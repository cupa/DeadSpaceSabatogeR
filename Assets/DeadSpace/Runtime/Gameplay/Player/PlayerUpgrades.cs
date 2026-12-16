using System;
using System.Collections.Generic;
using DeadSpace.Gameplay.Weapons;
using UnityEngine;

namespace DeadSpace.Gameplay.Player
{
    /// <summary>
    /// The bench nodes Isaac has bought (Bench::checkout) and what they do. Each node costs one power node and
    /// raises one stat of its item: a weapon's damage (DMG), capacity (CAP), fire rate (SPD), reload (REL),
    /// duration (DUR), the line gun's width (WID) and mines (MIN); the RIG's hit points (HP: health 200 + 25 each,
    /// GameObjectPlayable::getHealthMax; the bench shows half the base, getSuitHitPoints) and air (AIR: 60 + 10 s each, getSuitAirSupply); the stasis
    /// module's duration (DUR) and energy (ENG). Blank nodes only join others.
    /// </summary>
    public sealed class PlayerUpgrades : MonoBehaviour
    {
        public const string Rig = "RIG";
        public const string Stasis = "STASIS";
        private const float BaseHitPoints = 200f, HitPointsPerLevel = 25f;
        private const float BaseAirSeconds = 60f, AirSecondsPerLevel = 10f;

        private readonly HashSet<string> _bought = new(StringComparer.Ordinal);
        private PlayerArsenal _arsenal;
        private PlayerHealth _health;
        private PlayerStasis _stasis;
        private PlayerInventory _inventory;

        public int HitPointLevel { get; private set; }

        /// <summary>The RIG's hit points as the bench shows them (getSuitHitPoints: 100 + 25 a node).</summary>
        public float SuitHitPoints => BaseHitPoints * 0.5f + HitPointsPerLevel * HitPointLevel;
        public int AirLevel { get; private set; }
        public float AirSeconds => BaseAirSeconds + AirSecondsPerLevel * AirLevel;

        /// <summary>The bench's RIG figures with <paramref name="hp"/> and <paramref name="air"/> more nodes bought.</summary>
        public float SuitHitPointsWith(int hp) => BaseHitPoints * 0.5f + HitPointsPerLevel * (HitPointLevel + hp);
        public float AirSecondsWith(int air) => BaseAirSeconds + AirSecondsPerLevel * (AirLevel + air);

        /// <summary>Every node bought, as "item/node" (e.g. "ripper/BTN_DMG1").</summary>
        public IReadOnlyCollection<string> Bought => _bought;

        public void Initialize(PlayerArsenal arsenal, PlayerHealth health, PlayerStasis stasis, PlayerInventory inventory)
        {
            _arsenal = arsenal;
            _health = health;
            _stasis = stasis;
            _inventory = inventory;
        }

        public bool IsBought(string item, string node) => _bought.Contains(Key(item, node));

        /// <summary>Spends a power node on a node and applies it; false without a node to spend.</summary>
        public bool Buy(string item, string node, string type)
        {
            if (IsBought(item, node) || _inventory == null || !_inventory.TrySpendNode()) return false;
            _bought.Add(Key(item, node));
            _types[Key(item, node)] = type;
            Apply(item, type);
            return true;
        }

        /// <summary>Takes back nodes bought earlier (carried over from the last level) with their effects.</summary>
        public void Restore(IEnumerable<(string Key, string Type)> bought)
        {
            foreach (var (key, type) in bought)
            {
                if (!_bought.Add(key)) continue;
                _types[key] = type;
                var slash = key.IndexOf('/');
                if (slash > 0) Apply(key.Substring(0, slash), type);
            }
        }

        /// <summary>The upgrade type of each bought node, for carrying them over.</summary>
        public IEnumerable<(string Key, string Type)> Snapshot()
        {
            foreach (var pair in _types) yield return (pair.Key, pair.Value);
        }

        private readonly Dictionary<string, string> _types = new(StringComparer.Ordinal);

        private void Apply(string item, string type)
        {
            switch (item)
            {
                case Rig:
                    if (type == "HP")
                    {
                        HitPointLevel++;
                        _health?.SetMaxHealth(BaseHitPoints + HitPointsPerLevel * HitPointLevel);
                    }
                    else if (type == "AIR") AirLevel++;
                    return;
                case Stasis:
                    if (_stasis == null) return;
                    if (type == "DUR") _stasis.DurationLevel++;
                    else if (type == "ENG") _stasis.Level++;
                    return;
            }

            var definition = Array.Find(WeaponCatalog.All, d => d.Id == item);
            if (definition == null || _arsenal == null) return;
            var levels = _arsenal.UpgradesOf(definition);
            switch (type)
            {
                case "DMG": levels.Damage++; break;
                case "CAP": levels.Capacity++; break;
                case "SPD": levels.FireRate++; break;
                case "REL": levels.Reload++; break;
                case "DUR": levels.Duration++; break;
                case "WID": levels.Width++; break;
                case "MIN": levels.Mines++; break;
                default: return;
            }
            _arsenal.ApplyUpgrades(definition);
        }

        private static string Key(string item, string node) => item + "/" + node;
    }
}
