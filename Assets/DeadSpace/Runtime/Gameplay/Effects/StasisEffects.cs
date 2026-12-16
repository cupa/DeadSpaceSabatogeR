using System.Collections.Generic;
using System.Linq;
using DeadSpace.Audio;
using DeadSpace.Formats.M3g;
using DeadSpace.Gameplay.Combat;
using DeadSpace.Gameplay.Level;
using DeadSpace.Gameplay.Weapons;
using DeadSpace.Import;
using UnityEngine;

namespace DeadSpace.Gameplay.Effects
{
    /// <summary>
    /// Stasis visuals: the blast (fx_stasis) and the crackling cloud that hangs over anything in stasis
    /// (fx_stasis_cloud playing fx_stasis_cloud_loop, turned to the camera, GameObject::applyStasisEffect).
    /// The object itself is drawn through the stasis fog (GameWorld+0x338): colour Tweaks 0x128 (#008080),
    /// linear from -1000 to 1000 (0x12c), which at any sensible distance mixes in about half of the teal.
    /// GameObject::updateStasisEffect hangs the cloud 1 m from the object's stasis point toward the camera and
    /// fades it in over the first half second of the stasis and out over the last.
    /// </summary>
    public sealed class StasisEffects : MonoBehaviour
    {
        private const string BlastFile = "models/fx_stasis.m3g";
        private const string CloudFile = "models/fx_stasis_cloud.m3g";
        private const string CloudLoop = "fx_stasis_cloud_loop";
        private const float CloudTowardCamera = 1f;
        private const float CloudFadeSeconds = 0.5f;
        private static readonly int BaseColor = Shader.PropertyToID("_BaseColor");

        private GameAssets _assets;
        private SoundPlayer _sounds;
        private readonly Dictionary<Stasis, Cloud> _clouds = new();
        private static readonly int FogColor = Shader.PropertyToID("_FogColor");
        private static readonly Color StasisFog = new(0f, 128f / 255f, 128f / 255f, 0.5f);
        private MaterialPropertyBlock _block;

        private sealed class Cloud
        {
            public Stasis Target;
            public GameObject Root;
            public List<NodeTrackPlayer> Tracks;
            public float StartMs, LengthMs, Time;
            public float Elapsed;
            public Renderer[] Renderers;
            public Color[] Colors;
        }

        public void Initialize(GameAssets assets, SoundPlayer sounds)
        {
            _assets = assets;
            _sounds = sounds;
            Stasis.Changed += OnStasisChanged;
        }

        private void OnDestroy() => Stasis.Changed -= OnStasisChanged;

        /// <summary>Fires a stasis blast from <paramref name="origin"/>.</summary>
        public void Fire(Vector3 origin, Vector3 direction, float stasisSeconds, int mask)
        {
            var blast = new GameObject("StasisBlast");
            blast.transform.position = origin;
            Transform spin = null;
            var file = _assets.Models.Get(BlastFile);
            var root = file?.Roots.OfType<M3gNode>().FirstOrDefault(n => n.Parent == null);
            if (root != null)
            {
                var holder = new GameObject("Model").transform;
                holder.SetParent(blast.transform, false);
                spin = _assets.ModelBuilder.Build(root, BlastFile, holder).Root.transform;
            }
            blast.AddComponent<StasisProjectile>().Launch(direction, stasisSeconds, mask, _sounds, spin);
        }

        private void OnStasisChanged(Stasis target, bool on)
        {
            Tint(target, on);
            if (!on)
            {
                if (_clouds.Remove(target, out var old) && old.Root != null) Destroy(old.Root);
                return;
            }
            if (_clouds.ContainsKey(target)) return;
            var file = _assets.Models.Get(CloudFile);
            var root = file?.Roots.OfType<M3gNode>().FirstOrDefault(n => n.Parent == null);
            if (root == null) return;

            var holder = new GameObject("StasisCloud");
            holder.transform.SetParent(target.transform, false);
            holder.transform.localPosition = target.EffectOffset;
            holder.transform.localScale = Vector3.one * target.EffectScale;
            var facing = holder.AddComponent<CameraFacing>();
            facing.Anchor = target.transform;
            facing.AnchorOffset = target.EffectOffset;
            facing.TowardCamera = CloudTowardCamera;
            var model = _assets.ModelBuilder.Build(root, CloudFile, holder.transform);

            var cloud = new Cloud { Target = target, Root = holder, Tracks = new List<NodeTrackPlayer>() };
            cloud.Renderers = holder.GetComponentsInChildren<Renderer>(includeInactive: true);
            cloud.Colors = new Color[cloud.Renderers.Length];
            for (var i = 0; i < cloud.Renderers.Length; i++)
            {
                var material = cloud.Renderers[i].sharedMaterial;
                cloud.Colors[i] = material != null && material.HasProperty(BaseColor) ? material.GetColor(BaseColor) : Color.white;
            }
            foreach (var o in file.Objects)
                if (o is M3gNode node && node.AnimationTracks.Count > 0 && model[node] is { } t)
                    cloud.Tracks.Add(new NodeTrackPlayer(t, node.AnimationTracks));
            var definitions = _assets.Animations.Get(CloudFile);
            if (definitions != null && definitions.TryGet(CloudLoop, out var loop))
            {
                cloud.StartMs = loop.StartTime * 1000f;
                cloud.LengthMs = loop.Duration * 1000f;
            }
            else cloud.LengthMs = cloud.Tracks.Count > 0 ? cloud.Tracks.Max(p => p.Duration) : 1000f;
            _clouds[target] = cloud;
        }

        /// <summary>Turns the stasis fog on or off for everything the target draws (its cloud excepted).</summary>
        private void Tint(Stasis target, bool on)
        {
            if (target == null) return;
            _block ??= new MaterialPropertyBlock();
            _clouds.TryGetValue(target, out var cloud);
            foreach (var r in target.GetComponentsInChildren<Renderer>(includeInactive: true))
            {
                if (cloud?.Root != null && r.transform.IsChildOf(cloud.Root.transform)) continue;
                if (IsPickupItem(r)) continue;
                r.GetPropertyBlock(_block);
                _block.SetColor(FogColor, on ? StasisFog : Color.clear);
                r.SetPropertyBlock(_block);
            }
        }

        /// <summary>
        /// The item a box holds (Pickup on the box): in the original it is an object of its own, spawned when the
        /// box breaks and never in the box's stasis. Its additive glow cards, fogged, showed as teal squares.
        /// </summary>
        private static bool IsPickupItem(Renderer r)
        {
            var pickup = r.GetComponentInParent<Pickup>(includeInactive: true);
            return pickup != null && pickup.Visual != null && r.transform.IsChildOf(pickup.Visual);
        }

        private void Update()
        {
            foreach (var cloud in _clouds.Values)
            {
                if (cloud.Root == null) continue;
                cloud.Elapsed += Time.deltaTime;
                Fade(cloud, Mathf.Clamp01(Mathf.Min(cloud.Elapsed, cloud.Target != null ? cloud.Target.Remaining : 0f) / CloudFadeSeconds));
                if (cloud.LengthMs <= 0f) continue;
                cloud.Time = (cloud.Time + Time.deltaTime * 1000f) % cloud.LengthMs;
                foreach (var track in cloud.Tracks) track.Apply(cloud.StartMs + cloud.Time);
            }
        }

        /// <summary>Model::setAlphaFactor on the cloud.</summary>
        private void Fade(Cloud cloud, float alpha)
        {
            _block ??= new MaterialPropertyBlock();
            for (var i = 0; i < cloud.Renderers.Length; i++)
            {
                var r = cloud.Renderers[i];
                if (r == null) continue;
                r.GetPropertyBlock(_block);
                var c = cloud.Colors[i];
                c.a *= alpha;
                _block.SetColor(BaseColor, c);
                r.SetPropertyBlock(_block);
            }
        }
    }
}
