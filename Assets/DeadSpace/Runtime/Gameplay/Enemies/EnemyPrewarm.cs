using System.Collections.Generic;
using System.Linq;
using DeadSpace.Formats.M3g;
using DeadSpace.Import;
using DeadSpace.World;
using UnityEngine;

namespace DeadSpace.Gameplay.Enemies
{
    /// <summary>
    /// The enemies a level can bring in, made ready behind its loading screen: their models' textures decoded and
    /// uploaded, their clips read and their meshes and materials built once out of sight. Without it the first of
    /// each kind to appear stalled the game while its art loaded (the brute's intro froze before it began).
    /// </summary>
    public static class EnemyPrewarm
    {
        private sealed class Kind
        {
            public readonly string[] Models;
            public readonly string[] Textures;

            public Kind(string[] models, params string[] textures)
            {
                Models = models;
                Textures = textures;
            }
        }

        private static readonly string[] BossFiles =
        {
            BossRig.ModelFile, BossRig.BloodFile, BossRig.NeedleFile, BossRig.SpikeballFile, BossRig.CarrieHeadFile,
        };

        private static readonly Dictionary<string, Kind> Kinds = new()
        {
            ["slasher"] = new Kind(new[] { SlasherRig.ModelFile }, SlasherRig.Texture, SlasherRig.AltTexture),
            ["slasher_uber"] = new Kind(new[] { SlasherRig.ModelFile }, SlasherRig.UberTexture),
            ["slasher_play_dead"] = new Kind(new[] { SlasherRig.ModelFile }, SlasherRig.Texture, SlasherRig.AltTexture),
            ["lurker"] = new Kind(new[] { LurkerRig.ModelFile, LurkerRig.ProjectileModelFile }, LurkerRig.Texture),
            ["lurker_uber"] = new Kind(new[] { LurkerRig.ModelFile, LurkerRig.ProjectileModelFile }, LurkerRig.UberTexture),
            ["exploder"] = new Kind(new[] { ExploderRig.ModelFile }, ExploderRig.Texture),
            ["exploder_uber"] = new Kind(new[] { ExploderRig.ModelFile }, ExploderRig.UberTexture),
            ["pregnant"] = new Kind(new[] { PregnantRig.ModelFile, SwarmRig.ModelFile }, PregnantRig.Texture),
            ["pregnant_uber"] = new Kind(new[] { PregnantRig.ModelFile, SwarmRig.ModelFile }, PregnantRig.UberTexture),
            ["swarm"] = new Kind(new[] { SwarmRig.ModelFile }),
            ["brute"] = new Kind(new[] { BruteRig.ModelFile, BruteRig.SpitFile }, BruteRig.Texture),
            ["brute_uber"] = new Kind(new[] { BruteRig.ModelFile, BruteRig.SpitFile }, BruteRig.UberTexture),
        };

        /// <summary>
        /// The model and texture files the level's spawn zones (and its play-dead corpses) will need, with the body
        /// a brute's intro tears into and the level's objects sheet it wears.
        /// </summary>
        public static (List<string> Models, List<string> Textures) FilesFor(LoadedLevel level, string objectsTexture)
        {
            var models = new List<string>();
            var textures = new List<string>();
            foreach (var actor in level.Root.GetComponentsInChildren<ActorDefinition>(includeInactive: true))
            {
                string type = null, mode = null;
                if (actor.TryGetComponentData("DSSpawnComponent", out var spawn))
                {
                    type = spawn["SpawnType"].AsString();
                    mode = spawn["SpawnMode"].AsString();
                }
                else if (actor.TryGetComponentData("ObjectTypeComponent", out var objectType))
                {
                    var id = objectType["ExportObjectID"].AsString();
                    if (id == "slasher_play_dead") type = id;
                    // The boss is built with the level's setup: its model (seconds of work on a handheld) is read
                    // and built here a step a frame, under the loading screen, so that setup finds it ready.
                    else if (id == "boss")
                    {
                        foreach (var m in BossFiles) if (!models.Contains(m)) models.Add(m);
                        continue;
                    }
                }
                if (type == null || !Kinds.TryGetValue(type, out var kind)) continue;
                foreach (var m in kind.Models) if (!models.Contains(m)) models.Add(m);
                foreach (var t in kind.Textures) if (!textures.Contains(t)) textures.Add(t);
                if (mode == "brute_intro" && !models.Contains(DeadSpace.Gameplay.Level.CorpseCinematic.ModelFile))
                {
                    models.Add(DeadSpace.Gameplay.Level.CorpseCinematic.ModelFile);
                    if (!string.IsNullOrEmpty(objectsTexture) && !textures.Contains(objectsTexture)) textures.Add(objectsTexture);
                }
            }
            return (models, textures);
        }

        /// <summary>Loads them a step a frame (for a loading screen to keep turning).</summary>
        public static IEnumerable<string> Prewarm(GameAssets assets, IReadOnlyList<string> models, IReadOnlyList<string> textures)
        {
            foreach (var path in models)
            {
                if (!assets.Files.Exists(path)) continue;
                var file = assets.Models.Get(path);
                yield return path;
                if (file == null) continue;
                foreach (var appearance in file.OfType<M3gAppearance>()) assets.Materials.Prepare(appearance, path);
            }
            foreach (var path in textures)
                if (assets.Files.Exists(path)) assets.Textures.RequestFile(path);
            while (assets.Textures.HasPending)
            {
                assets.Textures.Pump(0.015f);
                yield return "textures";
            }
            foreach (var path in models)
            {
                if (!assets.Files.Exists(path)) continue;
                var file = assets.Models.Get(path);
                var root = file?.Roots.OfType<M3gNode>().FirstOrDefault(n => n.Parent == null);
                if (root == null) continue;
                assets.Animations.Get(path);
                yield return path + " clips";
                foreach (var appearance in file.OfType<M3gAppearance>()) assets.Materials.Get(appearance, path);
                var scratch = new GameObject("Prewarm");
                scratch.SetActive(false);
                assets.ModelBuilder.Build(root, path, scratch.transform);
                Object.Destroy(scratch);
                yield return path + " meshes";
            }
            foreach (var path in textures)
                if (assets.Files.Exists(path)) assets.Textures.GetFile(path);
        }
    }
}
