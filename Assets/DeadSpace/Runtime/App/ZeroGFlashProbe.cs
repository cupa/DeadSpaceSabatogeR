using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using DeadSpace.Gameplay.Player;
using UnityEngine;
using UnityEngine.Rendering;

namespace DeadSpace.App
{
    /// <summary>
    /// Diagnostic, off unless a file named "flashprobe" sits in the save folder: through every zero-G jump (and a
    /// second and a half after it lands) it keeps a 48x30 brightness grid of each finished frame with what the game
    /// was doing, then writes them to flashprobe-*.txt there. A frame unlike both its neighbours while they match
    /// each other is a one-frame flash; its score and the state around it say what blinked.
    /// </summary>
    public sealed class ZeroGFlashProbe : MonoBehaviour
    {
        private const string MarkerFile = "flashprobe";
        private const int GridWidth = 48, GridHeight = 30;
        private const float AfterLanding = 1.5f;

        public static void AttachIfRequested(GameObject host)
        {
            if (File.Exists(Path.Combine(Application.persistentDataPath, MarkerFile))) host.AddComponent<ZeroGFlashProbe>();
        }

        private sealed class Frame
        {
            public int Number;
            public float[] Grid;
            public string State;
        }

        private readonly List<Frame> _frames = new();
        private readonly Dictionary<int, Frame> _pending = new();
        private RenderTexture _small;
        private Texture2D _readback;
        private bool _recording;
        private float _landedAt = -1f;
        private int _jumps;

        private void Start()
        {
            UnityEngine.Debug.Log($"[FlashProbe] on (async readback {SystemInfo.supportsAsyncGPUReadback}, {SystemInfo.graphicsDeviceType})");
            StartCoroutine(Watch());
        }

        private IEnumerator Watch()
        {
            var endOfFrame = new WaitForEndOfFrame();
            while (true)
            {
                yield return endOfFrame;
                var player = FindAnyObjectByType<PlayerController>();
                var zeroG = player != null ? player.GetComponent<PlayerZeroG>() : null;
                var flying = zeroG != null && zeroG.InFlight;
                if (flying && !_recording)
                {
                    _recording = true;
                    _landedAt = -1f;
                    _frames.Clear();
                    _pending.Clear();
                }
                if (!_recording) continue;
                if (!flying && _landedAt < 0f) _landedAt = Time.unscaledTime;
                Capture(player, zeroG);
                if (_landedAt >= 0f && Time.unscaledTime - _landedAt > AfterLanding)
                {
                    _recording = false;
                    // The last readbacks come in a frame or two later.
                    for (var i = 0; i < 4 && _pending.Count > 0; i++) yield return null;
                    Write();
                }
            }
        }

        private void Capture(PlayerController player, PlayerZeroG zeroG)
        {
            var frame = new Frame { Number = Time.frameCount, State = Describe(player, zeroG) };
            _frames.Add(frame);
            var full = RenderTexture.GetTemporary(Screen.width, Screen.height, 0, RenderTextureFormat.ARGB32);
            ScreenCapture.CaptureScreenshotIntoRenderTexture(full);
            if (_small == null) _small = new RenderTexture(GridWidth * 4, GridHeight * 4, 0, RenderTextureFormat.ARGB32);
            Graphics.Blit(full, _small);
            RenderTexture.ReleaseTemporary(full);
            if (SystemInfo.supportsAsyncGPUReadback)
            {
                _pending[frame.Number] = frame;
                AsyncGPUReadback.Request(_small, 0, TextureFormat.RGBA32, request =>
                {
                    _pending.Remove(frame.Number);
                    if (!request.hasError) frame.Grid = Shrink(request.GetData<Color32>().ToArray());
                });
            }
            else
            {
                if (_readback == null) _readback = new Texture2D(_small.width, _small.height, TextureFormat.RGBA32, false);
                var active = RenderTexture.active;
                RenderTexture.active = _small;
                _readback.ReadPixels(new Rect(0, 0, _small.width, _small.height), 0, 0, false);
                RenderTexture.active = active;
                frame.Grid = Shrink(_readback.GetPixels32());
            }
        }

        private float[] Shrink(Color32[] pixels)
        {
            var width = GridWidth * 4;
            var grid = new float[GridWidth * GridHeight];
            for (var y = 0; y < GridHeight * 4; y++)
                for (var x = 0; x < width; x++)
                {
                    var c = pixels[y * width + x];
                    grid[y / 4 * GridWidth + x / 4] += (c.r + c.g + c.b) / 3f / 16f;
                }
            return grid;
        }

        private static string Describe(PlayerController player, PlayerZeroG zeroG)
        {
            var camera = Camera.main;
            var animator = player != null ? player.GetComponentInChildren<Animation.CharacterAnimator>() : null;
            var shown = 0;
            if (player != null)
                foreach (var renderer in player.GetComponentsInChildren<Renderer>())
                    if (renderer.enabled && renderer.isVisible) shown++;
            var walled = false;
            if (player != null && camera != null)
            {
                var chest = player.transform.position + player.transform.up * 1.2f;
                var toCamera = camera.transform.position - chest;
                foreach (var hit in Physics.RaycastAll(chest, toCamera.normalized, toCamera.magnitude, ~0, QueryTriggerInteraction.Ignore))
                    if (!hit.transform.IsChildOf(player.transform)) { walled = true; break; }
            }
            return $"dt={Time.unscaledDeltaTime * 1000f:0} st={(zeroG != null ? zeroG.StateName : "-")} " +
                   $"clip={(animator != null ? animator.CurrentClip : "-")}@{(animator != null ? animator.NormalizedTime : 0f):0.00} " +
                   $"aim={(player != null && player.IsAiming)} sight={(player != null && player.Weapon != null && player.Weapon.Sight != null && player.Weapon.Sight.Visible)} " +
                   $"isaacShown={shown} walled={walled} " +
                   (camera != null
                       ? $"fov={camera.fieldOfView:0.0} cam={camera.transform.position:F2} fwd={camera.transform.forward:F2} camUp={camera.transform.up:F2}"
                       : "nocam") +
                   (player != null ? $" up={player.transform.up:F2} pos={player.transform.position:F2}" : "");
        }

        private void Write()
        {
            _jumps++;
            var lines = new List<string>();
            var best = 0f;
            var bestAt = -1;
            for (var i = 0; i < _frames.Count; i++)
            {
                var score = 0f;
                var cell = "-";
                if (i > 0 && i < _frames.Count - 1 && _frames[i - 1].Grid != null && _frames[i].Grid != null && _frames[i + 1].Grid != null)
                {
                    float before = 0f, after = 0f, across = 0f, worst = 0f;
                    var worstCell = -1;
                    var a = _frames[i - 1].Grid;
                    var b = _frames[i].Grid;
                    var c = _frames[i + 1].Grid;
                    for (var k = 0; k < b.Length; k++)
                    {
                        var d1 = Mathf.Abs(b[k] - a[k]);
                        var d2 = Mathf.Abs(b[k] - c[k]);
                        var d3 = Mathf.Abs(c[k] - a[k]);
                        before += d1;
                        after += d2;
                        across += d3;
                        var flash = Mathf.Min(d1, d2) - d3;
                        if (flash > worst) { worst = flash; worstCell = k; }
                    }
                    score = (Mathf.Min(before, after) - across) / b.Length;
                    if (worstCell >= 0) cell = $"{worst:0}@{worstCell % GridWidth},{worstCell / GridWidth}";
                    if (score > best) { best = score; bestAt = i; }
                }
                lines.Add($"{i} f={_frames[i].Number} flash={score:0.00} cell={cell} {_frames[i].State}");
            }
            lines.Insert(0, $"jump {_jumps}: {_frames.Count} frames, strongest flash {best:0.00} at {bestAt}");
            var path = Path.Combine(Application.persistentDataPath, $"flashprobe-{System.DateTime.Now:HHmmss}-{_jumps}.txt");
            File.WriteAllLines(path, lines);
            UnityEngine.Debug.Log($"[FlashProbe] {lines[0]} -> {path}");
        }

        private void OnDestroy()
        {
            if (_small != null) _small.Release();
        }
    }
}
