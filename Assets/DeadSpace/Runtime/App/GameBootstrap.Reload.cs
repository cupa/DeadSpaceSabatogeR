using System.Collections;
using System.Collections.Generic;
using DeadSpace.Import;
using DeadSpace.DataSource;
using DeadSpace.Gameplay.Level;
using DeadSpace.Input;
using UnityEngine;

namespace DeadSpace.App
{
    /// <summary>
    /// Reloading the game data in place, without quitting: after a new APK or IPA is confirmed, or when the textures
    /// settings (upscaling, iPad HD art, overrides) differ from what is loaded: from the main menu as Options is left,
    /// and in a campaign level at the next level load (a new chapter, a restart or a checkpoint), which then goes on
    /// with what Isaac carries. Everything built over the data (sounds, effects, UI art, fonts, menus, the HUD) is
    /// thrown away and built again; otherwise the game comes back at the main menu.
    /// </summary>
    public sealed partial class GameBootstrap
    {
        private int _loadedTextureQuality;
        private bool _loadedHd;
        private bool _loadedOverrides;
        // What the UI art was loaded with (a texture change in play remakes only the 3D textures; the menus' and
        // HUD's art follows at the next load).
        private bool _uiUpscaled;
        private bool _uiOverrides;
        private bool _reloading;
        private bool _skipSplashes;
        // The language the text and menus were built in (a change takes effect as the textures settings do).
        private string _loadedLanguage = "en-us";

        /// <summary>What to do once the data is loaded again instead of going to the main menu (a level resumed).</summary>
        private System.Func<IEnumerator> _resumeAfterReload;

        /// <summary>Remembers what the textures were loaded with (called as the data is opened).</summary>
        private void NoteLoadedTextures(GameSettings settings, bool hd)
        {
            _loadedTextureQuality = settings.TextureQuality;
            _loadedHd = hd;
            _loadedOverrides = settings.TextureOverrides;
            _uiUpscaled = settings.TextureUpscale > 1;
            _uiOverrides = settings.TextureOverrides;
            DisplayOptions.Applying = () => _assets != null && _assets.Textures.IsRebuilding;
            DisplayOptions.Loaded = () => (_loadedTextureQuality, _loadedHd, _loadedOverrides);
            DisplayOptions.InLevel = () => _level != null;
        }

        /// <summary>The textures settings now differ from what is loaded.</summary>
        private bool TexturesChanged()
        {
            var s = _settings ?? GameSettings.Load();
            var hdWanted = s.IpadHdArt && _locatorHasHd();
            if (_assets != null && _assets.HasLocale(s.Language ?? "en-us") && (s.Language ?? "en-us") != _loadedLanguage) return true;
            return s.TextureQuality != _loadedTextureQuality || hdWanted != _loadedHd || s.TextureOverrides != _loadedOverrides
                   || (s.TextureUpscale > 1) != _uiUpscaled || s.TextureOverrides != _uiOverrides;
        }

        /// <summary>
        /// In a level, a change to Texture upscaling or Texture overrides takes effect at once: every texture is made
        /// again in the background (<see cref="UpdateRetexture"/>) and swapped into the materials when all are
        /// ready, with nothing else touched. The iPad HD art swaps models too, so it waits for the next load.
        /// </summary>
        private void RetextureInPlay()
        {
            if (_level == null || _assets == null || _reloading || _changingLevel || _settings == null) return;
            var s = _settings;
            if (s.TextureQuality == _loadedTextureQuality && s.TextureOverrides == _loadedOverrides) return;
            var textures = _assets.Textures;
            if (s.TextureUpscale > 1 && textures.UpscaleMaterial == null)
            {
                var upscale = Resources.Load<Shader>("DeadSpaceUpscale");
                if (upscale != null) textures.UpscaleMaterial = new Material(upscale) { name = "texture upscale" };
            }
            textures.BeginRebuild(s.TextureUpscale,
                s.TextureOverrides ? new TextureOverrides(TextureOverrides.DefaultFolder) : null);
            _loadedTextureQuality = s.TextureQuality;
            _loadedOverrides = s.TextureOverrides;
        }

        // Main-thread time a frame for making textures again in play (the rest runs on worker threads).
        private const float RetextureBudget = 0.004f;
        private readonly List<int> _textureIds = new();

        /// <summary>Moves a texture rebuild along, and once it is done puts the new textures into every material.</summary>
        private void UpdateRetexture()
        {
            var textures = _assets?.Textures;
            if (textures == null || !textures.IsRebuilding) return;
            textures.Pump(RetextureBudget);
            var replaced = textures.FinishRebuild();
            if (replaced == null || replaced.Count == 0) return;
            foreach (var material in Resources.FindObjectsOfTypeAll<Material>())
            {
                material.GetTexturePropertyNameIDs(_textureIds);
                foreach (var id in _textureIds)
                {
                    var texture = material.GetTexture(id);
                    if (texture != null && replaced.TryGetValue(texture, out var now)) material.SetTexture(id, now);
                }
            }
        }

        private bool _locatorHasHd() => _gameFiles is LayeredFileSystem { HasHd: true };

        private IGameFileSystem _gameFiles;

        /// <summary>Back at the main menu: reload first when the textures settings changed.</summary>
        private bool ReloadIfTexturesChanged()
        {
            if (_reloading || !TexturesChanged()) return false;
            StartCoroutine(ReloadGameData());
            return true;
        }

        /// <summary>A new game file was confirmed (Extras > Game Files): load everything again from it.</summary>
        private void OnGameFilesChanged()
        {
            if (!_reloading) StartCoroutine(ReloadGameData());
        }

        /// <summary>
        /// A level is about to load and the textures settings changed in play: the data is loaded again first and
        /// the level then loads as it would have, with what Isaac carries and the checkpoint kept.
        /// </summary>
        private bool ReloadBeforeLevel(int number)
        {
            if (_reloading || InSurvival || InTestMap || !TexturesChanged()) return false;
            _levelNumber = number;
            _resumeAfterReload = ResumeLevelAfterReload;
            StartCoroutine(ReloadGameData(keepGame: true));
            return true;
        }

        private IEnumerator ResumeLevelAfterReload()
        {
            yield return FadeTo(1f, 0f);
            yield return LoadBehindLoadingScreen(StartLevel);
            yield return null;
            yield return FadeTo(0f, FadeSeconds);
            _changingLevel = false;
        }

        private IEnumerator ReloadGameData(bool keepGame = false)
        {
            _reloading = true;
            yield return FadeTo(1f, FadeSeconds);
            if (_level != null) TearDownLevel();
            EndSurvival();
            if (InFrontEnd) LeaveFrontEnd();
            _menu?.Close();
            _menu = null;
            _sounds?.StopAll();

            Pickup.AnyRefused -= OnPickupRefused;
            Gameplay.DlcModules.Changed -= OnDlcChanged;
            _input.DeviceChanged -= OnInputDeviceChanged;
            var touch = GetComponent<TouchControls>();
            if (touch != null) Destroy(touch);
            if (_sounds != null) Destroy(_sounds.gameObject);
            if (_effects != null) Destroy(_effects.gameObject);
            yield return null;

            _uiSprites?.Dispose();
            _dynamicText?.Dispose();
            _fonts?.Dispose();
            _assets?.Dispose();
            _specular?.Dispose();
            _specular = null;
            _gameFiles?.Dispose();
            _gameFiles = null;
            if (!keepGame)
            {
                _carried = null;
                _profile = -1;
                _save = null;
            }
            _document.rootVisualElement.Clear();
            _fade = null;
            // The menus went with the screen; the next visit builds them afresh.
            _playModeScreen = null;
            _survivalSelect = null;
            _survivalResults = null;
            _difficultyScreen = null;

            _skipSplashes = true;
            _reloading = false;
            if (_locator.ValidateSaved().IsValid) OnGameDataReady();
            else ShowApkSetup();
        }
    }
}
