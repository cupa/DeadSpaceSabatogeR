using System;
using System.Collections.Generic;
using DeadSpace.UI.Layouts;
using UnityEngine;
using UnityEngine.UIElements;

namespace DeadSpace.UI.Screens
{
    /// <summary>What a profile card shows (ProfileButton): an empty slot, or the saved game in it.</summary>
    public readonly struct ProfileCard
    {
        public readonly bool Used;
        public readonly bool Completed;
        public readonly string Difficulty;
        public readonly string Chapter;
        public readonly string Time;
        public readonly string Picture;

        public ProfileCard(bool used, bool completed, string difficulty, string chapter, string time, string picture)
        {
            Used = used;
            Completed = completed;
            Difficulty = difficulty;
            Chapter = chapter;
            Time = time;
            Picture = picture;
        }
    }

    /// <summary>
    /// Select Profile (UI_PROFILE), where Play leads: three cards. An empty one shows the profile figure and
    /// New Game; a used one its checkpoint picture, chapter and time played (and New Game+ once the game is
    /// finished in it). OK or a click takes the lit profile; Delete (BTN_DELETE) clears it after asking
    /// (prof_delete).
    /// </summary>
    public sealed class ProfileScreen : FrontEndScreen
    {
        private static readonly string[] Cards = { "BTN_PROFILE1", "BTN_PROFILE2", "BTN_PROFILE3" };
        // The room a card has for a line, and a character's width relative to the font size (the menu font).
        private const float CardTextWidth = 145f;
        private const float CharacterWidth = 0.62f;

        private readonly MenuButton[] _cards = new MenuButton[Cards.Length];
        private readonly MenuButton _delete;
        private readonly Dictionary<Label, float> _fontSizes = new();
        private ProfileCard[] _profiles = new ProfileCard[Cards.Length];
        private int _lit;

        /// <summary>A profile was chosen (0-based).</summary>
        public event Action<int> ProfileChosen;

        /// <summary>A profile's game was deleted (after the question).</summary>
        public event Action<int> ProfileDeleted;

        public ProfileScreen(LayoutContext layouts, VisualElement parent) : base(layouts, parent, "UI_PROFILE", "UI_PROFILE")
        {
            if (View == null) return;
            for (var i = 0; i < Cards.Length; i++)
            {
                var slot = i;
                _cards[i] = Add(View.Child(Cards[i]), null, () => ProfileChosen?.Invoke(slot));
            }
            Add(View.Child("BTN_OK"), "OK", () => ProfileChosen?.Invoke(_lit));
            var delete = View.Child("BTN_DELETE");
            delete?.SetText("BTN_TEXT_ON", Text("DELETE"));
            delete?.SetText("BTN_TEXT_OFF", Text("DELETE"));
            _delete = Add(delete, "DELETE", AskDelete);
        }

        public void SetProfiles(IReadOnlyList<ProfileCard> profiles)
        {
            for (var i = 0; i < Cards.Length; i++) _profiles[i] = i < profiles.Count ? profiles[i] : default;
            for (var i = 0; i < Cards.Length; i++) Show(i);
            UpdateDelete();
        }

        protected override MenuButton FirstFocus => _cards[_lit];

        protected override void OnFocusChanged(MenuButton button)
        {
            var slot = Array.IndexOf(_cards, button);
            if (slot < 0) return;
            _lit = slot;
            UpdateDelete();
        }

        private void UpdateDelete() => _delete?.View.Root.SetDisplay(_profiles[_lit].Used);

        private void AskDelete()
        {
            if (!_profiles[_lit].Used) return;
            var slot = _lit;
            Confirm("prof_delete", () =>
            {
                ProfileDeleted?.Invoke(slot);
                Light(_cards[slot], quiet: true);
            });
        }

        private void Show(int slot)
        {
            var card = _cards[slot];
            if (card == null) return;
            var profile = _profiles[slot];
            foreach (var half in new[] { "BTN_ON", "BTN_OFF" })
            {
                var part = card.View.Child(half);
                if (part == null) continue;
                // An empty slot: the figure and New Game. A used one: Profile n over its game, or New Game+
                // once the game has been beaten in it, through any New Game+ after (ProfileButton::setProfile:
                // SaveGame::hasGameBeenCompleted).
                part.SetVisible("ICON", !profile.Used);
                part.SetVisible("TEXT_NEWGAME", !profile.Used);
                part.SetVisible("TEXT_NEWGAME+", profile.Used && profile.Completed);
                part.SetVisible("TEXT_PROFILE", profile.Used && !profile.Completed);
                Fit(part, "TEXT_PROFILE", Text($"PROFILE{slot + 1}_NAME"));
                Fit(part, "TEXT_DIFFICULTY", profile.Used ? profile.Difficulty : string.Empty);
                Fit(part, "TEXT_CHAPTER", profile.Used ? profile.Chapter : string.Empty);
                Fit(part, "TEXT_TIME", profile.Used ? profile.Time : string.Empty);
                var thumbnail = part.Find("THUMBNAIL_REGION");
                if (thumbnail == null) continue;
                var sprite = profile.Used ? Layouts.Sprites.Get(profile.Picture) : null;
                thumbnail.style.backgroundImage = sprite != null ? new StyleBackground(sprite) : StyleKeyword.None;
            }
        }

        /// <summary>Sets a card's line, made smaller when it would run past the card.</summary>
        private void Fit(LayoutView part, string entity, string text)
        {
            part.SetText(entity, text);
            if (part.Find(entity) is not Label label) return;
            if (!_fontSizes.TryGetValue(label, out var size)) _fontSizes[label] = size = label.style.fontSize.value.value;
            var fits = CardTextWidth / (Mathf.Max(1, text?.Length ?? 0) * CharacterWidth);
            label.style.fontSize = Mathf.Min(size, fits);
        }
    }
}
