using DeadSpace.Formats.Binx;
using DeadSpace.Gameplay.Player;
using UnityEngine;

namespace DeadSpace.Gameplay.Weapons
{
    /// <summary>
    /// The weapon model's own clips (Weapon::setAnim on its AnimPlayer3D): down at the side it holds
    /// AC_DISARMED_IDLE; raised it plays AC_ACTIVATE into AC_ARMED_IDLE and AC_DEACTIVATE on the way back; each
    /// shot plays AC_FIRE and a reload AC_RELOAD, stretched over the reload. Alt modes have their own variants
    /// (_SECONDARY, the ripper's AC_RELOAD_ALT, the corer's _BURST / _BEAM), and the line gun's primary clips come in
    /// a version per WID node taken (_L2.._L4, its fins open wider: WeaponLineGun::stateTransition / onRaise /
    /// onLower / onTilt pick by the width level). The clips carry everything that moves
    /// on the gun besides Isaac's hand: the muzzle flares (visibility, scale, alpha and texture scrolling), the
    /// clip coming out, the line gun's fins, the ripper's blade and sparks, the corer's barrels.
    /// </summary>
    public sealed class WeaponAnimator : MonoBehaviour
    {
        private Weapon _weapon;
        private AnimationDefinitions _clips;
        private float _msPerFrame;
        private AnimationDefinition _clip;
        private float _seconds, _speed = 1f;
        private bool _armed, _alt;

        /// <summary>The clip playing (for checks).</summary>
        public string CurrentClip => _clip?.Name;

        /// <summary>How far into the clip it is posed, never past its end.</summary>
        public float ClipSeconds => _clip == null ? 0f : Mathf.Clamp(_seconds, 0f, Mathf.Max(0f, _clip.Duration));

        public void Initialize(Weapon weapon, AnimationDefinitions clips, ModelTimelineTracks tracks)
        {
            _weapon = weapon;
            _clips = clips;
            _msPerFrame = 1000f / Mathf.Max(1f, clips.Fps);
            // A clip holds within its own frames: a one-frame clip (the pulse rifle's AC_DISARMED_IDLE, 0-0) stays on
            // its frame however long it plays, rather than running on into the next clips' frames (its vent flame
            // and brass, which then flickered beside the lowered gun).
            tracks.Initialize(() => _clip == null ? null : _clip.StartFrame * _msPerFrame + ClipSeconds * 1000f);
            weapon.Fired += OnFired;
            weapon.ReloadStarted += OnReload;
            if (weapon.PulseRifle != null)
            {
                // WeaponBurstRifle: FLAME_VENT when it overheats, FLAME_COOL_DOWN when it has cooled.
                weapon.PulseRifle.Vented += () => Play(Pick("AC_FLAME_VENT"));
                weapon.PulseRifle.CooledDown += () => Play(Pick("AC_FLAME_COOL_DOWN"));
            }
            _alt = weapon.AltMode;
            Play(Idle(false, _alt));
        }

        private void OnDestroy()
        {
            if (_weapon == null) return;
            _weapon.Fired -= OnFired;
            _weapon.ReloadStarted -= OnReload;
        }

        private bool Aiming => _weapon.Sight != null && _weapon.Sight.Visible;

        private void OnFired()
        {
            if (_weapon.PulseRifle != null && _clip?.Name == "AC_FIRE") return;
            _armed = true;
            _alt = _weapon.AltMode;
            Play(_alt ? Pick("AC_FIRE_SECONDARY", "AC_FIRE_BEAM", "AC_FIRE") : Pick("AC_FIRE", "AC_FIRE_BURST"));
        }

        private void OnReload(float seconds)
        {
            _alt = _weapon.AltMode;
            var clip = !Aiming && _clips.TryGet("AC_RELOAD_DISARMED", out var disarmed) ? disarmed
                : _alt ? Pick("AC_RELOAD_SECONDARY", "AC_RELOAD_ALT", "AC_RELOAD") : Pick("AC_RELOAD");
            _armed = clip?.Name != "AC_RELOAD_DISARMED" && _armed;
            Play(clip, clip != null && seconds > 0f ? clip.Duration / seconds : 1f);
        }

        private void Update()
        {
            if (_clip == null) return;
            _seconds += Time.deltaTime * _speed;
            // The pulse rifle's looping fire clip runs while the stream does, its vent while it is overheated.
            var rifle = _weapon.PulseRifle;
            if (rifle != null && ((_clip.Name == "AC_FIRE" && !rifle.IsFiring) || (_clip.Name == "AC_FLAME_VENT" && !rifle.Busy)))
            {
                Play(Idle(Aiming, false));
                return;
            }
            if (rifle != null && (_clip.Name == "AC_FIRE" || _clip.Name == "AC_FLAME_VENT"))
            {
                if (_clip.Duration > 0f) _seconds = Mathf.Repeat(_seconds, _clip.Duration);
                return;
            }
            if (_clip.Loops || _clip.Duration <= 0f)
            {
                if (_clip.Duration > 0f) _seconds = Mathf.Repeat(_seconds, _clip.Duration);
                if (_weapon.IsReloading) return;
                Settle();
                return;
            }
            if (_seconds < _clip.Duration) return;
            _seconds = _clip.Duration;
            // The corer's beam keeps its hold loop going for as long as the beam is out.
            if (_clip.Name == "AC_FIRE_BEAM" && _weapon.IsBusy && _clips.TryGet("AC_FIRE_BEAM_HOLD", out var hold))
            {
                Play(hold);
                return;
            }
            if (_clip.Name == "AC_FIRE_BEAM_HOLD" && _weapon.IsBusy) return;
            Settle(finished: true);
        }

        /// <summary>Moves toward where the gun should be (raised or lowered, alt or not) once a clip is done.</summary>
        private void Settle(bool finished = false)
        {
            var armed = Aiming;
            var alt = _weapon.AltMode;
            if (armed == _armed && alt == _alt)
            {
                if (finished || !_clip.Loops) Play(Idle(armed, alt));
                return;
            }
            AnimationDefinition move;
            if (armed && !_armed) move = alt ? Pick("AC_ACTIVATE_SECONDARY", "AC_ACTIVATE_BEAM") : Pick("AC_ACTIVATE", "AC_ACTIVATE_BURST");
            else if (!armed && _armed) move = _alt ? Pick("AC_DEACTIVATE_SECONDARY", "AC_DEACTIVATE") : Pick("AC_DEACTIVATE");
            // The ripper has no clips between modes: WeaponRipper::stateTransition 5 closes the blade housing
            // (DEACTIVATE) going to alt mode and opens it (ACTIVATE) back to the spinning blade.
            else if (_weapon.Definition.Kind == WeaponKind.Ripper) move = alt ? Pick("AC_DEACTIVATE") : Pick("AC_ACTIVATE");
            else move = alt ? Pick("AC_ACTIVATE_SECONDARY_FROM_PRIMARY", "AC_ACTIVATE_BEAM") : Pick("AC_ACTIVATE_FROM_SECONDARY", "AC_ACTIVATE_BURST");
            _armed = armed;
            _alt = alt;
            if (move != null) Play(move);
            else Play(Idle(armed, alt));
        }

        private AnimationDefinition Idle(bool armed, bool alt) =>
            !armed ? Pick("AC_DISARMED_IDLE")
            : alt ? Pick("AC_ARMED_IDLE_SECONDARY", "AC_ARMED_IDLE_BEAM", "AC_ARMED_IDLE", "AC_DISARMED_IDLE")
            : Pick("AC_ARMED_IDLE", "AC_ARMED_IDLE_BURST", "AC_DISARMED_IDLE");

        private AnimationDefinition Pick(params string[] names)
        {
            var level = _weapon.Stats.WidthLevel;
            foreach (var name in names)
            {
                if (level > 0 && _clips.TryGet(name + "_L" + (level + 1), out var widened)) return widened;
                if (_clips.TryGet(name, out var clip)) return clip;
            }
            return null;
        }

        private void Play(AnimationDefinition clip, float speed = 1f)
        {
            if (clip == null) return;
            _clip = clip;
            _seconds = 0f;
            _speed = speed;
        }
    }
}
