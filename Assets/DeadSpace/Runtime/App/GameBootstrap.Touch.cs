using System.Collections.Generic;
using DeadSpace.Gameplay.Player;
using DeadSpace.Gameplay.Weapons;
using DeadSpace.Input;
using DeadSpace.UI.Hud;
using UnityEngine;

namespace DeadSpace.App
{
    /// <summary>
    /// What touch taps in the world, as on the phone: the interaction icon or the item's card (use it), a kinesis
    /// marker (the GRIP icon: lift it), the stasis ring on Isaac's back while aiming (event 0xb) and the ammo count on
    /// the gun (event 10, reload).
    /// </summary>
    public sealed partial class GameBootstrap : ITouchSpotSource
    {
        // Spot sizes in the original's reference pixels (320 high): about a fingertip around each.
        private const float InteractSpotRadius = 34f, KinesisSpotRadius = 30f, StasisSpotRadius = 30f, AmmoSpotRadius = 30f;
        private const float JumpSpotRadius = 40f;
        private const int SpotInteract = 0, SpotStasis = 1, SpotReload = 2, SpotPickup = 3, SpotJump = 4, SpotKinesis = 100;

        // The item whose card is on screen (UpdateInteractIcon): tapping the card takes it, in reach or not.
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
            var unit = Screen.height / TouchScheme.ReferenceHeight;
            // A power box the saw cuts is cut by the swipe from the stomp / saw box (InputForwarderGestureToAction),
            // not by tapping it.
            // An item's card stands above it (UpdateInteractIcon): the whole card takes the tap, and any card on
            // screen takes its item, whether or not it is the one Interact would use.
            if (_cardPickup != null && _cardPickup.CanInteract && TryScreen(camera, _cardPickup.InteractPosition, out var foot) &&
                TryScreen(camera, _cardPickup.InteractPosition + camera.transform.up * PickupCardWorldHeight, out var top))
            {
                var height = Mathf.Min((top - foot).magnitude, Screen.height * PickupCardMaxScreenFraction);
                var centre = foot + (top - foot).normalized * (height * 0.5f);
                spots.Add(new TouchSpot(SpotPickup, centre, Mathf.Max(InteractSpotRadius * unit, height * 0.6f)));
            }
            if (_focus != null && !ReferenceEquals(_focus, _cardPickup) && !(_focus is DeadSpace.Gameplay.Level.PowerBox { WillCut: true }) &&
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
                case SpotPickup:
                    if (ReferenceEquals(_cardPickup, _focus)) touch.InteractPressed = true;
                    else if (_cardPickup != null && _cardPickup.CanInteract) _cardPickup.Interact();
                    break;
                case SpotStasis: touch.StasisPressed = true; break;
                case SpotReload: touch.ReloadPressed = true; break;
                default:
                    if (id >= SpotKinesis) touch.KinesisPressed = true;
                    break;
            }
        }

        private static bool TryScreen(Camera camera, Vector3 world, out Vector2 screen)
        {
            var point = camera.WorldToScreenPoint(world);
            screen = new Vector2(point.x, point.y);
            return point.z > 0f && point.x >= 0f && point.y >= 0f && point.x <= Screen.width && point.y <= Screen.height;
        }
    }
}
