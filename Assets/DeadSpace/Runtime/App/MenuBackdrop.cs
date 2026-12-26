using System.Collections.Generic;
using System.Linq;
using DeadSpace.Formats.Binx;
using DeadSpace.Formats.M3g;
using DeadSpace.Gameplay.Level;
using DeadSpace.Import;
using UnityEngine;

namespace DeadSpace.App
{
    /// <summary>
    /// The 3D scene behind the main menu (LayerMainMenu's hub, models/main_menu.m3g): a store room seen from its
    /// camera_02 node. Each screen has a camera move into place and a hold (AC_OPTIONS then AC_OPTIONS_LOOP, ...);
    /// going back plays the move in reverse. AC_STORY carries the camera off as a game starts.
    /// </summary>
    public sealed class MenuBackdrop : MonoBehaviour
    {
        public const string ModelFile = "models/main_menu.m3g";
        private const string CameraNode = "camera_02";
        // LayerMainMenu sets its camera's vertical field of view to 55 degrees over the screen's aspect (width /
        // height): about 37 on the 3:2 phones it was made for, 25 on a 19.5:9 one.
        private const float FieldOfViewTimesAspect = 55f;

        private readonly List<NodeTrackPlayer> _tracks = new();
        private AnimationDefinitions _clips;
        private Transform _cameraNode;
        private UnityEngine.Camera _camera;
        private AnimationDefinition _playing;
        private string _then;
        private float _time;
        private bool _reverse, _moving;

        /// <summary>Time left in a camera move, excluding the idle clip that follows it.</summary>
        public float MoveRemaining => _moving ? Mathf.Max(0f, _playing.Duration - _time) : 0f;
        public bool IsSettled => MoveRemaining <= 0f;

        public static MenuBackdrop Build(GameAssets assets, UnityEngine.Camera camera)
        {
            var file = assets.Models.Get(ModelFile);
            var clips = assets.Animations.Get(ModelFile);
            if (file == null || clips == null) return null;
            var backdrop = new GameObject("Main Menu").AddComponent<MenuBackdrop>();
            backdrop._clips = clips;
            backdrop._camera = camera;
            foreach (var root in file.Roots.OfType<M3gNode>().Where(n => n.Parent == null))
            {
                var model = assets.ModelBuilder.Build(root, ModelFile, backdrop.transform);
                foreach (var o in file.Objects)
                {
                    if (o is not M3gNode node || model[node] is not { } t) continue;
                    if (node.AnimationTracks.Count > 0) backdrop._tracks.Add(new NodeTrackPlayer(t, node.AnimationTracks));
                    if (node.Name == CameraNode) backdrop._cameraNode = t;
                }
            }
            // LayerMainMenu::updateCameraAnimation runs the room's moving textures on a clock of their own, whatever the
            // camera does: the bar and lines sweeping the hologram screens, and the drifting dust.
            var textures = backdrop.gameObject.AddComponent<AmbientAnimations>();
            foreach (var appearance in file.OfType<M3gAppearance>())
                if (appearance.AnimationTracks.Count > 0) textures.AddMaterial(appearance, assets.Materials.Get(appearance, ModelFile));
            return backdrop;
        }

        /// <summary>The view's height in degrees on a screen of this shape: the original's, however wide the screen.</summary>
        public static float FieldOfView(float aspect) => FieldOfViewTimesAspect / Mathf.Max(aspect, 0.1f);

        /// <summary>Plays a move (e.g. "OPTIONS"), then holds on its loop ("OPTIONS_LOOP") if it has one.</summary>
        public void Play(string move)
        {
            if (!_clips.TryGet("AC_" + move, out var clip)) return;
            _playing = clip;
            _then = _clips.TryGet("AC_" + move + "_LOOP", out _) ? "AC_" + move + "_LOOP" : null;
            _reverse = false;
            _moving = true;
            _time = 0f;
        }

        /// <summary>Plays a move backwards (leaving its screen), ending on its first frame.</summary>
        public void Reverse(string move, string thenHold)
        {
            if (!_clips.TryGet("AC_" + move, out var clip)) return;
            _playing = clip;
            _then = thenHold != null ? "AC_" + thenHold : null;
            _reverse = true;
            _moving = true;
            _time = 0f;
        }

        /// <summary>Holds a still pose (a _LOOP clip) at once.</summary>
        public void Hold(string loop)
        {
            if (!_clips.TryGet("AC_" + loop, out var clip)) return;
            _playing = clip;
            _then = null;
            _reverse = false;
            _moving = false;
            _time = 0f;
        }

        private void LateUpdate()
        {
            if (_playing == null) return;
            _time += Time.unscaledDeltaTime;
            if (_moving && _time >= _playing.Duration)
            {
                _moving = false;
                if (_then != null && _clips.TryGet(_then, out var next))
                {
                    _playing = next;
                    _then = null;
                    _reverse = false;
                    _time = 0f;
                }
            }
            var t = Mathf.Min(_time, _playing.Duration);
            if (_reverse) t = _playing.Duration - t;
            var ms = (_playing.StartTime + t) * 1000f;
            foreach (var track in _tracks) track.Apply(ms);
            if (_cameraNode != null && _camera != null)
            {
                _camera.transform.SetPositionAndRotation(_cameraNode.position, _cameraNode.rotation);
                _camera.fieldOfView = FieldOfView(_camera.aspect);
                _camera.nearClipPlane = 0.05f;
            }
        }
    }
}
