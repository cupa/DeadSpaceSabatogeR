namespace DeadSpace.Gameplay.Weapons
{
    /// <summary>How a weapon's shots work.</summary>
    public enum WeaponKind
    {
        /// <summary>Three bolts along the sight lines, landing at once (WeaponPlasmaCutter).</summary>
        PlasmaCutter,
        /// <summary>A spinning blade held out on the aim line, or thrown in alt mode (WeaponRipper).</summary>
        Ripper,
        /// <summary>A wide line of energy flying out, or a mine in alt mode (WeaponLineGun).</summary>
        LineGun,
        /// <summary>A stream of rounds while Fire is held, heating up until it vents (WeaponBurstRifle, iOS only).</summary>
        BurstRifle,
        /// <summary>A slow core of energy, or a held beam in alt mode (WeaponCorer).</summary>
        Corer,
    }

    /// <summary>
    /// Static description of a weapon: its model, animation naming and base stats. Stat values are the
    /// original game's tuning (Tweaks, read by each weapon's getDamage/getFireSpeed/getAmmoPerClip/getReloadSpeed);
    /// per-upgrade increments are applied by <see cref="WeaponStats"/>.
    /// </summary>
    public sealed class WeaponDefinition
    {
        public string Id { get; init; }
        public WeaponKind Kind { get; init; }

        /// <summary>The weapon's slot (GameObjectPlayable::WeaponIndex): 1-5 select it.</summary>
        public int Slot { get; init; }

        /// <summary>Pickup item that gives the weapon, and the ammo item it fires.</summary>
        public string ItemType { get; init; }
        public string AmmoItem { get; init; }

        /// <summary>
        /// Rounds one inventory slot holds (Item::getInventoryQuantity, normal difficulty); the player carries one
        /// slot of each ammo plus one per capacity upgrade (Item::getInventoryMaxItemCount and its increment).
        /// </summary>
        public int AmmoPerSlot { get; init; }

        /// <summary>Weapon model file in the game data.</summary>
        public string ModelFile { get; init; }

        /// <summary>Node attached to the player's hand.</summary>
        public string AttachNode { get; init; }

        /// <summary>Suffix used by the player's weapon animations, e.g. "PLASMACUTTER" in AC_FIRE_PLASMACUTTER.</summary>
        public string AnimationSuffix { get; init; }

        /// <summary>Isaac's firing clips (actions completed with the suffix): primary and alt mode.</summary>
        public string FireAction { get; init; } = "FIRE";
        public string AltFireAction { get; init; } = "FIRE";

        /// <summary>Laser sight origins, in order across the sight line.</summary>
        public string[] SightLocators { get; init; }

        /// <summary>
        /// In alt mode the sight is one beam, from the middle of <see cref="SightLocators"/> (the line gun's mine
        /// shot: WeaponLineGun::getAltFireQuadOffset draws its aiming quad alone in place of the primary's spread).
        /// </summary>
        public bool AltModeSingleSight { get; init; }

        /// <summary>Node at the start of the barrel; with the centre sight it gives the barrel direction.</summary>
        public string BarrelStart { get; init; }

        /// <summary>Node the ammo count's reload icon is centred on (locator_ammo_&lt;weapon&gt;).</summary>
        public string AmmoLocator { get; init; }

        /// <summary>Joint turned by alternate fire (null if the weapon has no alt orientation).</summary>
        public string AltRotateJoint { get; init; }

        /// <summary>Never needs ammo or reloading (the Heavy Pulse Rifle).</summary>
        public bool InfiniteAmmo { get; init; }

        /// <summary>Only in the iOS release's data: the weapon exists only when that data has its model.</summary>
        public bool IosOnly { get; init; }

        public float FireInterval { get; init; }
        public float FireIntervalPerUpgrade { get; init; }
        public int ClipSize { get; init; }
        public int ClipSizePerUpgrade { get; init; }
        public float Damage { get; init; }
        public float DamagePerUpgrade { get; init; }
        public float Range { get; init; }
        public float ReloadSpeed { get; init; }
        public float ReloadSpeedPerUpgrade { get; init; }

        /// <summary>Alt mode's damage where it differs (the thrown ripper blade, the line gun mine).</summary>
        public float AltDamage { get; init; }
        public float AltDamagePerUpgrade { get; init; }

        /// <summary>How long a held blade or beam lasts (seconds), per upgrade more, and how often it bites.</summary>
        public float Duration { get; init; }
        public float DurationPerUpgrade { get; init; }
        public float TickInterval { get; init; } = 0.2f;

        /// <summary>Flying shots (GameObjectProjectile +0x17c speed, +0x188 life).</summary>
        public float ProjectileSpeed { get; init; }
        public float ProjectileLife { get; init; }

        /// <summary>
        /// Cutting weapons do reduced damage when their cut line runs along the surface they hit:
        /// if |dot(cut axis, hit direction info)| ≥ threshold, damage is multiplied by the factor.
        /// </summary>
        public float CutAlignmentThreshold { get; init; }
        public float CutAlignmentDamageFactor { get; init; } = 1f;

        /// <summary>Sound events (sounds/soundBase.sb names).</summary>
        public string FireSound { get; init; }
        public string AltFireSound { get; init; }

        /// <summary>Played when a reload starts (may chain to further parts via the sound table).</summary>
        public string ReloadSound { get; init; }

        /// <summary>Played at the weapon model's "reload" trigger (the clip locking home).</summary>
        public string ReloadEndSound { get; init; }
    }

    /// <summary>Stats after upgrades (the bench upgrade levels for each stat).</summary>
    public readonly struct WeaponStats
    {
        public readonly float FireInterval;
        public readonly int ClipSize;
        public readonly float Damage;
        public readonly float AltDamage;
        public readonly float ReloadSpeed;
        public readonly float Duration;
        /// <summary>How much wider the line gun's line is than at the start (WID nodes).</summary>
        public readonly float WidthScale;

        /// <summary>The line gun's WID nodes taken (0-3): its fins open wider, on the gun's _L2.._L4 clips.</summary>
        public readonly int WidthLevel;

        // WeaponLineGun::onFire: the line is (1 + 0.1 per WID node) times the span between its end locators.
        private const float WidthPerUpgrade = 0.1f;

        public WeaponStats(WeaponDefinition d, int fireRateLevel, int capacityLevel, int damageLevel, int reloadLevel,
            int durationLevel = 0, int widthLevel = 0, int minesLevel = 0)
        {
            FireInterval = System.Math.Max(0.05f, d.FireInterval + d.FireIntervalPerUpgrade * fireRateLevel);
            ClipSize = d.ClipSize + d.ClipSizePerUpgrade * capacityLevel;
            Damage = d.Damage + d.DamagePerUpgrade * damageLevel;
            // The mine has its own upgrades (MIN nodes); a thrown ripper blade grows with the blade's damage.
            AltDamage = d.AltDamage + d.AltDamagePerUpgrade * (d.Kind == WeaponKind.LineGun ? minesLevel : damageLevel);
            ReloadSpeed = d.ReloadSpeed + d.ReloadSpeedPerUpgrade * reloadLevel;
            Duration = d.Duration + d.DurationPerUpgrade * durationLevel;
            WidthScale = 1f + WidthPerUpgrade * widthLevel;
            WidthLevel = widthLevel;
        }
    }

    public static class WeaponCatalog
    {
        public static readonly WeaponDefinition PlasmaCutter = new()
        {
            Id = "plasmacutter",
            Kind = WeaponKind.PlasmaCutter,
            Slot = 0,
            ItemType = "WEAPON_PLASMA_CUTTER",
            AmmoItem = "AMMO_PLASMA_CUTTER",
            AmmoPerSlot = 15,
            ModelFile = "models/plasmacutter.m3g",
            AttachNode = "plasmacutter_offsetgroup",
            AnimationSuffix = "PLASMACUTTER",
            SightLocators = new[] { "locator_beam_01", "locator_beam_02", "locator_beam_03" },
            AmmoLocator = "locator_ammo_plasmacutter",
            AltRotateJoint = "J_plasmacutter_rotate",
            BarrelStart = "J_plasmacutter_rotate",
            FireInterval = 0.5f,
            FireIntervalPerUpgrade = -0.25f,
            ClipSize = 10,
            ClipSizePerUpgrade = 2,
            Damage = 10f,
            DamagePerUpgrade = 2.5f,
            Range = 50f,
            ReloadSpeed = 1f,
            ReloadSpeedPerUpgrade = 0.15f,
            CutAlignmentThreshold = 0.4f,
            CutAlignmentDamageFactor = 0.3f,
            FireSound = "deadspace/plasma_cutter/fire",
            ReloadSound = "deadspace/plasma_cutter/reload_intro",
            ReloadEndSound = "deadspace/plasma_cutter/reload_release",
        };

        // WeaponRipper: one round runs the blade for 2.5 s (+1.5 s per capacity upgrade, Tweaks 0xa68/0xa6c), dragged
        // about 5 m out in front (RipperAction), biting 5 (+1) every 200 ms (0xa48/0xa4c, 0xa50). getRange: 10 m.
        // Alt mode throws it (GameObjectProjectileRipperBlade): 12 m/s for 2 s, 50 (+10) a bite (0xa54/0xa58).
        public static readonly WeaponDefinition Ripper = new()
        {
            Id = "ripper",
            Kind = WeaponKind.Ripper,
            Slot = 1,
            ItemType = "WEAPON_RIPPER",
            AmmoItem = "AMMO_RIPPER",
            AmmoPerSlot = 7,
            ModelFile = "models/ripper.m3g",
            AttachNode = "ripper_offsetgroup",
            AnimationSuffix = "RIPPER",
            AltFireAction = "FIRE_RIPPER_SECONDARY",
            SightLocators = new[] { "locator_beam_01" },
            AmmoLocator = "locator_ammo_ripper",
            BarrelStart = "J_rippermain",
            FireInterval = 1f,
            FireIntervalPerUpgrade = -0.25f,
            ClipSize = 8,
            ClipSizePerUpgrade = 2,
            Damage = 5f,
            DamagePerUpgrade = 1f,
            AltDamage = 50f,
            AltDamagePerUpgrade = 10f,
            Range = 10f,
            ReloadSpeed = 1f,
            ReloadSpeedPerUpgrade = 0.15f,
            Duration = 2.5f,
            DurationPerUpgrade = 1.5f,
            ProjectileSpeed = 12f,
            ProjectileLife = 2f,
            FireSound = "deadspace/ripper/fire",
            AltFireSound = "deadspace/ripper_blade/launch",
            ReloadSound = "deadspace/ripper/reload",
        };

        // WeaponLineGun: a line of energy as wide as the gun's fins (GameObjectProjectileLineGun, 8 m/s for 5 s,
        // 20 (+5) to everything it crosses); alt mode lobs a mine (GameObjectProjectileLineGunMine: 16 m/s under
        // gravity, armed after 0.75 s, 60 (+10) to everything within 4 m when it goes off).
        public static readonly WeaponDefinition LineGun = new()
        {
            Id = "linegun",
            Kind = WeaponKind.LineGun,
            Slot = 2,
            ItemType = "WEAPON_LINE_GUN",
            AmmoItem = "AMMO_LINE_GUN",
            AmmoPerSlot = 6,
            ModelFile = "models/linegun.m3g",
            AttachNode = "linegun_offsetgroup",
            AnimationSuffix = "LINEGUN",
            FireAction = "FIRE_LINEGUN_PRIMARY",
            AltFireAction = "FIRE_LINEGUN_SECONDARY",
            SightLocators = new[] { "locator_beam_01", "locator_beam_02", "locator_beam_03" },
            AltModeSingleSight = true,
            AmmoLocator = "locator_ammo_linegun",
            BarrelStart = "J_linegun_body",
            FireInterval = 2f,
            FireIntervalPerUpgrade = -0.25f,
            ClipSize = 5,
            ClipSizePerUpgrade = 1,
            Damage = 20f,
            DamagePerUpgrade = 5f,
            AltDamage = 60f,
            AltDamagePerUpgrade = 10f,
            Range = 50f,
            ReloadSpeed = 1f,
            ReloadSpeedPerUpgrade = 0.3f,
            ProjectileSpeed = 8f,
            ProjectileLife = 5f,
            CutAlignmentThreshold = 0.4f,
            CutAlignmentDamageFactor = 0.3f,
            FireSound = "deadspace/line_gun/line_gun_fire",
            AltFireSound = "deadspace/line_gun/line_gun_alt_fire",
            ReloadSound = "deadspace/line_gun/line_gun_reload",
        };

        // WeaponCorer: a slow core of energy (GameObjectProjectileCorerBeam, 8 m/s for 5 s, 25 (+5)); alt mode holds
        // a beam out to 50 m for 2.5 s (+1.5 s), biting 25 (+5) every 200 ms (onSetWorldTransform, 0xaa0/0xab0).
        public static readonly WeaponDefinition Corer = new()
        {
            Id = "corer",
            Kind = WeaponKind.Corer,
            Slot = 3,
            ItemType = "WEAPON_CORER",
            AmmoItem = "AMMO_CORER",
            AmmoPerSlot = 4,
            ModelFile = "models/corer.m3g",
            AttachNode = "corer_offsetgroup",
            AnimationSuffix = "CORER",
            FireAction = "FIRE_CORER_BURST",
            AltFireAction = "FIRE_CORER_BEAM",
            SightLocators = new[] { "locator_beam_01", "locator_beam_02", "locator_beam_05", "locator_beam_03", "locator_beam_04" },
            AmmoLocator = "locator_ammo_corer",
            BarrelStart = "J_barrel",
            FireInterval = 5f,
            FireIntervalPerUpgrade = -2f,
            ClipSize = 1,
            ClipSizePerUpgrade = 1,
            Damage = 25f,
            DamagePerUpgrade = 5f,
            AltDamage = 25f,
            AltDamagePerUpgrade = 5f,
            Range = 50f,
            ReloadSpeed = 1f,
            ReloadSpeedPerUpgrade = 0.15f,
            Duration = 2.5f,
            DurationPerUpgrade = 1.5f,
            ProjectileSpeed = 8f,
            ProjectileLife = 5f,
            FireSound = "deadspace/corer/fire_projectile",
            AltFireSound = "deadspace/corer/beam_in",
            ReloadSound = "deadspace/corer/reload",
        };

        // WeaponBurstRifle (iOS release, sold as the "burst_rifle" add-on): slot 4, the corer's carry clips
        // (GetAnimId: IDLE/RUN/WALK/RELOAD/DAMAGE.._CORER) with its own AC_FIRE_BURST_RIFLE; infinite ammo. Shots and
        // heat are in BurstRifleAction.
        public static readonly WeaponDefinition PulseRifle = new()
        {
            Id = "burst_rifle",
            Kind = WeaponKind.BurstRifle,
            Slot = 4,
            ItemType = "WEAPON_BURST_RIFLE",
            AmmoItem = null,
            AmmoPerSlot = 0,
            ModelFile = "models/burst_rifle.m3g",
            AttachNode = "burst_rifle_offsetgroup",
            AnimationSuffix = "CORER",
            FireAction = "AC_FIRE_BURST_RIFLE",
            AltFireAction = "AC_FIRE_BURST_RIFLE",
            SightLocators = new[] { "locator_beam_01" },
            AmmoLocator = "locator_ammo_burst_rifle",
            BarrelStart = "J_burst_rifle_body",
            InfiniteAmmo = true,
            IosOnly = true,
            FireInterval = 0.05f,
            ClipSize = 1,
            Damage = 5f,
            Range = 50f,
            ReloadSpeed = 1f,
            FireSound = null,
        };

        /// <summary>All weapons, by slot.</summary>
        public static readonly WeaponDefinition[] All = { PlasmaCutter, Ripper, LineGun, Corer, PulseRifle };

        /// <summary>Slots there are (the four story weapons and the pulse rifle).</summary>
        public static int SlotCount => All.Length;

        public static WeaponDefinition ForItem(string itemType)
        {
            foreach (var d in All)
                if (string.Equals(d.ItemType, itemType, System.StringComparison.OrdinalIgnoreCase)) return d;
            return null;
        }

        public static WeaponDefinition ForAmmo(string ammoItem)
        {
            foreach (var d in All)
                if (d.AmmoItem != null && string.Equals(d.AmmoItem, ammoItem, System.StringComparison.OrdinalIgnoreCase)) return d;
            return null;
        }
    }
}
