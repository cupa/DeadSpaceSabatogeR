using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using DeadSpace.Formats.Binx;
using DeadSpace.Formats.M3g;
using DeadSpace.Gameplay.Player;
using DeadSpace.Import;
using UnityEngine;

namespace DeadSpace.Gameplay.Level
{
    /// <summary>
    /// The opening of the game (GameObjectCinematic, cinematic_sprawl in 01_gov_01): models/env_sprawl.m3g plays
    /// AC_CINEMATIC1, a minute-long flight past the Sprawl that ends behind Isaac, with the camera riding its
    /// Sprawl_Locator node. Its windows bring the opening titles in and out (TEXT_* / LOGO_*, a second's fade at
    /// each end), pull the clip planes in as the camera arrives and set the fog ("fog_near:a:b", "fog_far:a:b",
    /// overriding the level's until the end: only the level is fogged, not the flight's own model, whose planet,
    /// nebula and stars lie kilometres out); Isaac walks on the spot (AC_CINEMATIC1_LOOP)
    /// until the clip's player_walk_to_idle event, then stops (AC_CINEMATIC1_WALK_TO_IDLE). When he has, the
    /// cinematic's end triggers fire and play begins.
    /// </summary>
    public sealed class IntroCinematic : MonoBehaviour
    {
        public const string ModelFile = "models/env_sprawl.m3g";
        public const string TitlesLayout = "OPENING_TITLES";
        private const string Clip = "AC_CINEMATIC1";
        private const string CameraNode = "Sprawl_Locator";
        private const string WalkToIdleEvent = "player_walk_to_idle";
        private const string PlayerLoop = "AC_CINEMATIC1_LOOP";
        private const string PlayerWalkToIdle = "AC_CINEMATIC1_WALK_TO_IDLE";
        private const float TitleFadeSeconds = 1f;
        // The level's own fog (LevelFog), where a fog window has set only one end.
        private const float DefaultFogNear = 10f, DefaultFogFar = 25f;
        private float _fogNear = DefaultFogNear, _fogFar = DefaultFogFar;

        private readonly List<NodeTrackPlayer> _tracks = new();
        private readonly Dictionary<string, float> _titles = new();
        private AnimationDefinition _clip;
        private Transform _camera;
        private Camera.ThirdPersonCamera _view;
        private UnityEngine.Camera _lens;
        private float _near;
        private PlayerController _player;
        private LevelTriggers _triggers;
        private GameObject _model;
        private readonly Dictionary<Material, Material> _unfogged = new();
        private float _time;
        private bool _walking, _done;

        /// <summary>A title's opacity changed (entity of <see cref="TitlesLayout"/>, 0-1).</summary>
        public event Action<string, float> TitleChanged;

        /// <summary>The cinematic is over and its end triggers have fired.</summary>
        public event Action Finished;

        public bool IsPlaying => !_done;

        /// <summary>Starts the cinematic at <paramref name="actor"/>, or returns null if the model can't be had.</summary>
        public static IntroCinematic Play(Transform actor, GameAssets assets, LevelTriggers triggers, PlayerController player)
        {
            var file = assets.Models.Get(ModelFile);
            var definitions = assets.Animations.Get(ModelFile);
            if (file == null || definitions == null || !definitions.TryGet(Clip, out var clip)) return null;
            var view = UnityEngine.Camera.main != null ? UnityEngine.Camera.main.GetComponent<Camera.ThirdPersonCamera>() : null;
            if (view == null) return null;

            var cinematic = actor.gameObject.AddComponent<IntroCinematic>();
            cinematic._model = new GameObject("env_sprawl");
            cinematic._model.transform.SetParent(actor, false);
            var nodes = new Dictionary<M3gNode, Transform>();
            foreach (var root in file.Roots.OfType<M3gNode>().Where(n => n.Parent == null))
            {
                var model = assets.ModelBuilder.Build(root, ModelFile, cinematic._model.transform);
                foreach (var o in file.Objects)
                    if (o is M3gNode node && model[node] is { } t) nodes[node] = t;
            }
            foreach (var (node, t) in nodes)
            {
                if (node.AnimationTracks.Count > 0) cinematic._tracks.Add(new NodeTrackPlayer(t, node.AnimationTracks));
                if (node.Name == CameraNode) cinematic._camera = t;
            }
            if (cinematic._camera == null)
            {
                cinematic.DestroyModel();
                Destroy(cinematic);
                return null;
            }
            cinematic.KeepOutOfFog();
            cinematic._clip = clip;
            cinematic._triggers = triggers;
            cinematic._player = player;
            cinematic._view = view;
            cinematic._lens = view.GetComponent<UnityEngine.Camera>();
            cinematic._near = cinematic._lens.nearClipPlane;
            cinematic.Begin();
            return cinematic;
        }

        /// <summary>State 1: the flight starts, Isaac walks in place and the player has no say.</summary>
        private void Begin()
        {
            _player.Frozen = true;
            _player.TryPlayFullBody(PlayerLoop);
            _view.Anchor = _camera;
            _time = 0f;
            foreach (var window in _clip.Windows)
                if (IsTitle(window.Id)) _titles[window.Id] = 0f;
            Pose();
        }

        /// <summary>Jumps to the end (the port lets the opening be skipped).</summary>
        public void Skip()
        {
            if (_done) return;
            if (!_walking) _time = _clip.Duration;
            Finish();
        }

        private void Update()
        {
            if (_done) return;
            // On the real clock, as its score (cinematics/01) plays: the frames the level takes to settle after
            // loading are clamped in game time, and would leave the pictures behind the music. Only while the game
            // runs, though: the loading screen holds the level (and the music) paused until it is tapped away, and
            // the flight mustn't go on behind it.
            if (Time.timeScale > 0f && !AudioListener.pause) _time += Time.unscaledDeltaTime;
            if (!_walking && _clip.TryGetTrigger(WalkToIdleEvent, out var walk) && _time >= walk.Time)
            {
                // State 2: Isaac comes to a stop as the camera settles behind him.
                _walking = true;
                _player.SequenceEnded += OnPlayerSequenceEnded;
                if (!_player.TryPlayFullBody(PlayerWalkToIdle)) Finish();
            }
            Pose();
        }

        private void OnPlayerSequenceEnded(string clip)
        {
            if (clip == PlayerWalkToIdle) Finish();
        }

        /// <summary>
        /// The flight's model on materials of its own that the world fog doesn't reach. The fog windows (complete at
        /// 500 m to 1 km out) are for the level, which comes out of the black as the camera arrives; on this model
        /// they left the planet, nebula and starfield black and only the nearest rocks showing.
        /// </summary>
        private void KeepOutOfFog()
        {
            var fogAmount = Shader.PropertyToID("_FogAmount");
            foreach (var renderer in _model.GetComponentsInChildren<Renderer>(true))
            {
                var materials = renderer.sharedMaterials;
                for (var i = 0; i < materials.Length; i++)
                {
                    var source = materials[i];
                    if (source == null || !source.HasProperty(fogAmount)) continue;
                    if (!_unfogged.TryGetValue(source, out var copy))
                    {
                        copy = new Material(source) { name = source.name + " (no fog)" };
                        copy.SetFloat(fogAmount, 0f);
                        _unfogged[source] = copy;
                    }
                    materials[i] = copy;
                }
                renderer.sharedMaterials = materials;
            }
        }

        private void DestroyModel()
        {
            if (_model != null) Destroy(_model);
            _model = null;
            foreach (var material in _unfogged.Values) Destroy(material);
            _unfogged.Clear();
        }

        private void Pose()
        {
            var time = Mathf.Min(_time, _clip.Duration);
            var trackMs = (_clip.StartTime + time) * 1000f;
            foreach (var track in _tracks) track.Apply(trackMs);

            var fogged = false;
            foreach (var window in _clip.Windows)
            {
                var inside = window.Contains(time);
                var progress = window.End > window.Start ? Mathf.Clamp01((time - window.Start) / (window.End - window.Start)) : 1f;
                if (IsTitle(window.Id))
                {
                    var alpha = inside
                        ? Mathf.Clamp01(Mathf.Min(time - window.Start, window.End - time) / TitleFadeSeconds)
                        : 0f;
                    if (!Mathf.Approximately(_titles[window.Id], alpha))
                    {
                        _titles[window.Id] = alpha;
                        TitleChanged?.Invoke(window.Id, alpha);
                    }
                }
                else if (inside && TryRamp(window.Id, "clip_near:", progress, out var near)) _lens.nearClipPlane = Mathf.Max(0.01f, near);
                else if (inside && TryRamp(window.Id, "clip_far:", progress, out var far)) CameraClip.Override = far;
                else if (inside && TryRamp(window.Id, "fog_near:", progress, out var fogNear))
                {
                    _fogNear = fogNear;
                    fogged = true;
                }
                else if (inside && TryRamp(window.Id, "fog_far:", progress, out var fogFar))
                {
                    _fogFar = fogFar;
                    fogged = true;
                }
            }
            if (fogged) WorldFog.Set(_fogNear, _fogFar, Color.black);
        }

        private static bool IsTitle(string id) =>
            id.StartsWith("TEXT_", StringComparison.Ordinal) || id.StartsWith("LOGO_", StringComparison.Ordinal);

        /// <summary>A "name:from:to" window's value, from at its start to to at its end.</summary>
        private static bool TryRamp(string id, string prefix, float progress, out float value)
        {
            value = 0f;
            if (!id.StartsWith(prefix, StringComparison.Ordinal)) return false;
            var parts = id.Substring(prefix.Length).Split(':');
            if (parts.Length != 2 ||
                !float.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var from) ||
                !float.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var to)) return false;
            value = Mathf.Lerp(from, to, progress);
            return true;
        }

        /// <summary>State 3: control returns, the camera goes back behind Isaac and the end triggers fire.</summary>
        private void Finish()
        {
            if (_done) return;
            _done = true;
            _player.SequenceEnded -= OnPlayerSequenceEnded;
            if (_player.SequenceClip == PlayerLoop || _player.SequenceClip == PlayerWalkToIdle) _player.EndFullBody();
            _player.Frozen = false;
            _view.Anchor = null;
            _view.SnapBehindTarget();
            _lens.nearClipPlane = _near;
            // State 3 clears the clip override (clearClipOverride): back to the mode's far plane.
            CameraClip.Override = 0f;
            CameraClip.Apply(_lens);
            // State 3 clears the cinematic's overrides.
            WorldFog.Clear();
            foreach (var title in _titles.Keys.ToArray()) TitleChanged?.Invoke(title, 0f);
            DestroyModel();
            _triggers?.Fire(TriggerKind.End);
            Finished?.Invoke();
        }

        private void OnDestroy()
        {
            if (_player != null) _player.SequenceEnded -= OnPlayerSequenceEnded;
            DestroyModel();
        }
    }
}
