using System.Collections.Generic;
using DeadSpace.Formats.M3g;
using DeadSpace.Import;
using DeadSpace.World;
using UnityEngine;

namespace DeadSpace.Gameplay.Level
{
    /// <summary>
    /// The air rushing through an airlock's outer door (its "vacuum" node: a fog sheet, two streak cards and four
    /// steam puffs). GameObjectDoor keeps it hidden until the door moves. Opening plays "vacuum_opening" and then
    /// loops "vacuum_open" for as long as the door stays open. Closing plays "vacuum_closing" and then
    /// "vacuum_pressurize", during which the steam puffs run. When that ends the node is hidden again.
    /// Each steam puff is a flipbook on texture_FX_animated (TexFrameAnim: 8 × 8 cells, 24 frames, looping back to
    /// frame 8, 35-45 ms a frame picked at random per puff).
    /// </summary>
    public sealed class AirlockVacuum : MonoBehaviour
    {
        private const string NodeName = "vacuum";
        private const string SteamPrefix = "steam_";
        private const int SteamFrames = 24;
        private const int SteamLoopFrame = 8;
        private const int SteamColumns = 8;
        private const int SteamRows = 8;
        private const int SteamMinFrameMs = 35;
        private const int SteamMaxFrameMs = 45;
        private static readonly int BaseMap = Shader.PropertyToID("_BaseMap");

        private enum Clip { None, Opening, Open, Closing, Pressurize }

        private readonly struct Range
        {
            public readonly float From, To;
            public readonly bool Loops;

            public Range(float from, float to, bool loops)
            {
                From = from;
                To = to;
                Loops = loops;
            }

            public float Length => Mathf.Max(0f, To - From);
        }

        private readonly Range[] _ranges = new Range[5];
        private readonly List<NodeTrackPlayer> _parts = new();
        private readonly List<Renderer> _renderers = new();
        private readonly List<Steam> _steam = new();
        private Clip _clip;
        private float _timeMs;

        /// <summary>Where the effect is on its model's timeline, or null while it is hidden.</summary>
        public float? TimelineMs => _clip == Clip.None ? null : _ranges[(int)_clip].From + _timeMs;

        /// <summary>Whether the effect is showing (the door is moving or open).</summary>
        public bool IsPlaying => _clip != Clip.None;

        /// <summary>
        /// Sets up the door's vacuum effect if its model has one and the clips to play it. Its parts are then driven
        /// here rather than looping with the level's ambient animations.
        /// </summary>
        public static AirlockVacuum Build(Door door, ActorDefinition actor, GameAssets assets)
        {
            var vacuum = LevelScripting.FindDescendant(actor.transform, NodeName);
            if (vacuum == null) return null;
            var prefab = actor.Prefab;
            var clip = "AC_" + NodeName + "_";
            var ranges = new Range[5];
            if (!TryRange(assets, prefab, clip + "opening", out ranges[(int)Clip.Opening])
                || !TryRange(assets, prefab, clip + "open", out ranges[(int)Clip.Open])
                || !TryRange(assets, prefab, clip + "closing", out ranges[(int)Clip.Closing])
                || !TryRange(assets, prefab, clip + "pressurize", out ranges[(int)Clip.Pressurize]))
                return null;
            if (!AssetPaths.TrySplitModelPath(prefab, out var file, out _)) return null;

            var component = vacuum.gameObject.AddComponent<AirlockVacuum>();
            ranges.CopyTo(component._ranges, 0);
            component.Collect(vacuum, file, assets);
            door.MotionStarted += component.OnDoorMoved;
            component.Show(false);
            return component;
        }

        private static bool TryRange(GameAssets assets, string prefab, string clip, out Range range)
        {
            var found = ModelClips.TryGetRange(assets, prefab, clip, out var from, out var to, out var loops);
            range = new Range(from, to, loops);
            return found;
        }

        private void Collect(Transform vacuum, string file, GameAssets assets)
        {
            foreach (var part in vacuum.GetComponentsInChildren<ActorDefinition>(includeInactive: true))
            {
                if (!part.TryGetComponentData("GroupComponent", out var group)) continue;
                var player = NodeTrackPlayer.ForGroup(assets.Models, group["FileName"].AsString(), group["GroupName"].AsString(), part.transform);
                if (player != null) _parts.Add(player);
            }

            // The animated appearances (the streaks' scroll and fade) get a copy of their own here, so this airlock's
            // effect fades on its own timeline (and other airlocks' do on theirs).
            var animated = new Dictionary<Material, M3gAppearance>();
            var model = assets.Models.Get(file);
            if (model != null)
                foreach (var appearance in model.OfType<M3gAppearance>())
                    if (appearance.AnimationTracks.Count > 0)
                    {
                        var material = assets.Materials.Get(appearance, file);
                        if (material != null) animated[material] = appearance;
                    }

            DeadSpace.Gameplay.Player.ModelTimelineTracks tracks = null;
            foreach (var renderer in vacuum.GetComponentsInChildren<Renderer>(includeInactive: true))
            {
                var shared = renderer.sharedMaterial;
                var steam = IsSteam(renderer.transform, vacuum);
                if (steam)
                {
                    var copy = new Material(shared) { name = shared.name };
                    renderer.sharedMaterial = copy;
                    _steam.Add(new Steam(renderer, copy, Random.Range(SteamMinFrameMs, SteamMaxFrameMs + 1)));
                    continue;
                }
                _renderers.Add(renderer);
                if (shared == null || !animated.TryGetValue(shared, out var source)) continue;
                var own = new Material(shared) { name = shared.name };
                renderer.sharedMaterial = own;
                if (tracks == null)
                {
                    tracks = gameObject.AddComponent<DeadSpace.Gameplay.Player.ModelTimelineTracks>();
                    tracks.Initialize(() => TimelineMs);
                }
                tracks.AddMaterial(source, own);
            }
        }

        private static bool IsSteam(Transform node, Transform vacuum)
        {
            for (var t = node; t != null && t != vacuum; t = t.parent)
                if (t.name.StartsWith(SteamPrefix, System.StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        /// <summary>GameObjectDoor::stateTransition 4 (opening) and 6 (closing).</summary>
        private void OnDoorMoved(bool opening) => Play(opening ? Clip.Opening : Clip.Closing);

        private void Play(Clip clip)
        {
            _clip = clip;
            _timeMs = 0f;
        }

        private void Update()
        {
            if (_clip != Clip.None)
            {
                _timeMs += Time.deltaTime * 1000f;
                var range = _ranges[(int)_clip];
                if (_timeMs >= range.Length)
                {
                    if (range.Loops && range.Length > 0f) _timeMs = Mathf.Repeat(_timeMs, range.Length);
                    else Finished();
                }
            }

            Show(_clip != Clip.None);
            if (_clip != Clip.None)
                foreach (var part in _parts) part.Apply(_ranges[(int)_clip].From + Mathf.Min(_timeMs, _ranges[(int)_clip].Length));
            var showSteam = _clip != Clip.None;
            foreach (var steam in _steam) steam.Update(Time.deltaTime * 1000f, showSteam);
        }

        /// <summary>
        /// GameObjectDoor::onUpdate: a finished closing clip moves on to pressurizing and starts the steam; any
        /// other finished clip stops the steam, and a finished opening clip moves on to the open loop.
        /// </summary>
        private void Finished()
        {
            switch (_clip)
            {
                case Clip.Closing:
                    Play(Clip.Pressurize);
                    foreach (var steam in _steam) steam.Restart();
                    break;
                case Clip.Opening:
                    foreach (var steam in _steam) steam.Stop();
                    Play(Clip.Open);
                    break;
                default:
                    foreach (var steam in _steam) steam.Stop();
                    _clip = Clip.None;
                    break;
            }
        }

        private void Show(bool visible)
        {
            foreach (var renderer in _renderers)
                if (renderer != null && renderer.enabled != visible) renderer.enabled = visible;
        }

        private sealed class Steam
        {
            private readonly Renderer _renderer;
            private readonly Material _material;
            private readonly int _msPerFrame;
            private bool _running;
            private int _frame;
            private float _elapsedMs;

            public Steam(Renderer renderer, Material material, int msPerFrame)
            {
                _renderer = renderer;
                _material = material;
                _msPerFrame = Mathf.Max(1, msPerFrame);
            }

            public void Restart()
            {
                _running = true;
                _frame = 0;
                _elapsedMs = 0f;
            }

            public void Stop() => _running = false;

            public void Update(float deltaMs, bool parentVisible)
            {
                var visible = _running && parentVisible;
                if (_renderer != null && _renderer.enabled != visible) _renderer.enabled = visible;
                if (!_running) return;
                _elapsedMs += deltaMs;
                if (_elapsedMs >= _msPerFrame)
                {
                    var steps = (int)(_elapsedMs / _msPerFrame);
                    _elapsedMs -= steps * _msPerFrame;
                    _frame += steps;
                    if (_frame >= SteamFrames) _frame = SteamLoopFrame + (_frame - SteamFrames) % (SteamFrames - SteamLoopFrame);
                }
                // The mesh's UVs frame the first cell; each frame moves one cell along, row by row. Texture space is
                // upside down relative to Unity's, so V is mirrored.
                _material.SetTextureOffset(BaseMap, new Vector2(
                    (_frame % SteamColumns) / (float)SteamColumns,
                    -(_frame / SteamColumns) / (float)SteamRows));
            }
        }
    }
}
