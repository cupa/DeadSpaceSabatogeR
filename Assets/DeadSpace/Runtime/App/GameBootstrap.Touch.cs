using System.Collections.Generic;
using DeadSpace.Gameplay.Player;
using DeadSpace.Gameplay.Weapons;
using DeadSpace.Input;
using DeadSpace.UI.Hud;
using UnityEngine;

namespace DeadSpace.App
{
    /// <summary>
    /// What touch taps in the world, as on the phone: an item or its card (take it, before anything else the finger
    /// could mean there), the interaction icon (use it), a kinesis marker (the GRIP icon: lift it), the stasis hologram
    /// or the ring under it on his back while aiming (event 0xb) and the ammo count on the gun (event 10, reload).
    /// </summary>
    public sealed partial class GameBootstrap : ITouchSpotSource
    {
        // Spot sizes in the original's reference pixels (320 high): about a fingertip around each.
        private const float InteractSpotRadius = 34f, KinesisSpotRadius = 30f, StasisSpotRadius = 30f, AmmoSpotRadius = 30f;
        private const float JumpSpotRadius = 40f;
        private const float PickupSpotRadius = 44f;
        // How far from its middle a card can be touched, as a part of its size: to its edges and a little over.
        private const float CardSpotReach = 0.6f;
        private const int SpotInteract = 0, SpotStasis = 1, SpotReload = 2, SpotJump = 4, SpotKinesis = 100, SpotPickup = 100000;

        // Items touch has offered, each with a spot id of its own (SpotPickup + its place here) for as long as it lasts.
        private readonly List<DeadSpace.Gameplay.Level.Pickup> _spotPickups = new();
        private readonly List<(DeadSpace.Gameplay.Level.Pickup Item, float Distance)> _pickupsInReach = new();

        // The item whose card is on screen (UpdateInteractIcon).
        private DeadSpace.Gameplay.Level.Pickup _cardPickup;

        // The touch buttons fade away once the screen hasn't been touched for this long.
        private const float TouchHudIdleSeconds = 6f;

        private TouchRigView _touchRig;

        /// <summary>
        /// The RIG buttons on screen while touch is in use and the screen was touched lately, in play (not in a menu,
        /// a scene or a death); the RIG closes as play is taken away.
        /// </summary>
        private void UpdateTouchRig()
        {
            if (_touchRig == null || _touch == null) return;
            var playing = _menu == null && !_inScene && _player != null && !_player.Health.IsDead && !_changingLevel &&
                          !_player.IsGrappled;
            var touch = _input.CurrentDevice == ControlDevice.Touch;
            // The pause list opened from the touch pause button keeps the RIG and play buttons up (state 2).
            var paused = touch && _menu == _rigScreen && !_rigScreen.WeaponsShown;
            _touchRig.Paused = paused;
            var shown = paused || (playing && touch && Time.unscaledTime - _touch.LastTouchTime < TouchHudIdleSeconds);
            if (!playing) _touchRig.Close();
            _touchRig.Update(shown, Time.unscaledDeltaTime);
        }

        public void AddSpots(List<TouchSpot> spots)
        {
            var camera = Camera.main;
            if (camera == null || _player == null || _inScene || _hud == null || _menu != null) return;
            if (IsStruggling()) return;
            var unit = Screen.height / TouchScheme.ReferenceHeight;
            AddPickupSpots(spots, camera, unit);
            // A power box the saw cuts is cut by the swipe from the stomp / saw box (InputForwarderGestureToAction),
            // not by tapping it.
            if (_focus != null && _focus is not DeadSpace.Gameplay.Level.Pickup && !(_focus is DeadSpace.Gameplay.Level.PowerBox { WillCut: true }) &&
                TryScreen(camera, _focus.InteractPosition, out var focus))
                spots.Add(new TouchSpot(SpotInteract, focus, InteractSpotRadius * unit));
            // In zero gravity, with the crosshair green, tapping it jumps there (the phone's shake; a Steam Deck is
            // no thing to shake).
            if (_zeroG != null && _zeroG.Active && _zeroG.CanJump && !_zeroG.InFlight && _player.IsAiming)
                spots.Add(new TouchSpot(SpotJump, new Vector2(Screen.width * 0.5f, Screen.height * 0.5f), JumpSpotRadius * unit));
            for (var i = 0; i < _kinesisMarkers.Count; i++)
                spots.Add(new TouchSpot(SpotKinesis + i, _kinesisMarkers[i], KinesisSpotRadius * unit));
            if (_player.IsAiming)
            {
                var meter = _player.GetComponent<StasisMeter>();
                if (meter != null && meter.Quad != null && meter.Quad.enabled &&
                    TryScreen(camera, meter.Quad.transform.position, out var hologram))
                    spots.Add(new TouchSpot(SpotStasis, hologram, StasisSpotRadius * unit));
                var gauge = _player.GetComponent<StasisGauge>();
                if (gauge != null && gauge.WorldCentre is { } back && TryScreen(camera, back, out var ring))
                    spots.Add(new TouchSpot(SpotStasis, ring, StasisSpotRadius * unit));
            }
            var counter = _player.Weapon != null ? _player.Weapon.GetComponent<AmmoCounter>() : null;
            if (counter != null && counter.Anchor != null && counter.isActiveAndEnabled &&
                TryScreen(camera, counter.Anchor.position, out var ammo))
                spots.Add(new TouchSpot(SpotReload, ammo, AmmoSpotRadius * unit));
        }

        public void OnSpotTapped(int id)
        {
            var touch = _input.Touch;
            switch (id)
            {
                case SpotInteract: touch.InteractPressed = true; break;
                case SpotJump: touch.JumpPressed = true; break;
                case SpotStasis: touch.StasisPressed = true; break;
                case SpotReload: touch.ReloadPressed = true; break;
                default:
                    if (id >= SpotPickup)
                    {
                        var index = id - SpotPickup;
                        var item = index < _spotPickups.Count ? _spotPickups[index] : null;
                        if (item != null) item.Interact();
                    }
                    else if (id >= SpotKinesis) touch.KinesisPressed = true;
                    break;
            }
        }

        /// <summary>
        /// Every item within a card's range, nearest first: a finger on it, or on the card shown for it, takes it.
        /// </summary>
        private void AddPickupSpots(List<TouchSpot> spots, Camera camera, float unit)
        {
            _pickupsInReach.Clear();
            var from = _player.transform.position;
            var all = DeadSpace.Gameplay.Level.Pickup.All;
            for (var i = 0; i < all.Count; i++)
            {
                var item = all[i];
                if (!Takes(item)) continue;
                var distance = Vector3.Distance(item.InteractPosition, from);
                if (distance < PickupCardRange || ReferenceEquals(item, _focus) || ReferenceEquals(item, _cardPickup))
                    _pickupsInReach.Add((item, distance));
            }
            _pickupsInReach.Sort((a, b) => a.Distance.CompareTo(b.Distance));
            // The card first: it is what the player sees and reaches for. Most items lie on the floor below the view,
            // with the card held up on screen, so it goes by where the card is drawn and not by where the item is.
            if (_cardPickup != null && Takes(_cardPickup) && _hud.PickupCardOnScreen is { } card)
                spots.Add(new TouchSpot(PickupSpotId(_cardPickup), card.Centre,
                    Mathf.Max(PickupSpotRadius * unit, card.Size * CardSpotReach), easy: true));
            foreach (var (item, _) in _pickupsInReach)
                if (TryScreen(camera, item.InteractPosition, out var place))
                    spots.Add(new TouchSpot(PickupSpotId(item), place, PickupSpotRadius * unit, easy: true));
        }

        /// <summary>
        /// Touching the item means it. Ammo there is no room for only answers with its fail sound, so while aiming
        /// the touch is left to the gun: its card would otherwise swallow the shots in a fight beside it.
        /// </summary>
        private bool Takes(DeadSpace.Gameplay.Level.Pickup item) => item.CanInteract && (item.HasRoom || !_player.IsAiming);

        private int PickupSpotId(DeadSpace.Gameplay.Level.Pickup item)
        {
            var place = _spotPickups.IndexOf(item);
            if (place < 0)
            {
                // A new level: the last one's items are gone, and so are their spots.
                if (_spotPickups.TrueForAll(p => p == null)) _spotPickups.Clear();
                place = _spotPickups.Count;
                _spotPickups.Add(item);
            }
            return SpotPickup + place;
        }

        /// <summary>Swarm creatures on him, or a Lurker he pushes off: fingers coming down are the fight.</summary>
        private bool IsStruggling() => _player != null && !_player.Health.IsDead &&
            (_grapple != null && _grapple.IsActive ? _grapple.Prompt == GrapplePrompt.Tap : _swarm != null && _swarm.AttachedCount > 0);

        private bool OnStruggleTouch(Vector2 screen)
        {
            // A push counts wherever it lands (onGrappleEvent); a swarm creature has to be touched itself.
            if (_grapple != null && _grapple.IsActive) return true;
            _swarm.TearAt(screen, Camera.main, PlayerSwarm.TouchReach * Screen.height / TouchScheme.ReferenceHeight);
            return false;
        }

        private static bool TryScreen(Camera camera, Vector3 world, out Vector2 screen)
        {
            var point = camera.WorldToScreenPoint(world);
            screen = new Vector2(point.x, point.y);
            return point.z > 0f && point.x >= 0f && point.y >= 0f && point.x <= Screen.width && point.y <= Screen.height;
        }
    }
}
