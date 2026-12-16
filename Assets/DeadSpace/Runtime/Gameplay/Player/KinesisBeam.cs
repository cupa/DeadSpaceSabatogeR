using DeadSpace.Audio;
using DeadSpace.Gameplay.Level;
using UnityEngine;

namespace DeadSpace.Gameplay.Player
{
    /// <summary>
    /// What kinesis looks and sounds like (GameObjectTelekinesisBeam): the beam (fx_telekenisis_beam.m3g, a
    /// unit-long strip along -Z) runs from Isaac's locator_stasis_firepoint to the held prop, stretched to reach it
    /// and scrolling its texture (two widths every 800 ms, the model's own track); it fades in on a grab and out on
    /// release. The module's sounds: activate on a grab, a loop while holding, launch on a throw.
    /// </summary>
    public sealed class KinesisBeam : MonoBehaviour
    {
        private const string ActivateSound = "deadspace/kinesis/activate";
        private const string LoopSound = "deadspace/kinesis/loop";
        private const string LaunchSound = "deadspace/kinesis/launch";
        private const float ScrollSeconds = 0.8f;
        private const float ScrollWidths = 2f;
        private const float FadeSeconds = 0.4f;
        private static readonly int BaseMapST = Shader.PropertyToID("_BaseMap_ST");
        private static readonly int BaseColor = Shader.PropertyToID("_BaseColor");

        private PlayerKinesis _kinesis;
        private Transform _firePoint;
        private Transform _beam;
        private Renderer[] _renderers;
        private MaterialPropertyBlock _block;
        private SoundPlayer _sounds;
        private SoundHandle _loop;
        private KinesisObject _target;
        private float _alpha;

        /// <param name="beam">The beam model's root, outside the player's hierarchy.</param>
        public void Initialize(PlayerKinesis kinesis, Transform firePoint, Transform beam, SoundPlayer sounds)
        {
            _kinesis = kinesis;
            _firePoint = firePoint != null ? firePoint : transform;
            _beam = beam;
            _renderers = beam.GetComponentsInChildren<Renderer>(includeInactive: true);
            _block = new MaterialPropertyBlock();
            _sounds = sounds;
            kinesis.Grabbed += OnGrabbed;
            kinesis.Released += OnReleased;
            Show(false);
        }

        private void OnDestroy()
        {
            if (_kinesis != null)
            {
                _kinesis.Grabbed -= OnGrabbed;
                _kinesis.Released -= OnReleased;
            }
            if (_sounds != null) _sounds.Stop(_loop);
            if (_beam != null) Destroy(_beam.gameObject);
        }

        private void OnGrabbed(KinesisObject target)
        {
            _target = target;
            if (_sounds == null) return;
            _sounds.PlayAttached(ActivateSound, transform);
            _sounds.Stop(_loop);
            _loop = _sounds.PlayAttached(LoopSound, transform);
        }

        private void OnReleased(KinesisObject target, bool thrown)
        {
            if (_sounds == null) return;
            _sounds.Stop(_loop);
            if (thrown) _sounds.PlayAttached(LaunchSound, transform);
        }

        private void LateUpdate()
        {
            if (_beam == null) return;
            var holding = _kinesis != null && _kinesis.IsHolding;
            _alpha = Mathf.MoveTowards(_alpha, holding ? 1f : 0f, Time.deltaTime / FadeSeconds);
            if (_alpha <= 0f || _target == null)
            {
                Show(false);
                return;
            }

            var from = _firePoint.position;
            var to = _target.Body.worldCenterOfMass;
            var span = to - from;
            var length = span.magnitude;
            if (length < 0.05f)
            {
                Show(false);
                return;
            }
            _beam.SetPositionAndRotation(from, Quaternion.LookRotation(-span / length, Vector3.up));
            _beam.localScale = new Vector3(1f, 1f, length);

            var scroll = Mathf.Repeat(Time.time, ScrollSeconds) / ScrollSeconds * ScrollWidths;
            _block.SetVector(BaseMapST, new Vector4(1f, 1f, scroll, 0f));
            _block.SetColor(BaseColor, new Color(1f, 1f, 1f, _alpha));
            foreach (var r in _renderers)
                if (r != null) r.SetPropertyBlock(_block);
            Show(true);
        }

        private void Show(bool visible)
        {
            if (_renderers == null) return;
            foreach (var r in _renderers)
                if (r != null && r.enabled != visible) r.enabled = visible;
        }
    }
}
