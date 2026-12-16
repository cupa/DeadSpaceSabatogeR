using System;
using System.Collections.Generic;
using UnityEngine;

namespace DeadSpace.Gameplay.Player
{
    /// <summary>What the player carries besides weapon ammo: credits, power nodes and collected items.</summary>
    public sealed class PlayerInventory : MonoBehaviour
    {
        private readonly HashSet<string> _items = new(StringComparer.OrdinalIgnoreCase);

        public int Credits { get; private set; }
        public int Nodes { get; private set; }
        public IReadOnlyCollection<string> Items => _items;

        /// <summary>Something was added (for HUD notifications).</summary>
        public event Action Changed;

        public void AddCredits(int amount)
        {
            Credits = Mathf.Max(0, Credits + amount);
            Changed?.Invoke();
        }

        /// <summary>Spends one Power Node if there is one.</summary>
        public bool TrySpendNode()
        {
            if (Nodes <= 0) return false;
            AddNodes(-1);
            return true;
        }

        public void AddNodes(int amount)
        {
            Nodes = Mathf.Max(0, Nodes + amount);
            Changed?.Invoke();
        }

        /// <summary>Weapons, the Peng treasure and other one-off items, by pickup item type.</summary>
        public bool AddItem(string itemType)
        {
            if (!_items.Add(itemType)) return false;
            Changed?.Invoke();
            return true;
        }

        public bool Has(string itemType) => _items.Contains(itemType);

        /// <summary>Takes an item away (sold at the store).</summary>
        public bool Remove(string itemType)
        {
            if (!_items.Remove(itemType)) return false;
            Changed?.Invoke();
            return true;
        }
    }
}
