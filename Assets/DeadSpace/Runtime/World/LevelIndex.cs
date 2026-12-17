using System;
using System.Collections.Generic;
using DeadSpace.Formats.Sbin;

namespace DeadSpace.World
{
    /// <summary>One playable level in story order.</summary>
    public readonly struct LevelEntry
    {
        public readonly string Id;          // "01_gov_01"
        public readonly string SceneFile;   // "maps/01_gov_01.scene.sb"
        public readonly int Chapter;        // 1-based
        public readonly string MusicCue;    // the level's own music or ambience ("amb_fan"), or empty
        public readonly string EnvironmentModel; // the level's environment set ("env_gov.m3g"), or empty

        public readonly string NameStringId;      // "test_survival1"
        public readonly string ShortNameStringId; // "CHAPTER_03" or "SURVIVAL_MAP_01"
        public readonly string Thumb;             // "checkpoints/07_survival_minerthreat_01.tif"

        public LevelEntry(string id, string sceneFile, int chapter, string musicCue = "", string environmentModel = "",
            string nameStringId = "", string shortNameStringId = "", string thumb = "")
        {
            Id = id;
            SceneFile = sceneFile;
            Chapter = chapter;
            MusicCue = musicCue ?? string.Empty;
            EnvironmentModel = environmentModel ?? string.Empty;
            NameStringId = nameStringId ?? string.Empty;
            ShortNameStringId = shortNameStringId ?? string.Empty;
            Thumb = thumb ?? string.Empty;
        }

        /// <summary>
        /// MapIndexData::getLevelObjects02Texture: the texture sheet of the environment's loose objects
        /// ("textures/texture_env_gov_objects_02.m3g"); the prototype and water plant sets have their own names.
        /// </summary>
        public string ObjectsTexture
        {
            get
            {
                var dot = EnvironmentModel.IndexOf('.');
                var tag = dot >= 0 ? EnvironmentModel.Substring(0, dot) : EnvironmentModel;
                if (tag.Contains("prototype")) return "textures/texture_env_generic_objects_02.m3g";
                if (tag.Contains("water_plant")) return "textures/texture_env_waterplant_objects_02.m3g";
                return "textures/texture_" + tag + "_objects_02.m3g";
            }
        }
    }

    /// <summary>
    /// The story's level order (data/level_index.sb): Chapters[] {Levels[] LevelRef{LevelId}} and Levels[]
    /// {Level{LevelId, Map}}. Levels in no chapter and not of Type "survival" are the developers' test maps
    /// (<see cref="TestMaps"/>), which no menu of the game reaches.
    /// </summary>
    public sealed class LevelIndex
    {
        public const string Path = "data/level_index.sb";

        private readonly List<LevelEntry> _levels = new();
        private readonly List<LevelEntry> _survival = new();
        private readonly List<LevelEntry> _tests = new();

        public IReadOnlyList<LevelEntry> Levels => _levels;

        /// <summary>
        /// The Survival maps (Levels of Type "survival", in no chapter): only the iOS release's index has them
        /// ("survival_01".."survival_04", Miner Threat, The Boom Room, Waterworks, No Pressure).
        /// </summary>
        public IReadOnlyList<LevelEntry> Survival => _survival;

        /// <summary>
        /// The developers' test maps: Levels in no chapter that aren't Survival maps ("test_map", "test_ag",
        /// "test_freakout", "ui_test", "telekinesis_test"), in index order.
        /// </summary>
        public IReadOnlyList<LevelEntry> TestMaps => _tests;

        public LevelIndex(byte[] data)
        {
            var root = new SbinDocument(data).Root;
            var maps = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var names = new Dictionary<string, (string Name, string ShortName, string Thumb)>(StringComparer.OrdinalIgnoreCase);
            var music = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var environments = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var value in root["Levels"].AsArray())
            {
                var level = value.AsObject();
                maps[level["LevelId"].AsString()] = level["Map"].AsString();
                names[level["LevelId"].AsString()] = (level.Has("NameStringId") ? level["NameStringId"].AsString() : string.Empty,
                    level.Has("ShortNameStringId") ? level["ShortNameStringId"].AsString() : string.Empty,
                    level.Has("Thumb") ? level["Thumb"].AsString() : string.Empty);
                music[level["LevelId"].AsString()] = level["DefaultMusicCue"].AsString();
                environments[level["LevelId"].AsString()] = level.Has("Environment") ? level["Environment"].AsString() : string.Empty;
                if (level.Has("Type") && level["Type"].AsString() == "survival")
                    _survival.Add(new LevelEntry(level["LevelId"].AsString(), "maps/" + level["Map"].AsString(), 0,
                        level["DefaultMusicCue"].AsString(), level.Has("Environment") ? level["Environment"].AsString() : string.Empty,
                        level.Has("NameStringId") ? level["NameStringId"].AsString() : string.Empty,
                        level.Has("ShortNameStringId") ? level["ShortNameStringId"].AsString() : string.Empty,
                        level.Has("Thumb") ? level["Thumb"].AsString() : string.Empty));
            }
            var order = new List<string>(maps.Keys);

            var chapter = 0;
            foreach (var chapterValue in root["Chapters"].AsArray())
            {
                chapter++;
                foreach (var refValue in chapterValue.AsObject()["Levels"].AsArray())
                {
                    var id = refValue.AsObject()["LevelId"].AsString();
                    if (maps.TryGetValue(id, out var map))
                        _levels.Add(new LevelEntry(id, "maps/" + map, chapter, music[id], environments[id], names[id].Name, names[id].ShortName, names[id].Thumb));
                }
            }

            foreach (var id in order)
            {
                if (_levels.Exists(l => string.Equals(l.Id, id, StringComparison.OrdinalIgnoreCase))
                    || _survival.Exists(l => string.Equals(l.Id, id, StringComparison.OrdinalIgnoreCase))) continue;
                _tests.Add(new LevelEntry(id, "maps/" + maps[id], 0, music[id], environments[id], names[id].Name, names[id].ShortName, names[id].Thumb));
            }
        }

        /// <summary>Position of a level in story order, or -1.</summary>
        public int IndexOf(string sceneFile)
        {
            for (var i = 0; i < _levels.Count; i++)
                if (string.Equals(_levels[i].SceneFile, sceneFile, StringComparison.OrdinalIgnoreCase)) return i;
            return -1;
        }
    }
}
