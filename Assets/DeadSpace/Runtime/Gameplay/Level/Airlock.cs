using UnityEngine;

namespace DeadSpace.Gameplay.Level
{
    /// <summary>
    /// An airlock (ScriptAirlock: "script_airlock", "script_zerogairlock"): two member doors, the outer one marked
    /// "vacuum" (DSScriptMemberComponent Type). While either door is open the other is held shut (setLockDown).
    /// Opening the outer door lets the outside in: the level's environment takes on the airlock's flags (vacuum,
    /// and for a zero-G airlock no gravity either). When the outer door has shut again with Isaac on the inner
    /// side, the flags come off.
    /// </summary>
    public sealed class Airlock : MonoBehaviour
    {
        private enum State { Closed, InnerOpen, OuterOpen }

        private Door _inner, _outer;
        private EnvironmentFlags _flags;
        private LevelEnvironment _environment;
        private Transform _player;
        private State _state;

        public void Initialize(Door inner, Door outer, EnvironmentFlags flags, LevelEnvironment environment, Transform player)
        {
            _inner = inner;
            _outer = outer;
            _flags = flags;
            _environment = environment;
            _player = player;
        }

        private void Update()
        {
            switch (_state)
            {
                case State.Closed:
                    if (_inner != null && _inner.IsOpening) Go(State.InnerOpen);
                    else if (_outer != null && _outer.IsOpening) Go(State.OuterOpen);
                    break;
                case State.InnerOpen:
                    if (_inner == null || !_inner.IsOpening) Go(State.Closed);
                    break;
                case State.OuterOpen:
                    if (_outer == null || !_outer.IsOpening) Go(State.Closed);
                    break;
            }
        }

        private void Go(State next)
        {
            var was = _state;
            _state = next;
            // ScriptAirlock::stateTransition: the door not in use is locked down while the other is open.
            if (_outer != null && (was == State.InnerOpen) != (next == State.InnerOpen)) _outer.SetLockdown(next == State.InnerOpen);
            if (_inner != null && (was == State.OuterOpen) != (next == State.OuterOpen)) _inner.SetLockdown(next == State.OuterOpen);
            if (next == State.OuterOpen) _environment?.Set(_flags, true);
            else if (next == State.Closed && was == State.OuterOpen && PlayerInside()) _environment?.Set(_flags, false);
        }

        /// <summary>
        /// Isaac is on the airlock's pressurised side of the outer door (the script stands at that door facing out,
        /// and checks the player is behind it): in the chamber or further in.
        /// </summary>
        private bool PlayerInside()
        {
            if (_player == null || _inner == null || _outer == null) return true;
            var outward = _outer.transform.position - _inner.transform.position;
            return Vector3.Dot(_player.position - _outer.transform.position, outward) < 0f;
        }
    }
}
