using System.Collections.Generic;
using DeadSpace.Audio;
using DeadSpace.Gameplay.Player;
using DeadSpace.Gameplay.Weapons;
using UnityEngine;

namespace DeadSpace.Gameplay.Level
{
    /// <summary>
    /// A pickup (DSPickupComponent{ItemType}): taken with Interact when in reach, unless locked (locked
    /// pickups stay hidden until their unlock event) or still shut inside its container (a locker, a stomp
    /// box). Collecting gives ammo, credits, a power node or an item, plays the pickup sound (and the suit's
    /// announcement for new equipment) and fires the actor's "pickup" triggers.
    /// </summary>
    public sealed class Pickup : MonoBehaviour, IInteractable, ICheckpointState
    {
        public string CheckpointKey { get; private set; }

        /// <summary>Recovers a collected weapon from older saves whose actor key changed when actors were removed.</summary>
        public void RestoreOwnedWeapon()
        {
            if (!_collected && _arsenal != null && _arsenal.Owns(WeaponCatalog.ForItem(ItemType)) &&
                _triggers != null && _triggers.WasBroadcast(TriggerKind.Pickup))
                RestoreState("taken");
        }

        public string SaveState() => _collected ? "taken" : _taken > 0 ? "part:" + _taken : null;

        public void RestoreState(string state)
        {
            if (state == "taken")
            {
                _collected = true;
                ShowVisual();
            }
            else if (state.StartsWith("part:") && int.TryParse(state.Substring(5), out var taken)) _taken = taken;
        }
        private const string PickupSound = "deadspace/ui/pickup";
        // There's no room for it (GameObjectPickup::onOpen when GameObjectPlayable::pickup refuses).
        private const string FailSound = "deadspace/ui/fail";
        private const string NodeSound = "deadspace/props/power_node_pickup";
        private const string SuitAnnouncementPrefix = "deadspace/suit/pickups/";
        private const string PickUpText = "PICKUP";

        // Rounds per ammo pickup: GameObjectPickup::setItem makes Item(type, 0), which takes Item::getStoreQuantity
        // (by difficulty, GameDifficulty.AmmoPack). getInventoryQuantity (15/7/6/4) is how many one slot holds.

        private LockState _lock;
        private LevelTriggers _triggers;
        private SoundPlayer _sounds;
        private Transform _player;
        private PlayerInventory _inventory;
        private PlayerArsenal _arsenal;
        private GameObject _visual;
        private Transform _point;
        private bool _collected;
        private bool _held;
        private int _credits;

        public string ItemType { get; private set; }
        public bool IsCollected => _collected;

        private static readonly List<Pickup> _all = new();

        /// <summary>The pickups in the level now (laid out or dropped).</summary>
        public static IReadOnlyList<Pickup> All => _all;

        private void OnEnable() => _all.Add(this);
        private void OnDisable() => _all.Remove(this);

        // Ammo rounds already taken by a pickup that didn't all fit.
        private int _taken;

        /// <summary>The item's name in the string table (ITM_*), or null.</summary>
        public string NameId => ItemName(ItemType);

        /// <summary>How many it gives (ammo rounds, credits, nodes); 0 for equipment.</summary>
        public int Amount => ItemType switch
        {
            "AMMO_PLASMA_CUTTER" or "AMMO_RIPPER" or "AMMO_LINE_GUN" or "AMMO_CORER" => GameDifficulty.AmmoPack(ItemType) - _taken,
            "CREDITS_SMALL" or "CREDITS_MEDIUM" or "CREDITS_LARGE" => _credits,
            "NODE" => 1,
            _ => 0,
        };

        /// <summary>
        /// A credits pickup's value, fixed when it is made (Item::Item): small 800, medium 1600, large 2400, plus
        /// 0-2 steps of 100 / 200 / 300 (Tweaks 0xc54-0xc68).
        /// </summary>
        private static int CreditValue(string itemType) => itemType switch
        {
            "CREDITS_SMALL" => 800 + 100 * Random.Range(0, 3),
            "CREDITS_MEDIUM" => 1600 + 200 * Random.Range(0, 3),
            "CREDITS_LARGE" => 2400 + 300 * Random.Range(0, 3),
            _ => 0,
        };

        /// <summary>Taken by the player (after the item has been given).</summary>
        public event System.Action<Pickup> Collected;

        /// <param name="visual">What shows the item (the pickup glow, or a weapon on its rack); hidden once taken.</param>
        /// <param name="point">Where the item sits (the container's locator_pickup); the actor itself if null.</param>
        public void Initialize(string itemType, LockState lockState, LevelTriggers triggers, SoundPlayer sounds,
            Transform player, PlayerInventory inventory, PlayerArsenal arsenal, GameObject visual, Transform point = null)
        {
            ItemType = itemType;
            CheckpointKey = CheckpointKeys.Of(transform, "pickup");
            _credits = DlcModules.Credits(CreditValue(itemType));
            _lock = lockState;
            _triggers = triggers;
            _sounds = sounds;
            _player = player;
            _inventory = inventory;
            _arsenal = arsenal;
            _visual = visual;
            _point = point != null ? point : transform;
            if (_lock != null) _lock.Changed += _ => ShowVisual();
            ShowVisual();
        }

        /// <summary>The item is inside something that has to be opened first.</summary>
        public void Hold()
        {
            _held = true;
            ShowVisual();
        }

        /// <summary>The item's own model (with its glow cards), or null.</summary>
        public Transform Visual => _visual != null ? _visual.transform : null;

        /// <summary>Its container was opened: the item can be taken.</summary>
        public void Release()
        {
            _held = false;
            ShowVisual();
        }

        /// <summary>
        /// Its box was smashed (GameObjectStompBox::doBreak): the original makes the box's item a new pickup with
        /// dropPickup(item, arc) at <paramref name="position"/>, so it leaves the box there as a loose item
        /// (<see cref="DroppedPickup"/>) that falls to the floor, or stays put in zero G.
        /// </summary>
        public void Free(Vector3 position)
        {
            var loose = new GameObject(name + "_item").transform;
            loose.SetParent(transform.parent, worldPositionStays: false);
            loose.position = position;
            if (_visual != null)
            {
                // The glow keeps its height above the item's point.
                var lift = _visual.transform.position - _point.position;
                _visual.transform.SetParent(loose, worldPositionStays: true);
                _visual.transform.position = position + lift;
            }
            _point = loose;
            loose.gameObject.AddComponent<DroppedPickup>();
            Release();
        }

        public Vector3 InteractPosition => _point.position;
        public Transform Owner => _owner != null ? _owner : transform;

        /// <summary>The item sits inside another object (an opened box): that object doesn't hide it from reach.</summary>
        public void SetOwner(Transform owner) => _owner = owner;

        private Transform _owner;
        public InteractPrompt Prompt => new(PickUpText, ItemName(ItemType));
        public bool CanInteract => !_collected && !_held && (_lock == null || !_lock.IsLocked);

        /// <summary>He can carry at least some of it (false for ammo with no room left).</summary>
        public bool HasRoom => _arsenal == null || WeaponCatalog.ForAmmo(ItemType) is not { } ammo || _arsenal.AmmoRoom(ammo) > 0;

        public void Interact()
        {
            if (CanInteract) Collect();
        }

        /// <summary>Isaac can't carry it (an ammo slot that is full): it stays, with the fail sound and a flash of its card.</summary>
        public event System.Action<Pickup> Refused;

        /// <summary>Any item refused (for the HUD's card pulse).</summary>
        public static event System.Action<Pickup> AnyRefused;

        private void Collect()
        {
            if (TopUp()) return;
            if (!Give())
            {
                _sounds?.Play2D(FailSound);
                Refused?.Invoke(this);
                AnyRefused?.Invoke(this);
                return;
            }
            _collected = true;
            _sounds?.Play(ItemType == "NODE" ? NodeSound : PickupSound, _point.position);
            if (Announces && AnnouncementSound != null) _sounds?.Play2D(AnnouncementSound);
            if (_triggers != null) _triggers.Fire(TriggerKind.Pickup);
            ShowVisual();
            Collected?.Invoke(this);
        }

        /// <summary>
        /// Ammo that only partly fits fills the stack and the rest stays here (Inventory::addItem merges what it can
        /// and leaves the remainder in the item). True when that happened and the pickup stays.
        /// </summary>
        private bool TopUp()
        {
            var definition = WeaponCatalog.ForAmmo(ItemType);
            if (_arsenal == null || definition == null) return false;
            var amount = Amount;
            var room = _arsenal.AmmoRoom(definition);
            if (room <= 0 || room >= amount) return false;
            _arsenal.TryAddAmmo(definition, room);
            _taken += room;
            _sounds?.Play(PickupSound, _point.position);
            return true;
        }

        private bool Give()
        {
            switch (ItemType)
            {
                case "AMMO_PLASMA_CUTTER":
                case "AMMO_RIPPER":
                case "AMMO_LINE_GUN":
                case "AMMO_CORER":
                    return _arsenal == null || _arsenal.TryAddAmmo(WeaponCatalog.ForAmmo(ItemType), Amount);
                case "CREDITS_SMALL":
                case "CREDITS_MEDIUM":
                case "CREDITS_LARGE":
                    _inventory?.AddCredits(_credits);
                    break;
                case "NODE": _inventory?.AddNodes(1); break;
                default:
                    // Weapons, stasis/kinesis, the Peng: kept as items (the arsenal and modules follow them).
                    _inventory?.AddItem(ItemType);
                    break;
            }
            return true;
        }

        /// <summary>The item's name in the string table (ITM_*, Item::getName), or null when the game has none.</summary>
        public static string NameOf(string itemType) => ItemName(itemType);

        private static string ItemName(string itemType) => itemType switch
        {
            "WEAPON_PLASMA_CUTTER" => "ITM_PLASMACUTTER",
            "WEAPON_LINE_GUN" => "ITM_LINEGUN",
            "WEAPON_RIPPER" => "ITM_RIPPER",
            "WEAPON_CORER" => "ITM_CORER",
            "WEAPON_STASIS" => "ITM_STASIS",
            "WEAPON_TELEKINESIS" => "ITM_TELEKINESIS",
            "WEAPON_PLASMA_SAW" => "ITM_PLASMASAW",
            "AMMO_PLASMA_CUTTER" => "ITM_PLASMAENERGY",
            "AMMO_RIPPER" => "ITM_RIPPERBLADES",
            "AMMO_LINE_GUN" => "ITM_LINERACK",
            "AMMO_CORER" => "ITM_CORERENERGY",
            "CREDITS_SMALL" or "CREDITS_MEDIUM" or "CREDITS_LARGE" => "ITM_CREDITS",
            "NODE" => "ITM_NODE",
            "PENG" => "ITM_PENG",
            "SUIT_UPGRADE_2" => "ITM_SUIT_UPGRADE_2",
            "SUIT_UPGRADE_3" => "ITM_SUIT_UPGRADE_3",
            "SUIT_UPGRADE_4" => "ITM_SUIT_UPGRADE_4",
            _ => null,
        };

        /// <summary>The suit's voice line for this equipment ("deadspace/suit/pickups/plasma_cutter"), or null.</summary>
        public string AnnouncementSound => Announcement(ItemType) is { } name ? SuitAnnouncementPrefix + name : null;

        /// <summary>
        /// Whether collecting plays <see cref="AnnouncementSound"/>. Levels usually place it themselves (a sound
        /// emitter unlocked by the pickup), and then the pickup stays quiet so the line isn't heard twice.
        /// </summary>
        public bool Announces { get; set; } = true;

        private static string Announcement(string itemType) => itemType switch
        {
            "WEAPON_PLASMA_CUTTER" => "plasma_cutter",
            "WEAPON_PLASMA_SAW" => "plasma_saw",
            "WEAPON_RIPPER" => "ripper",
            "WEAPON_LINE_GUN" => "line_gun",
            "WEAPON_CORER" => "corer",
            "WEAPON_STASIS" => "stasis",
            "WEAPON_TELEKINESIS" => "kinesis",
            _ => null,
        };

        private void ShowVisual()
        {
            if (_visual != null) _visual.SetActive(!_collected && !_held && (_lock == null || !_lock.IsLocked));
        }
    }
}
