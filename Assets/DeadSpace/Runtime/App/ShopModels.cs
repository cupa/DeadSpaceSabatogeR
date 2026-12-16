using System;
using System.Collections.Generic;
using DeadSpace.Gameplay;
using DeadSpace.Gameplay.Level;
using DeadSpace.Gameplay.Player;
using DeadSpace.Gameplay.Weapons;
using DeadSpace.UI.Screens;
using UnityEngine;

namespace DeadSpace.App
{
    /// <summary>
    /// The store's stock and prices (StoreItemList::init, Item::getStoreCost). It sells ammo for the weapons Isaac
    /// has, power nodes and the suits above the one he wears; weapons and modules are never sold, only found.
    /// A purchase is one store pack (Item::getStoreQuantity) at so much a round; selling pays half
    /// (Tweaks 0xc50) for everything in that slot. The Peng sells for 25,000.
    /// </summary>
    internal sealed class StoreModel : IStore
    {
        private const float SellFactor = 0.5f;

        /// <summary>Credits went on a purchase (for the achievements).</summary>
        public System.Action<int> Spent { get; set; }

        /// <summary>
        /// A suit was bought: the store's new suit scene puts it on (the level, 2..4). Without a handler it goes on
        /// at once.
        /// </summary>
        public System.Action<int> SuitBought { get; set; }
        private const int NodePrice = 10000;
        private const int PengPrice = 50000;
        private const int RiflePrice = 200000;
        private static string RifleItem => WeaponCatalog.PulseRifle.ItemType;
        private static readonly int[] SuitPrices = { 30000, 60000, 90000 };

        // Per round (Item::getStoreCostPerItem); rounds per pack (getStoreQuantity) go by the difficulty.
        private static readonly Dictionary<string, (int Price, string Picture)> Ammo = new()
        {
            ["AMMO_PLASMA_CUTTER"] = (200, "ICON_AMMO_PLASMA"),
            ["AMMO_RIPPER"] = (300, "ICON_AMMO_RIPPER"),
            ["AMMO_LINE_GUN"] = (400, "ICON_AMMO_LINEGUN"),
            ["AMMO_CORER"] = (1000, "ICON_AMMO_CORER"),
        };

        private readonly Func<PlayerController> _getPlayer;

        public StoreModel(Func<PlayerController> player) => _getPlayer = player;

        private PlayerController _player => _getPlayer();

        private PlayerInventory Inventory => _player.Inventory;
        private PlayerArsenal Arsenal => _player.Arsenal;

        public int Credits => Inventory.Credits;
        public int Nodes => Inventory.Nodes;

        public void List(StoreTab tab, List<StoreEntry> into)
        {
            if (tab == StoreTab.Shop) ListShop(into);
            else if (tab == StoreTab.Dlc) ListDlc(into);
            else ListInventory(into);
        }

        private void ListShop(List<StoreEntry> into)
        {
            // The iOS release also sells the Heavy Pulse Rifle for credits (Item::getStoreCost type 0: 200,000),
            // for this profile only and until Isaac has it (Item::isAvailable: weapon slot 4 not yet available).
            if (RifleAvailable() && !Arsenal.Owns(WeaponCatalog.PulseRifle))
                into.Add(new StoreEntry(RifleItem, "ITM_BURST_RIFLE", "ITM_BURST_RIFLE_DESC", "ICON_BURST", "WEAPONS", 1,
                    RiflePrice, true));
            foreach (var definition in WeaponCatalog.All)
            {
                if (definition.InfiniteAmmo || !Arsenal.Owns(definition) || !Ammo.TryGetValue(definition.AmmoItem, out var ammo)) continue;
                var pack = GameDifficulty.AmmoPack(definition.AmmoItem);
                var price = ammo.Price * pack;
                // Inventory::canAddItem: a pack can be bought while there is any room left for that ammo (it tops
                // up the part-full stack); only a full supply greys it out.
                var fits = Arsenal.AmmoRoom(definition) > 0;
                into.Add(new StoreEntry(definition.AmmoItem, Pickup.NameOf(definition.AmmoItem), Pickup.NameOf(definition.AmmoItem) + "_DESC",
                    ammo.Picture, "AMMO", pack, price, fits));
            }
            // StoreItemList::init: a line is lit by Item::isAvailable and Inventory::canAddItem, not by its price
            // (buying without the credits says so).
            into.Add(new StoreEntry("NODE", "ITM_NODE", "ITM_NODE_DESC", "ICON_NODE", "NODE", 1, NodePrice, true));
            var suit = _player.Outfit != null ? _player.Outfit.Suit : 1;
            for (var level = 2; level <= 4; level++)
            {
                if (level <= suit) continue;
                var price = SuitPrices[level - 2];
                var item = "SUIT_UPGRADE_" + level;
                // Item::isAvailable: suits are bought in order; the later ones are listed but not on sale yet.
                into.Add(new StoreEntry(item, "ITM_" + item, "ITM_" + item + "_DESC", "ICON_RIG", "SUIT", 0, price,
                    level == suit + 1));
            }
        }

        // The DLC tab's modules (Store::refreshDLCList): picture, list icon and name.
        private static readonly (DlcModule Module, string Item, string Picture, string ListIcon)[] Modules =
        {
            (DlcModule.Attack, "DLC_ATTACK", "ICON_BOOST_OFFENSIVE", "WEAPONS"),
            (DlcModule.Defense, "DLC_DEFENSE", "ICON_BOOST_DEFENSIVE", "SUIT"),
            (DlcModule.Loot, "DLC_LOOT", "ICON_BOOST_LOOT", "CREDITS"),
            (DlcModule.BurstRifle, "ITM_BURST_RIFLE", "ICON_BURST", "WEAPONS"),
        };

        /// <summary>Whether the player's game data has the Heavy Pulse Rifle (only the iOS release does).</summary>
        public static Func<bool> RifleAvailable = () => false;

        private static bool Offered(DlcModule module) => module != DlcModule.BurstRifle || RifleAvailable();

        private static void ListDlc(List<StoreEntry> into)
        {
            foreach (var (module, item, picture, icon) in Modules)
            {
                if (!Offered(module)) continue;
                var installed = DlcModules.IsUnlocked(module);
                into.Add(new StoreEntry(item, item, item + "_DESC", picture, icon, 0, 0, !installed, installed ? "DLC_INSTALLED" : "DLC_FREE"));
            }
        }

        private static bool TryGetModule(string item, out DlcModule module)
        {
            foreach (var m in Modules)
                if (m.Item == item)
                {
                    module = m.Module;
                    return true;
                }
            module = default;
            return false;
        }

        private void ListInventory(List<StoreEntry> into)
        {
            // Installed modules can be taken off again here (the original's were bought for good).
            foreach (var (module, item, picture, icon) in Modules)
                if (DlcModules.IsUnlocked(module) && Offered(module))
                    into.Add(new StoreEntry(item, item, item + "_DESC", picture, icon, 0, 0, true, "DLC_REMOVE"));
            foreach (var definition in WeaponCatalog.All)
            {
                if (definition.InfiniteAmmo || !Ammo.TryGetValue(definition.AmmoItem, out var ammo)) continue;
                var weapon = Arsenal.Get(definition);
                if (weapon == null || weapon.ReserveAmmo <= 0) continue;
                var value = (int)(ammo.Price * SellFactor) * weapon.ReserveAmmo;
                into.Add(new StoreEntry(definition.AmmoItem, Pickup.NameOf(definition.AmmoItem), Pickup.NameOf(definition.AmmoItem) + "_DESC",
                    ammo.Picture, "AMMO", weapon.ReserveAmmo, value, true));
            }
            if (Inventory.Has("PENG"))
                into.Add(new StoreEntry("PENG", "ITM_PENG", "FIND_PENG_TITLE", "ICON_PENG", "PENG", 1, (int)(PengPrice * SellFactor), true));
        }

        public bool Buy(StoreEntry entry, out string failId)
        {
            failId = "CREDITS_NO";
            if (entry.Price > Credits) return false;
            if (TryGetModule(entry.Item, out var module))
            {
                DlcModules.SetUnlocked(module, true);
                return true;
            }
            if (Ammo.ContainsKey(entry.Item))
            {
                failId = "STORE_FULL";
                var definition = WeaponCatalog.ForAmmo(entry.Item);
                var room = Arsenal.AmmoRoom(definition);
                if (room <= 0 || !Arsenal.TryAddAmmo(definition, Mathf.Min(room, entry.Quantity))) return false;
            }
            else if (entry.Item == "NODE") Inventory.AddNodes(1);
            else if (entry.Item == RifleItem)
            {
                // Carried as an item like the other weapons: in his hands at once and kept on this profile.
                if (Arsenal.Owns(WeaponCatalog.PulseRifle)) return false;
                Inventory.AddItem(entry.Item);
            }
            else if (entry.Item.StartsWith("SUIT_UPGRADE_") && int.TryParse(entry.Item.Substring("SUIT_UPGRADE_".Length), out var level))
            {
                Inventory.AddItem(entry.Item);
                if (SuitBought != null) SuitBought(level);
                else _player.Outfit?.Wear(level);
            }
            else return false;
            Inventory.AddCredits(-entry.Price);
            Spent?.Invoke(entry.Price);
            return true;
        }

        public bool Sell(StoreEntry entry)
        {
            if (TryGetModule(entry.Item, out var module))
            {
                DlcModules.SetUnlocked(module, false);
                return true;
            }
            if (Ammo.ContainsKey(entry.Item))
            {
                var weapon = Arsenal.Get(WeaponCatalog.ForAmmo(entry.Item));
                if (weapon == null || weapon.ReserveAmmo <= 0) return false;
                weapon.ReserveAmmo = 0;
            }
            else if (entry.Item == "PENG")
            {
                if (!Inventory.Remove("PENG")) return false;
            }
            else return false;
            Inventory.AddCredits(entry.Price);
            return true;
        }
    }

    /// <summary>What the bench can upgrade: the weapons Isaac has, his RIG and (once found) the stasis module.</summary>
    internal sealed class BenchModel : IBench
    {
        private readonly Func<PlayerController> _getPlayer;

        public BenchModel(Func<PlayerController> player) => _getPlayer = player;

        private PlayerController _player => _getPlayer();
        private PlayerUpgrades _upgrades => _player.GetComponent<PlayerUpgrades>();

        public int Nodes => _player.Inventory.Nodes;

        public void Items(List<BenchItem> into)
        {
            // The pulse rifle comes fully upgraded (WeaponBurstRifle::isFullyUpgraded): the bench has nothing for it.
            foreach (var definition in WeaponCatalog.All)
                if (_player.Arsenal.Owns(definition) && !definition.InfiniteAmmo)
                    into.Add(new BenchItem(definition.Id, Picture(definition), Pickup.NameOf(definition.ItemType), Grid(definition)));
            into.Add(new BenchItem(PlayerUpgrades.Rig, "ITM_SUIT", "ITM_SUIT", "HUD_BENCH_UPGRADE_RIG_BUTTON"));
            var stasis = _player.GetComponent<PlayerStasis>();
            if (stasis != null && stasis.IsAvailable)
                into.Add(new BenchItem(PlayerUpgrades.Stasis, "ITM_STASIS", "ITM_STASIS", "HUD_BENCH_UPGRADE_STASIS_BUTTON"));
        }

        /// <summary>Every grid the bench has, whether Isaac has the item yet or not.</summary>
        public IEnumerable<(string Item, string Grid)> EveryGrid()
        {
            foreach (var definition in WeaponCatalog.All)
                if (!definition.InfiniteAmmo) yield return (definition.Id, Grid(definition));
            yield return (PlayerUpgrades.Rig, "HUD_BENCH_UPGRADE_RIG_BUTTON");
            yield return (PlayerUpgrades.Stasis, "HUD_BENCH_UPGRADE_STASIS_BUTTON");
        }

        private static string Picture(WeaponDefinition d) => d.Kind switch
        {
            WeaponKind.Ripper => "ITM_RIPPER",
            WeaponKind.LineGun => "ITM_LINEGUN",
            WeaponKind.Corer => "ITM_CORER",
            _ => "ITM_PLASMACUTTER",
        };

        private static string Grid(WeaponDefinition d) => d.Kind switch
        {
            WeaponKind.Ripper => "HUD_BENCH_UPGRADE_RIPPER_BUTTON",
            WeaponKind.LineGun => "HUD_BENCH_UPGRADE_LINEGUN_BUTTON",
            WeaponKind.Corer => "HUD_BENCH_UPGRADE_CORER_BUTTON",
            _ => "HUD_BENCH_UPGRADE_PLASMA_BUTTON",
        };

        public bool IsBought(string item, string node) => _upgrades != null && _upgrades.IsBought(item, node);

        /// <summary>A node was bought (leaving the bench afterwards is a checkpoint).</summary>
        public Action Bought { get; set; }

        public bool Buy(string item, string node, string type)
        {
            if (_upgrades == null || !_upgrades.Buy(item, node, type)) return false;
            Bought?.Invoke();
            return true;
        }

        public void Stats(string item, IReadOnlyList<string> cart, List<(string Name, string Value)> into)
        {
            int Count(string type)
            {
                var n = 0;
                foreach (var t in cart) if (t == type) n++;
                return n;
            }
            if (item == PlayerUpgrades.Rig)
            {
                into.Add(("UPG_HITPOINTS", (_upgrades != null ? _upgrades.SuitHitPointsWith(Count("HP")) : _player.Health.MaxHealth * 0.5f).ToString("0")));
                into.Add(("UPG_AIRSUPPLY", (_upgrades != null ? _upgrades.AirSecondsWith(Count("AIR")) : 60f).ToString("0") + "s"));
                return;
            }
            if (item == PlayerUpgrades.Stasis)
            {
                var stasis = _player.GetComponent<PlayerStasis>();
                into.Add(("UPG_DURATION", stasis.DurationWith(Count("DUR")).ToString("0.0") + "s"));
                into.Add(("UPG_ENERGY", stasis.MaxChargesWith(Count("ENG")).ToString()));
                return;
            }
            var definition = Array.Find(WeaponCatalog.All, d => d.Id == item);
            var weapon = _player.Arsenal.Get(definition);
            if (weapon == null) return;
            var stats = weapon.Stats;
            if (cart.Count > 0)
            {
                // Bench::getShoppingCartStats: the stats as they will be with the chosen nodes bought.
                var levels = new WeaponUpgrades();
                levels.CopyFrom(_player.Arsenal.UpgradesOf(definition));
                levels.Damage += Count("DMG");
                levels.Capacity += Count("CAP");
                levels.FireRate += Count("SPD");
                levels.Reload += Count("REL");
                levels.Duration += Count("DUR");
                levels.Width += Count("WID");
                levels.Mines += Count("MIN");
                stats = levels.StatsFor(definition);
            }
            into.Add(("UPG_DAMAGE", stats.Damage.ToString("0.#")));
            into.Add(("UPG_CAPACITY", stats.ClipSize.ToString()));
            into.Add(("UPG_SPEED", stats.FireInterval.ToString("0.##") + "s"));
            into.Add(("UPG_RELOAD", "x" + stats.ReloadSpeed.ToString("0.##")));
            if (definition.Duration > 0f) into.Add(("UPG_DURATION", stats.Duration.ToString("0.#") + "s"));
            else if (definition.Kind == WeaponKind.LineGun) into.Add(("UPG_MINES", stats.AltDamage.ToString("0")));
        }
    }

    /// <summary>The RIG menu's view of Isaac: his weapons and ammo, his nodes; restarting and quitting.</summary>
    internal sealed class RigModel : IRig
    {
        private readonly Func<PlayerController> _getPlayer;
        private readonly Func<bool> _hasCheckpoint;
        private readonly Action<bool> _restart;
        private readonly Action _options, _help, _quit;

        public RigModel(Func<PlayerController> player, Func<bool> hasCheckpoint, Action<bool> restart,
            Action options, Action help, Action quit)
        {
            _getPlayer = player;
            _hasCheckpoint = hasCheckpoint;
            _restart = restart;
            _options = options;
            _help = help;
            _quit = quit;
        }

        private PlayerController Player => _getPlayer();

        public int Nodes => Player.Inventory.Nodes;
        public bool Owns(int slot) => Player.IsArmed && Player.Arsenal.CanEquip(slot);

        public int Ammo(int slot)
        {
            var weapon = Player.Arsenal.Weapons[slot];
            return weapon != null ? weapon.AmmoInClip + weapon.ReserveAmmo : 0;
        }

        public int CurrentSlot => Player.Arsenal.CurrentSlot;
        public void Equip(int slot) => Player.Arsenal.Equip(slot);
        public bool HasCheckpoint => _hasCheckpoint();
        public void Restart(bool checkpoint) => _restart(checkpoint);
        public void Options() => _options();
        public void Help() => _help();
        public void Quit() => _quit();
    }
}
