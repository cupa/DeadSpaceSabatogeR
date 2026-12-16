using System;
using System.Collections.Generic;
using DeadSpace.Formats.Sbin;

namespace DeadSpace.UI.Hud
{
    /// <summary>
    /// The subtitles (SubtitleData, data/subtitles.sb): a track for each sound event with spoken lines, and the one
    /// playing now (SubtitleTrack, Hud::updateSubtitle). A track is a list of steps, each a string id (empty for a
    /// pause, which keeps the box up with nothing in it) and how long it stays. A track with any step of -1 is timed by
    /// its sound: every step gets an equal share of the sound's length plus a second.
    /// When a line wraps to more than two lines it is shown two at a time, its time shared evenly between them
    /// (Hud::renderSubtitle, Tweaks 0xf40). A sound with a track starts it over whatever was showing.
    /// The track runs on game time from the moment its sound starts; the box fades in for 200 ms before its text shows.
    /// The text keeps its own clock from when it is first drawn (Hud's text layout): each step's line is shown for the
    /// step's whole time, so it changes a fade-in later than the track does, and the last line goes when the track ends.
    /// </summary>
    public sealed class Subtitles
    {
        public const string Path = "data/subtitles.sb";
        private const int LinesPerPage = 2;
        // SubtitleData's loader: a track with any step of -1 gives every step getLengthMS / step count + 0xf3c (1000 ms).
        private const float SoundTimedPadding = 1f;
        // SubtitlePopup::initPopup: the box fades in over 200 ms; showText only once it has.
        private const float FadeInSeconds = 0.2f;

        private readonly struct Step
        {
            public readonly string Id;
            public readonly int Milliseconds;

            public Step(string id, int milliseconds)
            {
                Id = id;
                Milliseconds = milliseconds;
            }
        }

        // The two epilogue mixes speak their line at the start and then run on as music (Epilogue_Credits_Mix_v02:
        // Van_28 from 1 s to 24.5 s of 65 s; Epilogue_Tyler_Mix_v01: Vill_69 from 2.5 s to 8 s of 29 s). Timed by the
        // whole sound, the second half of Van_28 came up after it had been said and Vill_69 sat on screen for half a
        // minute, so these tracks are timed by when the speaking ends instead.
        private static readonly Dictionary<string, float> SpokenSeconds = new(StringComparer.OrdinalIgnoreCase)
        {
            ["deadspace/cinematics/credits_karrie"] = 24.5f,
            ["deadspace/cinematics/credits_tyler"] = 8.5f,
        };

        private readonly Dictionary<string, Step[]> _tracks = new(StringComparer.OrdinalIgnoreCase);
        private readonly Func<string, string> _localize;
        private readonly Func<string, IReadOnlyList<string>> _wrap;
        private readonly Action<string> _show;
        private readonly Action _hide;

        private Step[] _track;
        private float _soundTimedStep;
        private int _step;
        private float _stepRemaining, _sinceStart;
        // What is on screen (Hud's text layout): built from the track's step when first drawn, then run on its own
        // clock, a page at a time; when its last page is up it is dropped and the step the track is on now is drawn.
        private IReadOnlyList<string> _lines;
        private int _page;
        private float _pageSeconds, _pageRemaining;

        /// <summary>The options' Subtitles: off, tracks still run but nothing is shown.</summary>
        public bool Enabled { get; set; } = true;

        /// <param name="localize">A string id to its text.</param>
        /// <param name="wrap">Text broken into the lines it takes in the box.</param>
        /// <param name="show">Shows the box with this text (empty for a pause).</param>
        /// <param name="hide">Closes the box.</param>
        public Subtitles(byte[] data, Func<string, string> localize, Func<string, IReadOnlyList<string>> wrap, Action<string> show, Action hide)
        {
            _localize = localize;
            _wrap = wrap;
            _show = show;
            _hide = hide;
            if (data == null) return;
            foreach (var value in new SbinDocument(data).Root["Subtitles"].AsArray())
            {
                var track = value.AsObject();
                var steps = new List<Step>();
                foreach (var stepValue in track["Steps"].AsArray())
                {
                    var step = stepValue.AsObject();
                    steps.Add(new Step(step["ID"].AsString(), step["timeout"].AsInt(-1)));
                }
                var name = track["AudioName"].AsString();
                if (name.Length > 0 && steps.Count > 0) _tracks[name] = steps.ToArray();
            }
        }

        public int Count => _tracks.Count;

        /// <summary>A sound event began (<paramref name="seconds"/> long): its track, if it has one, starts (Hud::startSubtitle).</summary>
        public bool HasTrack(string eventName) => eventName != null && _tracks.ContainsKey(eventName);

        public void OnSound(string eventName, float seconds)
        {
            if (eventName == null || !_tracks.TryGetValue(eventName, out var track)) return;
            _track = track;
            _soundTimedStep = -1f;
            if (SpokenSeconds.TryGetValue(eventName, out var spoken) && spoken < seconds) seconds = spoken;
            foreach (var step in track)
                if (step.Milliseconds < 0)
                {
                    _soundTimedStep = Math.Max(0f, seconds) / track.Length + SoundTimedPadding;
                    break;
                }
            // SubtitleTrack::reset, and the old text layout goes.
            _step = 0;
            _stepRemaining = StepSeconds(0);
            _sinceStart = 0f;
            _lines = null;
            ShowPage();
        }

        /// <summary>Stops whatever is showing (Hud::clearSubtitle, leaving a level).</summary>
        public void Clear()
        {
            if (_track == null) return;
            _track = null;
            _lines = null;
            _hide();
        }

        public void Update(float deltaSeconds)
        {
            if (_track == null) return;
            _sinceStart += deltaSeconds;

            // SubtitleTrack::onUpdate: the track's own clock, on game time. Done: the box closes.
            _stepRemaining -= deltaSeconds;
            while (_stepRemaining <= 0f)
            {
                if (_step + 1 >= _track.Length)
                {
                    Clear();
                    return;
                }
                _step++;
                _stepRemaining += StepSeconds(_step);
            }

            // Hud::updateSubtitle: the text on screen keeps its own time.
            if (_lines != null)
            {
                _pageRemaining -= deltaSeconds;
                if (_pageRemaining <= 0f)
                {
                    if ((_page + 1) * LinesPerPage < _lines.Count)
                    {
                        _page++;
                        _pageRemaining = _pageSeconds;
                        ShowPage();
                    }
                    else
                    {
                        _lines = null;
                    }
                }
            }

            // Hud::renderSubtitle: once the box has faded in (SubtitlePopup::showText), the step the track is on is
            // laid out and shown for its whole time, shared between its pages.
            if (_lines == null && _sinceStart >= FadeInSeconds)
            {
                var step = _track[_step];
                var text = string.IsNullOrEmpty(step.Id) ? string.Empty : _localize(step.Id);
                _lines = text.Length > 0 ? _wrap(text) : Array.Empty<string>();
                var pages = Math.Max(1, (_lines.Count + LinesPerPage - 1) / LinesPerPage);
                _pageSeconds = StepSeconds(_step) / pages;
                _pageRemaining = _pageSeconds;
                _page = 0;
                ShowPage();
            }
        }

        private float StepSeconds(int index)
        {
            var seconds = _soundTimedStep >= 0f ? _soundTimedStep : _track[index].Milliseconds / 1000f;
            return Math.Max(0.01f, seconds);
        }

        private void ShowPage()
        {
            if (!Enabled)
            {
                _hide();
                return;
            }
            // Fading in: the box is up, the text not yet.
            if (_lines == null)
            {
                _show(string.Empty);
                return;
            }
            var first = _page * LinesPerPage;
            var count = Math.Min(LinesPerPage, _lines.Count - first);
            _show(count > 0 ? string.Join("\n", Slice(_lines, first, count)) : string.Empty);
        }

        private static IEnumerable<string> Slice(IReadOnlyList<string> lines, int first, int count)
        {
            for (var i = first; i < first + count; i++) yield return lines[i];
        }
    }
}
