using System;
using System.Collections.Generic;
using UnityEngine;

namespace DeadSpace.Gameplay.Level
{
    /// <summary>GameWorld's environment flags (GameWorld::getEnvFlag / addEnvFlag).</summary>
    [Flags]
    public enum EnvironmentFlags
    {
        None = 0,
        /// <summary>No gravity everywhere (an airlock to the zero-G outside, ScriptAirlock flag 1).</summary>
        ZeroGravity = 0x1,
        /// <summary>No air: Isaac's oxygen runs down (ScriptAirlock flag 0x80).</summary>
        Vacuum = 0x80,
    }

    /// <summary>
    /// Where gravity and air are (GameObject::isInZeroGEnvironment): the level-wide flags that airlocks switch, and
    /// the zero-G rooms (locator_zerog boxes, object type 0x32) that are weightless whatever the flags say.
    /// One per level; <see cref="Current"/> is the running level's.
    /// </summary>
    public sealed class LevelEnvironment
    {
        private readonly List<Bounds> _zeroGRooms = new();

        public static LevelEnvironment Current { get; private set; }

        public EnvironmentFlags Flags { get; private set; }

        /// <summary>The flags changed (zero-G or vacuum switched on or off).</summary>
        public event Action<EnvironmentFlags> Changed;

        public LevelEnvironment() => Current = this;

        public void AddZeroGRoom(Bounds box) => _zeroGRooms.Add(box);

        public int ZeroGRoomCount => _zeroGRooms.Count;

        private readonly List<Bounds> _dimZones = new();

        /// <summary>A lighting_dim box (GameObjectLighting, object type 0x6b): necromorphs inside are drawn darker.</summary>
        public void AddDimZone(Bounds box) => _dimZones.Add(box);

        public int DimZoneCount => _dimZones.Count;

        /// <summary>A quarantine's alarm lights are on; the dim zones give way to them (GameWorld+0x28c).</summary>
        public bool AlarmLights { get; set; }

        /// <summary>
        /// How far into the dark <paramref name="position"/> is (GameObjectLighting::getLightingFactor), the most of
        /// any dim zone: 1 inside a box, falling to 0 over the last metre of its sides (the floor and ceiling
        /// excepted).
        /// </summary>
        public float DimFactor(Vector3 position)
        {
            var best = 0f;
            foreach (var box in _dimZones)
            {
                if (!box.Contains(position)) continue;
                var min = box.min;
                var max = box.max;
                var f = Mathf.Min(1f, position.x - min.x, max.x - position.x);
                f *= Mathf.Min(1f, position.z - min.z, max.z - position.z);
                if (f > best) best = f;
            }
            return best;
        }

        public void Set(EnvironmentFlags flags, bool on)
        {
            var next = on ? Flags | flags : Flags & ~flags;
            if (next == Flags) return;
            Flags = next;
            Changed?.Invoke(next);
        }

        public bool IsZeroG(Vector3 position)
        {
            if ((Flags & EnvironmentFlags.ZeroGravity) != 0) return true;
            foreach (var room in _zeroGRooms)
                if (room.Contains(position)) return true;
            return false;
        }

        public bool IsVacuum(Vector3 position) => (Flags & EnvironmentFlags.Vacuum) != 0;

        /// <summary>The level is going away.</summary>
        public void Dispose()
        {
            if (Current == this) Current = null;
        }
    }
}
