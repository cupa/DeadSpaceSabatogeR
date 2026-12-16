using System;
using System.Collections.Generic;
using DeadSpace.DataSource;
using DeadSpace.Formats.M3g;
using DeadSpace.Formats.Textures;
using DeadSpace.Formats.Ui;
using UnityEngine;

namespace DeadSpace.Import
{
    /// <summary>
    /// UI images from the texture packs (texturepacks_ui/*.m3g): each pack is one or more atlas pages plus a sprite
    /// table. Sprites are looked up by the names layouts use ("framework/endscrn_bg.tif"). Pages are stored with
    /// rows bottom-up (GL order), which is already upright in Unity; sprite rects are authored with a top-left
    /// origin and converted. Pages have no mipmaps; sprites are created on first use.
    /// <para>
    /// With <see cref="Upscale"/> set (the Upscaling option) each page is drawn larger as it loads; its sprites
    /// keep their size in the layouts (pixels per unit go up with the page), only sharper.
    /// </para>
    /// </summary>
    public sealed class UiSpriteLibrary : IDisposable
    {
        public const string PackDirectory = "texturepacks_ui/";

        private readonly IGameFileSystem _files;
        private readonly M3gAssetCache _models;
        private readonly Dictionary<string, string> _packOf = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Pack> _packs = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Sprite> _sprites = new(StringComparer.OrdinalIgnoreCase);
        private bool _indexed;

        /// <summary>Images that replace whole pages (the Texture overrides option), or null.</summary>
        public TextureOverrides Overrides { get; set; }

        /// <summary>Draws a page larger (sharper on big screens), or returns null to keep it as it is.</summary>
        public Func<Texture2D, Texture2D> Upscale { get; set; }

        /// <summary>A sprite's size in the original art's pixels, whatever its page was upscaled to.</summary>
        public static Vector2 SizeOf(Sprite sprite) => sprite.rect.size * (BasePixelsPerUnit / sprite.pixelsPerUnit);

        private const float BasePixelsPerUnit = 100f;

        public UiSpriteLibrary(IGameFileSystem files, M3gAssetCache models)
        {
            _files = files;
            _models = models;
        }

        /// <summary>All sprite names across the packs.</summary>
        public IEnumerable<string> Names
        {
            get
            {
                EnsureIndex();
                return _packOf.Keys;
            }
        }

        /// <summary>Where a sprite is packed, or false if no pack has it.</summary>
        public bool TryGetInfo(string name, out AtlasSprite sprite, out string packPath)
        {
            sprite = default;
            EnsureIndex();
            if (!_packOf.TryGetValue(name ?? string.Empty, out packPath)) return false;
            return LoadPack(packPath).Atlas.TryGet(name, out sprite);
        }

        /// <summary>The page texture a sprite lives on (upright), or null.</summary>
        public Texture2D PageOf(string name)
        {
            if (!TryGetInfo(name, out var info, out var packPath)) return null;
            var pack = LoadPack(packPath);
            return info.Page >= 0 && info.Page < pack.Pages.Length ? pack.Pages[info.Page] : null;
        }

        /// <summary>The sprite (trimmed content) for a layout image name, or null.</summary>
        public Sprite Get(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            if (_sprites.TryGetValue(name, out var sprite)) return sprite;

            var page = PageOf(name);
            if (page != null && TryGetInfo(name, out var info, out var packPath))
            {
                var r = info.DestRect;
                var scale = LoadPack(packPath).ScaleOf(info.Page);
                // Rects are authored with a top-left origin, in the page's own pixels; Unity's texture origin is
                // bottom-left, and an upscaled page is that many times larger.
                var rect = new Rect(r.X * scale, page.height - (r.Y + r.Height) * scale, r.Width * scale, r.Height * scale);
                // An override page of another size lands its rects between pixels: kept inside the page.
                rect = Rect.MinMaxRect(Mathf.Clamp(rect.xMin, 0f, page.width), Mathf.Clamp(rect.yMin, 0f, page.height),
                    Mathf.Clamp(rect.xMax, 0f, page.width), Mathf.Clamp(rect.yMax, 0f, page.height));
                sprite = Sprite.Create(page, rect, new Vector2(0.5f, 0.5f), BasePixelsPerUnit * scale, 0, SpriteMeshType.FullRect);
                sprite.name = name;
            }
            return _sprites[name] = sprite;
        }

        public void Dispose()
        {
            foreach (var s in _sprites.Values) Destroy(s);
            foreach (var p in _packs.Values)
            foreach (var t in p.Pages) Destroy(t);
            _sprites.Clear();
            _packs.Clear();
        }

        private void EnsureIndex()
        {
            if (_indexed) return;
            _indexed = true;
            // The game's packs first; then the iOS release's own copies, which add the art only it has (Survival,
            // the Heavy Pulse Rifle) under the same pack names. The iPhone's "~2x" retina packs are left out: their
            // sprites are drawn at twice the size the layouts are made for.
            Index(PackDirectory);
            if (_files is DataSource.LayeredFileSystem { HasAndroid: true, HasIos: true })
                Index(DataSource.LayeredFileSystem.IosPrefix + PackDirectory);
        }

        private void Index(string directory)
        {
            foreach (var path in _files.Enumerate(directory))
            {
                if (!path.EndsWith(".m3g", StringComparison.OrdinalIgnoreCase) || path.Contains("~")) continue;
                var atlas = ReadAtlas(path);
                if (atlas == null) continue;
                foreach (var sprite in atlas.Sprites) _packOf.TryAdd(sprite.Name, path);
            }
        }

        private UiAtlas ReadAtlas(string packPath)
        {
            foreach (var image in _models.Get(packPath)?.OfType<M3gImage2D>() ?? Array.Empty<M3gImage2D>())
                if (image.UserParameters.TryGetValue(UiAtlas.SpriteTableParameter, out var table))
                    return new UiAtlas(table);
            return null;
        }

        private Pack LoadPack(string packPath)
        {
            if (_packs.TryGetValue(packPath, out var pack)) return pack;
            var pages = new List<Texture2D>();
            var scales = new List<float>();
            var index = 0;
            foreach (var image in _models.Get(packPath).OfType<M3gImage2D>())
            {
                if (image.IsPlaceholder) continue;
                var number = index++;
                if (image.Pixels == null) continue;
                // A page given as an override is drawn as it is, at whatever size it was made.
                if (Overrides != null && Overrides.TryGet(TextureOverrides.KeyFor(packPath, number), out var file) &&
                    TextureOverrides.Load(file, mips: false) is { } replacement)
                {
                    replacement.name = packPath + "#" + pages.Count;
                    replacement.wrapMode = TextureWrapMode.Clamp;
                    replacement.filterMode = FilterMode.Bilinear;
                    pages.Add(replacement);
                    scales.Add((float)replacement.width / Mathf.Max(1, image.Width));
                    continue;
                }
                var page = CreatePage(DecodedImage.FromM3g(image), packPath + "#" + pages.Count);
                var scale = 1f;
                if (Upscale?.Invoke(page) is { } larger)
                {
                    scale = Mathf.Max(1, larger.width / page.width);
                    larger.name = page.name;
                    Destroy(page);
                    page = larger;
                }
                pages.Add(page);
                scales.Add(scale);
            }
            return _packs[packPath] = new Pack(ReadAtlas(packPath), pages.ToArray(), scales.ToArray());
        }

        /// <summary>Uploads a page as stored (rows bottom-up, so it is upright in Unity).</summary>
        internal static Texture2D CreatePage(DecodedImage image, string name)
        {
            var texture = new Texture2D(image.Width, image.Height, TextureFormat.RGBA32, mipChain: false, linear: false)
            {
                name = name,
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
            };
            texture.SetPixelData(image.Rgba, 0);
            texture.Apply(updateMipmaps: false, makeNoLongerReadable: false);
            return texture;
        }

        private static void Destroy(UnityEngine.Object o)
        {
            if (o == null) return;
            if (Application.isPlaying) UnityEngine.Object.Destroy(o);
            else UnityEngine.Object.DestroyImmediate(o);
        }

        private sealed class Pack
        {
            public readonly UiAtlas Atlas;
            public readonly Texture2D[] Pages;
            private readonly float[] _scales;

            public Pack(UiAtlas atlas, Texture2D[] pages, float[] scales)
            {
                Atlas = atlas;
                Pages = pages;
                _scales = scales;
            }

            /// <summary>How many times larger a page was drawn than the pack stores it.</summary>
            public float ScaleOf(int page) => page >= 0 && page < _scales.Length ? _scales[page] : 1f;
        }
    }
}
