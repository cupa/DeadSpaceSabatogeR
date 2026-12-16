using System;
using System.Collections.Generic;
using UnityEngine;

namespace DeadSpace.Gameplay.Combat
{
    /// <summary>
    /// Something the stasis module can slow down (GameObject::startStasis / endStasis). While in stasis its
    /// owner runs at <see cref="Factor"/> of its normal speed: necromorphs and loose props at 0.1 (Tweaks
    /// 0x104-0x110), a malfunctioning door at 0.2 (0xd68). Owners read <see cref="TimeScale"/>.
    /// </summary>
    public sealed class Stasis : MonoBehaviour
    {
        /// <summary>Everything that can be put in stasis right now.</summary>
        public static readonly List<Stasis> All = new();

        /// <summary>Any target went into (true) or came out of (false) stasis: for the stasis cloud.</summary>
        public static event Action<Stasis, bool> Changed;

        /// <summary>Speed while in stasis.</summary>
        public float Factor { get; set; } = 0.1f;

        /// <summary>Where the stasis cloud sits, relative to the object, and how big it is.</summary>
        public Vector3 EffectOffset { get; set; } = Vector3.up;
        public float EffectScale { get; set; } = 1f;

        /// <summary>Whether it can be stasised at the moment (a door only while it malfunctions). Null: always.</summary>
        public Func<bool> CanApply { get; set; }

        public float Remaining { get; private set; }
        public bool IsActive => Remaining > 0f;
        public float TimeScale => IsActive ? Factor : 1f;

        /// <summary>Started or ended for this object.</summary>
        public event Action<bool> StateChanged;

        /// <summary>Puts it in stasis for <paramref name="seconds"/> (restarting the time if it already is).</summary>
        public bool Apply(float seconds)
        {
            if (!enabled || (CanApply != null && !CanApply())) return false;
            var was = IsActive;
            Remaining = seconds;
            if (!was) Notify(true);
            return true;
        }

        public void End()
        {
            if (!IsActive) return;
            Remaining = 0f;
            Notify(false);
        }

        private void Notify(bool on)
        {
            StateChanged?.Invoke(on);
            Changed?.Invoke(this, on);
        }

        private void OnEnable() => All.Add(this);

        private void OnDisable()
        {
            All.Remove(this);
            End();
        }

        private void Update()
        {
            if (!IsActive) return;
            Remaining -= Time.deltaTime;
            if (Remaining <= 0f)
            {
                Remaining = 0f;
                Notify(false);
            }
        }
    }
}
