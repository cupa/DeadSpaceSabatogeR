using System;
using System.Collections;
using System.Collections.Generic;
using DeadSpace.DataSource;
using DeadSpace.Formats.M3g;
using DeadSpace.Formats.Sbin;
using DeadSpace.Import;
using UnityEngine;

namespace DeadSpace.World
{
    /// <summary>
    /// Builds a level from its scene file ("maps/xx.scene.sb"): one GameObject per actor with its transform,
    /// render meshes and collision. Remaining component records stay on <see cref="ActorDefinition"/>.
    /// </summary>
    public sealed class LevelLoader
    {
        private readonly IGameFileSystem _files;
        private readonly M3gAssetCache _models;
        private readonly MeshBuilder _meshes;
        private readonly MaterialLibrary _materials;

        // Reused per mesh to avoid allocations while building.
        private readonly List<M3gTriangleStripArray> _indexBuffers = new();
        private readonly List<Material> _sharedMaterials = new();

        public LevelLoader(IGameFileSystem files, M3gAssetCache models, MeshBuilder meshes, MaterialLibrary materials)
        {
            _files = files;
            _models = models;
            _meshes = meshes;
            _materials = materials;
        }

        public LoadedLevel Load(string sceneFile)
        {
            var document = new SbinDocument(_files.ReadAllBytes(sceneFile));
            var root = new GameObject(LevelName(sceneFile));

            var scene = document.Root["asset"].AsObject()["data"].AsObject();
            foreach (var actor in scene["actors"].AsArray())
                BuildActor(actor.AsObject(), root.transform, visible: true);

            return new LoadedLevel(root, document);
        }

        /// <summary>
        /// As <see cref="Load"/>, a little at a time: it yields once it has spent <paramref name="budgetSeconds"/> on a
        /// frame (between top-level actors), so a loading screen keeps moving while a level's models and textures are
        /// read for the first time. <paramref name="done"/> gets the level once it is all built.
        /// </summary>
        public IEnumerator LoadGradually(string sceneFile, float budgetSeconds, Action<LoadedLevel> done)
        {
            var started = Time.realtimeSinceStartup;
            var textures = _materials.Textures;
            var document = new SbinDocument(_files.ReadAllBytes(sceneFile));
            var scene = document.Root["asset"].AsObject()["data"].AsObject();
            var actors = scene["actors"].AsArray();

            // Every texture the scene draws with is asked for first, in build order, so worker threads make them
            // while the actors are built.
            var walk = new Stack<SbinObject>();
            for (var i = actors.Count - 1; i >= 0; i--) walk.Push(actors[i].AsObject());
            while (walk.Count > 0)
            {
                var actor = walk.Pop();
                PrepareTextures(actor);
                var children = actor["children"].AsArray();
                for (var i = children.Count - 1; i >= 0; i--) walk.Push(children[i].AsObject());
                if (Time.realtimeSinceStartup - started < budgetSeconds) continue;
                textures.Pump(budgetSeconds * 0.5f);
                yield return null;
                started = Time.realtimeSinceStartup;
            }

            var root = new GameObject(LevelName(sceneFile));
            // Depth first, as BuildActor recurses, but an actor at a time so a frame can end between any two; an actor
            // waits for its textures.
            var pending = new Stack<(SbinObject actor, Transform parent, bool visible)>();
            for (var i = actors.Count - 1; i >= 0; i--) pending.Push((actors[i].AsObject(), root.transform, true));
            while (pending.Count > 0)
            {
                var next = pending.Peek();
                if (PrepareTextures(next.actor))
                {
                    pending.Pop();
                    var (built, childrenVisible) = BuildActorNode(next.actor, next.parent, next.visible);
                    var children = next.actor["children"].AsArray();
                    for (var i = children.Count - 1; i >= 0; i--) pending.Push((children[i].AsObject(), built, childrenVisible));
                    if (Time.realtimeSinceStartup - started < budgetSeconds) continue;
                }
                textures.Pump(budgetSeconds);
                yield return null;
                started = Time.realtimeSinceStartup;
                // Torn down while it was being built (the game quit to the menu).
                if (root == null) yield break;
            }
            done(new LoadedLevel(root, document));
        }

        /// <summary>Asks for the textures an actor's own meshes draw with. True when they are all ready.</summary>
        private bool PrepareTextures(SbinObject actor)
        {
            var ready = true;
            foreach (var value in actor["components"].AsArray())
            {
                var component = value.AsObject();
                if (component.TypeName != "MeshComponent" || !TryResolveMesh(component, out var source, out var modelFile, quiet: true)) continue;
                for (var i = 0; i < _indexBuffers.Count; i++)
                    ready &= _materials.Prepare(source.Submeshes[i]?.Appearance, modelFile);
            }
            return ready;
        }

        /// <summary>"maps/01_gov_01.scene.sb" → "01_gov_01".</summary>
        public static string LevelName(string sceneFile)
        {
            var name = System.IO.Path.GetFileName(sceneFile);
            var dot = name.IndexOf('.');
            return dot < 0 ? name : name.Substring(0, dot);
        }

        private void BuildActor(SbinObject actor, Transform parent, bool visible)
        {
            var (built, childrenVisible) = BuildActorNode(actor, parent, visible);
            foreach (var child in actor["children"].AsArray())
                BuildActor(child.AsObject(), built, childrenVisible);
        }

        /// <summary>One actor without its children: its object, meshes and collision. Returns it and whether its children show.</summary>
        private (Transform built, bool childrenVisible) BuildActorNode(SbinObject actor, Transform parent, bool visible)
        {
            var go = new GameObject(actor["name"].AsString("actor"));
            go.transform.SetParent(parent, worldPositionStays: false);

            var components = actor["components"].AsArray();
            foreach (var value in components)
            {
                var component = value.AsObject();
                switch (component.TypeName)
                {
                    case "TransformComponent":
                        ApplyTransform(go.transform, component);
                        break;
                    case "NodeComponent":
                    case "GroupComponent":
                        visible &= component["RenderingEnabled"].AsBool(true);
                        break;
                    case "MeshComponent":
                        visible &= component["RenderingEnabled"].AsBool(true);
                        AddMeshRenderer(go, component, visible);
                        break;
                    case "MeshShapeComponent":
                        AddMeshCollider(go, component);
                        break;
                }
            }

            go.AddComponent<ActorDefinition>().Initialize(actor["prefab"].AsString(), components);
            return (go.transform, visible);
        }

        private static void ApplyTransform(Transform t, SbinObject component)
        {
            var position = component["LocalTranslation"].AsObject();
            var rotation = component["LocalRotation"].AsObject();
            var scale = component["LocalScale"].AsObject();

            t.localPosition = CoordinateSystem.Position(position["x"].AsFloat(), position["y"].AsFloat(), position["z"].AsFloat());
            t.localRotation = CoordinateSystem.Euler(rotation["yaw"].AsFloat(), rotation["pitch"].AsFloat(), rotation["roll"].AsFloat());
            t.localScale = scale.IsValid
                ? new Vector3(scale["x"].AsFloat(1), scale["y"].AsFloat(1), scale["z"].AsFloat(1))
                : Vector3.one;
        }

        private void AddMeshRenderer(GameObject go, SbinObject component, bool visible)
        {
            if (!TryResolveMesh(component, out var source, out var modelFile)) return;
            var mesh = _meshes.Build(source.VertexBuffer, _indexBuffers);
            if (mesh == null) return;
            FollowMovedOrigin(go.transform.parent, component, source, modelFile);

            _sharedMaterials.Clear();
            for (var i = 0; i < _indexBuffers.Count; i++)
                _sharedMaterials.Add(_materials.Get(source.Submeshes[i]?.Appearance, modelFile));

            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterials = _sharedMaterials.ToArray();
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.enabled = visible;
        }

        /// <summary>
        /// The iPad's models are drawn at the places the scene gives the normal ones' nodes. A few of their pieces were
        /// modelled about another origin, with their node moved the other way to make up for it (the mines' walkways'
        /// black "blocker" slabs, which belong under the floor), and at the normal model's place they stand metres off,
        /// across the ceiling. Such a piece's node is moved as its own model moves it.
        /// </summary>
        private void FollowMovedOrigin(Transform node, SbinObject component, M3gMesh mesh, string modelFile)
        {
            // Only a part of a piece: the pieces themselves (right below the model's root) stand where the scene says.
            if (node == null || mesh.Parent is not { Parent: { Parent: not null } } own) return;
            var moved = CoordinateSystem.Position(own.Translation.X, own.Translation.Y, own.Translation.Z);
            if ((moved - node.localPosition).sqrMagnitude < OriginMoved * OriginMoved) return;
            var normal = _models.FindNormalMeshFor(modelFile, component["VertexBuffer"].AsObject()["path"].AsString());
            if (normal?.VertexBuffer?.Positions == null || normal.Parent is not { } was) return;
            moved -= CoordinateSystem.Position(was.Translation.X, was.Translation.Y, was.Translation.Z);
            if (moved.sqrMagnitude < OriginMoved * OriginMoved) return;
            var left = Centre(mesh.VertexBuffer) + moved - Centre(normal.VertexBuffer);
            if (left.sqrMagnitude < moved.sqrMagnitude * 0.25f) node.localPosition += moved;
        }

        private const float OriginMoved = 0.25f;

        private static Vector3 Centre(M3gVertexBuffer vertices)
        {
            var array = vertices.Positions;
            Vector3 min = Vector3.positiveInfinity, max = Vector3.negativeInfinity;
            for (var v = 0; v < array.VertexCount; v++)
            {
                var at = new Vector3(array.Get(v, 0), array.Get(v, 1), array.Get(v, 2));
                min = Vector3.Min(min, at);
                max = Vector3.Max(max, at);
            }
            var centre = (min + max) * 0.5f * vertices.PositionScale;
            return CoordinateSystem.Position(centre.x + vertices.PositionBias.X, centre.y + vertices.PositionBias.Y, centre.z + vertices.PositionBias.Z);
        }

        private void AddMeshCollider(GameObject go, SbinObject component)
        {
            if (!TryResolveMesh(component, out var source, out _)) return;
            var mesh = _meshes.Build(source.VertexBuffer, _indexBuffers);
            if (mesh == null) return;
            go.AddComponent<MeshCollider>().sharedMesh = mesh;
            var names = new string[mesh.subMeshCount];
            var firstTriangles = new int[mesh.subMeshCount];
            for (var i = 0; i < mesh.subMeshCount; i++)
            {
                names[i] = i < _indexBuffers.Count ? source.Submeshes[i]?.Appearance?.Name : null;
                firstTriangles[i] = mesh.GetSubMesh(i).indexStart / 3;
            }
            go.AddComponent<CollisionSurfaces>().Initialize(names, firstTriangles);
        }

        /// <summary>
        /// Finds the M3G mesh a Mesh/MeshShape component points at and fills <see cref="_indexBuffers"/> with
        /// the submeshes it uses. Part paths ("…/mesh/indices_2") map to submeshes by position.
        /// </summary>
        private bool TryResolveMesh(SbinObject component, out M3gMesh mesh, out string modelFile, bool quiet = false)
        {
            var reference = component["VertexBuffer"].AsObject();
            modelFile = reference["asset"].AsString();
            mesh = _models.FindMeshFor(modelFile, reference["path"].AsString());
            if (mesh?.VertexBuffer == null)
            {
                if (!quiet) Debug.LogWarning($"Mesh not found: {modelFile} {reference["path"].AsString()}");
                return false;
            }

            _indexBuffers.Clear();
            var count = Mathf.Min(component["IndexBuffers"].AsArray().Count, mesh.Submeshes.Count);
            for (var i = 0; i < count; i++)
                _indexBuffers.Add(mesh.Submeshes[i]?.Indices);
            return _indexBuffers.Count > 0;
        }
    }

    /// <summary>A built level: its root object and the scene data it came from.</summary>
    public sealed class LoadedLevel
    {
        public GameObject Root { get; }
        public SbinDocument Scene { get; }

        public LoadedLevel(GameObject root, SbinDocument scene)
        {
            Root = root;
            Scene = scene;
        }

        /// <summary>
        /// Actors whose ObjectTypeComponent has the given export id, e.g. "player_start", "spawnzone", "pickup".
        /// </summary>
        public List<ActorDefinition> FindByObjectType(string exportObjectId)
        {
            var result = new List<ActorDefinition>();
            foreach (var actor in Root.GetComponentsInChildren<ActorDefinition>(includeInactive: true))
            {
                if (actor.TryGetComponentData("ObjectTypeComponent", out var type) &&
                    type["ExportObjectID"].AsString() == exportObjectId)
                    result.Add(actor);
            }
            return result;
        }
    }
}
