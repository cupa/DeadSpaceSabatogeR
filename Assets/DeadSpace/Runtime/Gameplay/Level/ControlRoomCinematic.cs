using System.Collections.Generic;
using System.Linq;
using DeadSpace.Animation;
using DeadSpace.Formats.M3g;
using DeadSpace.Gameplay.Player;
using DeadSpace.Import;
using DeadSpace.World;
using UnityEngine;

namespace DeadSpace.Gameplay.Level
{
    /// <summary>
    /// The control room scene in 05_tube_01 (env_control_room, GameObjectCinematic2):
    /// <list type="bullet">
    /// <item>The room carries a hologram of the Sprawl over a projector (models/cutscene_prop_holgram.m3g), turning
    /// on the spot (LOOP_HOLOGRAM).</item>
    /// <item>When the desk is used it sends OBJ_TUBE_05. Isaac is put on the room's own transform and plays
    /// SECOND_CINEMATIC (camera mode 8: his locator_camera_Cinematic2). His clip starts the desk's screens one by
    /// one, and at cin2_hologram_warning the hologram shows its warnings (WARNING_DISPLAY_HOLOGRAM, back to the loop
    /// after).</item>
    /// <item>When his clip ends he is put on locator_cutscene_exit (GameObjectPlayable::onAnimEnd, state 0x1d). The
    /// hologram stays, turning on the spot: the room's own ending (stateTransition(2): "end" triggers, destroy) is
    /// never reached, as nothing sends it there.</item>
    /// </list>
    /// The warning panels' sheet (hologram_warning_locators) is drawn blended with its alpha, so only the panels and
    /// dots show and not the dark red around them.
    /// </summary>
    public sealed class ControlRoomCinematic : MonoBehaviour
    {
        public const string Prefab = "env_control_room";
        public const string ModelFile = "models/cutscene_prop_holgram.m3g";
        public const string StartEvent = "OBJ_TUBE_05";
        private const string ExitLocator = "locator_cutscene_exit";
        private const string LoopClip = "AC_LOOP_HOLOGRAM";
        private const string WarningClip = "AC_WARNING_DISPLAY_HOLOGRAM";
        private const string WarningTrigger = "cin2_hologram_warning";
        private const string WarningPanels = "hologram_warning_locators";

        private enum State { Waiting, Playing, Done }

        private readonly List<NodeTrackPlayer> _tracks = new();
        private State _state;
        private GameObject _model;
        private ControlDesk _desk;
        private PlayerController _player;
        private CharacterAnimator _animator;
        private LevelEvents _events;
        private Transform _exit;
        private float _loopFrom, _loopTo, _warningFrom, _warningTo;
        private float _timeMs;
        private bool _warningShown;

        public static ControlRoomCinematic Build(ActorDefinition room, ControlDesk desk, GameAssets assets, LevelEvents events,
            PlayerController player)
        {
            var file = assets.Models.Get(ModelFile);
            var definitions = assets.Animations.Get(ModelFile);
            var root = file?.Roots.OfType<M3gNode>().FirstOrDefault(n => n.Parent == null);
            if (root == null || definitions == null || definitions.Fps <= 0f ||
                !definitions.TryGet(LoopClip, out var loop) || !definitions.TryGet(WarningClip, out var warning)) return null;

            var cinematic = room.gameObject.AddComponent<ControlRoomCinematic>();
            var model = assets.ModelBuilder.Build(root, ModelFile, room.transform);
            cinematic._model = model.Root;
            BlendWithAlpha(model.Root, WarningPanels);
            // The room's own collision (collision_wall round the hologram, its floor and ceiling) is the cinematic
            // object's, outside the camera ray's mask: the scene's later shots are taken from behind that wall.
            var rig = FindFirstObjectByType<DeadSpace.Gameplay.Camera.ThirdPersonCamera>();
            if (rig != null)
                foreach (var collider in room.GetComponentsInChildren<Collider>(includeInactive: true))
                    if (!collider.transform.IsChildOf(model.Root.transform)) rig.IgnoreForAnchor(collider);
            foreach (var node in model.Nodes)
                if (node.AnimationTracks.Count > 0 && model[node] is { } target)
                    cinematic._tracks.Add(new NodeTrackPlayer(target, node.AnimationTracks) { ApplyVisibility = true });
            var msPerFrame = 1000f / definitions.Fps;
            cinematic._loopFrom = loop.StartFrame * msPerFrame;
            cinematic._loopTo = loop.EndFrame * msPerFrame;
            cinematic._warningFrom = warning.StartFrame * msPerFrame;
            cinematic._warningTo = warning.EndFrame * msPerFrame;
            cinematic._timeMs = cinematic._loopFrom;
            cinematic._desk = desk;
            cinematic._events = events;
            cinematic._player = player;
            cinematic._animator = player != null ? player.GetComponentInChildren<CharacterAnimator>() : null;
            foreach (var t in room.GetComponentsInChildren<Transform>(includeInactive: true))
                if (t.name == ExitLocator) { cinematic._exit = t; break; }
            cinematic.Pose();
            events.Broadcast += cinematic.OnEvent;
            return cinematic;
        }

        private static void BlendWithAlpha(GameObject root, string materialName)
        {
            Material blended = null;
            foreach (var renderer in root.GetComponentsInChildren<Renderer>(includeInactive: true))
            {
                var material = renderer.sharedMaterial;
                if (material == null || material.name != materialName) continue;
                if (blended == null)
                {
                    blended = new Material(material) { name = materialName };
                    blended.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
                    blended.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                    blended.SetFloat("_ZWrite", 0f);
                    blended.SetOverrideTag("RenderType", "Transparent");
                    blended.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent + (material.renderQueue - (int)UnityEngine.Rendering.RenderQueue.Geometry);
                }
                renderer.sharedMaterial = blended;
            }
        }

        private void OnDestroy()
        {
            if (_events != null) _events.Broadcast -= OnEvent;
            Unhook();
        }

        private void OnEvent(string name)
        {
            if (_state != State.Waiting || name != StartEvent || _player == null) return;
            // stateTransition(1): Isaac takes the room's transform and plays his part.
            if (!_player.PlayControlRoomScene(transform.position, SceneFacing.Of(transform))) return;
            _state = State.Playing;
            if (_animator != null) _animator.Triggered += OnTrigger;
            _player.SequenceEnded += OnSequenceEnded;
        }

        private void OnTrigger(string id)
        {
            if (ControlDesk.TryParseScreenTrigger(id, out var screen))
            {
                if (_desk != null) _desk.StartScreen(screen);
            }
            else if (id == WarningTrigger)
            {
                _warningShown = true;
                _timeMs = _warningFrom;
            }
        }

        private void OnSequenceEnded(string clip)
        {
            if (clip != IsaacRig.Clips.SecondCinematic) return;
            Unhook();
            if (_exit != null)
            {
                _player.Teleport(_exit.position, SceneFacing.Of(_exit));
                _player.CutToIdle();
            }
            _state = State.Done;
        }

        private void Unhook()
        {
            if (_animator != null) _animator.Triggered -= OnTrigger;
            if (_player != null) _player.SequenceEnded -= OnSequenceEnded;
        }

        private void Update()
        {
            _timeMs += Time.deltaTime * 1000f;
            if (_warningShown)
            {
                // onAnimEnd: back to the loop.
                if (_timeMs >= _warningTo)
                {
                    _warningShown = false;
                    _timeMs = _loopFrom;
                }
            }
            else if (_timeMs >= _loopTo && _loopTo > _loopFrom)
            {
                _timeMs = _loopFrom + (_timeMs - _loopFrom) % (_loopTo - _loopFrom);
            }
            Pose();
        }

        private void Pose()
        {
            foreach (var track in _tracks) track.Apply(_timeMs);
        }
    }
}
