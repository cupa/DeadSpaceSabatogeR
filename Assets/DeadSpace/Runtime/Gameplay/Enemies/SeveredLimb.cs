using System;
using Random = UnityEngine.Random;
using System.Collections.Generic;
using DeadSpace.Gameplay.Combat;
using DeadSpace.Gameplay.Level;
using UnityEngine;

namespace DeadSpace.Gameplay.Enemies
{
    /// <summary>
    /// A cut-off limb (GameObjectLimb, made by DismembermentComponent when a zone is severed): the limb's part of
    /// the enemy's mesh in the pose it was cut in. It goes after 10 s (Tweaks 0x418), with the timer paused while a
    /// kinesis-enabled limb is held.
    /// <para>
    /// Like the original's (GameObjectLimb::addRagdollSegment: one rigid body per bone of the zone, jointed) a limb
    /// of several bones is a little ragdoll: a capsule for each bone, joined at the joints, the mesh skinned to them,
    /// so an arm cut off bent folds and drops flat instead of standing on its elbow. One bone falls as one body.
    /// </para>
    /// </summary>
    public sealed class SeveredLimb : MonoBehaviour, IDamageable
    {
        private const float Lifetime = 10f;
        // An explosive limb (the exploder's sack) lies for 30 s (Tweaks 0x420).
        private const float ExplosiveLifetime = 30f;

        private Action<Vector3> _blast;
        private bool _armed, _exploded;

        /// <summary>
        /// Makes it a live explosive (GameObjectLimb 0x244): shot or hit it goes up on the next update (onHit, all
        /// but stasis), and thrown into something hard it goes up there; <paramref name="blast"/> does the explosion.
        /// </summary>
        public void MakeExplosive(Action<Vector3> blast)
        {
            _blast = blast;
            // Thrown with kinesis, it goes off at the first thing it touches (GameObjectLimb::contactProcessed).
            if (_prop != null) _prop.ThrownContact += () => _armed = true;
        }

        public bool IsExplosive => _blast != null;

        public void TakeHit(in HitInfo hit)
        {
            if (_blast != null && !_exploded) _armed = true;
        }

        private void Explode()
        {
            _exploded = true;
            var centre = _prop != null && _prop.Body != null ? _prop.Body.worldCenterOfMass : transform.position;
            Destroy(gameObject);
            _blast?.Invoke(centre);
        }
        // A cut sends it off at this speed, away from the body and a little up.
        private const float CutSpeed = 1.5f;

        private KinesisObject _prop;
        private float _untouched;
        private Mesh _mesh;

        /// <summary>
        /// Makes the limb from <paramref name="skin"/>'s submesh <paramref name="submesh"/> as it is posed now, or
        /// null if it has nothing to show.
        /// </summary>
        public static SeveredLimb Spawn(SkinnedMeshRenderer skin, int submesh, Vector3 away, bool canUseKinesis,
            IReadOnlyList<Transform> bones = null, Collider owner = null)
        {
            // Only in a running game (edit-mode tests sever limbs too, and want no props left behind).
            if (!Application.isPlaying) return null;
            if (skin == null || skin.sharedMesh == null || submesh < 0 || submesh >= skin.sharedMesh.subMeshCount) return null;
            var triangles = skin.sharedMesh.GetTriangles(submesh);
            if (triangles.Length < 3) return null;

            var baked = new Mesh();
            skin.BakeMesh(baked, true);
            var vertices = baked.vertices;
            var normals = baked.normals;
            var uvs = baked.uv;
            Destroy(baked);

            // BakeMesh leaves the renderer's own position and rotation out (its scale is in).
            var toWorld = Matrix4x4.TRS(skin.transform.position, skin.transform.rotation, Vector3.one);
            var remap = new Dictionary<int, int>();
            var points = new List<Vector3>();
            var pointNormals = new List<Vector3>();
            var pointUvs = new List<Vector2>();
            var newTriangles = new int[triangles.Length];
            for (var i = 0; i < triangles.Length; i++)
            {
                var v = triangles[i];
                if (!remap.TryGetValue(v, out var n))
                {
                    n = points.Count;
                    remap[v] = n;
                    points.Add(toWorld.MultiplyPoint3x4(vertices[v]));
                    pointNormals.Add(v < normals.Length ? toWorld.MultiplyVector(normals[v]) : Vector3.up);
                    pointUvs.Add(v < uvs.Length ? uvs[v] : Vector2.zero);
                }
                newTriangles[i] = n;
            }

            if (bones != null && bones.Count >= 2)
            {
                var jointed = SpawnJointed(skin, submesh, remap, points, pointNormals, pointUvs, newTriangles, bones,
                    away, canUseKinesis);
                if (jointed != null)
                {
                    jointed.IgnoreOwner(owner);
                    return jointed;
                }
            }

            var centre = Vector3.zero;
            foreach (var p in points) centre += p;
            centre /= points.Count;
            for (var i = 0; i < points.Count; i++) points[i] -= centre;

            var mesh = new Mesh { name = skin.sharedMesh.name + " limb " + submesh };
            mesh.SetVertices(points);
            mesh.SetNormals(pointNormals);
            mesh.SetUVs(0, pointUvs);
            mesh.SetTriangles(newTriangles, 0);
            mesh.RecalculateBounds();

            var go = new GameObject("Severed limb");
            var layer = GameLayers.SeveredLimb;
            if (layer >= 0) go.layer = layer;
            go.transform.position = centre;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var materials = skin.sharedMaterials;
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = submesh < materials.Length ? materials[submesh] : materials.Length > 0 ? materials[0] : null;

            var prop = KinesisObject.Make(go, canUseKinesis);
            if (prop == null)
            {
                Destroy(go);
                Destroy(mesh);
                return null;
            }
            var limb = go.AddComponent<SeveredLimb>();
            limb._prop = prop;
            limb._mesh = mesh;
            var push = away;
            push.y = 0f;
            if (push.sqrMagnitude < 1e-4f) push = Random.insideUnitSphere;
            push.y = 0f;
            prop.Body.linearVelocity = (push.normalized + Vector3.up * 0.5f) * CutSpeed;
            prop.Body.angularVelocity = Random.insideUnitSphere * 4f;
            prop.Body.sleepThreshold = SleepEnergy;
            limb.IgnoreOwner(owner);
            return limb;
        }

        // Segment joints: how far a bone swings and twists against the one before (the original's ragdoll limits
        // are not in its data; these let a limb fold flat without folding through itself).
        private const float SwingLimit = 70f, TwistLimit = 30f;

        /// <summary>The limb as a chain of jointed bodies, one per bone; null if it can't be made.</summary>
        private static SeveredLimb SpawnJointed(SkinnedMeshRenderer skin, int submesh, Dictionary<int, int> remap,
            List<Vector3> points, List<Vector3> pointNormals, List<Vector2> pointUvs, int[] newTriangles,
            IReadOnlyList<Transform> bones, Vector3 away, bool canUseKinesis)
        {
            var count = bones.Count;
            foreach (var bone in bones)
                if (bone == null) return null;

            // Each vertex goes with the bone of the zone it mostly moves with (bones below the zone, a hand's
            // fingers, count as their zone bone; bones above it, the body's, as the first).
            var weights = skin.sharedMesh.boneWeights;
            var skinBones = skin.bones;
            var segmentOf = new int[points.Count];
            var boneSegment = new Dictionary<Transform, int>();
            foreach (var pair in remap)
            {
                var segment = 0;
                if (pair.Key < weights.Length && weights[pair.Key].boneIndex0 < skinBones.Length)
                {
                    var bone = skinBones[weights[pair.Key].boneIndex0];
                    if (bone != null && !boneSegment.TryGetValue(bone, out segment))
                    {
                        segment = 0;
                        for (var t = bone; t != null; t = t.parent)
                        {
                            var at = IndexOf(bones, t);
                            if (at >= 0)
                            {
                                segment = at;
                                break;
                            }
                        }
                        boneSegment[bone] = segment;
                    }
                }
                segmentOf[pair.Value] = segment;
            }

            var root = new GameObject("Severed limb");
            var layer = GameLayers.SeveredLimb;
            if (layer >= 0) root.layer = layer;
            root.transform.SetPositionAndRotation(bones[0].position, bones[0].rotation);

            // The segments: each bone's own body, nested as the bones are (a ragdoll's hierarchy).
            var segments = new Transform[count];
            var bodies = new Rigidbody[count];
            var totalLength = 0f;
            for (var i = 0; i + 1 < count; i++) totalLength += Vector3.Distance(bones[i].position, bones[i + 1].position);
            for (var i = 0; i < count; i++)
            {
                var segment = i == 0 ? root : new GameObject("Segment " + bones[i].name);
                if (i > 0)
                {
                    if (layer >= 0) segment.layer = layer;
                    segment.transform.SetParent(segments[i - 1], worldPositionStays: false);
                    segment.transform.SetPositionAndRotation(bones[i].position, bones[i].rotation);
                }
                segments[i] = segment.transform;
            }

            // A box for each bone fitted to its part of the mesh in the bone's own axes (the middle 90% of it each
            // way, so a stray spike doesn't hold the limb up off the floor): a capsule of the mesh's average
            // thickness sat inside the brute's spiky plates in places and stood out of them in others.
            var volume = 0f;
            var colliders = new Collider[count];
            var own = new List<Vector3>();
            for (var i = 0; i < count; i++)
            {
                own.Clear();
                for (var v = 0; v < points.Count; v++)
                    if (segmentOf[v] == i) own.Add(segments[i].InverseTransformPoint(points[v]));
                Vector3 min, max;
                if (own.Count >= 4)
                {
                    min = new Vector3(Percentile(own, 0, Trim), Percentile(own, 1, Trim), Percentile(own, 2, Trim));
                    max = new Vector3(Percentile(own, 0, 1f - Trim), Percentile(own, 1, 1f - Trim), Percentile(own, 2, 1f - Trim));
                }
                else
                {
                    // Too little of the mesh on it: a thin box along the bone.
                    var to = i + 1 < count ? segments[i].InverseTransformPoint(bones[i + 1].position) : Vector3.zero;
                    min = Vector3.Min(Vector3.zero, to) - Vector3.one * 0.04f;
                    max = Vector3.Max(Vector3.zero, to) + Vector3.one * 0.04f;
                }
                var box = segments[i].gameObject.AddComponent<BoxCollider>();
                box.center = (min + max) * 0.5f;
                box.size = Vector3.Max(max - min, Vector3.one * MinBoxSize);
                colliders[i] = box;
                volume += box.size.x * box.size.y * box.size.z * 0.6f;
                var body = segments[i].gameObject.AddComponent<Rigidbody>();
                body.linearDamping = 0.1f;
                body.angularDamping = 2f;
                body.solverIterations = 16;
                body.solverVelocityIterations = 4;
                body.maxDepenetrationVelocity = 2f;
                // Settled to a twitch, it sleeps rather than shivering on the floor.
                body.sleepThreshold = SleepEnergy;
                body.interpolation = RigidbodyInterpolation.Interpolate;
                body.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
                bodies[i] = body;
            }
            // The limb's own pieces overlap at the joints: pushing each other apart they never settled.
            for (var a = 0; a < count; a++)
                for (var b = a + 1; b < count; b++)
                    Physics.IgnoreCollision(colliders[a], colliders[b]);
            var mass = Mathf.Clamp(volume * 1000f, 5f, 200f);
            for (var i = 0; i < count; i++)
            {
                var share = i + 1 < count && totalLength > 1e-3f
                    ? Vector3.Distance(bones[i].position, bones[i + 1].position) / totalLength
                    : 1f / count;
                bodies[i].mass = Mathf.Max(1f, mass * Mathf.Clamp(share, 0.1f, 1f));
                if (i == 0) continue;
                var joint = segments[i].gameObject.AddComponent<CharacterJoint>();
                joint.connectedBody = bodies[i - 1];
                joint.anchor = Vector3.zero;
                joint.lowTwistLimit = new SoftJointLimit { limit = -TwistLimit };
                joint.highTwistLimit = new SoftJointLimit { limit = TwistLimit };
                joint.swing1Limit = new SoftJointLimit { limit = SwingLimit };
                joint.swing2Limit = new SoftJointLimit { limit = SwingLimit };
                joint.enableProjection = true;
            }

            // The mesh, skinned to the segments as they are now.
            var local = new Vector3[points.Count];
            var localNormals = new Vector3[points.Count];
            var toRoot = root.transform.worldToLocalMatrix;
            var boneWeights = new BoneWeight[points.Count];
            for (var v = 0; v < points.Count; v++)
            {
                local[v] = toRoot.MultiplyPoint3x4(points[v]);
                localNormals[v] = toRoot.MultiplyVector(pointNormals[v]);
                boneWeights[v] = new BoneWeight { boneIndex0 = segmentOf[v], weight0 = 1f };
            }
            var bindposes = new Matrix4x4[count];
            for (var i = 0; i < count; i++) bindposes[i] = segments[i].worldToLocalMatrix * root.transform.localToWorldMatrix;
            var mesh = new Mesh { name = skin.sharedMesh.name + " limb " + submesh };
            mesh.SetVertices(local);
            mesh.SetNormals(localNormals);
            mesh.SetUVs(0, pointUvs);
            mesh.SetTriangles(newTriangles, 0);
            mesh.boneWeights = boneWeights;
            mesh.bindposes = bindposes;
            mesh.RecalculateBounds();

            var renderer = root.AddComponent<SkinnedMeshRenderer>();
            renderer.sharedMesh = mesh;
            renderer.bones = segments;
            renderer.rootBone = root.transform;
            renderer.updateWhenOffscreen = true;
            var materials = skin.sharedMaterials;
            renderer.sharedMaterial = submesh < materials.Length ? materials[submesh] : materials.Length > 0 ? materials[0] : null;

            var bounds = mesh.bounds;
            var stasis = root.AddComponent<DeadSpace.Gameplay.Combat.Stasis>();
            stasis.EffectOffset = bounds.center;
            stasis.EffectScale = Mathf.Clamp(bounds.size.magnitude * 0.5f, 0.5f, 1.5f);
            var prop = KinesisObject.Attach(root, canUseKinesis);

            var limb = root.AddComponent<SeveredLimb>();
            limb._prop = prop;
            limb._mesh = mesh;
            var push = away;
            push.y = 0f;
            if (push.sqrMagnitude < 1e-4f) push = Random.insideUnitSphere;
            push.y = 0f;
            var velocity = (push.normalized + Vector3.up * 0.5f) * CutSpeed;
            foreach (var body in bodies)
            {
                body.linearVelocity = velocity;
                body.angularVelocity = Random.insideUnitSphere * 2f;
            }
            return limb;
        }

        private static int IndexOf(IReadOnlyList<Transform> list, Transform t)
        {
            for (var i = 0; i < list.Count; i++)
                if (list[i] == t) return i;
            return -1;
        }

        private const float Trim = 0.05f, MinBoxSize = 0.06f;
        private const float SleepEnergy = 0.15f;

        /// <summary>
        /// It doesn't land on the enemy it came off: its body's capsule is moved without waking what rests on it,
        /// so a limb caught on the brute's shoulder hung in the air once the brute walked on.
        /// </summary>
        private void IgnoreOwner(Collider owner)
        {
            if (owner == null) return;
            foreach (var c in GetComponentsInChildren<Collider>()) Physics.IgnoreCollision(c, owner);
        }

        /// <summary>The value <paramref name="fraction"/> of the way through the points' coordinate on one axis.</summary>
        private static float Percentile(List<Vector3> points, int axis, float fraction)
        {
            var values = new float[points.Count];
            for (var i = 0; i < values.Length; i++) values[i] = points[i][axis];
            System.Array.Sort(values);
            return values[Mathf.Clamp(Mathf.RoundToInt(fraction * (values.Length - 1)), 0, values.Length - 1)];
        }


        private void Update()
        {
            // GameObjectLimb::onUpdate: a hit sack goes up on the update after.
            if (_armed && !_exploded)
            {
                Explode();
                return;
            }
            if (_prop != null && _prop.IsHeld) return;
            _untouched += Time.deltaTime;
            if (_untouched >= (IsExplosive ? ExplosiveLifetime : Lifetime)) Destroy(gameObject);
        }

        private void OnDestroy()
        {
            if (_mesh != null) Destroy(_mesh);
        }
    }
}
