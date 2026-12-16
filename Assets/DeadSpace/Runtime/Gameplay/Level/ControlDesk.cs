using UnityEngine;

namespace DeadSpace.Gameplay.Level
{
    /// <summary>
    /// The control room's desk in 05_tube_01 (intobj_controldesk, GameObjectCinematic2Desk), a control panel with
    /// more on it:
    /// <list type="bullet">
    /// <item>Its hologram layers are cyan (applyColorAdditive, Tweaks 0xd34) until it is switched on, then red. Once
    /// on, the "on" and "off" holograms go and its red warning (hol_warning) fades in over half a second.</item>
    /// <item>Ten screens (cutscene_cinematic_01..10) stay dark until the control room scene reaches each one (Isaac's
    /// clip's desk_cutscene_cinematic_NN triggers), then loop their footage: a flipbook on an 8x16 sheet at 80 ms a
    /// frame, the first screen all 128 cells and the rest the first 56 (TexFrameAnim::init(mesh, n, 0, 80, 8, 16)).</item>
    /// </list>
    /// </summary>
    public sealed class ControlDesk : MonoBehaviour
    {
        public const string Prefab = "intobj_controldesk";

        private const int ScreenCount = 10;
        private const string ScreenPrefix = "cutscene_cinematic_";
        private const string WarningNode = "hol_warning";
        private const int FrameMs = 80, Columns = 8, Rows = 16;
        private const int FirstScreenFrames = 128, ScreenFrames = 56;
        // AnimTimer::startTimer(500, ...): the warning's fade in.
        private const float WarningFadeSeconds = 0.5f;
        // 0xffe64632: the switched desk and its warning.
        private static readonly Color Warning = new Color32(0xE6, 0x46, 0x32, 0xFF);

        private static readonly int BaseMapST = Shader.PropertyToID("_BaseMap_ST");
        private static readonly int BaseColor = Shader.PropertyToID("_BaseColor");

        private readonly Screen[] _screens = new Screen[ScreenCount];
        private MaterialPropertyBlock _block;
        private GameObject _warning;
        private Renderer[] _warningRenderers;
        private float _warningFade = -1f;

        public void Initialize(ControlPanel panel)
        {
            _block = new MaterialPropertyBlock();
            HologramTint.ApplyAdditive(gameObject, HologramTint.Usable);
            for (var i = 0; i < ScreenCount; i++)
            {
                var node = Find(ScreenPrefix + (i + 1).ToString("00"));
                var renderer = node != null ? node.GetComponentInChildren<Renderer>(includeInactive: true) : null;
                _screens[i] = new Screen { Renderer = renderer, Frames = i == 0 ? FirstScreenFrames : ScreenFrames };
                if (renderer == null) continue;
                renderer.enabled = false;
                ShowFrame(_screens[i], 0);
            }
            var warning = Find(WarningNode);
            _warning = warning != null ? warning.gameObject : null;
            if (_warning != null)
            {
                _warningRenderers = _warning.GetComponentsInChildren<Renderer>(includeInactive: true);
                HologramTint.Apply(_warning, Warning);
                _warning.SetActive(false);
            }

            panel.HidesWhenSwitched = true;
            panel.Switched += OnSwitched;
            if (panel.IsSwitched) OnSwitched();
        }

        /// <summary>A screen's footage starts (desk_cutscene_cinematic_NN, <paramref name="number"/> from 1).</summary>
        public void StartScreen(int number)
        {
            if (number < 1 || number > ScreenCount) return;
            var screen = _screens[number - 1];
            if (screen.Renderer == null) return;
            screen.Playing = true;
            screen.Renderer.enabled = true;
        }

        public static bool TryParseScreenTrigger(string trigger, out int number)
        {
            number = 0;
            const string prefix = "desk_" + ScreenPrefix;
            return trigger != null && trigger.StartsWith(prefix, System.StringComparison.Ordinal) &&
                   int.TryParse(trigger.Substring(prefix.Length), out number);
        }

        private void OnSwitched()
        {
            // GameObjectCinematic2Desk::setOnState.
            HologramTint.ApplyAdditive(gameObject, Warning);
            if (_warning == null || _warningFade >= 0f) return;
            _warning.SetActive(true);
            _warningFade = 0f;
            SetWarningAlpha(0f);
        }

        private void Update()
        {
            var dtMs = Time.deltaTime * 1000f;
            foreach (var screen in _screens)
            {
                if (screen.Renderer == null || !screen.Playing) continue;
                screen.TimeMs += dtMs;
                var steps = (int)(screen.TimeMs / FrameMs);
                if (steps == 0) continue;
                screen.TimeMs -= steps * FrameMs;
                ShowFrame(screen, (screen.Frame + steps) % screen.Frames);
            }
            if (_warningFade >= 0f && _warningFade < WarningFadeSeconds)
            {
                _warningFade = Mathf.Min(WarningFadeSeconds, _warningFade + Time.deltaTime);
                SetWarningAlpha(_warningFade / WarningFadeSeconds);
            }
        }

        /// <summary>The cell's offset on the sheet (TexFrameAnim::update: column, then row, down the texture).</summary>
        private void ShowFrame(Screen screen, int frame)
        {
            screen.Frame = frame;
            screen.Renderer.GetPropertyBlock(_block);
            _block.SetVector(BaseMapST, new Vector4(1f, 1f, frame % Columns / (float)Columns, -(frame / Columns) / (float)Rows));
            screen.Renderer.SetPropertyBlock(_block);
        }

        // Model::applyAlphaFactor.
        private void SetWarningAlpha(float alpha)
        {
            var color = Warning;
            color.a = alpha;
            foreach (var renderer in _warningRenderers)
            {
                renderer.GetPropertyBlock(_block);
                _block.SetColor(BaseColor, color);
                renderer.SetPropertyBlock(_block);
            }
        }

        private Transform Find(string name)
        {
            foreach (var t in GetComponentsInChildren<Transform>(includeInactive: true))
                if (t.name == name) return t;
            return null;
        }

        private sealed class Screen
        {
            public Renderer Renderer;
            public int Frames;
            public bool Playing;
            public float TimeMs;
            public int Frame;
        }
    }
}
