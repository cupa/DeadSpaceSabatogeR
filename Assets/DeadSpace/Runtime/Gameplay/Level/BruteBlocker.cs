using System.Collections.Generic;
using DeadSpace.Audio;
using UnityEngine;

namespace DeadSpace.Gameplay.Level
{
    /// <summary>
    /// A barricade a brute bursts through as it enters (intobj_bruteBlocker, the brute locator GameWorld::findClosestLocator
    /// finds): ai::ActionSpawnSequenceBrute plays its AC_intobj_bruteBlocker_break clip once, with the smash sound, and
    /// what was in the way is gone. Until then it stands still.
    /// </summary>
    public sealed class BruteBlocker : MonoBehaviour
    {
        private const string SmashSound = "deadspace/props/brute_smash";

        private static readonly List<BruteBlocker> _all = new();

        private readonly List<NodeTrackPlayer> _parts = new();
        private SoundPlayer _sounds;
        private float _fromMs, _toMs, _timeMs;
        private bool _breaking;

        public bool IsBroken { get; private set; }

        /// <summary>
        /// The camera the entrance is watched from, if the blocker has one (camera_bruteblocker: 04_food_02's,
        /// in env_flesh_processing). Its node tracks move with the break clip.
        /// </summary>
        public Transform CutCamera { get; private set; }

        private void OnEnable() => _all.Add(this);
        private void OnDisable() => _all.Remove(this);

        public void Initialize(IEnumerable<NodeTrackPlayer> parts, float fromMs, float toMs, SoundPlayer sounds)
        {
            _parts.AddRange(parts);
            _fromMs = _timeMs = fromMs;
            _toMs = toMs;
            _sounds = sounds;
            foreach (var node in GetComponentsInChildren<Transform>(includeInactive: true))
                if (node.name == "camera_bruteblocker") CutCamera = node;
            Pose();
        }

        /// <summary>The unbroken blocker nearest <paramref name="point"/>, or null.</summary>
        public static BruteBlocker Nearest(Vector3 point)
        {
            BruteBlocker best = null;
            var bestDistance = float.MaxValue;
            foreach (var blocker in _all)
            {
                if (blocker.IsBroken) continue;
                var d = (blocker.transform.position - point).sqrMagnitude;
                if (d >= bestDistance) continue;
                bestDistance = d;
                best = blocker;
            }
            return best;
        }

        public void Smash()
        {
            if (IsBroken) return;
            IsBroken = true;
            _breaking = true;
            _sounds?.Play(SmashSound, transform.position, priority: true);
            foreach (var solid in GetComponentsInChildren<Collider>()) solid.enabled = false;
        }

        private void Update()
        {
            if (!_breaking) return;
            _timeMs = Mathf.MoveTowards(_timeMs, _toMs, Time.deltaTime * 1000f);
            Pose();
            if (Mathf.Approximately(_timeMs, _toMs)) _breaking = false;
        }

        private void Pose()
        {
            foreach (var part in _parts) part.Apply(_timeMs);
        }
    }
}
