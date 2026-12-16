using System.Collections.Generic;
using DeadSpace.Formats.M3g;
using UnityEngine;

namespace DeadSpace.Import
{
    /// <summary>
    /// Instantiates an M3G node tree (characters, weapons, props) as GameObjects: groups become transforms,
    /// meshes become renderers, skinned meshes become SkinnedMeshRenderers bound to their bone nodes.
    /// </summary>
    public sealed class ModelBuilder
    {
        private readonly MeshBuilder _meshes;
        private readonly MaterialLibrary _materials;

        // Skinned meshes and their bind poses are shared by every instance of a model.
        private readonly Dictionary<M3gSkinnedMesh, Mesh> _skinnedMeshes = new();

        public ModelBuilder(MeshBuilder meshes, MaterialLibrary materials)
        {
            _meshes = meshes;
            _materials = materials;
        }

        public ModelInstance Build(M3gNode root, string modelPath, Transform parent)
        {
            var nodes = new Dictionary<M3gNode, Transform>();
            var skinned = new List<(M3gSkinnedMesh Source, GameObject Target, bool Visible)>();

            var rootTransform = CreateNode(root, parent, visible: true, nodes, skinned, modelPath);

            // Bones can live anywhere in the tree, so skins are bound once every node exists (at rest pose).
            foreach (var (source, target, visible) in skinned)
                AddSkin(source, target, visible, nodes, modelPath);

            return new ModelInstance(rootTransform.gameObject, nodes);
        }

        private Transform CreateNode(M3gNode node, Transform parent, bool visible, Dictionary<M3gNode, Transform> nodes,
            List<(M3gSkinnedMesh, GameObject, bool)> skinned, string modelPath)
        {
            var go = new GameObject(node.Name ?? node.Type.ToString());
            var t = go.transform;
            t.SetParent(parent, worldPositionStays: false);
            ApplyTransform(t, node);
            nodes[node] = t;
            visible &= node.RenderingEnabled;

            switch (node)
            {
                case M3gSkinnedMesh skin:
                    // The skeleton is a child of the skinned mesh node (JSR-184 rule).
                    if (skin.Skeleton != null) CreateNode(skin.Skeleton, t, visible, nodes, skinned, modelPath);
                    skinned.Add((skin, go, visible));
                    break;
                case M3gMesh mesh:
                    AddMesh(mesh, go, visible, modelPath);
                    break;
            }

            if (node is M3gGroup group)
            {
                foreach (var child in group.Children)
                    if (child != null) CreateNode(child, t, visible, nodes, skinned, modelPath);
            }
            return t;
        }

        private static void ApplyTransform(Transform t, M3gTransformable node)
        {
            if (node.HasComponentTransform)
            {
                t.localPosition = CoordinateSystem.Position(node.Translation);
                t.localRotation = CoordinateSystem.AngleAxis(node.OrientationAngle, node.OrientationAxis);
                t.localScale = CoordinateSystem.Scale(node.Scale);
            }
            if (node.GeneralTransform is { } matrix)
            {
                // Rare in shipped data; fold the general matrix into the component transform.
                var m = Matrix4x4.TRS(t.localPosition, t.localRotation, t.localScale) * CoordinateSystem.Matrix(matrix);
                t.localPosition = m.GetPosition();
                t.localRotation = m.rotation;
                t.localScale = m.lossyScale;
            }
        }

        private void AddMesh(M3gMesh source, GameObject go, bool visible, string modelPath)
        {
            var mesh = _meshes.Build(source.VertexBuffer, IndexBuffers(source));
            if (mesh == null) return;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterials = Materials(source, modelPath);
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.enabled = visible;
        }

        private void AddSkin(M3gSkinnedMesh source, GameObject go, bool visible, Dictionary<M3gNode, Transform> nodes, string modelPath)
        {
            var bones = new Transform[source.BonePalette.Count];
            for (var i = 0; i < bones.Length; i++)
                bones[i] = source.BonePalette[i] != null && nodes.TryGetValue(source.BonePalette[i], out var b) ? b : go.transform;

            if (!_skinnedMeshes.TryGetValue(source, out var mesh))
            {
                var shared = _meshes.Build(source.VertexBuffer, IndexBuffers(source));
                if (shared == null) return;
                mesh = Object.Instantiate(shared);
                mesh.name = (source.Name ?? "skin") + " (skinned)";
                mesh.boneWeights = BoneWeights(source, mesh.vertexCount);

                // Bind poses: the rest pose the vertices were authored in, relative to the skinned mesh node.
                var bindposes = new Matrix4x4[bones.Length];
                for (var i = 0; i < bones.Length; i++)
                    bindposes[i] = bones[i].worldToLocalMatrix * go.transform.localToWorldMatrix;
                mesh.bindposes = bindposes;
                _skinnedMeshes[source] = mesh;
            }

            var renderer = go.AddComponent<SkinnedMeshRenderer>();
            renderer.sharedMesh = mesh;
            renderer.bones = bones;
            renderer.rootBone = go.transform;
            renderer.sharedMaterials = Materials(source, modelPath);
            renderer.updateWhenOffscreen = false;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.enabled = visible;
        }

        private static BoneWeight[] BoneWeights(M3gSkinnedMesh source, int vertexCount)
        {
            var indices = source.BoneIndices;
            var weights = source.BoneWeights;
            var result = new BoneWeight[vertexCount];
            if (indices == null || weights == null) return result;

            var influences = Mathf.Min(4, Mathf.Min(indices.ComponentCount, weights.ComponentCount));
            for (var v = 0; v < vertexCount; v++)
            {
                var w = new BoneWeight();
                for (var c = 0; c < influences; c++)
                {
                    var bone = indices.GetUnsigned(v, c);
                    var weight = weights.Get(v, c);
                    switch (c)
                    {
                        case 0: w.boneIndex0 = bone; w.weight0 = weight; break;
                        case 1: w.boneIndex1 = bone; w.weight1 = weight; break;
                        case 2: w.boneIndex2 = bone; w.weight2 = weight; break;
                        case 3: w.boneIndex3 = bone; w.weight3 = weight; break;
                    }
                }
                result[v] = w;
            }
            return result;
        }

        private static List<M3gTriangleStripArray> IndexBuffers(M3gMesh mesh)
        {
            var list = new List<M3gTriangleStripArray>(mesh.Submeshes.Count);
            foreach (var submesh in mesh.Submeshes) list.Add(submesh?.Indices);
            return list;
        }

        private Material[] Materials(M3gMesh mesh, string modelPath)
        {
            var materials = new Material[mesh.Submeshes.Count];
            for (var i = 0; i < materials.Length; i++)
                materials[i] = _materials.Get(mesh.Submeshes[i]?.Appearance, modelPath);
            return materials;
        }
    }

    /// <summary>A built model: its root object and the transform created for each source node.</summary>
    public sealed class ModelInstance
    {
        private readonly Dictionary<M3gNode, Transform> _nodes;

        public GameObject Root { get; }

        public ModelInstance(GameObject root, Dictionary<M3gNode, Transform> nodes)
        {
            Root = root;
            _nodes = nodes;
        }

        public Transform this[M3gNode node] => node != null && _nodes.TryGetValue(node, out var t) ? t : null;

        /// <summary>Every source node the model was built from.</summary>
        public IEnumerable<M3gNode> Nodes => _nodes.Keys;

        /// <summary>Finds a node transform by name anywhere in the model (e.g. "locator_camera_position").</summary>
        public Transform Find(string name)
        {
            foreach (var pair in _nodes)
                if (pair.Key.Name == name) return pair.Value;
            return null;
        }
    }
}
