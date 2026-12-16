using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace DeadSpace.App
{
    /// <summary>
    /// The PC's 3D upscalers (Options > Graphics > Upscaler), which the phone never had: AMD's FSR 1 (spatial, any
    /// card), Unity's STP (temporal, any card), NVIDIA's DLSS (RTX cards) and AMD's FSR 2 (temporal, any card), each
    /// at the usual modes (native resolution for anti-aliasing only, then quality, balanced, performance and ultra
    /// performance). Only the ones the machine can run are offered; Auto picks the best of them (DLSS, else FSR 2,
    /// else STP).
    /// <para>
    /// The temporal ones replace MSAA, and need the camera's post-processing pass and the shader's motion vectors.
    /// </para>
    /// </summary>
    public sealed class Upscalers
    {
        public const int Off = 0, Fsr1 = 1, Stp = 2, Dlss = 3, Fsr2 = 4, Auto = 5;
        private static readonly string[] Names = { "Off", "FSR 1", "STP", "DLSS", "FSR 2", "Auto" };
        // The order the row steps through them.
        private static readonly int[] Order = { Off, Auto, Fsr1, Stp, Dlss, Fsr2 };
        public const int ModeCount = 5;
        private static readonly string[] ModeNames = { "Native", "Quality", "Balanced", "Performance", "Ultra performance" };

        // Render resolution against the screen's for each mode (the vendors' own ratios: 1.5x, 1.7x, 2x, 3x).
        private static readonly float[] ModeScales = { 1f, 1f / 1.5f, 1f / 1.7f, 0.5f, 1f / 3f };

        private const string DlssId = "DLSS (IUpscaler)";
        private const string Fsr2Id = "FSR2 (IUpscaler)";

        private readonly bool[] _available = new bool[Names.Length];
        private bool _temporal;
#if ENABLE_UPSCALER_FRAMEWORK
        private readonly Dictionary<string, UpscalerOptions> _options = new();
#endif

        /// <param name="pipeline">The settings' own copy of the pipeline asset, before it is put in use.</param>
        public Upscalers(UniversalRenderPipelineAsset pipeline)
        {
            _available[Off] = true;
            _available[Auto] = true;
            _available[Fsr1] = FSRUtils.IsSupported();
            // STP says yes on OpenGL (the Linux player's) but fails there every frame (STP.Execute throws).
            _available[Stp] = STP.IsSupported() && !IsOpenGl();
#if ENABLE_UPSCALER_FRAMEWORK
            // The pipeline makes its upscalers from the asset's options as it starts, so they go in first.
            if (pipeline != null)
            {
                var list = pipeline.iUpscalerOptions;
                list.Clear();
                foreach (var entry in UpscalerRegistry.s_RegisteredUpscalers)
                {
                    if (entry.Value.OptionsType == null) continue;
                    var options = (UpscalerOptions)ScriptableObject.CreateInstance(entry.Value.OptionsType);
                    options.UpscalerName = entry.Value.ID;
                    options.hideFlags = HideFlags.DontSave;
                    list.Add(options);
                    _options[entry.Value.ID] = options;
                }
            }
            _available[Dlss] = _options.ContainsKey(DlssId) && DlssSupported();
            _available[Fsr2] = _options.ContainsKey(Fsr2Id) && Fsr2Supported();
#endif
            RenderPipelineManager.beginContextRendering += OnBeginContextRendering;
        }

        private static bool IsOpenGl() => SystemInfo.graphicsDeviceType is GraphicsDeviceType.OpenGLCore
            or GraphicsDeviceType.OpenGLES3;

        public bool IsAvailable(int upscaler) => upscaler >= 0 && upscaler < _available.Length && _available[upscaler];

        /// <summary>Whether the upscaler builds each frame from the last ones (and so does the anti-aliasing).</summary>
        public static bool IsTemporal(int upscaler) => upscaler == Stp || upscaler == Dlss || upscaler == Fsr2;

        /// <summary>
        /// The upscaler that runs for the setting: Auto's pick, or off for one this machine can't run.
        /// </summary>
        public int Effective(int upscaler)
        {
            if (upscaler == Auto) return _available[Dlss] ? Dlss : _available[Fsr2] ? Fsr2 : _available[Stp] ? Stp : Off;
            return upscaler != Auto && IsAvailable(upscaler) ? upscaler : Off;
        }

        /// <summary>The setting's name; Auto says what it picked.</summary>
        public string Name(int upscaler)
        {
            if (upscaler == Auto) return $"Auto ({Names[Effective(Auto)]})";
            return Names[Effective(upscaler)];
        }

        /// <summary>The setting's name as the anti-aliasing row gives it (what runs).</summary>
        public string RunningName(int upscaler) => Names[Effective(upscaler)];

        public static string ModeName(int upscaler, int mode)
        {
            mode = Mathf.Clamp(mode, 0, ModeCount - 1);
            if (mode != 0) return ModeNames[mode];
            return upscaler == Dlss ? "Native (DLAA)" : IsTemporal(upscaler) ? "Native (AA only)" : "Native (sharpen)";
        }

        /// <summary>The next upscaler this machine can run, <paramref name="direction"/> along the list.</summary>
        public int Step(int upscaler, int direction)
        {
            var at = Array.IndexOf(Order, upscaler == Auto ? Auto : Effective(upscaler));
            if (at < 0) at = 0;
            for (var i = 0; i < Order.Length; i++)
            {
                at = ((at + direction) % Order.Length + Order.Length) % Order.Length;
                // Auto is only offered when it picks something (else it is Off by another name, a step for nothing).
                if (Order[at] == Auto && Effective(Auto) == Off) continue;
                if (_available[Order[at]]) return Order[at];
            }
            return Off;
        }

        /// <summary>Other effects that need the camera's post-processing pass (motion blur, film grain).</summary>
        public bool PostEffects { get; set; }

        /// <summary>
        /// Sets the pipeline up for <paramref name="upscaler"/> at <paramref name="mode"/>; with none, the player's
        /// MSAA and render scale stand.
        /// </summary>
        public void Apply(UniversalRenderPipelineAsset pipeline, int upscaler, int mode, int msaa, float renderScale,
            float fsrSharpness)
        {
            upscaler = Effective(upscaler);
            mode = Mathf.Clamp(mode, 0, ModeCount - 1);
            _temporal = IsTemporal(upscaler);
            if (pipeline == null) return;

            pipeline.msaaSampleCount = _temporal ? 1 : Mathf.Clamp(msaa, 1, 8);
            pipeline.renderScale = upscaler == Off ? Mathf.Clamp(renderScale, 0.1f, 2f) : ModeScales[mode];
            switch (upscaler)
            {
                case Fsr1:
                    pipeline.upscalingFilter = UpscalingFilterSelection.FSR;
                    pipeline.fsrOverrideSharpness = true;
                    pipeline.fsrSharpness = Mathf.Clamp01(fsrSharpness);
                    break;
                case Stp:
                    pipeline.upscalingFilter = UpscalingFilterSelection.STP;
                    break;
#if ENABLE_UPSCALER_FRAMEWORK
                case Dlss:
                    SetFramework(pipeline, DlssId, "DLSSQualityMode",
                        mode switch { 0 => "DLAA", 1 => "MaximumQuality", 2 => "Balanced", 3 => "MaximumPerformance", _ => "UltraPerformance" });
                    break;
                case Fsr2:
                    SetFramework(pipeline, Fsr2Id, "FSR2QualityMode",
                        mode switch { 0 or 1 => "Quality", 2 => "Balanced", 3 => "Performance", _ => "UltraPerformance" });
                    break;
#endif
                default:
                    pipeline.upscalingFilter = UpscalingFilterSelection.Auto;
                    break;
            }
        }

        // The temporal upscalers run in the camera's post-processing pass (with no effects in it, the picture is
        // otherwise the same), as do motion blur and film grain.
        private void OnBeginContextRendering(ScriptableRenderContext context, List<Camera> cameras)
        {
            foreach (var camera in cameras)
            {
                if (camera == null || camera.cameraType != CameraType.Game) continue;
                if (camera.TryGetComponent<UniversalAdditionalCameraData>(out var data) && data.renderPostProcessing != (_temporal || PostEffects))
                    data.renderPostProcessing = _temporal || PostEffects;
            }
        }

#if ENABLE_UPSCALER_FRAMEWORK
        private static readonly FieldInfo UpscalerNameField =
            typeof(UniversalRenderPipelineAsset).GetField("m_IUpscalerName", BindingFlags.NonPublic | BindingFlags.Instance);

        private void SetFramework(UniversalRenderPipelineAsset pipeline, string id, string qualityField, string quality)
        {
            UpscalerNameField?.SetValue(pipeline, id);
            pipeline.upscalingFilter = UpscalingFilterSelection.IUpscaler;
            if (!_options.TryGetValue(id, out var options)) return;
            // The options' types only exist where the vendor's plugin does, so they are set by name.
            var field = options.GetType().GetField(qualityField);
            if (field != null && field.FieldType.IsEnum && Enum.IsDefined(field.FieldType, quality))
                field.SetValue(options, Enum.Parse(field.FieldType, quality));
        }

        // An NVIDIA card with DLSS (an RTX): the plugin loaded and the card says it can.
        private static bool DlssSupported()
        {
            try
            {
                if (!SystemInfo.graphicsDeviceVendor.ToLowerInvariant().Contains("nvidia")) return false;
                var plugin = Type.GetType("UnityEngine.NVIDIA.NVUnityPlugin, UnityEngine.NVIDIAModule");
                if (plugin == null || !(bool)plugin.GetMethod("IsLoaded").Invoke(null, null)) return false;
                var deviceType = Type.GetType("UnityEngine.NVIDIA.GraphicsDevice, UnityEngine.NVIDIAModule");
                var featureType = Type.GetType("UnityEngine.NVIDIA.GraphicsDeviceFeature, UnityEngine.NVIDIAModule");
                var device = deviceType?.GetProperty("device")?.GetValue(null)
                    ?? deviceType?.GetMethod("CreateGraphicsDevice", Type.EmptyTypes)?.Invoke(null, null);
                if (device == null || featureType == null) return false;
                return (bool)deviceType.GetMethod("IsFeatureAvailable")
                    .Invoke(device, new[] { Enum.Parse(featureType, "DLSS") });
            }
            catch (Exception)
            {
                return false;
            }
        }

        // AMD's plugin (FSR 2 runs on any card) loaded and working.
        private static bool Fsr2Supported()
        {
            try
            {
                var plugin = Type.GetType("UnityEngine.AMD.AMDUnityPlugin, UnityEngine.AMDModule");
                if (plugin == null || !(bool)plugin.GetMethod("IsLoaded").Invoke(null, null)) return false;
                var deviceType = Type.GetType("UnityEngine.AMD.GraphicsDevice, UnityEngine.AMDModule");
                var device = deviceType?.GetProperty("device")?.GetValue(null)
                    ?? deviceType?.GetMethod("CreateGraphicsDevice", Type.EmptyTypes)?.Invoke(null, null);
                return device != null;
            }
            catch (Exception)
            {
                return false;
            }
        }
#endif
    }
}
