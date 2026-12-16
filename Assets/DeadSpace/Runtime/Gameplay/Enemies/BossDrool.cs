using UnityEngine;

namespace DeadSpace.Gameplay.Enemies
{
    /// <summary>
    /// The strand of drool hanging from the boss's jaw (boss.m3g's own little skeleton J_drool_01..03, skinned mesh
    /// "drool"; GameObjectBoss::init and onUpdate). Its top joint takes the lower jaw's place every frame
    /// (Model::matchNodeTransform). The two below it are cut loose from it and trail it: each sits 2 m and 4 m
    /// straight below where the top joint was (NodeLagFilter offsets (0, -2, 0) and (0, -4, 0)), smoothed through a
    /// lag of 280 ms and 560 ms, in the model's own frame, so the strand swings after the head. The lag is
    /// SignalFilter's smoothstep FIR: every 30 ms the top joint's place joins a short history averaged with
    /// bell-shaped weights, the result eased between steps. Its texture runs down it once every 1.5 s (TexAnim).
    /// <para>
    /// The joints point down the strand, each at the one below it, rather than copying the jaw's turn as the
    /// original's NodeLagSampler does: the posed jaw here is tilted nearly upside down against the strand's bind
    /// pose, which hung the strand upward into the mouth, and joints each turned their own way kinked it.
    /// </para>
    /// </summary>
    [DefaultExecutionOrder(100)]
    public sealed class BossDrool : MonoBehaviour
    {
        private const int MiddleLagMs = 280, EndLagMs = 560;
        private const float MiddleDrop = 2f, EndDrop = 4f;
        private const float TexturePeriod = 1.5f;
        private static readonly int BaseMapST = Shader.PropertyToID("_BaseMap_ST");

        private Transform _jaw, _top, _middle, _end;
        private Renderer _renderer;
        private MaterialPropertyBlock _block;
        private Vector4 _st = new(1f, 1f, 0f, 0f);
        private SmoothstepFir _middleLag, _endLag;
        private float _textureClock;
        private DeadSpace.Animation.CharacterAnimator _animator;

        public static BossDrool Attach(GameObject owner, Transform modelRoot)
        {
            Transform jaw = null, top = null, middle = null, end = null;
            foreach (var t in modelRoot.GetComponentsInChildren<Transform>(true))
                switch (t.name)
                {
                    case "J_jaw_lower": jaw = t; break;
                    case "J_drool_01": top = t; break;
                    case "J_drool_02": middle = t; break;
                    case "J_drool_03": end = t; break;
                }
            if (jaw == null || top == null || middle == null || end == null) return null;
            Renderer renderer = null;
            foreach (var r in modelRoot.GetComponentsInChildren<Renderer>(true))
                foreach (var m in r.sharedMaterials)
                    if (m != null && m.name.StartsWith("drool", System.StringComparison.Ordinal)) renderer = r;
            var drool = owner.AddComponent<BossDrool>();
            drool._jaw = jaw;
            drool._top = top;
            drool._middle = middle;
            drool._end = end;
            drool._renderer = renderer;
            foreach (var m in renderer != null ? renderer.sharedMaterials : System.Array.Empty<Material>())
                if (m != null && m.name.StartsWith("drool", System.StringComparison.Ordinal) && m.HasProperty(BaseMapST))
                    drool._st = m.GetVector(BaseMapST);
            // Cut loose from the top joint (Model::orphanNode), so each is placed on its own.
            middle.SetParent(top.parent, worldPositionStays: true);
            end.SetParent(top.parent, worldPositionStays: true);
            return drool;
        }

        private void LateUpdate()
        {
            if (_jaw == null) return;
            var dt = Time.deltaTime;
            _top.position = _jaw.position;

            // In the model's frame (the parent the strand hangs in): the top joint's place goes through the lag
            // and the drops are added straight down that frame's own axis.
            var here = _top.localPosition;
            if (_middleLag == null)
            {
                _middleLag = new SmoothstepFir(MiddleLagMs, here);
                _endLag = new SmoothstepFir(EndLagMs, here);
            }
            _middle.localPosition = _middleLag.Update(here, dt) + new Vector3(0f, -MiddleDrop, 0f);
            _end.localPosition = _endLag.Update(here, dt) + new Vector3(0f, -EndDrop, 0f);

            // Each joint points at the one below it (the bind pose runs the strand down its joints' -Y), turned
            // from the model's own frame so the strand doesn't twist.
            var frame = _top.parent != null ? _top.parent.rotation : Quaternion.identity;
            var frameUp = frame * Vector3.up;
            _top.rotation = Quaternion.FromToRotation(frameUp, Hang(_top.position, _middle.position, frameUp)) * frame;
            _middle.rotation = Quaternion.FromToRotation(frameUp, Hang(_middle.position, _end.position, frameUp)) * frame;
            _end.rotation = _middle.rotation;

            if (_renderer == null) return;
            // Not during the boss's opening (its intro clip, the head reared right up): a strand hanging 4 m straight
            // down from the raised jaw looked wrong there. It shows once the fight starts.
            _animator ??= GetComponentInChildren<DeadSpace.Animation.CharacterAnimator>();
            var shown = _animator == null || _animator.CurrentClip != BossRig.Clips.Intro;
            if (_renderer.enabled != shown) _renderer.enabled = shown;
            _textureClock = (_textureClock + dt) % TexturePeriod;
            _block ??= new MaterialPropertyBlock();
            _renderer.GetPropertyBlock(_block);
            // Running down the strand (TexAnim's translation grows with time). The other sign, with the import's
            // upright images, ran it up into the mouth.
            _st.w = _textureClock / TexturePeriod;
            _block.SetVector(BaseMapST, _st);
            _renderer.SetPropertyBlock(_block);
        }

        /// <summary>The way up the strand at a joint: from the joint below towards it.</summary>
        private static Vector3 Hang(Vector3 joint, Vector3 below, Vector3 fallback)
        {
            var up = joint - below;
            return up.sqrMagnitude > 1e-6f ? up.normalized : fallback;
        }
    }

    /// <summary>
    /// SignalFilter type 0 (initSmoothstepFIR, doFilterStep, getFilteredValue) on a point: every 30 ms the input
    /// joins a history of n samples (the window over 30 ms, at least 4, made even) weighted by a mirrored smoothstep
    /// bell (3x^2 - 2x^3 rising over the first half, normalised to 1). Between steps the output eases from the last
    /// result to the newest.
    /// </summary>
    internal sealed class SmoothstepFir
    {
        private const float StepMs = 30f;

        private readonly float[] _weights;
        private readonly Vector3[] _history;
        private int _index;
        private Vector3 _previous, _current;
        private float _clockMs;

        public SmoothstepFir(int windowMs, Vector3 start)
        {
            var taps = (int)(windowMs / StepMs);
            if (taps < 3) taps = 4;
            else if ((taps & 1) != 0) taps++;
            _weights = new float[taps];
            var sum = 0f;
            for (var i = 0; i < taps / 2; i++)
            {
                var x = i * (2f / taps);
                var w = 3f * x * x - 2f * x * x * x;
                _weights[i] = _weights[taps - 1 - i] = w;
                sum += w + w;
            }
            for (var i = 0; i < taps; i++) _weights[i] /= sum;
            _history = new Vector3[taps];
            for (var i = 0; i < taps; i++) _history[i] = start;
            _previous = _current = start;
        }

        public Vector3 Update(Vector3 input, float dt)
        {
            for (_clockMs += dt * 1000f; _clockMs >= StepMs; _clockMs -= StepMs)
            {
                _previous = _current;
                _history[_index] = input;
                var sum = Vector3.zero;
                for (var k = 0; k < _weights.Length; k++) sum += _weights[k] * _history[(k + _index) % _history.Length];
                _current = sum;
                _index = (_index - 1 + _history.Length) % _history.Length;
            }
            return Vector3.LerpUnclamped(_previous, _current, _clockMs / StepMs);
        }
    }
}