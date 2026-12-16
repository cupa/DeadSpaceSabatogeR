using System;
using DeadSpace.Audio;
using UnityEngine;

namespace DeadSpace.Gameplay.Level
{
    /// <summary>
    /// The reactor's control panel in the final fight (GameObjectBossReactor, the flip switch on env_reactor_base).
    /// It is offline until the boss's phase-3 transition brings it up, and only usable while the boss has
    /// had a spitting arm shot off and left it uncovered (enablePanel); using it then starts the drill
    /// (onOpen, the boss's event 0xe). Its hologram shows offline, on, or nothing once used.
    /// </summary>
    public sealed class BossReactor : MonoBehaviour, IInteractable
    {
        private enum State { Offline, Activating, Enabled, Disabled, Used }

        private const string PanelNode = "panel";
        private const string OnNode = "hol_switch_on";
        private const string OffNode = "hol_switch_off";
        private const string OfflineNode = "hol_switch_offline";
        // clearPlayer: Isaac standing within this of the panel is moved 3 m clear of it for the cutscene.
        private const float ClearRange = 2.5f;
        private const float ClearOffset = 3f;
        private const string ActivateSound = "deadspace/props/control_panels/activate";

        /// <summary>The flip switch's animated part, which this drives rather than the level's looping props.</summary>
        public const string FlipPrefab = "/env_reactor_base/flipSwitch/panel";

        private Transform _point;
        private NodeTrackPlayer _flip;
        private float _flipMs;
        private const string ModulateNode = "hol_switch_modulate_ani";
        private GameObject _on, _off, _offline, _hologram;
        private SoundPlayer _sounds;
        private Transform _player;
        private State _state;

        /// <summary>Isaac used the panel while it was open.</summary>
        public event Action Used;

        /// <param name="flip">The panel's flip animation (GameObjectBossReactor's model animation), or null.</param>
        public void Initialize(Transform player, SoundPlayer sounds, NodeTrackPlayer flip = null)
        {
            _player = player;
            _sounds = sounds;
            _flip = flip;
            _point = FindDeep(transform, PanelNode) ?? transform;
            _on = FindDeep(transform, OnNode)?.gameObject;
            _off = FindDeep(transform, OffNode)?.gameObject;
            _offline = FindDeep(transform, OfflineNode)?.gameObject;
            if (_off != null) _off.SetActive(false);
            _hologram = FindDeep(transform, ModulateNode)?.gameObject;
            Set(State.Offline);
        }

        public Vector3 InteractPosition => _point.position;
        public Transform Owner => transform;
        public InteractPrompt Prompt => new("PROMPT_USE");
        public bool CanInteract => _state == State.Enabled;

        public void Interact()
        {
            if (_state != State.Enabled) return;
            _sounds?.Play(ActivateSound, _point.position);
            Set(State.Used);
            Used?.Invoke();
        }

        /// <summary>Back to how the fight starts (a checkpoint before phase 4).</summary>
        public void ResetPanel() => Set(State.Offline);

        /// <summary>
        /// The phase-3 transition brings the panel online, still covered (activatePanel): its flip plays once and,
        /// when it ends, the panel is up (onAnimEnd, state 1 to 3).
        /// </summary>
        public void Activate()
        {
            if (_state != State.Offline) return;
            if (_flip == null || _flip.Duration <= 0f)
            {
                Set(State.Disabled);
                return;
            }
            _flipMs = 0f;
            Set(State.Activating);
        }

        private void Update()
        {
            if (_state != State.Activating || _flip == null) return;
            _flipMs += Time.deltaTime * 1000f;
            _flip.Apply(Mathf.Min(_flipMs, _flip.Duration));
            if (_flipMs >= _flip.Duration) Set(State.Disabled);
        }

        public void Enable()
        {
            if (_state is State.Disabled or State.Activating) Set(State.Enabled);
        }

        public void Disable()
        {
            if (_state == State.Enabled) Set(State.Disabled);
        }

        /// <summary>Isaac out of the way of the cutscene (GameObjectBossReactor::clearPlayer).</summary>
        public void ClearPlayer()
        {
            if (_player == null) return;
            var feet = _player.position;
            var panel = _point.position;
            var flat = new Vector3(feet.x - panel.x, 0f, feet.z - panel.z);
            if (flat.magnitude > ClearRange) return;
            var away = flat.sqrMagnitude > 1e-4f ? flat.normalized : Vector3.right;
            var controller = _player.GetComponent<Player.PlayerController>();
            var to = new Vector3(panel.x, feet.y, panel.z) + away * ClearOffset;
            if (controller != null) controller.Teleport(to);
            else _player.position = to;
        }

        private void Set(State state)
        {
            _state = state;
            // Offline holds the panel at the start of its flip (stateTransition 0: animate at time 0); after the
            // flip it stays where the flip left it.
            if (state == State.Offline) _flip?.Apply(0f);
            if (_offline != null) _offline.SetActive(state == State.Offline);
            if (_on != null) _on.SetActive(state is State.Enabled or State.Disabled or State.Activating);
            // GameObjectBossReactor::stateTransition: cyan while online (covered or not), orange while offline or
            // spent (Tweaks 0xd34 / 0xd38).
            if (_hologram != null)
                HologramTint.Apply(_hologram, state is State.Enabled or State.Disabled ? HologramTint.Usable : HologramTint.Unusable);
        }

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
