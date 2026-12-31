using System.Reflection;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace DeadSpace.App
{
    /// <summary>
    /// The PC's optional screen effects, which the phone never had (Options > Graphics), each off, low or high (off
    /// by default, as the original): motion blur from the camera's movement, film grain, bloom on glowing things,
    /// a vignette, chromatic aberration and ambient occlusion. The screen effects live in a global volume of their
    /// own, kept across scenes; the ambient occlusion is the renderer's SSAO feature.
    /// </summary>
    public sealed class PostEffects
    {
        public static readonly string[] LevelNames = { "Off", "Low", "High" };
        private static readonly float[] BlurIntensity = { 0f, 0.25f, 0.6f };
        // URP's finer grain textures all but vanish at PC resolutions; these coarser ones read as grain on a
        // 1080p-4K screen. Response is kept low so the grain stays in the lit areas too.
        private static readonly float[] GrainIntensity = { 0f, 0.6f, 1f };
        private static readonly FilmGrainLookup[] GrainType = { FilmGrainLookup.Medium3, FilmGrainLookup.Medium3, FilmGrainLookup.Medium4 };
        private static readonly float[] GrainResponse = { 0.1f, 0.1f, 0f };

        // Bloom on glowing things only. The art is lit in its textures, so lit walls already reach full white; the
        // threshold (1.4, about 2 in linear terms, whose soft knee starts at 1) keeps everything up to white out
        // of it. Additive layers (lights, screens, holograms, muzzle flashes) and the RIG's displays (_Glow) are pushed
        // past white by _DeadSpaceGlow where they are full bright (up to 1 + it times), and those are what bloom; their
        // fainter parts look the same with bloom on or off.
        private const float BloomThreshold = 1.4f;
        private static readonly float[] BloomIntensity = { 0f, 0.8f, 2f };
        private static readonly float[] GlowBoost = { 0f, 1f, 2.5f };
        private static readonly int GlowId = Shader.PropertyToID("_DeadSpaceGlow");

        private static readonly float[] VignetteIntensity = { 0f, 0.25f, 0.4f };
        private static readonly float[] AberrationIntensity = { 0f, 0.12f, 0.25f };

        // SSAO from depth (the unlit shader has no normals pass), drawn over the finished opaques since nothing
        // samples it in lighting. Radius in metres; kept small, as wide occlusion haloes round the low-poly shapes.
        private static readonly float[] OcclusionIntensity = { 0f, 0.4f, 0.7f };
        private static readonly float[] OcclusionRadius = { 0f, 0.12f, 0.2f };

        private MotionBlur _blur;
        private FilmGrain _grain;
        private Bloom _bloom;
        private Vignette _vignette;
        private ChromaticAberration _aberration;

        /// <summary>The name of the renderer's SSAO feature for phones and tablets (the other is for everything else).</summary>
        public const string PhoneOcclusion = "PhoneAmbientOcclusion";

        /// <summary>The renderer's SSAO feature in use, if it has one (off until ambient occlusion is chosen).</summary>
        public ScreenSpaceAmbientOcclusion Occlusion { get; set; }

        /// <summary>
        /// The bloom and ambient occlusion are drawn the cheaper way, for a phone or tablet: its screen has as many
        /// pixels as a PC's for a fraction of the power (a Pixel 5 drew 23 frames a second with the PC's occlusion).
        /// </summary>
        public bool OnPhone { get; set; } = Application.isMobilePlatform;

        /// <summary>Whether any screen effect is on (the camera then needs its post-processing pass).</summary>
        public bool Active { get; private set; }

        public void Apply(GameSettings s)
        {
            var blur = Level(s.MotionBlur);
            var grain = Level(s.FilmGrain);
            var bloom = Level(s.Bloom);
            var vignette = Level(s.Vignette);
            var aberration = Level(s.ChromaticAberration);
            ApplyOcclusion(Level(s.AmbientOcclusion));
            Shader.SetGlobalFloat(GlowId, GlowBoost[bloom]);
            Active = blur > 0 || grain > 0 || bloom > 0 || vignette > 0 || aberration > 0;
            if (!Application.isPlaying || (!Active && _blur == null)) return;
            if (_blur == null) Create();
            _blur.active = blur > 0;
            _blur.intensity.value = BlurIntensity[blur];
            _grain.active = grain > 0;
            _grain.intensity.value = GrainIntensity[grain];
            _grain.type.value = GrainType[grain];
            _grain.response.value = GrainResponse[grain];
            _bloom.active = bloom > 0;
            _bloom.intensity.value = BloomIntensity[bloom];
            _vignette.active = vignette > 0;
            _vignette.intensity.value = VignetteIntensity[vignette];
            _aberration.active = aberration > 0;
            _aberration.intensity.value = AberrationIntensity[aberration];
        }

        private static int Level(int value) => Mathf.Clamp(value, 0, LevelNames.Length - 1);

        private void ApplyOcclusion(int level)
        {
            if (Occlusion == null) return;
            Occlusion.SetActive(level > 0);
            if (level == 0) return;
            var settings = typeof(ScreenSpaceAmbientOcclusion).GetField("m_Settings", BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(Occlusion);
            if (settings == null) return;
            var type = settings.GetType();
            void Set(string field, object value) => type.GetField(field, BindingFlags.NonPublic | BindingFlags.Instance)?.SetValue(settings, value);
            void SetEnum(string field, string value)
            {
                var info = type.GetField(field, BindingFlags.NonPublic | BindingFlags.Instance);
                if (info != null && System.Enum.IsDefined(info.FieldType, value)) info.SetValue(settings, System.Enum.Parse(info.FieldType, value));
            }
            Set("Intensity", OcclusionIntensity[level]);
            Set("Radius", OcclusionRadius[level]);
            // The qualities below must be those the renderer asset is saved with, and it must be saved switched on: a build
            // keeps only the shaders the asset itself uses, and without them the effect silently draws nothing.
            // So a phone's has a feature of its own (PhoneOcclusion): fewer samples, at half the resolution, blurred once.
            Set("Downsample", OnPhone);
            SetEnum("BlurQuality", OnPhone ? "Low" : "High");
            Set("Falloff", 20f);
            SetEnum("NormalSamples", OnPhone ? "Low" : "High");
            SetEnum("Samples", OnPhone ? "Low" : "High");
        }

        private void Create()
        {
            var go = new GameObject("Post effects (settings)") { layer = 0 };
            Object.DontDestroyOnLoad(go);
            var volume = go.AddComponent<Volume>();
            volume.isGlobal = true;
            volume.priority = 100f;
            var profile = ScriptableObject.CreateInstance<VolumeProfile>();
            profile.name = "Post effects (settings)";
            volume.sharedProfile = profile;

            _blur = profile.Add<MotionBlur>(true);
            _blur.mode.value = MotionBlurMode.CameraOnly;
            _blur.quality.value = MotionBlurQuality.Medium;
            _blur.clamp.value = 0.05f;

            _grain = profile.Add<FilmGrain>(true);

            _bloom = profile.Add<Bloom>(true);
            _bloom.threshold.value = BloomThreshold;
            _bloom.scatter.value = 0.7f;
            // From a quarter of the resolution, one halving fewer reaches as wide a glow.
            _bloom.highQualityFiltering.value = !OnPhone;
            _bloom.downscale.value = OnPhone ? BloomDownscaleMode.Quarter : BloomDownscaleMode.Half;
            _bloom.maxIterations.value = OnPhone ? 5 : 6;

            _vignette = profile.Add<Vignette>(true);
            _vignette.color.value = Color.black;
            _vignette.smoothness.value = 0.45f;

            _aberration = profile.Add<ChromaticAberration>(true);
        }
    }
}
