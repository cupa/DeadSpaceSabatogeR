using UnityEngine;

namespace DeadSpace.App
{
    /// <summary>
    /// What the options screen sets (the original's SaveGame settings), kept in PlayerPrefs: music and sound
    /// levels, look sensitivity and inversion, tutorials, auto reload, subtitles and brightness; and the PC's
    /// display options (<see cref="DisplayOptions"/>).
    /// </summary>
    public sealed class GameSettings
    {
        private const string Prefix = "DeadSpace.";

        // The original's levels start full (Settings::getMusicVolume / getSFXVolume: 1 with nothing saved), 10 on
        // the sliders; voice lines have their own level here.
        public float MusicLevel { get; set; } = 1f;
        public float EffectsLevel { get; set; } = 1f;
        public float VoiceLevel { get; set; } = 1f;

        /// <summary>Subtitle text size: 0 small, 1 normal, 2 large, 3 largest.</summary>
        public int SubtitleSize { get; set; } = 1;

        /// <summary>The box behind subtitles: 0 none, 1 light, 2 dark, 3 solid.</summary>
        public int SubtitleBackground { get; set; }

        /// <summary>On screens wider than 16:9, the HUD's corner pieces stay within a centred 16:9 area.</summary>
        public bool HudLimited { get; set; }

        public static readonly float[] SubtitleScales = { 0.85f, 1f, 1.25f, 1.5f };
        public static readonly float[] SubtitleBackgrounds = { 0f, 0.35f, 0.65f, 0.9f };

        /// <summary>The sensitivity slider (0-1); 0.5 is the game's normal turning speed.</summary>
        public float Sensitivity { get; set; } = 0.5f;

        public bool InvertY { get; set; }
        public bool Tutorials { get; set; } = true;
        public bool AutoReload { get; set; } = true;
        public bool Subtitles { get; set; } = true;

        /// <summary>The original's camera: looking turns Isaac, the camera stays behind him (else free look).</summary>
        public bool OriginalCamera { get; set; } = true;

        /// <summary>
        /// The original's crosshair: shown whenever Isaac stands ready with his weapon lowered. Otherwise it only
        /// shows to say something (green: a zero-G jump can be made; red: a jump or a shot didn't work).
        /// </summary>
        public bool OriginalCrosshair { get; set; } = true;

        /// <summary>Touching the screen plays with the original's touch controls (off: touches only work menus).</summary>
        public bool TouchControls { get; set; } = true;

        /// <summary>The touch layout swapped: move on the right, look and fire on the left, the buttons mirrored.</summary>
        public bool TouchSwapped { get; set; }

        /// <summary>Controls > Gyro aiming: how far the aim turns for the device's own turn, 1 to 3 times; 0 off (the original).</summary>
        public int GyroAiming { get; set; }

        /// <summary>Controls > Vibration, for shots, wounds and blasts. Off, as the original never vibrates.</summary>
        public bool Vibration { get; set; }

        /// <summary>Graphics > Reflections: the shine of the iPad's HD art (on, as on the iPad).</summary>
        public bool Reflections { get; set; } = true;

        /// <summary>Graphics > Anisotropic filtering: every texture at 16x, rather than 8x.</summary>
        public bool FullAnisotropic { get; set; }

        /// <summary>
        /// Accessibility > Camera shoulder: 0 the swap button chooses (D-pad up / V, starting on the right), 1 always
        /// the right shoulder, 2 always the left (the button then does nothing).
        /// </summary>
        public int ShoulderMode { get; set; }

        /// <summary>Accessibility > Run zoom-out: running widens the view, as in the original (on by default).</summary>
        public bool RunZoomOut { get; set; } = true;

        /// <summary>Accessibility > Aim kick: the aim view moves with the gun when it fires, as in the original (on by default).</summary>
        public bool AimKick { get; set; } = true;

        /// <summary>
        /// Accessibility > Ripper first person: aiming the ripper rides the gun and closes in, nearly first person, while its
        /// blade is out, as in the original (on by default). Off, it aims over the shoulder like the other weapons.
        /// </summary>
        public bool RipperCloseUp { get; set; } = true;

        /// <summary>Accessibility > Corer first person: the corer's beam (alt fire) is seen in first person, as in the original (on by default).</summary>
        public bool CorerCloseUp { get; set; } = true;

        /// <summary>
        /// Graphics > Super enemy skins: brutes and lurkers wear the "super" skins that ship unused with the iPad's
        /// HD art (nothing in the original's code or models names them: cut content). Off by default; only with the
        /// iPad release's HD art.
        /// </summary>
        public bool SuperEnemySkins { get; set; }

        /// <summary>
        /// Gameplay > Language: the game's own text in one of the languages it ships with (StringTable.Locales;
        /// the original's Settings::getLanguage). The port's own option names stay in English.
        /// </summary>
        public string Language { get; set; } = "en-us";

        /// <summary>Accessibility > Stick layout (a pad's sticks): 0 default, 1 southpaw, 2 legacy, 3 legacy southpaw.</summary>
        public int StickLayout { get; set; }

        /// <summary>Accessibility > Swap triggers and bumpers: LT with RT, LB with RB.</summary>
        public bool SwapTriggers { get; set; }

        /// <summary>Accessibility > Mirror menus: the pause / RIG menu and the weapon icons change sides.</summary>
        public bool MirrorMenus { get; set; }


        /// <summary>The brightness slider (0-1, Settings::getBrightness); 0.5 is the game's default.</summary>
        public float Brightness { get; set; } = 0.5f;

        /// <summary>Screen size in pixels; 0 is the desktop's.</summary>
        public int ResolutionWidth { get; set; }
        public int ResolutionHeight { get; set; }

        /// <summary>0 borderless full screen, 1 exclusive full screen, 2 windowed.</summary>
        public int WindowMode { get; set; }

        public bool VSync { get; set; } = true;

        /// <summary>Frames a second at most without VSync; 0 for no limit.</summary>
        public int FrameCap { get; set; }

        /// <summary>MSAA samples (1 = off).</summary>
        public int AntiAliasing { get; set; } = 4;

        /// <summary>3D rendering resolution against the screen's.</summary>
        public float RenderScale { get; set; } = 1f;

        /// <summary>
        /// The 3D upscaler (<see cref="DisplayOptions"/>): 0 off (MSAA and the render scale), 1 FSR 1, 2 STP, 3 DLSS,
        /// 4 FSR 2.
        /// </summary>
        public int Upscaler { get; set; }

        /// <summary>The upscaler's mode: 0 native (anti-aliasing only), 1 quality, 2 balanced, 3 performance, 4 ultra performance.</summary>
        public int UpscalerMode { get; set; } = 1;

        /// <summary>FSR 1's sharpening (0-1), its default 0.9.</summary>
        public float FsrSharpness { get; set; } = 0.9f;

        /// <summary>The camera's field of view in degrees (the original's 60 by default); aiming narrows it in step.</summary>
        public int FieldOfView { get; set; } = 60;

        /// <summary>Motion blur and film grain: 0 off (the original), 1 low, 2 high.</summary>
        public int MotionBlur { get; set; }
        public int FilmGrain { get; set; }

        /// <summary>Bloom on glowing things, vignette, chromatic aberration, ambient occlusion: 0 off (the original), 1 low, 2 high.</summary>
        public int Bloom { get; set; }
        public int Vignette { get; set; }
        public int ChromaticAberration { get; set; }
        public int AmbientOcclusion { get; set; }

        /// <summary>
        /// Textures: 0 the game's own, 1 upscaled 2x, 2 upscaled 4x, 3 the iPad's HD art (only with the iPad release;
        /// from the next launch).
        /// </summary>
        public int TextureQuality { get; set; }

        public const int IpadHdQuality = 3;

        /// <summary>How many times larger textures are drawn for <see cref="TextureQuality"/>.</summary>
        public int TextureUpscale => TextureQuality switch { 1 => 2, 2 => 4, _ => 1 };

        /// <summary>
        /// The iPad release's high-resolution models and textures (when the iPad .ipa is given), on top of any
        /// upscaling.
        /// </summary>
        public bool IpadHdArt { get; set; } = true;

        /// <summary>Images in the TextureOverrides folder replace the game's textures of the same name.</summary>
        public bool TextureOverrides { get; set; } = true;

        /// <summary>The iPad release's high-resolution models and textures are used.</summary>
        public bool IpadHd => IpadHdArt;

        /// <summary>The slider's turning speed as a multiplier: a quarter to twice normal.</summary>
        public float SensitivityScale => Sensitivity <= 0.5f ? Mathf.Lerp(0.25f, 1f, Sensitivity * 2f) : Mathf.Lerp(1f, 2f, (Sensitivity - 0.5f) * 2f);

        public static GameSettings Load()
        {
            return new GameSettings
            {
                MusicLevel = DeadSpace.Core.Prefs.GetFloat(Prefix + "MusicLevel", 1f),
                EffectsLevel = DeadSpace.Core.Prefs.GetFloat(Prefix + "EffectsLevel", 1f),
                VoiceLevel = DeadSpace.Core.Prefs.GetFloat(Prefix + "VoiceLevel", 1f),
                SubtitleSize = DeadSpace.Core.Prefs.GetInt(Prefix + "SubtitleSize", 1),
                SubtitleBackground = DeadSpace.Core.Prefs.GetInt(Prefix + "SubtitleBackground", 0),
                HudLimited = DeadSpace.Core.Prefs.GetInt(Prefix + "HudLimited", 0) != 0,
                Sensitivity = DeadSpace.Core.Prefs.GetFloat(Prefix + "Sensitivity", 0.5f),
                InvertY = DeadSpace.Core.Prefs.GetInt(Prefix + "InvertY", 0) != 0,
                Tutorials = DeadSpace.Core.Prefs.GetInt(Prefix + "Tutorials", 1) != 0,
                AutoReload = DeadSpace.Core.Prefs.GetInt(Prefix + "AutoReload", 1) != 0,
                Subtitles = DeadSpace.Core.Prefs.GetInt(Prefix + "Subtitles", 1) != 0,
                OriginalCamera = DeadSpace.Core.Prefs.GetInt(Prefix + "OriginalCamera", 1) != 0,
                OriginalCrosshair = DeadSpace.Core.Prefs.GetInt(Prefix + "OriginalCrosshair", 1) != 0,
                TouchControls = DeadSpace.Core.Prefs.GetInt(Prefix + "TouchControls", 1) != 0,
                TouchSwapped = DeadSpace.Core.Prefs.GetInt(Prefix + "TouchSwapped", 0) != 0,
                GyroAiming = DeadSpace.Core.Prefs.GetInt(Prefix + "GyroAiming", 0),
                Vibration = DeadSpace.Core.Prefs.GetInt(Prefix + "Vibration", 0) != 0,
                Reflections = DeadSpace.Core.Prefs.GetInt(Prefix + "Reflections", 1) != 0,
                FullAnisotropic = DeadSpace.Core.Prefs.GetInt(Prefix + "FullAnisotropic", 0) != 0,
                ShoulderMode = DeadSpace.Core.Prefs.GetInt(Prefix + "ShoulderMode", 0),
                RunZoomOut = DeadSpace.Core.Prefs.GetInt(Prefix + "RunZoomOut2", 1) != 0,
                AimKick = DeadSpace.Core.Prefs.GetInt(Prefix + "AimKick", 1) != 0,
                RipperCloseUp = DeadSpace.Core.Prefs.GetInt(Prefix + "RipperCloseUp", 1) != 0,
                CorerCloseUp = DeadSpace.Core.Prefs.GetInt(Prefix + "CorerCloseUp", 1) != 0,
                SuperEnemySkins = DeadSpace.Core.Prefs.GetInt(Prefix + "SuperEnemySkins", 0) != 0,
                Language = DeadSpace.Core.Prefs.GetString(Prefix + "Language", "en-us"),
                StickLayout = DeadSpace.Core.Prefs.GetInt(Prefix + "StickLayout", 0),
                SwapTriggers = DeadSpace.Core.Prefs.GetInt(Prefix + "SwapTriggers", 0) != 0,
                MirrorMenus = DeadSpace.Core.Prefs.GetInt(Prefix + "MirrorMenus", 0) != 0,
                Brightness = DeadSpace.Core.Prefs.GetFloat(Prefix + "Brightness", 0.5f),
                ResolutionWidth = DeadSpace.Core.Prefs.GetInt(Prefix + "ResolutionWidth", 0),
                ResolutionHeight = DeadSpace.Core.Prefs.GetInt(Prefix + "ResolutionHeight", 0),
                WindowMode = DeadSpace.Core.Prefs.GetInt(Prefix + "WindowMode", 0),
                VSync = DeadSpace.Core.Prefs.GetInt(Prefix + "VSync", 1) != 0,
                FrameCap = DeadSpace.Core.Prefs.GetInt(Prefix + "FrameCap", 0),
                AntiAliasing = DeadSpace.Core.Prefs.GetInt(Prefix + "AntiAliasing", 4),
                RenderScale = DeadSpace.Core.Prefs.GetFloat(Prefix + "RenderScale", 1f),
                Upscaler = DeadSpace.Core.Prefs.GetInt(Prefix + "Upscaler", 0),
                UpscalerMode = DeadSpace.Core.Prefs.GetInt(Prefix + "UpscalerMode", 1),
                FsrSharpness = DeadSpace.Core.Prefs.GetFloat(Prefix + "FsrSharpness", 0.9f),
                FieldOfView = DeadSpace.Core.Prefs.GetInt(Prefix + "FieldOfView", 60),
                MotionBlur = DeadSpace.Core.Prefs.GetInt(Prefix + "MotionBlur", 0),
                FilmGrain = DeadSpace.Core.Prefs.GetInt(Prefix + "FilmGrain", 0),
                Bloom = DeadSpace.Core.Prefs.GetInt(Prefix + "Bloom", 0),
                Vignette = DeadSpace.Core.Prefs.GetInt(Prefix + "Vignette", 0),
                ChromaticAberration = DeadSpace.Core.Prefs.GetInt(Prefix + "ChromaticAberration", 0),
                AmbientOcclusion = DeadSpace.Core.Prefs.GetInt(Prefix + "AmbientOcclusion", 0),
                TextureQuality = DeadSpace.Core.Prefs.GetInt(Prefix + "TextureQuality", 0),
                // On unless turned off (it is only used when the iPad release was given).
                IpadHdArt = DeadSpace.Core.Prefs.GetInt(Prefix + "IpadHdArt", 1) != 0,
                TextureOverrides = DeadSpace.Core.Prefs.GetInt(Prefix + "TextureOverrides", 1) != 0,
            }.Migrated();
        }

        /// <summary>The old "iPad HD" Textures value (3) is its own setting now.</summary>
        private GameSettings Migrated()
        {
            if (TextureQuality >= IpadHdQuality)
            {
                TextureQuality = 0;
                IpadHdArt = true;
            }
            return this;
        }

        public void Save()
        {
            DeadSpace.Core.Prefs.SetInt(Prefix + "IpadHdArt", IpadHdArt ? 1 : 0);
            DeadSpace.Core.Prefs.SetInt(Prefix + "TextureOverrides", TextureOverrides ? 1 : 0);
            DeadSpace.Core.Prefs.SetFloat(Prefix + "MusicLevel", MusicLevel);
            DeadSpace.Core.Prefs.SetFloat(Prefix + "EffectsLevel", EffectsLevel);
            DeadSpace.Core.Prefs.SetFloat(Prefix + "VoiceLevel", VoiceLevel);
            DeadSpace.Core.Prefs.SetInt(Prefix + "SubtitleSize", SubtitleSize);
            DeadSpace.Core.Prefs.SetInt(Prefix + "SubtitleBackground", SubtitleBackground);
            DeadSpace.Core.Prefs.SetInt(Prefix + "HudLimited", HudLimited ? 1 : 0);
            DeadSpace.Core.Prefs.SetFloat(Prefix + "Sensitivity", Sensitivity);
            DeadSpace.Core.Prefs.SetInt(Prefix + "InvertY", InvertY ? 1 : 0);
            DeadSpace.Core.Prefs.SetInt(Prefix + "Tutorials", Tutorials ? 1 : 0);
            DeadSpace.Core.Prefs.SetInt(Prefix + "AutoReload", AutoReload ? 1 : 0);
            DeadSpace.Core.Prefs.SetInt(Prefix + "Subtitles", Subtitles ? 1 : 0);
            DeadSpace.Core.Prefs.SetInt(Prefix + "OriginalCamera", OriginalCamera ? 1 : 0);
            DeadSpace.Core.Prefs.SetInt(Prefix + "OriginalCrosshair", OriginalCrosshair ? 1 : 0);
            DeadSpace.Core.Prefs.SetInt(Prefix + "TouchControls", TouchControls ? 1 : 0);
            DeadSpace.Core.Prefs.SetInt(Prefix + "TouchSwapped", TouchSwapped ? 1 : 0);
            DeadSpace.Core.Prefs.SetInt(Prefix + "GyroAiming", GyroAiming);
            DeadSpace.Core.Prefs.SetInt(Prefix + "Vibration", Vibration ? 1 : 0);
            DeadSpace.Core.Prefs.SetInt(Prefix + "Reflections", Reflections ? 1 : 0);
            DeadSpace.Core.Prefs.SetInt(Prefix + "FullAnisotropic", FullAnisotropic ? 1 : 0);
            DeadSpace.Core.Prefs.SetInt(Prefix + "ShoulderMode", ShoulderMode);
            DeadSpace.Core.Prefs.SetInt(Prefix + "RunZoomOut2", RunZoomOut ? 1 : 0);
            DeadSpace.Core.Prefs.SetInt(Prefix + "AimKick", AimKick ? 1 : 0);
            DeadSpace.Core.Prefs.SetInt(Prefix + "RipperCloseUp", RipperCloseUp ? 1 : 0);
            DeadSpace.Core.Prefs.SetInt(Prefix + "CorerCloseUp", CorerCloseUp ? 1 : 0);
            DeadSpace.Core.Prefs.SetInt(Prefix + "SuperEnemySkins", SuperEnemySkins ? 1 : 0);
            DeadSpace.Core.Prefs.SetString(Prefix + "Language", Language ?? "en-us");
            DeadSpace.Core.Prefs.SetInt(Prefix + "StickLayout", StickLayout);
            DeadSpace.Core.Prefs.SetInt(Prefix + "SwapTriggers", SwapTriggers ? 1 : 0);
            DeadSpace.Core.Prefs.SetInt(Prefix + "MirrorMenus", MirrorMenus ? 1 : 0);
            DeadSpace.Core.Prefs.SetFloat(Prefix + "Brightness", Brightness);
            DeadSpace.Core.Prefs.SetInt(Prefix + "ResolutionWidth", ResolutionWidth);
            DeadSpace.Core.Prefs.SetInt(Prefix + "ResolutionHeight", ResolutionHeight);
            DeadSpace.Core.Prefs.SetInt(Prefix + "WindowMode", WindowMode);
            DeadSpace.Core.Prefs.SetInt(Prefix + "VSync", VSync ? 1 : 0);
            DeadSpace.Core.Prefs.SetInt(Prefix + "FrameCap", FrameCap);
            DeadSpace.Core.Prefs.SetInt(Prefix + "AntiAliasing", AntiAliasing);
            DeadSpace.Core.Prefs.SetFloat(Prefix + "RenderScale", RenderScale);
            DeadSpace.Core.Prefs.SetInt(Prefix + "Upscaler", Upscaler);
            DeadSpace.Core.Prefs.SetInt(Prefix + "UpscalerMode", UpscalerMode);
            DeadSpace.Core.Prefs.SetFloat(Prefix + "FsrSharpness", FsrSharpness);
            DeadSpace.Core.Prefs.SetInt(Prefix + "FieldOfView", FieldOfView);
            DeadSpace.Core.Prefs.SetInt(Prefix + "MotionBlur", MotionBlur);
            DeadSpace.Core.Prefs.SetInt(Prefix + "FilmGrain", FilmGrain);
            DeadSpace.Core.Prefs.SetInt(Prefix + "Bloom", Bloom);
            DeadSpace.Core.Prefs.SetInt(Prefix + "Vignette", Vignette);
            DeadSpace.Core.Prefs.SetInt(Prefix + "ChromaticAberration", ChromaticAberration);
            DeadSpace.Core.Prefs.SetInt(Prefix + "AmbientOcclusion", AmbientOcclusion);
            DeadSpace.Core.Prefs.SetInt(Prefix + "TextureQuality", TextureQuality);
            DeadSpace.Core.Prefs.Save();
        }

        public GameSettings Clone() => (GameSettings)MemberwiseClone();
    }
}
