using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.TextCore;
using UnityEngine.TextCore.Text;
using UnityEngine.UIElements;

namespace DeadSpace.Input
{
    /// <summary>
    /// Controller button icons for prompts, drawn in code in the HUD's own look: a dark scanlined plate with the
    /// hologram cyan rim and glow (the interaction icon's 0x6EE1E1), the button's mark or letters in pale cyan.
    /// They are packed into a TextCore sprite asset that becomes the UI's default, so any prompt string can show one
    /// with <c>&lt;sprite name="..."&gt;</c> (<see cref="Tag"/>), inline with the words around it.
    /// </summary>
    public static class PadIcons
    {
        // Pixels per icon height in the sheet (mipmapped, so smaller text stays smooth).
        private const int Cell = 96;
        private const int SheetWidth = 1024;
        private const int Padding = 4;

        private static readonly Color Rim = new Color32(0x6E, 0xE1, 0xE1, 0xFF);
        private static readonly Color Mark = new Color32(0xD2, 0xFA, 0xFA, 0xFF);
        private static readonly Color PlateColor = new Color(0.025f, 0.07f, 0.08f, 0.9f);
        private static readonly Color PlateLineColor = new Color(0.05f, 0.13f, 0.14f, 0.9f);
        private static readonly Color Lit = new Color(0.43f, 0.88f, 0.88f, 0.95f);

        private const float RimWidth = 0.05f, GlowReach = 0.04f, GlowStrength = 0.5f, Stroke = 0.075f;

        /// <summary>The installed sprite asset, or null until <see cref="Install"/> has run.</summary>
        public static SpriteAsset Asset { get; private set; }

        /// <summary>Whether prompts can show icons (the sprite asset is in place).</summary>
        public static bool Ready => Asset != null;

        /// <summary>Rich text that shows the icon in a label.</summary>
        public static string Tag(string icon) => $"<sprite name=\"{icon}\">";

        /// <summary>Every icon's name.</summary>
        public static IEnumerable<string> Names => Shapes.Keys;

        /// <summary>
        /// Builds the icons and makes them the default sprite asset of the panel's text settings (the built-in
        /// settings when the panel has none of its own). Safe to call more than once.
        /// </summary>
        public static bool Install(PanelSettings panel)
        {
            var settings = panel != null ? panel.textSettings : null;
            if (settings == null)
            {
                // PanelSettings without its own text settings uses UI Toolkit's default ones (internal).
                var property = typeof(PanelTextSettings).GetProperty("defaultPanelTextSettings",
                    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
                settings = property?.GetValue(null) as PanelTextSettings;
            }
            if (settings == null) return false;
            Asset ??= Build();
            if (Asset == null) return false;
            settings.defaultSpriteAsset = Asset;
            return true;
        }

        /// <summary>Uppercases a key's text for a HUD label, leaving rich-text tags (icons) as they are.</summary>
        public static string Upper(string text)
        {
            if (string.IsNullOrEmpty(text) || text.IndexOf('<') < 0) return text?.ToUpperInvariant() ?? string.Empty;
            var chars = text.ToCharArray();
            var inTag = false;
            for (var i = 0; i < chars.Length; i++)
            {
                if (chars[i] == '<') inTag = true;
                else if (chars[i] == '>') inTag = false;
                else if (!inTag) chars[i] = char.ToUpperInvariant(chars[i]);
            }
            return new string(chars);
        }

        // ---- the icons ----

        private enum Plate { Disc, Shoulder, Trigger, Pill, Wide, DPad }

        private readonly struct Shape
        {
            public readonly Plate Plate;
            public readonly float Width;          // in icon heights
            public readonly string Label;          // letters / digits drawn in the middle
            public readonly Action<List<Vector2[]>> Marks; // extra strokes (unit coordinates, 0..Width x 0..1)
            public readonly int LitArm;            // d-pad arm filled: 0 up, 1 right, 2 down, 3 left; -1 none
            public readonly bool StickRing;        // the thumbstick's inner ring

            public Shape(Plate plate, float width, string label = null, Action<List<Vector2[]>> marks = null, int litArm = -1, bool stickRing = false)
            {
                Plate = plate;
                Width = width;
                Label = label;
                Marks = marks;
                LitArm = litArm;
                StickRing = stickRing;
            }
        }

        private static readonly Dictionary<string, Shape> Shapes = new()
        {
            ["pad_a"] = new Shape(Plate.Disc, 1f, "A"),
            ["pad_b"] = new Shape(Plate.Disc, 1f, "B"),
            ["pad_x"] = new Shape(Plate.Disc, 1f, "X"),
            ["pad_y"] = new Shape(Plate.Disc, 1f, "Y"),
            ["ps_cross"] = new Shape(Plate.Disc, 1f, marks: s =>
            {
                s.Add(new[] { P(0.3f, 0.3f), P(0.7f, 0.7f) });
                s.Add(new[] { P(0.3f, 0.7f), P(0.7f, 0.3f) });
            }),
            ["ps_circle"] = new Shape(Plate.Disc, 1f, marks: s => s.Add(Arc(0.5f, 0.5f, 0.21f, 0f, 360f, 40))),
            ["ps_square"] = new Shape(Plate.Disc, 1f, marks: s =>
                s.Add(new[] { P(0.31f, 0.31f), P(0.69f, 0.31f), P(0.69f, 0.69f), P(0.31f, 0.69f), P(0.31f, 0.31f) })),
            ["ps_triangle"] = new Shape(Plate.Disc, 1f, marks: s =>
                s.Add(new[] { P(0.5f, 0.74f), P(0.72f, 0.33f), P(0.28f, 0.33f), P(0.5f, 0.74f) })),

            ["pad_lb"] = new Shape(Plate.Shoulder, 1.45f, "LB"),
            ["pad_rb"] = new Shape(Plate.Shoulder, 1.45f, "RB"),
            ["ps_l1"] = new Shape(Plate.Shoulder, 1.45f, "L1"),
            ["ps_r1"] = new Shape(Plate.Shoulder, 1.45f, "R1"),
            ["pad_lt"] = new Shape(Plate.Trigger, 1.3f, "LT"),
            ["pad_rt"] = new Shape(Plate.Trigger, 1.3f, "RT"),
            ["ps_l2"] = new Shape(Plate.Trigger, 1.3f, "L2"),
            ["ps_r2"] = new Shape(Plate.Trigger, 1.3f, "R2"),

            ["pad_ls"] = new Shape(Plate.Disc, 1f, "LS", stickRing: true),
            ["pad_rs"] = new Shape(Plate.Disc, 1f, "RS", stickRing: true),
            ["ps_l3"] = new Shape(Plate.Disc, 1f, "L3", stickRing: true),
            ["ps_r3"] = new Shape(Plate.Disc, 1f, "R3", stickRing: true),
            ["stick_l"] = new Shape(Plate.Disc, 1f, "L", StickArrows),
            ["stick_r"] = new Shape(Plate.Disc, 1f, "R", StickArrows),

            ["dpad_up"] = new Shape(Plate.DPad, 1f, litArm: 0),
            ["dpad_right"] = new Shape(Plate.DPad, 1f, litArm: 1),
            ["dpad_down"] = new Shape(Plate.DPad, 1f, litArm: 2),
            ["dpad_left"] = new Shape(Plate.DPad, 1f, litArm: 3),

            ["pad_menu"] = new Shape(Plate.Disc, 1f, marks: s =>
            {
                s.Add(new[] { P(0.33f, 0.38f), P(0.67f, 0.38f) });
                s.Add(new[] { P(0.33f, 0.5f), P(0.67f, 0.5f) });
                s.Add(new[] { P(0.33f, 0.62f), P(0.67f, 0.62f) });
            }),
            ["pad_view"] = new Shape(Plate.Disc, 1f, marks: s =>
            {
                s.Add(new[] { P(0.3f, 0.42f), P(0.3f, 0.7f), P(0.58f, 0.7f), P(0.58f, 0.42f), P(0.3f, 0.42f) });
                s.Add(new[] { P(0.58f, 0.58f), P(0.7f, 0.58f), P(0.7f, 0.3f), P(0.42f, 0.3f), P(0.42f, 0.42f) });
            }),
            ["ps_options"] = new Shape(Plate.Pill, 0.8f, marks: s =>
            {
                s.Add(new[] { P(0.22f, 0.37f), P(0.58f, 0.37f) });
                s.Add(new[] { P(0.22f, 0.5f), P(0.58f, 0.5f) });
                s.Add(new[] { P(0.22f, 0.63f), P(0.58f, 0.63f) });
            }),
            ["ps_create"] = new Shape(Plate.Pill, 0.8f, marks: s =>
            {
                // The DualSense's Create mark: three rays rising from a short bar.
                s.Add(new[] { P(0.26f, 0.32f), P(0.54f, 0.32f) });
                s.Add(new[] { P(0.4f, 0.46f), P(0.4f, 0.7f) });
                s.Add(new[] { P(0.3f, 0.44f), P(0.21f, 0.62f) });
                s.Add(new[] { P(0.5f, 0.44f), P(0.59f, 0.62f) });
            }),
            ["ps_touchpad"] = new Shape(Plate.Wide, 1.7f, marks: s =>
                s.Add(new[] { P(0.85f, 0.32f), P(0.85f, 0.68f) })),
        };

        private static Vector2 P(float x, float y) => new(x, y);

        private static void StickArrows(List<Vector2[]> s)
        {
            const float c = 0.5f, near = 0.32f, far = 0.4f, half = 0.06f;
            s.Add(new[] { P(c - half, c + near), P(c, c + far), P(c + half, c + near) });
            s.Add(new[] { P(c - half, c - near), P(c, c - far), P(c + half, c - near) });
            s.Add(new[] { P(c + near, c - half), P(c + far, c), P(c + near, c + half) });
            s.Add(new[] { P(c - near, c - half), P(c - far, c), P(c - near, c + half) });
        }

        private static Vector2[] Arc(float cx, float cy, float r, float fromDeg, float toDeg, int steps)
        {
            var points = new Vector2[steps + 1];
            for (var i = 0; i <= steps; i++)
            {
                var a = Mathf.Lerp(fromDeg, toDeg, i / (float)steps) * Mathf.Deg2Rad;
                points[i] = new Vector2(cx + Mathf.Cos(a) * r, cy + Mathf.Sin(a) * r);
            }
            return points;
        }

        private static Vector2[] Join(params Vector2[][] parts)
        {
            var all = new List<Vector2>();
            foreach (var part in parts) all.AddRange(part);
            return all.ToArray();
        }

        // A small stroke font (unit height, 0.62 wide, y up) for the letters on the buttons.
        private static float GlyphWidth(char c) => c == '1' ? 0.36f : 0.62f;

        private static void Glyph(char c, List<Vector2[]> s)
        {
            switch (c)
            {
                case 'A':
                    s.Add(new[] { P(0f, 0f), P(0.31f, 1f), P(0.62f, 0f) });
                    s.Add(new[] { P(0.1f, 0.33f), P(0.52f, 0.33f) });
                    break;
                case 'B':
                    s.Add(Join(new[] { P(0f, 0.5f), P(0f, 1f), P(0.34f, 1f) }, Arc(0.34f, 0.75f, 0.25f, 90f, -90f, 14), new[] { P(0f, 0.5f) }));
                    s.Add(Join(new[] { P(0f, 0.5f), P(0.36f, 0.5f) }, Arc(0.36f, 0.25f, 0.25f, 90f, -90f, 14), new[] { P(0f, 0f), P(0f, 0.5f) }));
                    break;
                case 'X':
                    s.Add(new[] { P(0f, 0f), P(0.62f, 1f) });
                    s.Add(new[] { P(0f, 1f), P(0.62f, 0f) });
                    break;
                case 'Y':
                    s.Add(new[] { P(0f, 1f), P(0.31f, 0.5f), P(0.62f, 1f) });
                    s.Add(new[] { P(0.31f, 0.5f), P(0.31f, 0f) });
                    break;
                case 'L':
                    s.Add(new[] { P(0.04f, 1f), P(0.04f, 0f), P(0.58f, 0f) });
                    break;
                case 'R':
                    s.Add(Join(new[] { P(0f, 0f), P(0f, 1f), P(0.34f, 1f) }, Arc(0.34f, 0.75f, 0.25f, 90f, -90f, 14), new[] { P(0f, 0.5f) }));
                    s.Add(new[] { P(0.26f, 0.5f), P(0.62f, 0f) });
                    break;
                case 'T':
                    s.Add(new[] { P(0f, 1f), P(0.62f, 1f) });
                    s.Add(new[] { P(0.31f, 1f), P(0.31f, 0f) });
                    break;
                case 'S':
                    s.Add(Join(Arc(0.31f, 0.75f, 0.25f, 20f, 270f, 18), Arc(0.31f, 0.25f, 0.25f, 90f, -160f, 18)));
                    break;
                case '1':
                    s.Add(new[] { P(0f, 0.78f), P(0.22f, 1f), P(0.22f, 0f) });
                    break;
                case '2':
                    s.Add(Join(Arc(0.31f, 0.71f, 0.28f, 160f, -35f, 16), new[] { P(0f, 0f), P(0.62f, 0f) }));
                    break;
                case '3':
                    s.Add(Join(Arc(0.31f, 0.75f, 0.25f, 150f, -90f, 16), Arc(0.31f, 0.26f, 0.26f, 90f, -150f, 16)));
                    break;
            }
        }

        /// <summary>The label's strokes, centred on the plate, <paramref name="height"/> tall.</summary>
        private static void Label(string label, float width, float height, List<Vector2[]> strokes)
        {
            const float gap = 0.16f;
            var total = 0f;
            foreach (var c in label) total += GlyphWidth(c);
            total += gap * (label.Length - 1);
            var x = width * 0.5f - total * height * 0.5f;
            var y = 0.5f - height * 0.5f;
            foreach (var c in label)
            {
                var glyph = new List<Vector2[]>();
                Glyph(c, glyph);
                foreach (var line in glyph)
                {
                    var placed = new Vector2[line.Length];
                    for (var i = 0; i < line.Length; i++) placed[i] = new Vector2(x + line[i].x * height, y + line[i].y * height);
                    strokes.Add(placed);
                }
                x += (GlyphWidth(c) + gap) * height;
            }
        }

        // ---- drawing ----

        private static float RoundBox(Vector2 p, Vector2 centre, Vector2 half, float radius)
        {
            var q = new Vector2(Mathf.Abs(p.x - centre.x), Mathf.Abs(p.y - centre.y)) - half + new Vector2(radius, radius);
            var outside = new Vector2(Mathf.Max(q.x, 0f), Mathf.Max(q.y, 0f)).magnitude;
            return outside + Mathf.Min(Mathf.Max(q.x, q.y), 0f) - radius;
        }

        /// <summary>Signed distance to the plate's edge (negative inside), in icon heights.</summary>
        private static float PlateDistance(in Shape shape, Vector2 p)
        {
            var w = shape.Width;
            var centre = new Vector2(w * 0.5f, 0.5f);
            switch (shape.Plate)
            {
                case Plate.Disc:
                    return (p - centre).magnitude - 0.44f;
                case Plate.Shoulder:
                    return RoundBox(p, centre, new Vector2(w * 0.5f - 0.06f, 0.3f), 0.2f);
                case Plate.Trigger:
                    // Rounded off at the top like the trigger's face.
                    return RoundBox(p, centre, new Vector2(w * 0.5f - 0.06f, 0.4f), p.y > 0.5f ? 0.3f : 0.1f);
                case Plate.Pill:
                    return RoundBox(p, centre, new Vector2(w * 0.5f - 0.08f, 0.36f), 0.18f);
                case Plate.Wide:
                    return RoundBox(p, centre, new Vector2(w * 0.5f - 0.06f, 0.36f), 0.12f);
                case Plate.DPad:
                    return Mathf.Min(RoundBox(p, centre, new Vector2(0.15f, 0.43f), 0.05f), RoundBox(p, centre, new Vector2(0.43f, 0.15f), 0.05f));
            }
            return 1f;
        }

        private static float SegmentDistance(Vector2 p, Vector2 a, Vector2 b)
        {
            var ab = b - a;
            var t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / Mathf.Max(ab.sqrMagnitude, 1e-6f));
            return (p - (a + ab * t)).magnitude;
        }

        private static Color Over(Color under, Color over)
        {
            var a = over.a + under.a * (1f - over.a);
            if (a <= 0f) return Color.clear;
            var rgb = ((Vector4)over * over.a + (Vector4)under * under.a * (1f - over.a)) / a;
            return new Color(rgb.x, rgb.y, rgb.z, a);
        }

        private static Color[] Draw(in Shape shape, int width, int height)
        {
            var strokes = new List<Vector2[]>();
            if (!string.IsNullOrEmpty(shape.Label))
                Label(shape.Label, shape.Width, shape.Label.Length > 1 ? 0.3f : (shape.Marks != null ? 0.26f : 0.4f), strokes);
            shape.Marks?.Invoke(strokes);
            var centre = new Vector2(shape.Width * 0.5f, 0.5f);

            var pixel = 1f / height;
            var colours = new Color[width * height];
            for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
            {
                var p = new Vector2((x + 0.5f) * pixel, (y + 0.5f) * pixel);
                var d = PlateDistance(shape, p);
                Color c;
                if (d > 0f)
                {
                    // Glow outside the rim.
                    var glow = GlowStrength * Mathf.Exp(-d / GlowReach) * Mathf.Clamp01(1f - d / (GlowReach * 3f));
                    c = new Color(Rim.r, Rim.g, Rim.b, glow);
                    var edge = Mathf.Clamp01(0.5f - d / pixel);
                    c = Over(c, new Color(Rim.r, Rim.g, Rim.b, edge));
                }
                else
                {
                    // The plate, with the menus' scanlines.
                    c = (y / 2) % 2 == 0 ? PlateColor : PlateLineColor;
                    if (shape.Plate == Plate.DPad && shape.LitArm >= 0 && LitArm(shape.LitArm, p - centre)) c = Lit;
                    if (shape.StickRing)
                    {
                        var ring = Mathf.Abs((p - centre).magnitude - 0.3f) - 0.018f;
                        c = Over(c, new Color(Rim.r, Rim.g, Rim.b, 0.7f * Mathf.Clamp01(0.5f - ring / pixel)));
                    }
                    var rim = Mathf.Abs(d + RimWidth * 0.5f) - RimWidth * 0.5f;
                    c = Over(c, new Color(Rim.r, Rim.g, Rim.b, Mathf.Clamp01(0.5f - rim / pixel)));
                }

                if (strokes.Count > 0)
                {
                    var nearest = float.MaxValue;
                    foreach (var line in strokes)
                        for (var i = 0; i + 1 < line.Length; i++)
                            nearest = Mathf.Min(nearest, SegmentDistance(p, line[i], line[i + 1]));
                    var ink = Mathf.Clamp01(0.5f - (nearest - Stroke * 0.5f) / pixel);
                    if (ink > 0f) c = Over(c, new Color(Mark.r, Mark.g, Mark.b, ink));
                }
                colours[y * width + x] = c;
            }
            return colours;
        }

        private static bool LitArm(int arm, Vector2 offset)
        {
            const float inner = 0.15f;
            return arm switch
            {
                0 => offset.y > inner,
                1 => offset.x > inner,
                2 => offset.y < -inner,
                _ => offset.x < -inner,
            };
        }

        /// <summary>Draws every icon into one sheet and makes the sprite asset for it.</summary>
        public static SpriteAsset Build()
        {
            var layout = new List<(string name, RectInt rect)>();
            int x = Padding, y = Padding, rowHeight = Cell;
            foreach (var pair in Shapes)
            {
                var w = Mathf.CeilToInt(pair.Value.Width * Cell);
                if (x + w + Padding > SheetWidth)
                {
                    x = Padding;
                    y += rowHeight + Padding;
                }
                layout.Add((pair.Key, new RectInt(x, y, w, Cell)));
                x += w + Padding;
            }
            var sheetHeight = Mathf.NextPowerOfTwo(y + Cell + Padding);
            var sheet = new Texture2D(SheetWidth, sheetHeight, TextureFormat.RGBA32, true)
            {
                name = "PadIcons",
                filterMode = FilterMode.Trilinear,
                wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.DontSave,
            };
            sheet.SetPixels(new Color[SheetWidth * sheetHeight]);

            var asset = ScriptableObject.CreateInstance<SpriteAsset>();
            asset.name = "PadIcons";
            asset.hideFlags = HideFlags.DontSave;
            // The sheet's setter is internal; a sprite asset is normally made in the editor.
            var sheetProperty = typeof(SpriteAsset).GetProperty(nameof(SpriteAsset.spriteSheet));
            var setter = sheetProperty?.GetSetMethod(true);
            if (setter != null) setter.Invoke(asset, new object[] { sheet });
            else typeof(SpriteAsset).GetField("m_SpriteAtlasTexture", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)?.SetValue(asset, sheet);
            if (asset.spriteSheet == null)
            {
                UnityEngine.Object.Destroy(asset);
                UnityEngine.Object.Destroy(sheet);
                return null;
            }
            // Text layout needs a material on the asset; UI Toolkit draws the sprites from its texture.
            var shader = Shader.Find("Hidden/TextCore/Sprite") ?? Shader.Find("UI/Default") ?? Shader.Find("Sprites/Default");
            if (shader != null)
            {
                asset.material = new Material(shader) { name = "PadIcons", hideFlags = HideFlags.DontSave, mainTexture = sheet };
            }
            uint index = 0;
            foreach (var (name, rect) in layout)
            {
                sheet.SetPixels(rect.x, rect.y, rect.width, rect.height, Draw(Shapes[name], rect.width, rect.height));
                // Sits a little below the baseline so it centres on capitals, and a little larger than them.
                var metrics = new GlyphMetrics(rect.width, rect.height, 0f, rect.height * 0.86f, rect.width + Padding);
                var glyph = new SpriteGlyph(index, metrics, new GlyphRect(rect.x, rect.y, rect.width, rect.height), 1.3f, 0);
                asset.spriteGlyphTable.Add(glyph);
                asset.spriteCharacterTable.Add(new SpriteCharacter(0xE000 + index, asset, glyph) { name = name });
                index++;
            }
            sheet.Apply(true, false);
            asset.UpdateLookupTables();
            return asset;
        }
    }
}
