using UnityEngine;

namespace DeadSpace.World
{
    /// <summary>
    /// The surface names of a level collision mesh (its submeshes' appearance names, e.g. "mat_col_floor_metal_02"),
    /// so a raycast hit can tell what it landed on (GameWorld::initBasics's collision materials).
    /// </summary>
    public sealed class CollisionSurfaces : MonoBehaviour
    {
        private string[] _names;
        private int[] _firstTriangles;

        public void Initialize(string[] names, int[] firstTriangles)
        {
            _names = names;
            _firstTriangles = firstTriangles;
        }

        /// <summary>The surface name of triangle <paramref name="triangle"/> of the collision mesh, or null.</summary>
        public string NameOf(int triangle)
        {
            if (_names == null || triangle < 0) return null;
            for (var i = _firstTriangles.Length - 1; i >= 0; i--)
                if (triangle >= _firstTriangles[i]) return _names[i];
            return null;
        }
    }
}
