using DeadSpace.UI.Layouts;
using DeadSpace.UI.Screens;
using UnityEngine;
using UnityEngine.UIElements;

namespace DeadSpace.UI.Hud
{
    /// <summary>
    /// Survival's HUD (HudTime, HudCombo, HudComboCredits; the iOS release's HUD_SURVIVAL_TIME / _COMBO / _CREDITS).
    /// The clock shows the time left (or survived, in Endless) and blinks through its last 20 s in "5 Minutes to
    /// Kill"; time bought shows beside it as "+n" for 2.5 s, adding up while it shows (Tweaks 0x1050). The combo
    /// shows only while there is one: its count, and the bar beside it running down to when it lapses, both in the
    /// combo's colour and pulsing at each payout (and throbbing from 50 on). The credits
    /// show only when a combo pays out: "+n CREDITS" in the payout's colour for 2.5 s (0x10a4).
    /// </summary>
    public sealed class SurvivalHud
    {
        private const float AddShownSeconds = 2.5f;
        private const float AlarmSeconds = 20f;

        private readonly LayoutOverlay _time, _combo, _credits;
        private readonly VisualElement _bar;
        private float _timeAddLeft, _timeAdded, _creditsLeft, _blinkClock;

        public SurvivalHud(LayoutContext layouts, VisualElement parent)
        {
            _time = new LayoutOverlay(layouts, parent, "HUD_SURVIVAL_TIME", Color.clear);
            _combo = new LayoutOverlay(layouts, parent, "HUD_SURVIVAL_COMBO", Color.clear);
            _credits = new LayoutOverlay(layouts, parent, "HUD_SURVIVAL_CREDITS", Color.clear);
            // Where HUD_RIG_SURVIVAL puts them (TIME_BASE, COMBO_BASE, CREDITS_BASE): along the top, to the middle.
            _time.ReferencePosition = Place(layouts, "TIME_BASE", new Vector2(82f, 14f));
            _combo.ReferencePosition = Place(layouts, "COMBO_BASE", new Vector2(186f, 14f));
            _credits.ReferencePosition = Place(layouts, "CREDITS_BASE", new Vector2(155f, 35f));
            // The bar (COOLDOWN_BAR, the HUD_SURVIVAL_COMBO_BAR sublayout): HudCombo moves its right edge in as the combo runs out.
            _bar = _combo.View?.Find("COOLDOWN_BAR");
            if (_bar != null) _bar.style.transformOrigin = new TransformOrigin(0, Length.Percent(50), 0);
            _time.View?.SetText("AMOUNT_ADD", string.Empty);
            _time.SetEntityAlpha("BASE_ADD", 0f);
            _combo.SetAlpha(0f);
            _credits.SetAlpha(0f);
        }

        private static Vector2 Place(LayoutContext layouts, string entity, Vector2 fallback)
        {
            if (!layouts.Document.TryGetLayout("HUD_RIG_SURVIVAL", out var rig)) return fallback;
            var e = rig.Find(entity);
            if (e == null || e.Vertices.Count == 0) return fallback;
            var (x, y) = e.Vertices[0].Resolve(480f, 320f);
            return new Vector2(x, y);
        }

        public void Show(bool shown)
        {
            _time.Show(shown);
            _combo.Show(shown);
            _credits.Show(shown);
        }

        public void Remove()
        {
            _time.Root.RemoveFromHierarchy();
            _combo.Root.RemoveFromHierarchy();
            _credits.Root.RemoveFromHierarchy();
        }

        /// <summary>Called every frame with the session's figures.</summary>
        public void Update(float clockSeconds, bool timed, int combo, float comboFill, float comboPulse)
        {
            var dt = Time.deltaTime;
            var s = Mathf.Max(0, Mathf.CeilToInt(clockSeconds));
            _time.View?.SetText("AMOUNT_TIME", $"{s / 60}:{s % 60:00}");
            // HudTime::OnEvent: under 20 s left it is shown 700 ms of every second.
            _blinkClock = (_blinkClock + dt) % 1f;
            _time.SetEntityAlpha("AMOUNT_TIME", timed && clockSeconds < AlarmSeconds && _blinkClock < 0.3f ? 0f : 1f);

            var adding = _timeAddLeft > 0f;
            if (adding) _timeAddLeft -= dt;
            _time.SetEntityAlpha("AMOUNT_ADD", adding ? 1f : 0f);
            _time.SetEntityAlpha("BASE_ADD", adding ? 1f : 0f);

            // HudCombo::OnEvent: the count and its plate only with a combo going, the bar only while it has time.
            _combo.View?.SetText("TEXT_COMBO", combo > 0 ? combo.ToString() : string.Empty);
            _combo.SetAlpha(combo > 0 ? 1f : 0f);
            if (_bar != null) _bar.style.scale = new Scale(new Vector3(Mathf.Clamp01(comboFill), 1f, 1f));
            PaintCombo(combo, comboPulse);

            if (_creditsLeft > 0f) _creditsLeft -= dt;
            _credits.SetAlpha(_creditsLeft > 0f ? 1f : 0f);
        }

        // The count's and the bar's colour by the combo (Tweaks 0x1088..0x1098, below 10/20/30/40/50); from 50 on
        // they shift between white and grey with the throb (Util::MixColor of 0x109c and 0x10a0).
        private static readonly Color[] ComboColors =
        {
            new Color32(0x6E, 0xE1, 0xE1, 0xFF), new Color32(0x00, 0xFF, 0x00, 0xFF), new Color32(0xFC, 0xFF, 0x00, 0xFF),
            new Color32(0xFF, 0x90, 0x00, 0xFF), new Color32(0xFF, 0x00, 0x00, 0xFF),
        };
        private static readonly int[] ComboSteps = { 10, 20, 30, 40, 50 };
        private static readonly Color MaxComboColor = Color.white;
        private static readonly Color MaxComboShade = new Color32(0x90, 0x90, 0x90, 0xFF);

        /// <summary>
        /// HudCombo::OnEvent: the count and the bar take the combo's colour and pulse with it: under 50 both grow to
        /// 1.75x and fade to 75 % at the pulse's peak; from 50 only the count grows, to 1.5x.
        /// </summary>
        private void PaintCombo(int combo, float pulse)
        {
            var step = 0;
            while (step < ComboSteps.Length && combo >= ComboSteps[step]) step++;
            var maxed = step == ComboSteps.Length;
            var color = maxed ? Color.Lerp(MaxComboColor, MaxComboShade, pulse) : ComboColors[step];
            var textScale = maxed ? 1f + 0.5f * pulse : 1f + 0.75f * pulse;
            var barScale = maxed ? 1f : 1f + 0.75f * pulse;
            var fade = maxed ? 1f : 1f - 0.25f * pulse;

            if (_combo.View?.Find("TEXT_COMBO") is Label text)
            {
                text.style.color = color;
                text.style.scale = new Scale(new Vector3(textScale, textScale, 1f));
                text.style.opacity = fade;
            }
            var image = _bar != null && _bar.childCount > 0 ? _bar[0] : null;
            if (image != null)
            {
                image.style.unityBackgroundImageTintColor = color;
                image.style.scale = new Scale(new Vector3(barScale, barScale, 1f));
                image.style.opacity = fade;
            }
        }

        /// <summary>HudTime::TimeAdded: "+n" ("+0.5" for a fraction), added to what is still showing.</summary>
        public void TimeAdded(float seconds)
        {
            _timeAdded = _timeAddLeft > 0f ? _timeAdded + seconds : seconds;
            _timeAddLeft = AddShownSeconds;
            var whole = Mathf.Approximately(_timeAdded, Mathf.Round(_timeAdded));
            _time.View?.SetText("AMOUNT_ADD", "+" + (whole ? Mathf.RoundToInt(_timeAdded).ToString() : _timeAdded.ToString("0.0")));
        }

        /// <summary>HudComboCredits::CreditsAdded and SetColor: "+n" and its CREDITS label, in the payout's colour.</summary>
        public void CreditsAdded(int amount, Color color)
        {
            _credits.View?.SetText("AMOUNT_CREDITS", "+" + amount);
            foreach (var name in new[] { "AMOUNT_CREDITS", "CREDITS" })
                if (_credits.View?.Find(name) is Label label) label.style.color = color;
            _creditsLeft = AddShownSeconds;
        }
    }
}
