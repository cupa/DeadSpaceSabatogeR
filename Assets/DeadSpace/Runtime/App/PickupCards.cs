using System.Globalization;
using DeadSpace.Gameplay.Level;
using DeadSpace.UI.Hud;

namespace DeadSpace.App
{
    /// <summary>Which pickup card an item shows (GameObjectPickup::renderQuad's choice of layout and picture).</summary>
    public static class PickupCards
    {
        private const string Ammo = "HUD_PICKUPS1";
        private const string Money = "HUD_PICKUPS2";
        private const string Equipment = "HUD_PICKUPS3";

        // Asked for every frame for each item in range: the amount's text is made once per number.
        private static readonly System.Collections.Generic.Dictionary<int, string> Amounts = new();

        private static string AmountText(int amount)
        {
            if (amount <= 0) return null;
            if (!Amounts.TryGetValue(amount, out var text)) Amounts[amount] = text = amount.ToString(CultureInfo.InvariantCulture);
            return text;
        }

        public static PickupCard For(Pickup item)
        {
            var amount = AmountText(item.Amount);
            return item.ItemType switch
            {
                "AMMO_PLASMA_CUTTER" => new PickupCard(Ammo, "ITM_AMMO_PLASMA", null, item.NameId, amount),
                "AMMO_RIPPER" => new PickupCard(Ammo, "ITM_AMMO_RIPPER", null, item.NameId, amount),
                "AMMO_LINE_GUN" => new PickupCard(Ammo, "ITM_AMMO_LINEGUN", null, item.NameId, amount),
                "AMMO_CORER" => new PickupCard(Ammo, "ITM_AMMO_CORER", null, item.NameId, amount),
                "CREDITS_SMALL" or "CREDITS_MEDIUM" or "CREDITS_LARGE" =>
                    new PickupCard(Money, "ITM_CREDIT", "ICON_CREDITS", item.NameId, amount),
                "NODE" => new PickupCard(Money, "ITM_NODE", "ICON_NODE", item.NameId, amount),
                "WEAPON_PLASMA_CUTTER" => new PickupCard(Equipment, "ITM_PLASMA_CUTTER", null, item.NameId, null),
                "WEAPON_PLASMA_SAW" => new PickupCard(Equipment, "ITM_PLASMA_SWORD", null, item.NameId, null),
                "WEAPON_RIPPER" => new PickupCard(Equipment, "ITM_RIPPER", null, item.NameId, null),
                "WEAPON_LINE_GUN" => new PickupCard(Equipment, "ITM_LINEGUN", null, item.NameId, null),
                "WEAPON_CORER" => new PickupCard(Equipment, "ITM_CORER", null, item.NameId, null),
                "WEAPON_STASIS" => new PickupCard(Equipment, "ITM_STASIS", null, item.NameId, null),
                "WEAPON_TELEKINESIS" => new PickupCard(Equipment, "ITM_KINESIS", null, item.NameId, null),
                "PENG" => new PickupCard(Equipment, "ITM_PENG", null, item.NameId, null),
                _ => default,
            };
        }
    }
}
