using System;
using System.Collections.Generic;
using DeadSpace.Gameplay.Player;
using DeadSpace.Gameplay.Weapons;

namespace DeadSpace.App
{
    /// <summary>
    /// What the player keeps from one level to the next: each weapon's ammo, the bench nodes bought, credits,
    /// nodes, items (the weapons found among them) and the suit worn.
    /// </summary>
    public sealed class PlayerState
    {
        private readonly int[] _ammoInClip = new int[WeaponCatalog.All.Length];
        private readonly int[] _reserveAmmo = new int[WeaponCatalog.All.Length];
        private readonly List<(string Key, string Type)> _benchNodes = new();
        private int _currentSlot;
        private int _credits;
        private int _nodes;
        private int _suit = 1;
        private const string PlasmaCutterItem = "WEAPON_PLASMA_CUTTER";
        private const string PlasmaSawItem = "WEAPON_PLASMA_SAW";
        private readonly List<string> _items = new();

        public static PlayerState Capture(PlayerController player)
        {
            var state = new PlayerState { _suit = player.Outfit != null ? player.Outfit.Suit : 1 };
            var arsenal = player.Arsenal;
            if (arsenal != null)
            {
                state._currentSlot = arsenal.CurrentSlot;
                foreach (var definition in WeaponCatalog.All)
                {
                    var weapon = arsenal.Get(definition);
                    if (weapon == null) continue;
                    state._ammoInClip[definition.Slot] = weapon.AmmoInClip;
                    state._reserveAmmo[definition.Slot] = weapon.ReserveAmmo;
                }
            }
            var upgrades = player.GetComponent<PlayerUpgrades>();
            if (upgrades != null) state._benchNodes.AddRange(upgrades.Snapshot());
            var inventory = player.Inventory;
            if (inventory != null)
            {
                state._credits = inventory.Credits;
                state._nodes = inventory.Nodes;
                state._items.AddRange(inventory.Items);
            }
            // Whatever he holds goes with him even if it was handed over without its item (a level started
            // without carried state hands him the cutter and saw): the items are what bring weapons back.
            if (arsenal != null)
                foreach (var definition in WeaponCatalog.All)
                    if (arsenal.Owns(definition) && !state._items.Contains(definition.ItemType)) state._items.Add(definition.ItemType);
            if (player.IsArmed && !state._items.Contains(PlasmaCutterItem)) state._items.Add(PlasmaCutterItem);
            if (player.HasSaw && !state._items.Contains(PlasmaSawItem)) state._items.Add(PlasmaSawItem);
            return state;
        }

        /// <summary>The state as it is written into a profile's save.</summary>
        public PlayerStateData ToData()
        {
            var data = new PlayerStateData
            {
                AmmoInClip = (int[])_ammoInClip.Clone(),
                ReserveAmmo = (int[])_reserveAmmo.Clone(),
                CurrentSlot = _currentSlot,
                Credits = _credits,
                Nodes = _nodes,
                Suit = _suit,
                Items = new List<string>(_items),
            };
            foreach (var (key, type) in _benchNodes)
            {
                data.BenchKeys.Add(key);
                data.BenchTypes.Add(type);
            }
            return data;
        }

        public static PlayerState FromData(PlayerStateData data)
        {
            var state = new PlayerState
            {
                _currentSlot = data.CurrentSlot,
                _credits = data.Credits,
                _nodes = data.Nodes,
                _suit = Math.Max(1, data.Suit),
            };
            for (var i = 0; i < state._ammoInClip.Length; i++)
            {
                if (data.AmmoInClip != null && i < data.AmmoInClip.Length) state._ammoInClip[i] = data.AmmoInClip[i];
                if (data.ReserveAmmo != null && i < data.ReserveAmmo.Length) state._reserveAmmo[i] = data.ReserveAmmo[i];
            }
            for (var i = 0; i < Math.Min(data.BenchKeys.Count, data.BenchTypes.Count); i++)
                state._benchNodes.Add((data.BenchKeys[i], data.BenchTypes[i]));
            if (data.Items != null) state._items.AddRange(data.Items);
            return state;
        }

        public void ApplyTo(PlayerController player)
        {
            // Upgrades first: a bigger clip and more ammo slots must be in place before the ammo goes back in.
            player.GetComponent<PlayerUpgrades>()?.Restore(_benchNodes);
            var arsenal = player.Arsenal;
            if (arsenal != null)
                foreach (var definition in WeaponCatalog.All)
                    arsenal.Get(definition)?.SetAmmo(_ammoInClip[definition.Slot], _reserveAmmo[definition.Slot]);
            var outfit = player.Outfit;
            if (outfit != null) outfit.Wear(_suit);
            var inventory = player.Inventory;
            if (inventory == null) return;
            inventory.AddCredits(_credits);
            inventory.AddNodes(_nodes);
            foreach (var item in _items) inventory.AddItem(item);
            // The weapons found so far come back with the items; the one in hand stays in hand.
            if (arsenal == null) return;
            foreach (var definition in WeaponCatalog.All)
                if (inventory.Has(definition.ItemType)) arsenal.Give(definition, equip: false);
            arsenal.Equip(_currentSlot, quiet: true);
        }
    }

    /// <summary>A <see cref="PlayerState"/> in a form JsonUtility can write.</summary>
    [Serializable]
    public sealed class PlayerStateData
    {
        public int[] AmmoInClip;
        public int[] ReserveAmmo;
        public List<string> BenchKeys = new();
        public List<string> BenchTypes = new();
        public int CurrentSlot;
        public int Credits;
        public int Nodes;
        public int Suit = 1;
        public List<string> Items = new();
    }
}
