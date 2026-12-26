using System.Collections.Generic;
using UnityEngine;

namespace DeadSpace.Gameplay.Player
{
    /// <summary>
    /// The stasis gauge on Isaac's RIG (appearance isaac_stasis_gauge), as GameObjectPlayable::updateStasis
    /// drives it: the 4-bar RIG texture slides sideways with the module's charge, from -0.3 (empty) to 0 (full),
    /// following it smoothly. Without the module it reads empty.
    /// </summary>
    public sealed class StasisGauge : MonoBehaviour
    {
        private const float EmptyOffset = -0.3f;
        // Eases towards the charge like the original's SignalFilter.
        private const float Smoothing = 6f;
        private static readonly int BaseMap = Shader.PropertyToID("_BaseMap");

        private Material _material;
        private PlayerStasis _stasis;
        private float _shown;

        public void Initialize(SkinnedMeshRenderer skin, IReadOnlyList<int> submeshes, PlayerStasis stasis, Texture texture)
        {
            _stasis = stasis;
            var shared = skin.sharedMaterials;
            foreach (var i in submeshes)
            {
                if (i < 0 || i >= shared.Length || shared[i] == null) continue;
                if (_material == null)
                {
                    _material = new Material(shared[i]) { name = "isaac_stasis_gauge (rig)" };
                    if (texture != null) _material.SetTexture(BaseMap, texture);
                    _material.SetFloat(RigHealthDisplay.Glow, 1f);
                }
                shared[i] = _material;
            }
            skin.sharedMaterials = shared;
            _shown = Target;
            Apply();
            FindCentre(skin, submeshes);
        }

        private Transform _bone;
        private Vector3 _boneOffset;

        /// <summary>Where the gauge is on his back now (the ring touch taps for stasis), or null.</summary>
        public Vector3? WorldCentre => _bone != null ? _bone.TransformPoint(_boneOffset) : null;

        /// <summary>The gauge's middle, kept on the bone that carries most of it.</summary>
        private void FindCentre(SkinnedMeshRenderer skin, IReadOnlyList<int> submeshes)
        {
            var mesh = skin.sharedMesh;
            if (mesh == null || !mesh.isReadable || skin.bones == null || skin.bones.Length == 0) return;
            var vertices = mesh.vertices;
            var weights = mesh.boneWeights;
            var sum = Vector3.zero;
            var count = 0;
            var votes = new Dictionary<int, float>();
            foreach (var i in submeshes)
            {
                if (i < 0 || i >= mesh.subMeshCount) continue;
                foreach (var v in mesh.GetIndices(i))
                {
                    sum += vertices[v];
                    count++;
                    if (weights.Length <= v) continue;
                    var w = weights[v];
                    votes[w.boneIndex0] = (votes.TryGetValue(w.boneIndex0, out var t) ? t : 0f) + w.weight0;
                }
            }
            if (count == 0 || votes.Count == 0) return;
            var bone = -1;
            var best = -1f;
            foreach (var (index, vote) in votes)
                if (vote > best) (bone, best) = (index, vote);
            if (bone < 0 || bone >= skin.bones.Length || skin.bones[bone] == null || bone >= mesh.bindposes.Length) return;
            _bone = skin.bones[bone];
            _boneOffset = mesh.bindposes[bone].MultiplyPoint3x4(sum / count);
        }

        private float Target => _stasis != null && _stasis.IsAvailable ? _stasis.Fill : 0f;

        private void Update()
        {
            if (_material == null) return;
            _shown = Mathf.MoveTowards(_shown, Target, Smoothing * Time.deltaTime * Mathf.Max(0.05f, Mathf.Abs(Target - _shown)));
            Apply();
        }

        private void Apply() =>
            _material.SetTextureOffset(BaseMap, new Vector2(Mathf.Clamp(EmptyOffset - EmptyOffset * _shown, EmptyOffset, 0f), 0f));

        private void OnDestroy()
        {
            if (_material != null) Destroy(_material);
        }
    }
}
