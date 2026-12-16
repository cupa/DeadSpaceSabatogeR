using System;
using System.Collections.Generic;
using DeadSpace.DataSource;
using DeadSpace.Formats.Sbin;
using UnityEngine;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace DeadSpace.UI
{
    /// <summary>
    /// The environments' text textures (DynamicTextData): the words on door holograms and panels ("OPEN",
    /// "LOCKED", "OFFLINE", door signs) aren't in any image; the game writes them, translated, into a texture
    /// described by data/&lt;model&gt;_dynamic_text.sb (each string's rectangle in UV space and its font size),
    /// white on transparent in the default font. Here each texture is a small UI Toolkit panel drawing into a
    /// RenderTexture. Dispose with the game.
    /// </summary>
    public sealed class DynamicTextTextures : IDisposable
    {
        private const string FontFile = "RussellSquare.ttf";

        private readonly Dictionary<string, RenderTexture> _textures = new(StringComparer.OrdinalIgnoreCase);
        private readonly List<Object> _owned = new();
        private readonly IGameFileSystem _files;
        private readonly GameFonts _fonts;
        private readonly Func<string, string> _localize;
        private readonly ThemeStyleSheet _theme;

        public DynamicTextTextures(IGameFileSystem files, GameFonts fonts, Func<string, string> localize, ThemeStyleSheet theme)
        {
            _files = files;
            _fonts = fonts;
            _localize = localize;
            _theme = theme;
        }

        public static string PathFor(string modelName) => "data/" + modelName + "_dynamic_text.sb";

        /// <summary>The text texture for a model file's name ("prototype_env_generic"), or null if it has none.</summary>
        public Texture Get(string modelName)
        {
            if (string.IsNullOrEmpty(modelName)) return null;
            if (_textures.TryGetValue(modelName, out var texture)) return texture;
            var path = PathFor(modelName);
            return _textures[modelName] = _files.Exists(path) ? Build(modelName, new SbinDocument(_files.ReadAllBytes(path)).Root) : null;
        }

        private RenderTexture Build(string name, SbinObject data)
        {
            var width = Mathf.Max(16, data["width"].AsInt(256));
            var height = Mathf.Max(16, data["height"].AsInt(256));
            var texture = new RenderTexture(width, height, 0, RenderTextureFormat.ARGB32) { name = name + "_dynamic_text" };
            texture.Create();

            var settings = ScriptableObject.CreateInstance<PanelSettings>();
            settings.name = texture.name;
            settings.themeStyleSheet = _theme;
            settings.targetTexture = texture;
            settings.scaleMode = PanelScaleMode.ConstantPixelSize;
            settings.scale = 1f;
            settings.clearColor = true;
            settings.colorClearValue = Color.clear;

            var host = new GameObject(texture.name);
            Object.DontDestroyOnLoad(host);
            var document = host.AddComponent<UIDocument>();
            document.panelSettings = settings;
            var root = document.rootVisualElement;
            root.style.width = width;
            root.style.height = height;

            var font = _fonts.Get(FontFile);
            foreach (var value in data["strings"].AsArray())
            {
                var rect = value.AsObject();
                float u1 = rect["u1"].AsFloat(), v1 = rect["v1"].AsFloat(), u2 = rect["u2"].AsFloat(), v2 = rect["v2"].AsFloat();
                var label = new Label(_localize(rect["stringId"].AsString())) { pickingMode = PickingMode.Ignore };
                var s = label.style;
                s.position = Position.Absolute;
                // v runs bottom to top; the panel's rows run top to bottom.
                s.left = Mathf.Min(u1, u2) * width;
                s.top = (1f - Mathf.Max(v1, v2)) * height;
                s.width = Mathf.Abs(u2 - u1) * width;
                s.height = Mathf.Abs(v2 - v1) * height;
                s.fontSize = rect["fontSize"].AsFloat(16f);
                s.color = Color.white;
                s.whiteSpace = WhiteSpace.NoWrap;
                s.paddingLeft = s.paddingRight = s.paddingTop = s.paddingBottom = 0;
                s.marginLeft = s.marginRight = s.marginTop = s.marginBottom = 0;
                s.unityTextAlign = Align(rect["valign"].AsString(), rect["halign"].AsString());
                if (font != null) s.unityFontDefinition = FontDefinition.FromSDFFont(font);
                root.Add(label);
            }

            _owned.Add(host);
            _owned.Add(settings);
            _owned.Add(texture);
            return texture;
        }

        private static TextAnchor Align(string vertical, string horizontal)
        {
            var row = vertical == "top" ? 0 : vertical == "bottom" ? 2 : 1;
            var column = horizontal == "left" ? 0 : horizontal == "right" ? 2 : 1;
            return (TextAnchor)(row * 3 + column);
        }

        public void Dispose()
        {
            foreach (var owned in _owned)
                if (owned != null) Object.Destroy(owned);
            _owned.Clear();
            _textures.Clear();
        }
    }
}
