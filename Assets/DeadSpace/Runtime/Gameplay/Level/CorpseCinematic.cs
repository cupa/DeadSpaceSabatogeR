using System.Collections.Generic;
using System.Linq;
using DeadSpace.Animation;
using DeadSpace.Formats.M3g;
using DeadSpace.Import;
using UnityEngine;

namespace DeadSpace.Gameplay.Level
{
    /// <summary>
    /// A scripted corpse (cinematics.prefabs.xml, object type "corpse"), as GameObjectCorpse: models/corpse.m3g
    /// waits in an idle pose picked by its event type and plays its scare when its controller's name is
    /// broadcast (an enter trigger nearby). A hanging corpse drops (ROOF_HANG_FALL), a thrown one appears and is
    /// flung across the room (THROWN), and a "taken" corpse is pulled away by a slasher's arms and removed.
    /// </summary>
    public sealed class CorpseCinematic : MonoBehaviour, ICheckpointState
    {
        public string CheckpointKey => CheckpointKeys.Of(transform, "corpse");

        // Played: the scare is over (fallen, thrown, or taken away).
        private bool _played;

        public string SaveState()
        {
            if (!_played) return null;
            var clip = Current;
            if (gameObject.activeSelf && clip is "ROOF_HANG_FALL" or "THROWN" or
                "ROOF_HANG_TAKEN" or "WALL_VENT_TAKEN" or "FLOOR_VENT_TAKEN" or "THROWN_TAKEN")
                return "clip:" + clip;
            return "played";
        }

        public void RestoreState(string state)
        {
            // The original saves the clip name during the scare and a removal record once it is over.
            switch (state)
            {
                case "clip:ROOF_HANG_FALL":
                case "clip:THROWN":
                    _played = true;
                    _model.SetActive(true);
                    Play(state.Substring(5));
                    return;
                case "clip:ROOF_HANG_TAKEN":
                case "clip:WALL_VENT_TAKEN":
                case "clip:FLOOR_VENT_TAKEN":
                case "clip:THROWN_TAKEN":
                    _played = true;
                    Taken(state.Substring(5));
                    return;
                case "played":
                    break;
                default:
                    return;
            }

            _played = true;
            ShowArms(false);
            switch (_eventType)
            {
                case "corpse_hang_fall":
                    Play("ROOF_HANG_FALL_IDLE");
                    break;
                case "corpse_thrown":
                    _model.SetActive(true);
                    Play("THROWN_IDLE");
                    break;
                default:
                    gameObject.SetActive(false);
                    break;
            }
        }
        public const string ModelFile = "models/corpse.m3g";
        private const string ArmsTexture = "textures/texture_slasher.m3g";

        private CharacterAnimator _animator;
        private readonly List<(NodeTrackPlayer Track, GameObject Node)> _arms = new();
        private AnimationSet _set;
        private string _controller;
        private string _eventType;
        private GameObject _model;
        private bool _armsShown;
        private LevelEvents _events;

        /// <summary>Builds the animated corpse in place of the scene's static one.</summary>
        public static CorpseCinematic Build(DeadSpace.World.ActorDefinition actor, string controllerName, string eventType,
            GameAssets assets, LevelEvents events, string objectsTexture = null)
        {
            var file = assets.Models.Get(ModelFile);
            if (file == null) return null;
            var root = file.Roots.OfType<M3gNode>().FirstOrDefault(n => n.Parent == null);
            var skinned = file.OfType<M3gSkinnedMesh>().FirstOrDefault(m => m.AnimationGroup != null);
            if (root == null || skinned == null) return null;

            // The scene carries the corpse as unanimated meshes: replace them.
            foreach (Transform child in actor.transform) child.gameObject.SetActive(false);

            var model = assets.ModelBuilder.Build(root, ModelFile, actor.transform);
            var corpse = actor.gameObject.AddComponent<CorpseCinematic>();
            corpse._model = model.Root;
            corpse._controller = controllerName;
            corpse._eventType = eventType;
            corpse._set = new AnimationSet(skinned.AnimationGroup, model, assets.Animations.Get(ModelFile));
            corpse._animator = model.Root.AddComponent<CharacterAnimator>();
            corpse._animator.Initialize(corpse._set);
            foreach (var skin in model.Root.GetComponentsInChildren<SkinnedMeshRenderer>(true)) skin.updateWhenOffscreen = true;

            // The slasher arms that drag a corpse away move on their own node tracks.
            foreach (var o in file.Objects)
                if (o is M3gNode node && node.Name != null && node.Name.StartsWith("MESH_arm") && model[node] is { } t)
                    corpse._arms.Add((node.AnimationTracks.Count > 0 ? new NodeTrackPlayer(t, node.AnimationTracks) : null, t.gameObject));

            // GameObjectCorpse::init: the body wears the level's objects sheet, the slasher arms the slasher's skin.
            var armRoots = corpse._arms.Select(a => a.Node.transform).ToList();
            Retexture(assets, model.Root, objectsTexture, r => !armRoots.Any(arm => r.transform.IsChildOf(arm)));
            Retexture(assets, model.Root, ArmsTexture, r => armRoots.Any(arm => r.transform.IsChildOf(arm)));

            corpse.Begin();
            corpse._events = events;
            events.Broadcast += corpse.OnEvent;
            return corpse;
        }

        /// <summary>Repairs older port saves that lost the removed actor's checkpoint record.</summary>
        public void RestoreBroadcast()
        {
            if (!_played && _events.HasBeenSent(_controller)) RestoreState("played");
        }

        /// <summary>Model::replaceTexture: the picked renderers draw texture file <paramref name="file"/>.</summary>
        /// <summary>
        /// A corpse for an enemy's cutscene (GameObjectCorpse made by ai::ActionIntroSequenceBrute): its body in the
        /// level's objects sheet and the slasher arms it carries hidden (showArms(false)), under
        /// <paramref name="parent"/>. Null if the model is missing.
        /// </summary>
        public static CharacterAnimator BuildProp(Transform parent, GameAssets assets, string objectsTexture)
        {
            var file = assets.Models.Get(ModelFile);
            var root = file?.Roots.OfType<M3gNode>().FirstOrDefault(n => n.Parent == null);
            var skinned = file?.OfType<M3gSkinnedMesh>().FirstOrDefault(m => m.AnimationGroup != null);
            if (root == null || skinned == null) return null;
            var model = assets.ModelBuilder.Build(root, ModelFile, parent);
            foreach (var skin in model.Root.GetComponentsInChildren<SkinnedMeshRenderer>(true)) skin.updateWhenOffscreen = true;
            var arms = new List<Transform>();
            foreach (var o in file.Objects)
                if (o is M3gNode node && node.Name != null && node.Name.StartsWith("MESH_arm") && model[node] is { } t)
                    arms.Add(t.transform);
            Retexture(assets, model.Root, objectsTexture, r => !arms.Any(arm => r.transform.IsChildOf(arm)));
            foreach (var arm in arms) arm.gameObject.SetActive(false);
            var animator = model.Root.AddComponent<CharacterAnimator>();
            animator.Initialize(new AnimationSet(skinned.AnimationGroup, model, assets.Animations.Get(ModelFile)));
            return animator;
        }

        private static void Retexture(GameAssets assets, GameObject root, string file, System.Func<Renderer, bool> pick)
        {
            var texture = string.IsNullOrEmpty(file) ? null : assets.Textures.GetFile(file);
            if (texture == null) return;
            foreach (var r in root.GetComponentsInChildren<Renderer>(includeInactive: true))
            {
                if (!pick(r)) continue;
                var materials = r.sharedMaterials;
                for (var i = 0; i < materials.Length; i++) materials[i] = assets.Materials.WithTexture(materials[i], texture);
                r.sharedMaterials = materials;
            }
        }

        /// <summary>GameObjectCorpse::init: the waiting pose for each kind of scare.</summary>
        private void Begin()
        {
            ShowArms(false);
            switch (_eventType)
            {
                case "corpse_hang_fall":
                case "corpse_hang_taken":
                    Play("ROOF_HANG_IDLE");
                    break;
                case "corpse_wall_vent_taken":
                    Play("WALL_VENT_IDLE");
                    break;
                case "corpse_floor_vent_taken":
                    Play("FLOOR_VENT_IDLE");
                    break;
                case "corpse_thrown_taken":
                    Play("THROWN_IDLE");
                    break;
                case "corpse_thrown":
                    _model.SetActive(false); // appears when it is thrown
                    break;
            }
        }

        /// <summary>GameObjectCorpse::onTrigger: its controller's name sets the scare off.</summary>
        private void OnEvent(string name)
        {
            if (_played || !string.Equals(name, _controller, System.StringComparison.OrdinalIgnoreCase)) return;
            _played = true;
            switch (Current)
            {
                case "ROOF_HANG_IDLE":
                    if (_eventType == "corpse_hang_fall") Play("ROOF_HANG_FALL");
                    else Taken("ROOF_HANG_TAKEN");
                    break;
                case "WALL_VENT_IDLE":
                    Taken("WALL_VENT_TAKEN");
                    break;
                case "FLOOR_VENT_IDLE":
                    Taken("FLOOR_VENT_TAKEN");
                    break;
                case "THROWN_IDLE" when _eventType == "corpse_thrown_taken":
                    Taken("THROWN_TAKEN");
                    break;
                case null when _eventType == "corpse_thrown":
                    _model.SetActive(true);
                    Play("THROWN");
                    break;
            }
        }

        private void Taken(string clip)
        {
            ShowArms(true);
            Play(clip);
        }

        private string Current
        {
            get
            {
                var clip = _animator.CurrentClip;
                return clip != null && clip.StartsWith("AC_") ? clip.Substring(3) : clip;
            }
        }

        private void Play(string clip) => _animator.Play("AC_" + clip, 0f, restart: true);

        private void LateUpdate()
        {
            if (_animator == null || !_model.activeSelf) return;
            if (_armsShown)
            {
                var definition = _set.DefinitionOf(_set.IndexOf(_animator.CurrentClip));
                if (definition != null)
                {
                    var timeMs = (definition.StartTime + Mathf.Min(_animator.ClipTime, definition.Duration)) * 1000f;
                    foreach (var (track, _) in _arms) track?.Apply(timeMs);
                }
            }
            if (!_animator.IsFinished) return;

            // GameObjectCorpse::onAnimEnd
            switch (Current)
            {
                case "ROOF_HANG_FALL":
                    Play("ROOF_HANG_FALL_IDLE");
                    break;
                case "THROWN":
                    Play("THROWN_IDLE");
                    break;
                case "ROOF_HANG_TAKEN":
                case "WALL_VENT_TAKEN":
                case "FLOOR_VENT_TAKEN":
                case "THROWN_TAKEN":
                    gameObject.SetActive(false);
                    break;
            }
        }

        private void ShowArms(bool shown)
        {
            _armsShown = shown;
            foreach (var (_, node) in _arms) node.SetActive(shown);
        }

        private void OnDestroy()
        {
            if (_events != null) _events.Broadcast -= OnEvent;
        }
    }
}
