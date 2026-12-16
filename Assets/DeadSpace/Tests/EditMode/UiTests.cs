using System.Linq;
using DeadSpace.Formats.Ui;
using DeadSpace.Import;
using NUnit.Framework;
using UnityEngine;

namespace DeadSpace.Tests
{
    public class UiTests
    {
        private static readonly string[] AddOnImages =
        {
            "survival", "burst", "play_select", "results_", "rig_infinity", "icon_lock", "icon_chapter",
            "arrow_menu", "icon_story_off_large",
        };

        private UiSpriteLibrary _sprites;

        [SetUp]
        public void SetUp() => _sprites = new UiSpriteLibrary(TestGameData.Files, new M3gAssetCache(TestGameData.Files));

        [TearDown]
        public void TearDown() => _sprites.Dispose();

        [Test]
        public void Layouts_ReferenceExistingLayoutsFontsAndImages()
        {
            var doc = new LayoutDocument(TestGameData.Files.ReadAllBytes(LayoutDocument.Path));
            Assert.That(doc.Layouts.Count, Is.EqualTo(309));
            Assert.That(doc.TryGetLayout("SPLASH_EA", out var splash), Is.True);
            Assert.That(splash.Entities[0].Type, Is.EqualTo(LayoutEntityType.Image));
            Assert.That(splash.Entities[0].Image, Is.EqualTo("splash_ea/splash_ea.tif"));
            Assert.That(doc.TryGetFont("FONT_LARGE_WHITE", out var font), Is.True);
            Assert.That(doc.Fonts[font.FontIndex].FileName, Is.EqualTo("RussellSquare.ttf"));

            var entities = doc.Layouts.SelectMany(l => l.Entities).ToList();
            Assert.That(entities.Count(e => e.Type == LayoutEntityType.Unknown), Is.Zero);

            var badSubLayouts = entities.Where(e => e.Type == LayoutEntityType.SubLayout && !doc.TryGetLayout(e.SubLayout, out _))
                .Select(e => e.SubLayout).Distinct().ToList();
            Assert.That(badSubLayouts, Is.Empty, string.Join(", ", badSubLayouts));

            var badFonts = entities.Where(e => e.Font.Length > 0 && !doc.TryGetFont(e.Font, out _)).Select(e => e.Font).Distinct().ToList();
            Assert.That(badFonts, Is.Empty, string.Join(", ", badFonts));

            // Survival mode and the Heavy Pulse Rifle were downloadable add-ons: their UI art is not in the APK.
            var images = entities.Where(e => e.Image.Length > 0).Select(e => e.Image).Distinct().ToList();
            var missing = images.Where(i => !_sprites.TryGetInfo(i, out _, out _)).ToList();
            var unexplained = missing.Where(i => !AddOnImages.Any(i.Contains)).ToList();
            TestContext.WriteLine($"{images.Count} distinct images, {missing.Count} only in add-ons");
            Assert.That(unexplained, Is.Empty, string.Join(", ", unexplained));
        }

        [Test]
        public void AtlasRects_LandOnTheirPixels_WithTopLeftOrigin()
        {
            // Sum alpha inside every sprite rect, reading the rects with a top-left origin on the upright page (our
            // assumption) and with a bottom-left origin (the alternative). The right mapping covers the packed content.
            var names = _sprites.Names.ToList();
            Assert.That(names.Count, Is.GreaterThan(400));

            double topLeft = 0, bottomLeft = 0;
            var pixelCache = new System.Collections.Generic.Dictionary<Texture2D, Color32[]>();
            foreach (var name in names)
            {
                _sprites.TryGetInfo(name, out var info, out _);
                var page = _sprites.PageOf(name);
                if (!pixelCache.TryGetValue(page, out var pixels)) pixelCache[page] = pixels = page.GetPixels32();
                var r = info.DestRect;
                topLeft += MeanAlpha(page, pixels, r.X, page.height - r.Y - r.Height, r.Width, r.Height);
                bottomLeft += MeanAlpha(page, pixels, r.X, r.Y, r.Width, r.Height);
            }
            topLeft /= names.Count;
            bottomLeft /= names.Count;
            TestContext.WriteLine($"mean alpha in rects: top-left {topLeft:F3}, bottom-left {bottomLeft:F3}");
            Assert.That(topLeft, Is.GreaterThan(bottomLeft * 1.5), "rects use a top-left origin on the upright page");

            var sprite = _sprites.Get(names[0]);
            Assert.That(sprite, Is.Not.Null);
            Assert.That(_sprites.Get(names[0]), Is.SameAs(sprite));
        }

        private static double MeanAlpha(Texture2D page, Color32[] pixels, int x, int y, int w, int h)
        {
            x = Mathf.Clamp(x, 0, page.width - 1);
            y = Mathf.Clamp(y, 0, page.height - 1);
            w = Mathf.Clamp(w, 1, page.width - x);
            h = Mathf.Clamp(h, 1, page.height - y);
            double sum = 0;
            for (var row = y; row < y + h; row++)
            for (var col = x; col < x + w; col++)
                sum += pixels[row * page.width + col].a;
            return sum / (w * h * 255.0);
        }
    }
}
