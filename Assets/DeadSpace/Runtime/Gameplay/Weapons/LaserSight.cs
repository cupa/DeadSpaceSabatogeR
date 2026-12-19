using UnityEngine;

namespace DeadSpace.Gameplay.Weapons
{
    /// <summary>
    /// The weapon's laser sight: one beam per sight origin, running parallel towards the aim point for the weapon's
    /// range. Like Weapon::updateBeamBuffers it tests nothing in the world, so a wall doesn't stop it. Shown while
    /// aiming; doubles as the crosshair (no screen reticle needed).
    /// Drawn like Weapon::initBeamBuffers: 0.1 m wide strips of the aiming-beam texture's lower half, added on
    /// in teal (32, 160, 160), fading from full at the muzzle to a quarter at the far end.
    /// </summary>
    [RequireComponent(typeof(Weapon))]
    [DefaultExecutionOrder(100)] // after animation and aim pitch have posed the weapon
    public sealed class LaserSight : MonoBehaviour
    {
        [SerializeField] private float width = 0.1f;
        [SerializeField] private Color color = new(32f / 255f, 160f / 255f, 160f / 255f, 1f);
        [SerializeField] private float farAlpha = 0.25f;
        private static readonly int BaseMapST = Shader.PropertyToID("_BaseMap_ST");
        private const int BeamLayer = 50;
        private const float MinAimDistance = 1.5f;

        private Weapon _weapon;
        private LineRenderer[] _beams;

        public bool Visible { get; set; }

        public void Initialize(Material material, int hitMask)
        {
            _weapon = GetComponent<Weapon>();
            _beams = new LineRenderer[_weapon.Sights.Count];
            // The beam strip is the texture's lower half (v 0.5..1); the line's v runs 0..1 across its width.
            var beamMaterial = new Material(material) { name = material.name + " (laser sight)" };
            beamMaterial.SetVector(BaseMapST, new Vector4(1f, 0.5f, 0f, 0.5f));
            // Weapon::initBeamBuffers puts the beams on appearance layer 50, after the level's own blended layers
            // (the tram platform's grime would otherwise be laid over them).
            beamMaterial.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent + BeamLayer;
            var far = color;
            far.a *= farAlpha;
            for (var i = 0; i < _beams.Length; i++)
            {
                var line = new GameObject("LaserSight").AddComponent<LineRenderer>();
                line.transform.SetParent(transform, worldPositionStays: false);
                line.sharedMaterial = beamMaterial;
                line.useWorldSpace = true;
                line.positionCount = 2;
                line.widthMultiplier = width;
                line.startColor = color;
                line.endColor = far;
                line.textureMode = LineTextureMode.Stretch;
                line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                line.receiveShadows = false;
                line.enabled = false;
                _beams[i] = line;
            }
        }

        private void LateUpdate()
        {
            if (_beams == null) return;
            var center = _weapon.Sights[_weapon.Sights.Count / 2].position;
            // Up against a wall the aim point is at or behind the muzzle: the beams keep to the view's direction
            // instead of turning back.
            var toAim = _weapon.AimPoint - center;
            var direction = Vector3.Dot(toAim, _weapon.AimDirection) > MinAimDistance ? toAim.normalized : _weapon.AimDirection;
            var range = _weapon.Definition.Range;

            // The line gun's alt fire aims with a single beam, the middle one.
            var single = _weapon.AltMode && _weapon.Definition.AltModeSingleSight;
            var middle = _beams.Length / 2;
            for (var i = 0; i < _beams.Length; i++)
            {
                var beam = _beams[i];
                beam.enabled = Visible && (!single || i == middle);
                if (!beam.enabled) continue;

                var origin = _weapon.Sights[i].position;
                beam.SetPosition(0, origin);
                beam.SetPosition(1, origin + direction * range);
            }
        }
    }
}
