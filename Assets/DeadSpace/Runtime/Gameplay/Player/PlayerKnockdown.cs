using DeadSpace.Animation;
using DeadSpace.Audio;
using DeadSpace.Formats.Binx;
using UnityEngine;

namespace DeadSpace.Gameplay.Player
{
    /// <summary>
    /// Isaac bowled over by a brute's charge (HitEvent::initKnock → GameObjectPlayable state 8,
    /// stateTransitionKnockDown): "deadspace/player/damage/normal", the camera swings in to the knockback view
    /// (mode 7, locator_camera_position_knockback, 300 ms) and he is thrown back on his back
    /// (KNOCKBACK_BRUTE_HEADBUTT, its travel from the clip's locator_offset), lies there
    /// (KNOCKBACK_BRUTE_HEADBUTT_ON_GROUND) and gets up (_GETUP), then is himself again (state 0, camera mode 2).
    /// Killed by it, he stays down.
    /// A blast (an exploder, its sac, an explosive can) that he lives through knocks him down the same way: the
    /// original's knockdown state 0 plays the very same sound and clips, only without turning him first.
    /// </summary>
    public sealed class PlayerKnockdown : MonoBehaviour
    {
        public const string Headbutt = "AC_KNOCKBACK_BRUTE_HEADBUTT";
        public const string OnGround = "AC_KNOCKBACK_BRUTE_HEADBUTT_ON_GROUND";
        public const string GetUp = "AC_KNOCKBACK_BRUTE_HEADBUTT_GETUP";
        private const string Camera = "locator_camera_position_knockback";
        private const string DamageSound = "deadspace/player/damage/normal";
        private const float CameraInSeconds = 0.3f, CameraOutSeconds = 0.5f;

        private enum Step { None, Headbutt, OnGround, GetUp }

        private PlayerController _controller;
        private PlayerHealth _health;
        private CharacterAnimator _animator;
        private CharacterController _body;
        private RootMotion _rootMotion;
        private AnimationDefinitions _definitions;
        private SoundPlayer _sounds;
        private Transform _camera;
        private Step _step;
        private float _travelled;
        private float _fall;

        /// <summary>He is down (thrown, lying or getting up).</summary>
        public bool IsDown => _step != Step.None;

        public void Initialize(PlayerController controller, PlayerHealth health, CharacterAnimator animator, RootMotion rootMotion,
            AnimationDefinitions definitions, SoundPlayer sounds)
        {
            _controller = controller;
            _health = health;
            _animator = animator;
            _rootMotion = rootMotion;
            _definitions = definitions;
            _sounds = sounds;
            _body = GetComponent<CharacterController>();
            _camera = FindDeep(transform, Camera);
            _controller.SequenceEnded += OnSequenceEnded;
            _health.Died += OnDied;
            _health.Blasted += OnBlasted;
        }

        private void OnDestroy()
        {
            if (_controller != null) _controller.SequenceEnded -= OnSequenceEnded;
            if (_health != null)
            {
                _health.Died -= OnDied;
                _health.Blasted -= OnBlasted;
            }
        }

        /// <summary>Knocks him down, thrown away from <paramref name="from"/>. False if he can't be (already down, held, dead).</summary>
        public bool KnockDown(Vector3 from) => KnockDown((Vector3?)from);

        // stateTransitionKnockDown(0): no direction, he goes over backwards whichever way he faces.
        private void OnBlasted() => KnockDown(null);

        /// <summary>
        /// The boss's tongue knocks him down (GameObjectBoss::updateHit, HitEvent::initKnock). Its slam, stab and
        /// lash put him over backwards as he stands (knockdown state 0); a sweep (states 1 and 2) turns him side-on
        /// to the boss first, facing along the boss-to-Isaac line turned a quarter (mirrored for the other sweep),
        /// so the fall carries him off sideways (stateTransitionKnockDown, updateFacing).
        /// </summary>
        public bool KnockedByBoss(Vector3 boss, int sweep)
        {
            if (sweep == 0) return KnockDown(null);
            var d = transform.position - boss;
            var side = new Vector3(d.z, 0f, -d.x);
            if (sweep == 2) side = -side;
            return KnockDown(transform.position + side);
        }

        private bool KnockDown(Vector3? from)
        {
            if (IsDown || _health.IsDead || _controller.IsGrappled) return false;
            if (from.HasValue)
            {
                var toward = from.Value - transform.position;
                toward.y = 0f;
                // He faces what hit him, so the clip throws him back away from it.
                if (toward.sqrMagnitude > 1e-4f) transform.rotation = Quaternion.LookRotation(toward);
            }
            if (!_controller.TryPlayFullBody(Headbutt)) return false;
            _step = Step.Headbutt;
            _travelled = 0f;
            _fall = 0f;
            _sounds?.Play(DamageSound, transform.position);
            if (_camera != null) _controller.ViewCamera?.BlendTo(_camera, CameraInSeconds);
            return true;
        }

        private void Update()
        {
            if (_step != Step.Headbutt || _rootMotion == null || _body == null || !_body.enabled) return;
            // The clip's own travel, back along his facing (GameObjectPlayable's offset node).
            var definition = _definitions != null && _definitions.TryGet(Headbutt, out var d) ? d : null;
            var travelled = _rootMotion.Forward(definition, _animator.ClipTime);
            var step = travelled - _travelled;
            _travelled = travelled;
            _fall = _body.isGrounded ? -1f : _fall - 20f * Time.deltaTime;
            _body.Move(transform.forward * step + Vector3.up * (_fall * Time.deltaTime));
        }

        private void OnSequenceEnded(string clip)
        {
            if (_health.IsDead) return;
            switch (_step)
            {
                case Step.Headbutt when clip == Headbutt:
                    _step = Step.OnGround;
                    if (!_controller.TryPlayFullBody(OnGround)) StandUp();
                    break;
                case Step.OnGround when clip == OnGround:
                    _step = Step.GetUp;
                    if (!_controller.TryPlayFullBody(GetUp)) Finish();
                    break;
                case Step.GetUp when clip == GetUp:
                    Finish();
                    break;
            }
        }

        private void StandUp()
        {
            _step = Step.GetUp;
            if (!_controller.TryPlayFullBody(GetUp)) Finish();
        }

        private void Finish()
        {
            _step = Step.None;
            _controller.ViewCamera?.BlendTo(null, CameraOutSeconds);
        }

        // Killed by it he stays down (state 0x1a), and the death camera takes over.
        private void OnDied() => _step = Step.None;

        private static Transform FindDeep(Transform root, string name)
        {
            if (root.name == name) return root;
            foreach (Transform child in root)
            {
                var found = FindDeep(child, name);
                if (found != null) return found;
            }
            return null;
        }
    }
}
