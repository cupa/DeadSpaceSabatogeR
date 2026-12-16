using System;
using System.Collections.Generic;
using DeadSpace.Input;
using UnityEngine;

namespace DeadSpace.Gameplay.Level
{
    /// <summary>
    /// The Interact action: uses the nearest usable object in reach that isn't behind a wall (items, control
    /// panels, lockers, lift buttons, doors...). With an enemy in reach
    /// of the plasma saw, Interact swings the saw at it instead.
    /// </summary>
    public sealed class PlayerInteraction : MonoBehaviour
    {
        [SerializeField] private float reach = 2.2f;
        // Height of the object relative to the player's feet, so stacked lift buttons don't share reach. Panels
        // and racks sit 1.3-1.8 m up; power boxes mounted high on the wall (2.3 m+) are out of reach and get shot.
        [SerializeField] private float minHeight = -1f;
        [SerializeField] private float maxHeight = 2.1f;
        [SerializeField] private float eyeHeight = 1.4f;

        private readonly List<IInteractable> _usables = new();
        private GameInput _input;
        // While an enemy has hold of Isaac, Interact is his struggle, not a use.
        private Player.PlayerGrapple _grapple;
        private Player.PlayerController _controller;
        private Transform _player;
        private int _sightMask;

        /// <summary>The object Interact would use now, or null.</summary>
        public IInteractable Focus { get; private set; }

        /// <summary>Interact has something to do now: an object in reach, the saw's target, or a creature to fight off.</summary>
        public bool WantsUse => Focus != null || _sawTarget || (_grapple != null && _grapple.IsActive);
        private bool _sawTarget;

        /// <summary>The focus changed (for the HUD prompt); null when nothing is in reach.</summary>
        public event Action<IInteractable> FocusChanged;

        /// <summary>Something usable that appeared later (a reward in an opened box).</summary>
        public void Add(IInteractable usable) => _usables.Add(usable);

        public void Initialize(GameInput input, Transform player, IEnumerable<IInteractable> usables, int sightMask)
        {
            _input = input;
            _player = player;
            _usables.AddRange(usables);
            _sightMask = sightMask;
            _grapple = player.GetComponent<Player.PlayerGrapple>();
            _controller = player.GetComponent<Player.PlayerController>();
        }

        private void Update()
        {
            if (_player == null) return;
            var grappled = _grapple != null && _grapple.IsActive;
            // A threat comes before any item: the saw's arrow replaces the prompt.
            var sawTarget = !grappled && _controller != null && _controller.TryGetSlashTarget(out _);
            _sawTarget = sawTarget;
            var focus = grappled || sawTarget ? null : FindFocus();
            if (!ReferenceEquals(focus, Focus))
            {
                Focus = focus;
                FocusChanged?.Invoke(focus);
            }
            if (_input == null || !_input.InteractPressed) return;
            if (sawTarget) _controller.TrySlashEnemy();
            else Focus?.Interact();
        }

        private IInteractable FindFocus()
        {
            IInteractable best = null;
            var bestDistance = reach * reach;
            var feet = _player.position;
            var eye = feet + Vector3.up * eyeHeight;
            for (var i = 0; i < _usables.Count; i++)
            {
                var usable = _usables[i];
                if (usable == null || !usable.CanInteract) continue;
                var target = usable.InteractPosition;
                var delta = target - feet;
                if (delta.y < minHeight || delta.y > maxHeight) continue;
                delta.y = 0;
                var distance = delta.sqrMagnitude;
                if (distance >= bestDistance) continue;
                // GameObjectInteractive::canInteract asks aiCanSee only of the objects that set it (control panels,
                // corpses, lockers, switches); items are taken by reach alone. The Peng on the reactor platform sits
                // inside the flip switch's collision and was never in sight.
                if (usable is not Pickup && !InSight(eye, target, usable.Owner)) continue;
                best = usable;
                bestDistance = distance;
            }
            return best;
        }

        /// <summary>
        /// Nothing but the object itself between the player's eyes and it. Level walls are one-sided, so the
        /// line is tested both ways: a wall seen from behind is still a wall.
        /// </summary>
        private bool InSight(Vector3 eye, Vector3 target, Transform owner)
        {
            // Items sit inside their containers, and a locker set into a wall sits behind the wall's collision (a
            // solid block nearly a metre deep, with no hole where the locker is): the line stops that far short.
            var toEye = eye - target;
            var near = target + toEye * Mathf.Min(SightStandOff / Mathf.Max(toEye.magnitude, 1e-3f), 0.5f);
            if (Clear(eye, near, owner) && Clear(near, eye, owner)) return true;
            var recess = target + toEye * Mathf.Min(RecessDepth / Mathf.Max(toEye.magnitude, 1e-3f), 0.8f);
            return Clear(eye, recess, owner) && Clear(recess, eye, owner);
        }

        private const float SightStandOff = 0.3f;
        private const float RecessDepth = 0.95f;

        private bool Clear(Vector3 from, Vector3 to, Transform owner)
        {
            if (!Physics.Linecast(from, to, out var hit, _sightMask, QueryTriggerInteraction.Ignore)) return true;
            return owner != null && hit.collider.transform.IsChildOf(owner);
        }
    }
}
