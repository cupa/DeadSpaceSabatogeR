using System;
using System.Collections.Generic;
using DeadSpace.UI.Layouts;
using UnityEngine;
using UnityEngine.UIElements;

namespace DeadSpace.UI.Screens
{
    /// <summary>
    /// Play (UI_PLAY, LayerMainMenu "selectplay"), after a profile is picked, when the iOS release's Survival is there:
    /// Story, Chapter Select, 5 Minutes to Kill and Endless, with the lit one's description underneath
    /// (UI_PLAY_INFORMATION). Its art is only in the iOS release's packs.
    /// </summary>
    public sealed class PlayModeScreen : FrontEndScreen
    {
        public enum Choice { Story, Chapter, Timed, Endless }

        private readonly Dictionary<MenuButton, Choice> _choices = new();
        private MenuButton _story;
        private Choice _lit;

        public event Action<Choice> Chosen;

        public PlayModeScreen(LayoutContext layouts, VisualElement parent, bool chapterSelect)
            : base(layouts, parent, "UI_PLAY", "PLAY_TITLE")
        {
            if (View == null) return;
            _story = Option("BTN_STORY", Choice.Story);
            if (chapterSelect) Option("BTN_CHAPTER", Choice.Chapter);
            else View.Child("BTN_CHAPTER")?.Root.SetDisplay(false);
            Option("BTN_TIMED", Choice.Timed);
            Option("BTN_ENDLESS", Choice.Endless);
            Add(View.Child("BTN_OK"), "OK", () => Chosen?.Invoke(_lit));
        }

        protected override MenuButton FirstFocus => _story;

        private MenuButton Option(string entity, Choice choice)
        {
            var button = Add(View.Child(entity), null, () => Chosen?.Invoke(choice));
            if (button != null) _choices[button] = choice;
            return button;
        }

        protected override void OnFocusChanged(MenuButton button)
        {
            if (button == null || !_choices.TryGetValue(button, out var choice)) return;
            _lit = choice;
            var info = View.Child("INFO_DESCRIPTIONS");
            if (info == null) return;
            info.SetVisible("TEXT_STORY", choice == Choice.Story);
            info.SetVisible("TEXT_CHAPTER", choice == Choice.Chapter);
            info.SetVisible("TEXT_TIMED", choice == Choice.Timed);
            info.SetVisible("TEXT_ENDLESS", choice == Choice.Endless);
        }
    }

    /// <summary>One map or level on a select screen.</summary>
    public readonly struct SurvivalMapCard
    {
        public readonly string Name, Picture, BestTime, BestTotal;
        public readonly bool Locked;

        public SurvivalMapCard(string name, string picture, string bestTime, string bestTotal, bool locked = false)
        {
            Name = name;
            Picture = picture;
            BestTime = bestTime;
            BestTotal = bestTotal;
            Locked = locked;
        }
    }

    /// <summary>The figures a results screen shows, already formatted.</summary>
    public sealed class SurvivalResultsView
    {
        public bool Timed;
        public string Combo, BestCombo, Time, BestTime, Total, BestTotal, Credits, LimbBonus;
        /// <summary>Kills per row (Slashers, Lurkers, Exploders, Pregnants, Swarms, Brutes): normal, uber.</summary>
        public readonly (string Normal, string Uber)[] Kills = new (string, string)[6];
    }

    /// <summary>
    /// The end of a Survival game (UI_SURVIVAL_RESULTS_TIMED / _ENDLESS): kills by type and uber, limb bonus, combo,
    /// time and the total against the bests, and the credits banked for the Story. Replay, Map Select or the menu.
    /// </summary>
    public sealed class SurvivalResultsScreen : FrontEndScreen
    {
        private static readonly string[] Rows = { "SLASHERS", "LURKERS", "EXPLODERS", "PREGNANTS", "SWARMS", "BRUTES" };

        public event Action ReplayChosen, LevelsChosen, HomeChosen;

        private const float StartDelay = 1f;      // the screen is up a second before the first sum (state 0, 1000 ms)
        private const float SumSeconds = 0.4f;    // each figure's count up
        private readonly System.Collections.Generic.List<(string Entity, string Text)> _sums = new();
        private LayoutView _frame;
        private float _clock, _lastTick = -1f;
        private int _sum;

        private void Count(string entity, string text) => _sums.Add((entity, text ?? string.Empty));

        /// <summary>Counts the current figure up; numbers roll, anything else (the time) appears when its turn comes.</summary>
        private void Tally()
        {
            if (_frame == null || _sum >= _sums.Count || !IsOpen) return;
            // Real time between ticks: the panel's scheduler can run less often than every frame.
            var now = Time.realtimeSinceStartup;
            if (_lastTick >= 0f) _clock += now - _lastTick;
            _lastTick = now;
            var t = _clock - StartDelay;
            if (t < 0f) return;
            var (entity, text) = _sums[_sum];
            var f = Mathf.Clamp01(t / SumSeconds);
            if (int.TryParse(text, out var value) && f < 1f) _frame.SetText(entity, Mathf.RoundToInt(value * f).ToString());
            else _frame.SetText(entity, text);
            if (f < 1f) return;
            _sum++;
            _clock = StartDelay + (t - SumSeconds);
        }

        public SurvivalResultsScreen(LayoutContext layouts, VisualElement parent, SurvivalResultsView results)
            : base(layouts, parent, results.Timed ? "UI_SURVIVAL_RESULTS_TIMED" : "UI_SURVIVAL_RESULTS_ENDLESS", null)
        {
            Root.style.backgroundColor = new Color(0f, 0f, 0f, 0.7f);
            if (View == null) return;
            _frame = View.Child(results.Timed ? "RESULTS_TIMED" : "RESULTS_ENDLESS");
            if (_frame != null)
            {
                // TimedSurvivalResults::nextSum: the bests show at once; the run's own figures count up from 0 one
                // after another (each kill row normal then uber, the limb bonus, the combo, the time, the total and
                // the credits) once the screen has been up a second, while the tally sound runs.
                _frame.SetText("TEXT_AMOUNT_COMBO2", results.BestCombo);
                _frame.SetText("TEXT_AMOUNT_TIME2", results.BestTime);
                _frame.SetText("TEXT_AMOUNT_TOTAL2", results.BestTotal);
                for (var i = 0; i < Rows.Length; i++)
                {
                    Count("TEXT_AMOUNT_" + Rows[i] + "1", results.Kills[i].Normal);
                    Count("TEXT_AMOUNT_" + Rows[i] + "2", results.Kills[i].Uber);
                }
                Count("TEXT_AMOUNT_LIMB_BONUS", results.LimbBonus);
                Count("TEXT_AMOUNT_COMBO1", results.Combo);
                Count("TEXT_AMOUNT_TIME1", results.Time);
                Count("TEXT_AMOUNT_TOTAL1", results.Total);
                Count("TEXT_AMOUNT_CREDITS1", results.Credits);
                foreach (var (entity, _) in _sums) _frame.SetText(entity, string.Empty);
                Root.schedule.Execute(Tally).Every(16);
            }
            Add(View.Child("BTN_REPLAY"), "REPLAY", () => ReplayChosen?.Invoke());
            Add(View.Child("BTN_LEVELS"), "CHAPTER", () => LevelsChosen?.Invoke());
            Add(View.Child("BTN_HOME"), "HOME", () => HomeChosen?.Invoke());
        }
    }
}
