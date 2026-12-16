using System.Collections.Generic;
using DeadSpace.Audio;
using DeadSpace.Gameplay.Combat;
using DeadSpace.Gameplay.Player;
using UnityEngine;

namespace DeadSpace.Gameplay.Level
{
    /// <summary>
    /// A stomp box (intobj_stompbox_col): a stomp landing next to it, or any shot or blow, smashes it
    /// (GameObjectStompBox::onHit) and frees the pickup inside at its centre. The box is swapped for the model's
    /// intobj_stompbox_broken, whose chunks fly apart on its "_break" clip and are then removed
    /// (GameObjectTelekinesable::switchToBroken / onAnimEnd).
    /// Breaking it counts as its "use". Until then kinesis can lift it (GameObjectStompBox::isTelekinesisable), item
    /// and all, and a throw smashes it on the first thing it touches (GameObjectTelekinesable::contactProcessed).
    /// </summary>
    public sealed class StompBox : MonoBehaviour, IDamageable, ICheckpointState
    {
        public string CheckpointKey => CheckpointKeys.Of(transform, "stompbox");

        public string SaveState() => IsBroken ? "broken" : null;

        /// <summary>Already smashed: the pieces are long gone and what was inside is free.</summary>
        public void RestoreState(string state)
        {
            if (state != "broken" || IsBroken) return;
            IsBroken = true;
            if (_intact != null) _intact.SetActive(false);
            if (_broken != null) _broken.SetActive(false);
            _pickup?.Release();
            var prop = GetComponent<KinesisObject>();
            if (prop != null)
            {
                prop.ThrownContact -= Break;
                prop.Retire();
            }
        }
        private const string BreakSound = "deadspace/props/stompbox/break";
        private const float Reach = 1.6f;
        private const float MaxHeightDifference = 1f;

        private PlayerController _player;
        private Pickup _pickup;
        private LevelTriggers _triggers;
        private SoundPlayer _sounds;
        private GameObject _intact;
        private GameObject _broken;
        private IReadOnlyList<NodeTrackPlayer> _chunks;
        private float _breakFromMs, _breakToMs, _breakTimeMs = -1f;

        public bool IsBroken { get; private set; }

        /// <summary>It was smashed (the level drops a random item at <see cref="Centre"/> from one that holds none).</summary>
        public event System.Action<StompBox> Broken;

        /// <param name="intact">The box as placed (hidden once broken).</param>
        /// <param name="broken">The smashed box, inactive until then (may be null).</param>
        /// <param name="chunks">The broken box's pieces, played over <paramref name="breakFromMs"/>..<paramref name="breakToMs"/>.</param>
        public void Initialize(PlayerController player, Pickup pickup, LevelTriggers triggers, SoundPlayer sounds,
            GameObject intact, GameObject broken, IReadOnlyList<NodeTrackPlayer> chunks = null, float breakFromMs = 0f,
            float breakToMs = 0f)
        {
            _chunks = chunks;
            _breakFromMs = breakFromMs;
            _breakToMs = breakToMs;
            _player = player;
            _pickup = pickup;
            _triggers = triggers;
            _sounds = sounds;
            _intact = intact;
            _broken = broken;
            if (_broken != null) _broken.SetActive(false);
            PoseChunks(_breakFromMs);
            _pickup?.Hold();
            _player.Stomped += OnStomped;
        }

        private void OnDestroy()
        {
            if (_player != null) _player.Stomped -= OnStomped;
        }

        private void OnStomped()
        {
            if (InStompReach) Break();
        }

        /// <summary>
        /// Intact and close enough that a stomp would break it (GameObjectStompBox sets the HUD's stomp flag then).
        /// </summary>
        public bool InStompReach
        {
            get
            {
                if (IsBroken || _player == null) return false;
                var delta = transform.position - _player.transform.position;
                if (Mathf.Abs(delta.y) > MaxHeightDifference) return false;
                delta.y = 0f;
                return delta.magnitude <= Reach;
            }
        }

        public void TakeHit(in HitInfo hit) => Break();

        /// <summary>
        /// Where its item comes out once broken: the original box has no locator_pickup, so GameObject::dropPickup
        /// uses its body's position, which initColBox puts at the centre of the model's bounding box.
        /// </summary>
        public Vector3 Centre { get; private set; }

        private void Break()
        {
            if (IsBroken) return;
            IsBroken = true;
            Centre = MeshCentre();
            _breakTimeMs = _breakFromMs;
            if (_intact != null) _intact.SetActive(false);
            if (_broken != null) _broken.SetActive(true);
            _sounds?.Play(BreakSound, transform.position);
            _triggers?.Fire(TriggerKind.Use);
            _pickup?.Free(Centre);
            var prop = GetComponent<KinesisObject>();
            if (prop != null)
            {
                prop.ThrownContact -= Break;
                prop.Retire();
            }
            Broken?.Invoke(this);
        }

        private Vector3 MeshCentre()
        {
            if (_intact == null) return transform.position;
            var renderers = _intact.GetComponentsInChildren<Renderer>();
            if (renderers.Length == 0) return _intact.transform.position;
            var bounds = renderers[0].bounds;
            for (var i = 1; i < renderers.Length; i++) bounds.Encapsulate(renderers[i].bounds);
            return bounds.center;
        }

        private void Update()
        {
            if (_breakTimeMs < 0f) return;
            _breakTimeMs = Mathf.Min(_breakTimeMs + Time.deltaTime * 1000f, _breakToMs);
            PoseChunks(_breakTimeMs);
            if (_breakTimeMs < _breakToMs) return;
            // Like GameObjectTelekinesable::onAnimEnd, the pieces are gone once they have flown apart.
            _breakTimeMs = -1f;
            if (_broken != null) _broken.SetActive(false);
        }

        private void PoseChunks(float timeMs)
        {
            if (_chunks == null) return;
            foreach (var chunk in _chunks) chunk.Apply(timeMs);
        }
    }
}
