using System;
using System.Collections.Generic;
using UnityEngine;

namespace DeadSpace.Gameplay.Level
{
    /// <summary>
    /// Flames (GameWorld::registerNodeFireAnimate, TexFrameAnim): every mesh named "fire_..." or "fx_fire..." shows
    /// one cell of its 8x8 texture sheet at a time, stepping through the first 24 cells and looping. Each flame
    /// picks its own pace, 35 to 45 ms a frame, so neighbouring fires don't flicker in step.
    /// </summary>
    public sealed class FireFlipbooks : MonoBehaviour
    {
        private const int Frames = 24, Columns = 8, Rows = 8;
        private const int MinFrameMs = 35, MaxFrameMs = 45;
        private static readonly int BaseMapST = Shader.PropertyToID("_BaseMap_ST");

        private readonly List<Flame> _flames = new();
        private MaterialPropertyBlock _block;

        public int Count => _flames.Count;

        public static bool IsFireNode(string name) =>
            name.StartsWith("fire_", StringComparison.Ordinal) || name.StartsWith("fx_fire", StringComparison.Ordinal);

        public void Initialize(Transform root)
        {
            _block = new MaterialPropertyBlock();
            foreach (var node in root.GetComponentsInChildren<Transform>(includeInactive: true))
            {
                if (!IsFireNode(node.name)) continue;
                var renderer = node.GetComponent<Renderer>();
                if (renderer == null) continue;
                // Util::random(35, 45).
                var flame = new Flame { Renderer = renderer, FrameMs = UnityEngine.Random.Range(MinFrameMs, MaxFrameMs + 1), Frame = -1 };
                _flames.Add(flame);
                Show(flame, 0);
            }
        }

        private void Update()
        {
            var dtMs = Time.deltaTime * 1000f;
            foreach (var flame in _flames)
            {
                if (flame.Renderer == null) continue;
                flame.TimeMs += dtMs;
                var steps = (int)(flame.TimeMs / flame.FrameMs);
                if (steps == 0) continue;
                flame.TimeMs -= steps * flame.FrameMs;
                Show(flame, (flame.Frame + steps) % Frames);
            }
        }

        /// <summary>The cell's offset on the sheet (TexFrameAnim::update: column, then row, down the texture).</summary>
        private void Show(Flame flame, int frame)
        {
            if (frame == flame.Frame) return;
            flame.Frame = frame;
            flame.Renderer.GetPropertyBlock(_block);
            _block.SetVector(BaseMapST, new Vector4(1f, 1f, frame % Columns / (float)Columns, -(frame / Columns) / (float)Rows));
            flame.Renderer.SetPropertyBlock(_block);
        }

        private sealed class Flame
        {
            public Renderer Renderer;
            public float FrameMs;
            public float TimeMs;
            public int Frame;
        }
    }
}
