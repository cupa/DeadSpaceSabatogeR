using UnityEngine;

namespace DeadSpace.Gameplay.Player
{
    /// <summary>
    /// Bends the spine after animation so the weapon's barrel points at the look target when looking up or down.
    /// The aim clips are authored level; this adds the vertical aim on top, spread over a few spine bones.
    /// Runs after <see cref="Animation.CharacterAnimator"/> and before the laser sight reads the weapon pose.
    /// </summary>
    [DefaultExecutionOrder(50)]
    public sealed class AimPitchOffset : MonoBehaviour
    {
        [SerializeField] private float maxPitch = 85f;
        [SerializeField] private float blendSpeed = 6f;

        private Transform[] _spine;
        private Transform _character;
        private Transform _barrelStart;
        private Transform _barrelEnd;
        private float _weight;

        /// <summary>Whether the spine should track the aim (fades in and out).</summary>
        public bool Active { get; set; }

        /// <summary>What the bend follows.</summary>
        public enum Mode
        {
            /// <summary>Lines the weapon's barrel up with the look target (aiming).</summary>
            Barrel,
            /// <summary>
            /// Keeps the bend it had and adds how far the view has turned up or down since (holding a prop with
            /// kinesis: the gun isn't up, so lining up its barrel would bend him far back).
            /// </summary>
            View,
            /// <summary>Keeps the bend it had (an upper-body clip with its own arm work, firing stasis).</summary>
            Hold,
        }

        public Mode Follow
        {
            get => _mode;
            set
            {
                if (value == _mode) return;
                _bendAtSwitch = _applied;
                _barrelBlend = _mode == Mode.View && value == Mode.Barrel ? 0f : 1f;
                _mode = value;
                if (value == Mode.View) _viewAtSwitch = ViewPitch();
            }
        }

        private Mode _mode;
        private float _applied, _bendAtSwitch, _viewAtSwitch;
        private float _barrelBlend = 1f;
        private const float MaxViewBend = 45f;

        /// <summary>
        /// Point the barrel should face. Kept a few metres down the camera ray so nearby walls and floors
        /// don't demand impossible bends (bolts and sights still go to the real aim point).
        /// </summary>
        public Vector3 LookTarget { get; set; }

        /// <summary>The weapon in hand changed: its barrel is what gets lined up.</summary>
        public void SetBarrel(Transform barrelStart, Transform barrelEnd)
        {
            _barrelStart = barrelStart;
            _barrelEnd = barrelEnd;
        }

        public void Initialize(Transform character, Transform[] spineBones, Transform barrelStart, Transform barrelEnd)
        {
            _character = character;
            _spine = spineBones;
            _barrelStart = barrelStart;
            _barrelEnd = barrelEnd;
        }

        private void LateUpdate()
        {
            if (_spine == null || _spine.Length == 0) return;
            _weight = Mathf.MoveTowards(_weight, Active ? 1f : 0f, blendSpeed * Time.deltaTime);
            if (_weight <= 0f)
            {
                _applied = 0f;
                _bendAtSwitch = 0f;
                _barrelBlend = 1f;
                return;
            }

            if (_mode != Mode.Barrel)
            {
                if (_mode == Mode.View)
                    _applied = Mathf.Clamp(_bendAtSwitch + ViewPitch() - _viewAtSwitch, -MaxViewBend, MaxViewBend);
                Bend(_applied * _weight);
                return;
            }

            // Bending the spine moves the barrel origin, so refine over a few passes.
            var total = 0f;
            for (var pass = 0; pass < 3; pass++)
            {
                var angle = PitchError() * _weight;
                if (Mathf.Abs(angle) < 0.05f) break;
                Bend(angle);
                total += angle;
            }
            _applied = total / _weight;
            if (_barrelBlend < 1f)
            {
                // Ease out of the last kinesis bend as the gun comes back up.
                _barrelBlend = Mathf.MoveTowards(_barrelBlend, 1f, blendSpeed * Time.deltaTime);
                _applied = Mathf.Lerp(_bendAtSwitch, _applied, _barrelBlend);
                Bend(_applied * _weight - total);
            }
        }

        private void Bend(float angle)
        {
            var share = angle / _spine.Length;
            var axis = _character.right;
            foreach (var bone in _spine)
                bone.rotation = Quaternion.AngleAxis(share, axis) * bone.rotation;
        }

        /// <summary>How far up (negative) or down the look target is from level, seen from Isaac's chest.</summary>
        private float ViewPitch()
        {
            if (_character == null || _spine == null || _spine.Length == 0) return 0f;
            var axis = _character.right;
            var from = _spine[_spine.Length - 1].position;
            var forward = Vector3.ProjectOnPlane(_character.forward, Vector3.up);
            var target = Vector3.ProjectOnPlane(LookTarget - from, axis);
            if (forward.sqrMagnitude < 1e-6f || target.sqrMagnitude < 1e-6f) return 0f;
            return Mathf.Clamp(Vector3.SignedAngle(forward, target, axis), -maxPitch, maxPitch);
        }

        /// <summary>Signed vertical angle (degrees) from the barrel direction to the direction of the look target.</summary>
        private float PitchError()
        {
            var axis = _character.right;
            var barrel = Vector3.ProjectOnPlane(_barrelEnd.position - _barrelStart.position, axis);
            var target = Vector3.ProjectOnPlane(LookTarget - _barrelEnd.position, axis);
            if (barrel.sqrMagnitude < 1e-6f || target.sqrMagnitude < 1e-6f) return 0f;
            return Mathf.Clamp(Vector3.SignedAngle(barrel, target, axis), -maxPitch, maxPitch);
        }
    }
}
