using System;
using System.Collections.Generic;
using DeadSpace.Core;
using DeadSpace.Formats.Sbin;
using DeadSpace.Gameplay;
using DeadSpace.Gameplay.Combat;
using DeadSpace.Gameplay.Enemies;
using UnityEngine;

namespace DeadSpace.App
{
    /// <summary>
    /// The achievements (AchievementData): the game's list (data/achievements.sb: a name, a kind of goal and its
    /// target, and any achievement that must come first), the tallies towards them and those completed, kept for
    /// the whole game rather than per profile. Wallpapers (data/wallpapers.sb) open as achievements add up.
    /// Goals the port doesn't report yet (an exploder's pustule kill, a swarm killed before it jumps, a fully
    /// upgraded arsenal) stay locked.
    /// </summary>
    public sealed class Achievements
    {
        public const string ListPath = "data/achievements.sb";
        public const string WallpaperPath = "data/wallpapers.sb";
        // A kill or cut counted in the same moment as others from one shot (KILL_2_WITH_1, DISMEMBER_n_WITH_1).
        private const float OneShotWindow = 0.1f;
        private const float SpeedRunSeconds = 2f * 60f * 60f;

        public sealed class Entry
        {
            public string Name;
            public int LogicType;
            public int Target;
            public int Level = -1;
            /// <summary>The difficulty a level must be finished on (SaveGame::Difficulty), or -1 for any.</summary>
            public int Difficulty = -1;
            public bool OneShot;
            public string Prerequisite;
            public string TitleKey => Name + "_TITLE";
            public string DescriptionKey => Name + "_DESC";
            public string LargeIcon => "achievements/large/" + Name + ".tif";
            public string SmallIcon => "achievements/small/" + Name + "_SML.tif";
        }

        public readonly struct Wallpaper
        {
            public readonly string Image;
            public readonly string Thumbnail;
            public readonly int AchievementCount;

            public Wallpaper(string image, string thumbnail, int count)
            {
                Image = image;
                Thumbnail = thumbnail;
                AchievementCount = count;
            }
        }

        [Serializable]
        private sealed class Progress
        {
            public List<string> Completed = new();
            public List<string> CounterNames = new();
            public List<int> CounterValues = new();
        }

        private readonly List<Entry> _entries = new();
        private readonly List<Wallpaper> _wallpapers = new();
        private readonly JsonFileStore<Progress> _store = new("achievements.json");
        private readonly Progress _progress;
        private readonly HashSet<string> _completed;
        private readonly Dictionary<string, int> _counters = new();
        private float _killBurstAt = -1f, _severBurstAt = -1f;
        private int _killBurst, _severBurst;

        public IReadOnlyList<Entry> All => _entries;
        public IReadOnlyList<Wallpaper> Wallpapers => _wallpapers;
        public int CompletedCount => _completed.Count;

        /// <summary>An achievement was completed (AchievementData::onAchievementComplete: the in-game banner).</summary>
        public event Action<Entry> Completed;

        /// <summary>Whether Isaac is held in a grapple (cuts made then count for GRAB_BREAK_50).</summary>
        public Func<bool> PlayerGrappled { get; set; }

        public Achievements(byte[] list, byte[] wallpapers)
        {
            foreach (var value in new SbinDocument(list).Root["Achievements"].AsArray())
            {
                var item = value.AsObject();
                var entry = new Entry { Name = item["name"].AsString(), LogicType = Int(item["logic_type"]) };
                var data = item["logic_data"];
                if (data.IsValid)
                {
                    var o = data.AsObject();
                    if (o.Has("target")) entry.Target = Int(o["target"]);
                    if (o.Has("level_index")) entry.Level = Int(o["level_index"]);
                    // LevelCompleteData's difficulty counts from "any" (0), then SaveGame::Difficulty's order.
                    if (o.Has("difficulty")) entry.Difficulty = Int(o["difficulty"]) - 1;
                    if (o.Has("one_shot")) entry.OneShot = o["one_shot"].AsBool();
                }
                foreach (var pre in item["prerequisites"].AsArray()) entry.Prerequisite = Text(pre);
                _entries.Add(entry);
            }
            foreach (var value in new SbinDocument(wallpapers).Root["Wallpapers"].AsArray())
            {
                var item = value.AsObject();
                var image = item["ImageName"].AsString();
                var thumbnail = image.Replace("ds_wallpaper_", "ds_wallpaper_thumb_");
                _wallpapers.Add(new Wallpaper(image, thumbnail, Int(item["AchievementCount"])));
            }

            _progress = _store.Load();
            _completed = new HashSet<string>(_progress.Completed);
            for (var i = 0; i < Math.Min(_progress.CounterNames.Count, _progress.CounterValues.Count); i++)
                _counters[_progress.CounterNames[i]] = _progress.CounterValues[i];

            _onKinesisHit = () => Count("kinesis_hits", 1);
            _onSacBurst = () => Complete("BURST_SAC");
            _onSwarmCleared = () => Complete("KILL_SWARM_NO_JUMP");
            _onPregnantWhole = () => Complete("PREGNANT_KILL_NO_SAC");
            _onStasis = (_, on) => { if (on) Count("stasis_hits", 1); };
            GameStats.Killed += OnKilled;
            GameStats.Severed += OnSevered;
            GameStats.KinesisHit += _onKinesisHit;
            GameStats.SacBurst += _onSacBurst;
            GameStats.SwarmClearedWithoutJump += _onSwarmCleared;
            GameStats.PregnantKilledWhole += _onPregnantWhole;
            Stasis.Changed += _onStasis;
        }

        private readonly Action _onKinesisHit, _onSacBurst, _onSwarmCleared, _onPregnantWhole;
        private readonly Action<Stasis, bool> _onStasis;

        /// <summary>
        /// Stops listening to the game's stats (the game is going away). They are static, and outlive play mode in the
        /// editor: left attached, a later edit-mode test's sever counted towards an achievement and showed its card
        /// through the last session's closed game files.
        /// </summary>
        public void Detach()
        {
            GameStats.Killed -= OnKilled;
            GameStats.Severed -= OnSevered;
            GameStats.KinesisHit -= _onKinesisHit;
            GameStats.SacBurst -= _onSacBurst;
            GameStats.SwarmClearedWithoutJump -= _onSwarmCleared;
            GameStats.PregnantKilledWhole -= _onPregnantWhole;
            Stasis.Changed -= _onStasis;
        }

        public bool IsCompleted(Entry entry) => _completed.Contains(entry.Name);

        public bool IsUnlocked(Wallpaper wallpaper) => CompletedCount >= wallpaper.AchievementCount;

        // ---- what the game reports ----

        /// <summary>
        /// A level was finished on <paramref name="difficulty"/> (LevelCompleteLogic: the chapters, the game, and
        /// the game on Hard once it has been finished at all).
        /// </summary>
        public void LevelCompleted(int levelIndex, float playSeconds, bool lastLevel, int difficulty)
        {
            foreach (var entry in _entries)
                if (entry.LogicType == LogicLevelComplete && entry.Level == levelIndex
                    && (entry.Difficulty < 0 || entry.Difficulty == difficulty)
                    && (entry.Prerequisite == null || _completed.Contains(entry.Prerequisite)))
                    Complete(entry.Name);
            if (lastLevel && playSeconds > 0f && playSeconds <= SpeedRunSeconds) Complete("SPEED_RUN");
        }

        /// <summary>The last bench node was bought: every weapon, the suit and stasis fully upgraded.</summary>
        public void EverythingUpgraded() => Complete("UPGRADE_EVERY_WEAPON");

        /// <summary>The game was finished (SaveGame::markLevelCompleted on the last level).</summary>
        public void GameFinished(bool plasmaCutterOnly)
        {
            if (plasmaCutterOnly) Complete("KILL_BOSS_PLASMA_CUTTER");
        }

        public void ItemsChanged(bool hasPeng, bool hasEveryWeapon)
        {
            if (hasPeng) Complete("FIND_PENG");
            if (hasEveryWeapon) Complete("FIND_EVERY_WEAPON");
        }

        public void SuitWorn(int suit, int bestSuit)
        {
            if (suit >= bestSuit) Complete("FULL_SUIT_UPGRADE");
        }

        public void CreditsSpent(int credits) => Count("credits_spent", credits);

        private void OnKilled(EnemyKind kind, DamageSource source, bool inStasis, bool hurtByOtherWeapons)
        {
            Count("kills_" + source, 1);
            if (source == DamageSource.Stomp) Count("stomp_kills", 1);
            if (source == DamageSource.Saw && inStasis) Complete("STASIS_DISMEMBER");
            // GameObjectBrute::onDeath: no matter what lands the last blow, only what hurt it along the way.
            if (kind == EnemyKind.Brute && !hurtByOtherWeapons) Complete("PLASMA_SAW_BRUTE");
            // GameObjectNecromorph::onDeath: another enemy caught in an exploder's blast.
            if (source == DamageSource.Explosion && kind != EnemyKind.Exploder) Complete("EXPLODER_KILL");
            if (source == DamageSource.ExplosiveCan) Complete("EXPLOSIVE_CAN_KILL");
            if (Burst(ref _killBurstAt, ref _killBurst) >= 2) Complete("KILL_2_WITH_1");
        }

        private void OnSevered(EnemyKind kind, BodyZone zone, DamageSource source)
        {
            Count("severs", 1);
            if (kind == EnemyKind.Slasher && zone == BodyZone.Head) Complete("DECAPITATE_SLASHER");
            if (PlayerGrappled != null && PlayerGrappled()) Count("grab_severs", 1);
            var burst = Burst(ref _severBurstAt, ref _severBurst);
            foreach (var entry in _entries)
                if (entry.LogicType == LogicDismemberment && entry.OneShot && burst >= entry.Target) Complete(entry.Name);
        }

        /// <summary>How many have come within the one-shot window, this one included.</summary>
        private static int Burst(ref float at, ref int count)
        {
            var now = Time.time;
            count = now - at <= OneShotWindow ? count + 1 : 1;
            at = now;
            return count;
        }

        // ---- tallies ----

        private const int LogicLevelComplete = 1, LogicCount = 2, LogicDismemberment = 3, LogicMeleeKills = 5,
            LogicCredits = 6, LogicStompKills = 7, LogicStasisHits = 9, LogicWeaponKills = 10, LogicGrabBreak = 13;

        /// <summary>The tally an achievement's goal is counted on, or null for those completed some other way.</summary>
        private static string CounterOf(Entry entry) => entry.LogicType switch
        {
            LogicCount => "kinesis_hits",
            LogicDismemberment when !entry.OneShot => "severs",
            LogicMeleeKills => "kills_" + DamageSource.Saw,
            LogicCredits => "credits_spent",
            LogicStompKills => "stomp_kills",
            LogicStasisHits => "stasis_hits",
            LogicWeaponKills => "kills_" + WeaponOf(entry.Name),
            LogicGrabBreak => "grab_severs",
            _ => null,
        };

        private static DamageSource WeaponOf(string name) =>
            name.Contains("PLASMA_CUTTER") ? DamageSource.PlasmaCutter
            : name.Contains("RIPPER") ? DamageSource.Ripper
            : name.Contains("LINE_GUN") ? DamageSource.LineGun
            : name.Contains("CORER") ? DamageSource.Corer
            : DamageSource.None;

        private void Count(string counter, int amount)
        {
            _counters.TryGetValue(counter, out var value);
            _counters[counter] = value + amount;
            foreach (var entry in _entries)
                if (CounterOf(entry) == counter && _counters[counter] >= entry.Target) Complete(entry.Name, save: false);
            Save();
        }

        private void Complete(string name, bool save = true)
        {
            if (_completed.Contains(name)) return;
            var entry = _entries.Find(e => e.Name == name);
            if (entry == null) return;
            if (entry.Prerequisite != null && !_completed.Contains(entry.Prerequisite)) return;
            _completed.Add(name);
            if (save) Save();
            Completed?.Invoke(entry);
        }

        private void Save()
        {
            _progress.Completed = new List<string>(_completed);
            _progress.CounterNames = new List<string>(_counters.Keys);
            _progress.CounterValues = new List<int>(_counters.Values);
            try
            {
                _store.Save(_progress);
            }
            catch (Exception e)
            {
                UnityEngine.Debug.LogWarning($"[Achievements] Progress could not be saved. {e.Message}");
            }
        }

        private static int Int(SbinValue value)
        {
            if (value.IsNumeric) return value.AsInt();
            var bytes = value.AsBytes();
            return bytes.Length >= 4 ? BitConverter.ToInt32(bytes) : 0;
        }

        /// <summary>A prerequisite entry's achievement name (its one string field).</summary>
        private static string Text(SbinValue value)
        {
            if (value.Type == SbinFieldType.String) return value.AsString();
            var o = value.AsObject();
            foreach (var field in o.Fields)
                if (field.Value.Type == SbinFieldType.String) return field.Value.AsString();
            return null;
        }
    }
}
