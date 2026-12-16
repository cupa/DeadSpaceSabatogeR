using UnityEngine;

namespace DeadSpace.Gameplay.Effects
{
    /// <summary>
    /// Short-lived additive lines showing weapon bolts. A fixed pool of LineRenderers is reused, so firing
    /// never allocates; the oldest tracer is recycled when the pool is exhausted.
    /// </summary>
    public sealed class BoltTracers : MonoBehaviour
    {
        [SerializeField] private float lifetime = 0.08f;
        [SerializeField] private float width = 0.03f;
        [SerializeField] private Color color = new(0.55f, 0.85f, 1f, 1f);

        private LineRenderer[] _lines;
        private float[] _age;
        private int _next;

        public void Initialize(Material material, int poolSize = 12)
        {
            _lines = new LineRenderer[poolSize];
            _age = new float[poolSize];
            for (var i = 0; i < poolSize; i++)
            {
                var line = new GameObject("Tracer").AddComponent<LineRenderer>();
                line.transform.SetParent(transform, worldPositionStays: false);
                line.sharedMaterial = material;
                line.useWorldSpace = true;
                line.positionCount = 2;
                line.widthMultiplier = width;
                line.textureMode = LineTextureMode.Stretch;
                line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                line.receiveShadows = false;
                line.enabled = false;
                _lines[i] = line;
                _age[i] = float.MaxValue;
            }
        }

        public void Show(Vector3 from, Vector3 to)
        {
            if (_lines == null) return;
            var line = _lines[_next];
            line.SetPosition(0, from);
            line.SetPosition(1, to);
            line.startColor = line.endColor = color;
            line.enabled = true;
            _age[_next] = 0;
            _next = (_next + 1) % _lines.Length;
        }

        private void Update()
        {
            if (_lines == null) return;
            var dt = Time.deltaTime;
            for (var i = 0; i < _lines.Length; i++)
            {
                if (!_lines[i].enabled) continue;
                _age[i] += dt;
                if (_age[i] >= lifetime)
                {
                    _lines[i].enabled = false;
                    continue;
                }
                var fade = color;
                fade.a *= 1f - _age[i] / lifetime;
                _lines[i].startColor = _lines[i].endColor = fade;
            }
        }
    }
}
