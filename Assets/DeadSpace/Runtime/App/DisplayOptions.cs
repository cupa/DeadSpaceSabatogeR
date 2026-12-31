using System;
using System.Collections.Generic;
using DeadSpace.UI.Screens;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace DeadSpace.App
{
    /// <summary>
    /// The PC's display options, which the phone never had (Options > Graphics): screen resolution (the monitor's
    /// own unless another is chosen) and window mode, VSync, a frame cap (none by default), the 3D upscaler (DLSS,
    /// FSR, STP: <see cref="Upscalers"/>) and its mode, MSAA, the field of view, motion blur and film grain
    /// (<see cref="PostEffects"/>), the 3D render scale, texture upscaling, the iPad's HD art (only with the iPad release) and the HUD's area on wide screens.
    /// They apply at once. The pipeline asset is copied at start-up so the project's own asset is never changed.
    /// </summary>
    public sealed class DisplayOptions
    {
        private static readonly FullScreenMode[] WindowModes =
            { FullScreenMode.FullScreenWindow, FullScreenMode.ExclusiveFullScreen, FullScreenMode.Windowed };
        private static readonly string[] WindowModeNames = { "Borderless", "Full screen", "Windowed" };
        private static readonly int[] FrameCaps = { 0, 30, 45, 60, 120, 144, 240 };
        private static readonly int[] Samples = { 1, 2, 4, 8 };
        private static readonly float[] Scales = { 0.5f, 0.75f, 1f, 1.25f, 1.5f, 2f };
        private static readonly string[] PcOnly = { "Resolution", "Display", "VSync", "Overrides folder" };
        private static readonly string[] TextureNames = { "Off", "2x", "4x" };

        /// <summary>Whether the iPad release's HD art is there to choose (the iPad .ipa was given).</summary>
        public static Func<bool> IpadHdAvailable = () => false;

        /// <summary>What the textures were loaded with (upscaling, iPad HD art): a change reloads at the main menu.</summary>
        public static Func<(int Quality, bool Hd, bool Overrides)> Loaded = () => (0, false, false);

        /// <summary>Makes the texture overrides folder (with its README of texture names) and opens it.</summary>
        public static Action OpenOverridesFolder;

        // In a level, texture upscaling and overrides are remade at once ("applying"); the HD art waits for the
        // next level load. From the menus all of it loads again as Options is left. The row's label says so.
        private static string Pending => InLevel() ? " (next load)" : " (on leaving)";

        /// <summary>
        /// Whether a level is being played: there texture upscaling and overrides are remade in place at once, and
        /// the HD art waits for the next level load; from the menus everything loads again as Options closes.
        /// </summary>
        public static Func<bool> InLevel = () => false;

        /// <summary>Whether the textures are being made again for a change made in play.</summary>
        public static Func<bool> Applying = () => false;

        private static readonly int NoReflections = Shader.PropertyToID("_DeadSpaceNoReflections");

        private readonly Func<GameSettings> _settings;
        private readonly Action _changed;
        private readonly List<Vector2Int> _resolutions = new();
        private UniversalRenderPipelineAsset _pipeline;
        private readonly Upscalers _upscalers;
        private readonly PostEffects _effects = new();
        private static readonly int[] FieldsOfView = { 50, 55, 60, 65, 70, 75, 80, 85, 90 };
        private (int Width, int Height, int Mode) _applied = (-1, -1, -1);

        public IReadOnlyList<OptionChoice> Choices { get; }

        /// <summary>
        /// The project's URP asset: the default, or else a quality level's (an editor left by an older session
        /// with the destroyed settings copy in place still has it on the other levels).
        /// </summary>
        private static UniversalRenderPipelineAsset ProjectPipeline()
        {
            if (GraphicsSettings.defaultRenderPipeline is UniversalRenderPipelineAsset asset && asset != null) return asset;
            for (var i = 0; i < QualitySettings.count; i++)
                if (QualitySettings.GetRenderPipelineAssetAt(i) is UniversalRenderPipelineAsset level && level != null)
                    return level;
            return null;
        }

        /// <param name="changed">Called after a value changes (the game applies the settings).</param>
        public DisplayOptions(Func<GameSettings> settings, Action changed)
        {
            _settings = settings;
            _changed = changed;
            foreach (var r in Screen.resolutions)
            {
                var size = new Vector2Int(r.width, r.height);
                if (!_resolutions.Contains(size)) _resolutions.Add(size);
            }
            // The monitor's own size is always offered (a 4K monitor's 3840 x 2160 even if the driver's list
            // leaves it out), and is the default.
            if (!_resolutions.Contains(Native)) _resolutions.Add(Native);
            _resolutions.Sort((a, b) => a.x != b.x ? a.x.CompareTo(b.x) : a.y.CompareTo(b.y));
            if (_resolutions.Count == 0) _resolutions.Add(new Vector2Int(Screen.width, Screen.height));

            if (ProjectPipeline() is { } asset)
            {
                _pipeline = UnityEngine.Object.Instantiate(asset);
                _pipeline.name = asset.name + " (settings)";
                _effects.Occlusion = CopyRenderer(_pipeline, _effects.OnPhone);
                _upscalers = new Upscalers(_pipeline);
                GraphicsSettings.defaultRenderPipeline = _pipeline;
                QualitySettings.renderPipeline = _pipeline;
                // In the editor these settings outlive Play mode, and the copy doesn't: left pointing at it, the
                // next Play has no pipeline at all and draws none of the 3D (only the UI). Put the project's back.
                Application.quitting += () =>
                {
                    GraphicsSettings.defaultRenderPipeline = asset;
                    QualitySettings.renderPipeline = asset;
                };
            }

            _upscalers ??= new Upscalers(null);
            var choices = new List<OptionChoice>
            {
                new OptionChoice("Texture upscaling", () => TextureNames[Mathf.Clamp(S.TextureQuality, 0, TextureNames.Length - 1)],
                    d => Set(() => S.TextureQuality = Wrap(S.TextureQuality + d, TextureNames.Length)))
                {
                    LabelText = () => "Texture upscaling" + (Applying() ? " (applying)" : S.TextureQuality != Loaded().Quality ? Pending : string.Empty),
                },
                new OptionChoice("Resolution", ResolutionText, StepResolution)
                {
                    LabelText = () => CurrentResolution == Native ? "Resolution (native)" : "Resolution",
                },
                new OptionChoice("Display", () => WindowModeNames[Mathf.Clamp(S.WindowMode, 0, 2)],
                    d => Set(() => S.WindowMode = Wrap(S.WindowMode + d, WindowModes.Length))),
                new OptionChoice("VSync", () => S.VSync ? "On" : "Off", _ => Set(() => S.VSync = !S.VSync)),
                new OptionChoice("Frame cap", () => S.FrameCap <= 0 ? "None" : S.FrameCap.ToString(),
                    d => Set(() => S.FrameCap = FrameCaps[Wrap(Array.IndexOf(FrameCaps, S.FrameCap) + d, FrameCaps.Length)])),
                // DLSS on NVIDIA's RTX cards, FSR and STP on any: only those the machine can run are offered.
                new OptionChoice("Upscaler", () => _upscalers.Name(S.Upscaler),
                    d => Set(() => S.Upscaler = _upscalers.Step(S.Upscaler, d))),
                new OptionChoice("Upscaler mode", () => Upscaler == Upscalers.Off ? "-" : Upscalers.ModeName(Upscaler, S.UpscalerMode),
                    d => Set(() => S.UpscalerMode = Wrap(S.UpscalerMode + d, Upscalers.ModeCount)))
                {
                    Enabled = () => Upscaler != Upscalers.Off,
                },
                new OptionChoice("FSR 1 sharpness", () => Upscaler == Upscalers.Fsr1 ? $"{Mathf.RoundToInt(S.FsrSharpness * 100f)}%" : "-",
                    d => Set(() => S.FsrSharpness = Mathf.Clamp01(Mathf.Round(S.FsrSharpness * 10f + d) / 10f)))
                {
                    Enabled = () => Upscaler == Upscalers.Fsr1,
                },
                // A temporal upscaler does the anti-aliasing itself (MSAA can't run with it).
                new OptionChoice("Anti-aliasing", () => Upscalers.IsTemporal(Upscaler) ? _upscalers.RunningName(Upscaler)
                        : S.AntiAliasing <= 1 ? "Off" : $"{S.AntiAliasing}x MSAA",
                    d => Set(() => S.AntiAliasing = Samples[Wrap(Array.IndexOf(Samples, S.AntiAliasing) + d, Samples.Length)]))
                {
                    Enabled = () => !Upscalers.IsTemporal(Upscaler),
                },
                // An upscaler's mode sets the 3D resolution.
                new OptionChoice("Render scale", () => Upscaler != Upscalers.Off ? "By upscaler" : $"{Mathf.RoundToInt(S.RenderScale * 100f)}%",
                    d => Set(() => S.RenderScale = Scales[Wrap(Array.IndexOf(Scales, S.RenderScale) + d, Scales.Length)]))
                {
                    Enabled = () => Upscaler == Upscalers.Off,
                },
                new OptionChoice("Field of view", () => S.FieldOfView == 60 ? "Original" : $"{Mathf.RoundToInt(S.FieldOfView * 100f / 60f)}%",
                    d => Set(() => S.FieldOfView = FieldsOfView[Wrap(Array.IndexOf(FieldsOfView, S.FieldOfView) + d, FieldsOfView.Length)])),
                new OptionChoice("Motion blur", () => PostEffects.LevelNames[Mathf.Clamp(S.MotionBlur, 0, 2)],
                    d => Set(() => S.MotionBlur = Wrap(S.MotionBlur + d, PostEffects.LevelNames.Length))),
                new OptionChoice("Film grain", () => PostEffects.LevelNames[Mathf.Clamp(S.FilmGrain, 0, 2)],
                    d => Set(() => S.FilmGrain = Wrap(S.FilmGrain + d, PostEffects.LevelNames.Length))),
                new OptionChoice("Bloom", () => PostEffects.LevelNames[Mathf.Clamp(S.Bloom, 0, 2)],
                    d => Set(() => S.Bloom = Wrap(S.Bloom + d, PostEffects.LevelNames.Length))),
                new OptionChoice("Ambient occlusion", () => _effects.Occlusion == null ? "-" : PostEffects.LevelNames[Mathf.Clamp(S.AmbientOcclusion, 0, 2)],
                    d => Set(() => S.AmbientOcclusion = Wrap(S.AmbientOcclusion + d, PostEffects.LevelNames.Length)))
                {
                    Enabled = () => _effects.Occlusion != null,
                },
                new OptionChoice("Vignette", () => PostEffects.LevelNames[Mathf.Clamp(S.Vignette, 0, 2)],
                    d => Set(() => S.Vignette = Wrap(S.Vignette + d, PostEffects.LevelNames.Length))),
                new OptionChoice("Chromatic aberration", () => PostEffects.LevelNames[Mathf.Clamp(S.ChromaticAberration, 0, 2)],
                    d => Set(() => S.ChromaticAberration = Wrap(S.ChromaticAberration + d, PostEffects.LevelNames.Length))),
                // The iPad art's shine, which only its HD models and textures have.
                new OptionChoice("Reflections", () => !IpadHdAvailable() ? "iPad only" : S.Reflections ? "On" : "Off",
                    _ => Set(() => S.Reflections = !S.Reflections))
                {
                    Enabled = () => IpadHdAvailable() && S.IpadHdArt,
                },
                new OptionChoice("Anisotropic filtering", () => S.FullAnisotropic ? "16x" : "8x",
                    _ => Set(() => S.FullAnisotropic = !S.FullAnisotropic)),
                // Wider than 16:9: the HUD's corner pieces at the screen's edges, or in a centred 16:9 area.
                new OptionChoice("HUD area", () => S.HudLimited ? "16:9" : "Full width",
                    _ => Set(() => S.HudLimited = !S.HudLimited)),
            };
            // The iPad's HD art, with or without upscaling: only with the iPad release, else the row says so.
            choices.Insert(1, new OptionChoice("HD textures", () => !IpadHdAvailable() ? "iPad only" : S.IpadHdArt ? "On" : "Off",
                _ => Set(() => S.IpadHdArt = !S.IpadHdArt))
            {
                LabelText = () => "HD textures" + (IpadHdAvailable() && S.IpadHdArt != Loaded().Hd ? Pending : string.Empty),
                Enabled = () => IpadHdAvailable(),
            });
            // Images in the TextureOverrides folder over the game's own (and over the HD art), and the folder.
            choices.Insert(3, new OptionChoice("Texture overrides", () => S.TextureOverrides ? "On" : "Off",
                _ => Set(() => S.TextureOverrides = !S.TextureOverrides))
            {
                LabelText = () => "Texture overrides" + (Applying() ? " (applying)" : S.TextureOverrides != Loaded().Overrides ? Pending : string.Empty),
            });
            // The iPad HD art's unused super brute and super lurker skins, on the brutes and lurkers made from then on.
            choices.Insert(2, new OptionChoice("Super enemy skins", () => !IpadHdAvailable() ? "iPad only" : S.SuperEnemySkins ? "On" : "Off",
                _ => Set(() => S.SuperEnemySkins = !S.SuperEnemySkins))
            {
                // Waiting on a reload it takes the shorter name so the note fits the label.
                LabelText = () => IpadHdAvailable() && S.SuperEnemySkins && InLevel() ? "Super skins (reload)" : "Super enemy skins",
                Enabled = () => IpadHdAvailable() && S.IpadHdArt,
            });
            choices.Insert(4, new OptionChoice("Overrides folder", () => "Open folder", _ => OpenOverridesFolder?.Invoke())
            {
                IsButton = true,
                ButtonIcon = "DOWNLOAD",
            });
            // A phone has one screen, always full and always synced, and no folder window to open.
            if (Application.isMobilePlatform) choices.RemoveAll(c => Array.IndexOf(PcOnly, c.Label) >= 0);
            Choices = choices;
        }

        private GameSettings S => _settings();

        /// <summary>The upscaler as it runs here (one the machine can't run is off).</summary>
        private int Upscaler => _upscalers.Effective(S.Upscaler);

        private static int Wrap(int i, int count) => ((i % count) + count) % count;

        private void Set(Action change)
        {
            change();
            _changed?.Invoke();
        }

        /// <summary>The monitor's own resolution.</summary>
        private static Vector2Int Native => new(Display.main.systemWidth, Display.main.systemHeight);

        private Vector2Int CurrentResolution => S.ResolutionWidth > 0 && S.ResolutionHeight > 0
            ? new Vector2Int(S.ResolutionWidth, S.ResolutionHeight)
            : Native;

        private string ResolutionText()
        {
            var r = CurrentResolution;
            return $"{r.x} x {r.y}";
        }

        private void StepResolution(int direction)
        {
            var at = _resolutions.IndexOf(CurrentResolution);
            if (at < 0) at = _resolutions.Count - 1;
            var next = _resolutions[Wrap(at + direction, _resolutions.Count)];
            Set(() =>
            {
                // The monitor's own is kept as "native" (0), so it follows the monitor if that changes.
                var native = next == Native;
                S.ResolutionWidth = native ? 0 : next.x;
                S.ResolutionHeight = native ? 0 : next.y;
            });
        }

        /// <summary>
        /// Gives the settings' pipeline its own copy of the renderer (and its features), so what the options change
        /// at run time never touches the project's assets, and returns the copy's SSAO feature
        /// for a phone or for anything else, if it has one, with the other switched off.
        /// </summary>
        private static ScreenSpaceAmbientOcclusion CopyRenderer(UniversalRenderPipelineAsset pipeline, bool phone)
        {
            var field = typeof(UniversalRenderPipelineAsset).GetField("m_RendererDataList",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            if (field?.GetValue(pipeline) is not ScriptableRendererData[] list || list.Length == 0 || list[0] == null) return null;
            var copies = (ScriptableRendererData[])list.Clone();
            var data = UnityEngine.Object.Instantiate(list[0]);
            data.name = list[0].name + " (settings)";
            ScreenSpaceAmbientOcclusion occlusion = null;
            var features = data.rendererFeatures;
            for (var i = 0; i < features.Count; i++)
            {
                if (features[i] == null) continue;
                var forPhones = features[i].name == PostEffects.PhoneOcclusion;
                features[i] = UnityEngine.Object.Instantiate(features[i]);
                if (features[i] is not ScreenSpaceAmbientOcclusion ssao) continue;
                if (forPhones == phone) occlusion = ssao;
                else ssao.SetActive(false);
            }
            data.SetDirty();
            copies[0] = data;
            field.SetValue(pipeline, copies);
            return occlusion;
        }

        /// <summary>
        /// VSync and the frame cap together. Unity ignores a frame rate target while VSync is on, which left the cap
        /// doing nothing then. So a cap under the refresh rate wins: with VSync it waits that many refreshes when the
        /// cap divides the refresh rate (45 on 90 Hz, 30 on 60 Hz), and otherwise the cap is kept by the frame rate
        /// target with VSync off (VSync can't hold 45 on a 60 Hz screen).
        /// </summary>
        public static (int VSyncCount, int TargetFrameRate) FramePacing(bool vSync, int cap, double refreshHz)
        {
            if (cap <= 0) return (vSync ? 1 : 0, -1);
            if (refreshHz <= 1.0 || cap >= refreshHz - 0.5) return vSync ? (1, -1) : (0, cap);
            if (!vSync) return (0, cap);
            var refreshes = (int)System.Math.Round(refreshHz / cap);
            if (refreshes >= 1 && refreshes <= 4 && System.Math.Abs(refreshHz / refreshes - cap) < 1.0) return (refreshes, -1);
            return (0, cap);
        }

        /// <summary>
        /// A phone's frame rate target: phones ignore VSync's setting and hold 30 unless given one, so it is the
        /// screen's own rate, or the cap when that is lower.
        /// </summary>
        public static int PhoneFrameRate(int cap, double refreshHz)
        {
            var screen = refreshHz > 1.0 ? (int)System.Math.Round(refreshHz) : 60;
            return cap > 0 ? Mathf.Min(cap, screen) : screen;
        }

        private static double _fastestSeen;

        /// <summary>
        /// The fastest a phone's screen goes. Android slows the screen down to a frame cap, so its rate at the moment is
        /// no guide: with the cap taken off again the game stayed at 30.
        /// </summary>
        private static double FastestRefresh()
        {
            _fastestSeen = System.Math.Max(_fastestSeen, Screen.currentResolution.refreshRateRatio.value);
            foreach (var r in Screen.resolutions) _fastestSeen = System.Math.Max(_fastestSeen, r.refreshRateRatio.value);
            return _fastestSeen;
        }

        /// <summary>Puts the display settings into effect (the screen only when its size or mode changed).</summary>
        public void Apply()
        {
            var s = S;
            var (vSync, target) = FramePacing(s.VSync, s.FrameCap, Screen.currentResolution.refreshRateRatio.value);
            if (Application.isMobilePlatform) (vSync, target) = (0, PhoneFrameRate(s.FrameCap, FastestRefresh()));
            QualitySettings.vSyncCount = vSync;
            Application.targetFrameRate = target;
            _upscalers.Apply(_pipeline, s.Upscaler, s.UpscalerMode, s.AntiAliasing, s.RenderScale, s.FsrSharpness);
            _effects.Apply(s);
            // Only bloom needs brightness past white, and on a phone it costs a sixth of the frame rate.
            if (_effects.OnPhone && _pipeline != null) _pipeline.supportsHDR = s.Bloom > 0;
            Shader.SetGlobalFloat(NoReflections, s.Reflections ? 0f : 1f);
            // The textures ask for 8x (TextureLibrary.AnisotropicLevel), and the quality level lets these limits decide.
            var anisotropic = s.FullAnisotropic ? 16 : 8;
            Texture.SetGlobalAnisotropicFilteringLimits(anisotropic, anisotropic);
            _upscalers.PostEffects = _effects.Active;
            DeadSpace.Gameplay.Camera.ThirdPersonCamera.FieldOfViewScale = Mathf.Clamp(s.FieldOfView, 30, 120) / 60f;
            // A phone draws at its screen's own size (Render scale lowers the 3D's); there is no window to size.
            if (Application.isMobilePlatform) return;
            var size = CurrentResolution;
            var mode = Mathf.Clamp(s.WindowMode, 0, 2);
            if (_applied == (size.x, size.y, mode)) return;
            _applied = (size.x, size.y, mode);
#if !UNITY_EDITOR
            Screen.SetResolution(size.x, size.y, WindowModes[mode]);
#endif
        }
    }
}
