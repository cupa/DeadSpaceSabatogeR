using System.Collections.Generic;
using UnityEngine;

namespace DeadSpace.Gameplay.Level
{
    /// <summary>
    /// A door's light (door_fog_ani: the doorway glow, with the hologram inside it), as GameObjectDoor drives it:
    /// tinted cyan when the door can open and orange when it's locked (the game's tuning colours), faded out
    /// while the door opens. The hologram itself (hol_scale_ani) grows in when the player comes close and
    /// shrinks away when they leave. Both fades take half a second.
    /// </summary>
    public sealed class DoorHologram : MonoBehaviour
    {
        private static readonly Color OpenColor = HologramTint.Usable;
        private static readonly Color LockedColor = HologramTint.Unusable;
        private static readonly int BaseColor = Shader.PropertyToID("_BaseColor");

        private const float FadeSeconds = 0.5f;

        // Distance at which the hologram appears (GameObjectDoor state 0 to 1); the door opens when used.
        [SerializeField] private float hologramRange = 6f;

        private readonly List<Renderer> _glow = new();
        private readonly List<Renderer> _hologramRenderers = new();
        private MaterialPropertyBlock _block;
        private Door _door;
        private Transform _player;
        private Transform _hologram;
        private Vector3 _hologramScale;
        private float _glowAlpha = 1f;
        private float _hologramShown;
        private bool _locked;
        private float _appliedGlow = -1f, _appliedShown = -1f;
        private bool _appliedLocked;

        public void Initialize(Door door, Transform player, Transform glowRoot, Transform hologram)
        {
            _door = door;
            _player = player;
            _hologram = hologram;
            _block = new MaterialPropertyBlock();
            if (_hologram != null)
            {
                _hologramScale = _hologram.localScale;
                _hologramRenderers.AddRange(_hologram.GetComponentsInChildren<Renderer>(includeInactive: true));
            }
            foreach (var r in glowRoot.GetComponentsInChildren<Renderer>(includeInactive: true))
                if (!_hologramRenderers.Contains(r)) _glow.Add(r);

            _locked = _door.IsLocked;
            Apply();
        }

        private void Update()
        {
            if (_door == null || _player == null) return;
            var step = Time.deltaTime / FadeSeconds;
            _glowAlpha = Mathf.MoveTowards(_glowAlpha, _door.IsOpening ? 0f : 1f, step);

            var delta = _player.position - transform.position;
            delta.y = 0f;
            var near = delta.sqrMagnitude <= hologramRange * hologramRange && !_door.IsOpening;
            _hologramShown = Mathf.MoveTowards(_hologramShown, near ? 1f : 0f, step);
            _locked = _door.IsLocked;
            Apply();
        }

        private void Apply()
        {
            if (Mathf.Approximately(_glowAlpha, _appliedGlow) && Mathf.Approximately(_hologramShown, _appliedShown) && _locked == _appliedLocked) return;
            _appliedGlow = _glowAlpha;
            _appliedShown = _hologramShown;
            _appliedLocked = _locked;
            Render();
        }

        private void Render()
        {
            var tint = _locked ? LockedColor : OpenColor;
            SetColor(_glow, new Color(tint.r, tint.g, tint.b, _glowAlpha));
            SetColor(_hologramRenderers, new Color(tint.r, tint.g, tint.b, _glowAlpha * _hologramShown));
            if (_hologram != null) _hologram.localScale = _hologramScale * Mathf.Max(0.001f, _hologramShown);
        }

        private void SetColor(List<Renderer> renderers, Color color)
        {
            _block.SetColor(BaseColor, color);
            foreach (var r in renderers)
                if (r != null) r.SetPropertyBlock(_block);
        }
    }
}
