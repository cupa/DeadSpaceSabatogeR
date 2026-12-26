using UnityEngine;
using N = System.Numerics;

namespace DeadSpace.Import
{
    /// <summary>
    /// Converts from the game's right-handed OpenGL space to Unity's left-handed space by mirroring Z.
    /// Every conversion of positions, rotations and matrices goes through here so the rule lives in one place.
    /// Mirroring also flips triangle winding, which <see cref="MeshBuilder"/> compensates for.
    /// </summary>
    public static class CoordinateSystem
    {
        /// <summary>
        /// An Appearance's texture offset (its UV track, or a texture the game scrolls) as Unity's: the same way up.
        /// Models keep their own texture coordinates and images their row order, and the original adds the offset to
        /// them as it is (OpenGLES11Renderer, the texture matrix). Flipbooks are another matter: TexFrameAnim::update
        /// steps their rows with a negative V of its own.
        /// </summary>
        public static Vector2 TextureOffset(float u, float v) => new(u, v);

        public static Vector3 Position(N.Vector3 v) => new(v.X, v.Y, -v.Z);

        public static Vector3 Position(float x, float y, float z) => new(x, y, -z);

        public static Vector3 Direction(float x, float y, float z) => new(x, y, -z);

        public static Vector3 Scale(N.Vector3 v) => new(v.X, v.Y, v.Z);

        /// <summary>M3G orientation (degrees around an axis).</summary>
        public static Quaternion AngleAxis(float degrees, N.Vector3 axis)
        {
            if (axis.LengthSquared() < 1e-12f) return Quaternion.identity;
            return Quaternion.AngleAxis(-degrees, new Vector3(axis.X, axis.Y, -axis.Z));
        }

        /// <summary>Quaternion stored as (x, y, z, w), e.g. orientation keyframes.</summary>
        public static Quaternion Rotation(float x, float y, float z, float w) => new(-x, -y, z, w);

        /// <summary>
        /// Scene-file Euler angles in degrees, composed yaw (Y), then pitch (X), then roll (Z): Unity's order.
        /// The editor that exported the scenes measured yaw and pitch the other way round from the M3G models,
        /// so after mirroring only roll changes sign. Checked against the M3G orientation of every nested
        /// prefab part in 01_gov_01 (97 parts, exact match).
        /// </summary>
        public static Quaternion Euler(float yaw, float pitch, float roll) => Quaternion.Euler(pitch, yaw, -roll);

        /// <summary>Row-major M3G matrix (column vectors) to a Unity matrix in mirrored space.</summary>
        public static Matrix4x4 Matrix(N.Matrix4x4 m)
        {
            var result = new Matrix4x4(
                new Vector4(m.M11, m.M21, m.M31, m.M41),
                new Vector4(m.M12, m.M22, m.M32, m.M42),
                new Vector4(m.M13, m.M23, m.M33, m.M43),
                new Vector4(m.M14, m.M24, m.M34, m.M44));
            var mirror = Matrix4x4.Scale(new Vector3(1, 1, -1));
            return mirror * result * mirror;
        }
    }
}
