using System;
using System.Collections.Generic;

namespace DeadSpace.UI
{
    /// <summary>
    /// Text the port needs that the original never had (PC prompts). Looked up before the game's string table.
    /// Written in English; <see cref="PortText"/> gives them in the game's other languages.
    /// </summary>
    public static class PortStrings
    {
        private static readonly Dictionary<string, string> English = new(StringComparer.Ordinal)
        {
            ["PROMPT_USE"] = "Use",
            ["PROMPT_OPEN"] = "Open",
            ["PROMPT_LOCKED"] = "Locked",
            ["PROMPT_USE_LIFT"] = "Use lift",
            ["PROMPT_CALL_LIFT"] = "Call lift",
            ["PROMPT_CUT"] = "Cut open with",
            ["PROMPT_STORE"] = "Shop",
            ["PROMPT_BENCH"] = "Upgrade",
            ["PROMPT_O2"] = "Refill oxygen",
            ["STORE_FULL"] = "You can't carry any more of that.",
            ["BENCH_LOCKED"] = "That node isn't connected yet.",
            ["BTN_SAVETOPHOTOS"] = "Save to Pictures",
            ["WALLPAPER_SAVED"] = "Saved to your Pictures folder.",
            ["WALLPAPER_NOT_SAVED"] = "The wallpaper couldn't be saved.",
            ["WALLPAPER_SAVE_CONFIRM"] = "Save this wallpaper to your Pictures folder?",
            ["RESET_CONTROLS_CONFIRM"] = "Put every control back to its default?",
            ["UNLOCK_ALL"] = "Unlock All",
            ["RESET_UNLOCK"] = "Reset Unlock",
            ["RESET_UNLOCK_CONFIRM"] = "Lock the difficulties you haven't earned through gameplay again?",
            ["UNLOCK_ALL_CONFIRM"] = "All difficulties can be unlocked through gameplay. If you'd like to unlock them right now, confirm.",
            // The DLC modules' names and descriptions came from EA's store server.
            ["DLC_ATTACK"] = "Damage Booster",
            ["DLC_ATTACK_DESC"] = "Description: An attack module for your RIG. Every weapon deals 25% more damage to Necromorphs.",
            ["DLC_DEFENSE"] = "Defense Booster",
            ["DLC_DEFENSE_DESC"] = "Description: A guard module for your RIG. You take 25% less damage.",
            ["DLC_LOOT"] = "Credit Booster",
            ["DLC_LOOT_DESC"] = "Description: A loot module for your RIG. Credits you find are worth 25% more.",
            ["DLC_REMOVE"] = "[Remove]",
            // The original sold the DLC for real money; the port gives it away and asks the player to keep to that.
            ["CONFIRM_CLAIM_RIFLE"] = "This was paid DLC in the original. If you bought it, claim it free. If not, " +
                "please earn it in the Store for 200,000 credits, in the original's spirit. Claim it now?",
            ["CONFIRM_CLAIM_BOOSTER"] = "This was paid DLC in the original and can't be earned in the game. If you bought " +
                "it, claim it free. If not, please play without it, in the original's spirit. Claim it now?",
            ["BTN_GAME_FILES"] = "Game Files",
        };

        public static bool TryGet(string id, out string text)
        {
            if (!English.TryGetValue(id ?? string.Empty, out text)) return false;
            text = PortText.T(text);
            return true;
        }

        /// <summary>
        /// The game's own text that one release lacks (the iPad release has no exit question: iOS apps had no exit
        /// button), worded as the Android release has it, used only where the loaded string table doesn't have it.
        /// </summary>
        private static readonly Dictionary<string, string> Missing = new(StringComparer.Ordinal)
        {
            ["EXIT_CONFIRMATION_POPUP"] = "Are you sure you want to exit?",
        };

        public static bool TryGetMissing(string id, out string text)
        {
            if (!Missing.TryGetValue(id ?? string.Empty, out text)) return false;
            text = PortText.T(text);
            return true;
        }
    }
}
