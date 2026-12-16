using System;
using System.Collections.Generic;
using DeadSpace.Gameplay.Weapons;
using UnityEngine;

namespace DeadSpace.Gameplay.Player
{
    /// <summary>Upgrade levels bought at the bench for one weapon (each stat's node count).</summary>
    public sealed class WeaponUpgrades
    {
        public int Damage, FireRate, Capacity, Reload, Duration, Width, Mines;

        public WeaponStats StatsFor(WeaponDefinition definition) =>
            new(definition, FireRate, Capacity, Damage, Reload, Duration, Width, Mines);

        public void CopyFrom(WeaponUpgrades other)
        {
            Damage = other.Damage;
            FireRate = other.FireRate;
            Capacity = other.Capacity;
            Reload = other.Reload;
            Duration = other.Duration;
            Width = other.Width;
            Mines = other.Mines;
        }
    }

    /// <summary>
    /// Isaac's weapons (GameObjectPlayable's four weapon slots, +0x2d4): every weapon model hangs in his hand but
    /// only the one in use shows. A weapon is usable once found or bought. Ammo is carried per weapon: one
    /// inventory slot of its ammo (Item::getInventoryQuantity rounds) plus one more per capacity upgrade, and a
    /// pickup that doesn't fit is left where it is (Inventory::canAddItem).
    /// </summary>
    public sealed class PlayerArsenal : MonoBehaviour
    {
        private static readonly int SlotCount = WeaponCatalog.SlotCount;

        private readonly Weapon[] _weapons = new Weapon[SlotCount];
        private readonly bool[] _owned = new bool[SlotCount];
        private readonly WeaponUpgrades[] _upgrades = new WeaponUpgrades[SlotCount];
        private int _current;

        public Weapon Current => _weapons[_current];
        public int CurrentSlot => _current;
        public IReadOnlyList<Weapon> Weapons => _weapons;

        /// <summary>The weapon in use changed (old, new, quietly: restored rather than chosen).</summary>
        public event Action<Weapon, Weapon, bool> Switched;

        /// <summary>A weapon was found or bought.</summary>
        public event Action<WeaponDefinition> Given;

        public void Add(Weapon weapon)
        {
            var slot = weapon.Definition.Slot;
            _weapons[slot] = weapon;
            _upgrades[slot] = new WeaponUpgrades();
            weapon.gameObject.SetActive(slot == _current);
        }

        public bool Owns(WeaponDefinition definition) => definition != null && _owned[definition.Slot];

        public Weapon Get(WeaponDefinition definition) => definition != null ? _weapons[definition.Slot] : null;

        public WeaponUpgrades UpgradesOf(WeaponDefinition definition) => _upgrades[definition.Slot];

        /// <summary>Makes a weapon usable; switches to it when asked (a new weapon is put in Isaac's hands).</summary>
        public void Give(WeaponDefinition definition, bool equip)
        {
            if (definition == null || _weapons[definition.Slot] == null) return;
            var isNew = !_owned[definition.Slot];
            _owned[definition.Slot] = true;
            if (isNew) Given?.Invoke(definition);
            if (equip) Equip(definition.Slot);
        }

        /// <summary>The next (+1) or previous (-1) weapon Isaac has.</summary>
        public int NextOwned(int direction)
        {
            for (var i = 1; i <= SlotCount; i++)
            {
                var slot = ((_current + direction * i) % SlotCount + SlotCount) % SlotCount;
                if (_owned[slot]) return slot;
            }
            return _current;
        }

        public bool CanEquip(int slot) => slot >= 0 && slot < SlotCount && _owned[slot] && _weapons[slot] != null;

        /// <summary>Puts the current weapon away and takes out the one in <paramref name="slot"/>.</summary>
        public bool Equip(int slot, bool quiet = false)
        {
            if (!CanEquip(slot) || slot == _current) return false;
            var old = Current;
            if (old != null)
            {
                old.Lower();
                old.gameObject.SetActive(false);
            }
            _current = slot;
            var now = Current;
            Switched?.Invoke(old, now, quiet);
            return true;
        }

        /// <summary>Most rounds Isaac can carry for a weapon besides its clip.</summary>
        public int MaxReserve(WeaponDefinition definition) =>
            definition.AmmoPerSlot * (1 + (_upgrades[definition.Slot]?.Capacity ?? 0));

        /// <summary>How many more rounds fit for a weapon (0 when it isn't owned).</summary>
        public int AmmoRoom(WeaponDefinition definition)
        {
            var weapon = Get(definition);
            return weapon == null ? 0 : Mathf.Max(0, MaxReserve(definition) - weapon.ReserveAmmo);
        }

        /// <summary>Adds rounds if they all fit.</summary>
        public bool TryAddAmmo(WeaponDefinition definition, int rounds)
        {
            var weapon = Get(definition);
            if (weapon == null || weapon.ReserveAmmo + rounds > MaxReserve(definition)) return false;
            weapon.ReserveAmmo += rounds;
            return true;
        }

        /// <summary>Applies the bench's upgrade levels to a weapon's stats.</summary>
        public void ApplyUpgrades(WeaponDefinition definition)
        {
            var weapon = Get(definition);
            weapon?.SetStats(_upgrades[definition.Slot].StatsFor(definition));
        }
    }
}
