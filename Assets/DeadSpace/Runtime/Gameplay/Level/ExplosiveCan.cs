using DeadSpace.Audio;
using DeadSpace.Gameplay.Combat;
using DeadSpace.Gameplay.Effects;
using UnityEngine;

namespace DeadSpace.Gameplay.Level
{
    /// <summary>
    /// An explosive can (intobj_explode_can, GameWorld's "explosive", GameObjectExplosive): a prop kinesis can lift
    /// that goes off when anything hits it but a stomp (onHit) or when it is thrown into something hard (onBreak).
    /// It goes off on its next update (reallyExplode): a 2.5 m blast of 100 (Tweaks 0xda8, 0xdac) through
    /// <see cref="RangeHit"/>, the explosion_41 effect and the props explosion sound, and it is gone for good.
    /// </summary>
    public sealed class ExplosiveCan : MonoBehaviour, IDamageable
    {
        private const float BlastRadius = 2.5f;
        private const float BlastDamage = 100f;
        private const string ExplosionSound = "deadspace/props/explosion";

        private SoundPlayer _sounds;
        private ParticleEffects _effects;
        private KinesisObject _prop;
        private bool _primed, _gone;

        public static ExplosiveCan Make(GameObject actor, SoundPlayer sounds, ParticleEffects effects)
        {
            var prop = KinesisObject.Make(actor);
            if (prop == null) return null;
            prop.Sounds = sounds;
            var can = actor.AddComponent<ExplosiveCan>();
            can._sounds = sounds;
            can._effects = effects;
            can._prop = prop;
            // GameObjectTelekinesable::contactProcessed: thrown, a breakable prop breaks at the first thing it touches,
            // however softly, and for an explosive can that is going off (GameObjectExplosive::onBreak).
            prop.ThrownContact += can.Prime;
            return can;
        }

        /// <summary>
        /// Isaac shot a can that had not yet gone off (GameObjectExplosive::onHit tells Survival's combo: a hit from
        /// the player that is not a blast).
        /// </summary>
        public static event System.Action ShotByPlayer;

        public void TakeHit(in HitInfo hit)
        {
            if (hit.Source == DamageSource.Stomp) return;
            if (!_gone && IsPlayerWeapon(hit.Source)) ShotByPlayer?.Invoke();
            Prime();
        }

        private static bool IsPlayerWeapon(DamageSource source) => source is DamageSource.PlasmaCutter or DamageSource.Ripper
            or DamageSource.LineGun or DamageSource.Corer or DamageSource.Saw or DamageSource.PulseRifle;

        private void Prime()
        {
            if (!_gone) _primed = true;
        }

        private void Update()
        {
            if (!_primed || _gone) return;
            _gone = true;
            var centre = _prop != null && _prop.Body != null ? _prop.Body.worldCenterOfMass : transform.position;
            if (_prop != null)
            {
                _prop.ThrownContact -= Prime;
                _prop.Retire();
            }
            _sounds?.Play(ExplosionSound, centre, priority: true);
            _effects?.Play(ParticleEffects.Explosion, centre, Vector3.up);
            RangeHit.Explode(centre, BlastRadius, BlastDamage, DamageSource.ExplosiveCan, GameLayers.EnemyObstacleMask, this,
                p => _effects?.Play(ParticleEffects.BloodSpatter, p, Vector3.up));
            foreach (var r in GetComponentsInChildren<Renderer>()) r.enabled = false;
            Destroy(gameObject, 0.1f);
        }
    }
}
