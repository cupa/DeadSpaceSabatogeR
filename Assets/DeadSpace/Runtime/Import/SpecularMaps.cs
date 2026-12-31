using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DeadSpace.DataSource;
using DeadSpace.Formats.M3g;
using DeadSpace.Formats.Textures;
using UnityEngine;

namespace DeadSpace.Import
{
    /// <summary>
    /// The iPad 2's shine (ApplySpecularTextureCube::visit, iPad HD art only): every submesh whose texture "X" has an
    /// "X_spec" next to it gets that as a mask and a reflection cube map added over it: the environment's cube
    /// (textures_uncompressed/texture_cube_spec_px.. nz) at full strength for environment textures (names with
    /// "env_"), the characters' cube (texture_char_cube_spec_*) at half for the rest.
    /// </summary>
    public sealed class SpecularMaps : IDisposable
    {
        private const string EnvCube = "textures_uncompressed/texture_cube_spec_";
        private const string CharCube = "textures_uncompressed/texture_char_cube_spec_";
        // The files in the order the original hands them to its cube (+X, -X, +Y, -Y, +Z, -Z), which is not what their
        // names say, and not the same for the two. Put where they are named, the faces don't meet at their edges and
        // every reflection that crosses one is cut off along a hard line.
        internal static readonly string[] EnvFaces = { "px", "nx", "ny", "py", "nz", "pz" };
        internal static readonly string[] CharFaces = { "nx", "px", "ny", "py", "pz", "nz" };

        private readonly IGameFileSystem _files;
        private readonly TextureLibrary _textures;
        private readonly Dictionary<string, Texture> _specs = new(StringComparer.OrdinalIgnoreCase);
        private Cubemap _envCube, _charCube;
        private bool _cubesBuilt;

        public SpecularMaps(IGameFileSystem files, TextureLibrary textures)
        {
            _files = files;
            _textures = textures;
        }

        /// <summary>The mask, cube and strength for a texture (its file path as its name), or null for none.</summary>
        public (Texture Mask, Texture Cube, float Strength)? For(Texture texture)
        {
            if (texture == null || string.IsNullOrEmpty(texture.name)) return null;
            var path = texture.name;
            var dot = path.LastIndexOf(".m3g", StringComparison.OrdinalIgnoreCase);
            if (dot <= 0 || path.EndsWith("_spec.m3g", StringComparison.OrdinalIgnoreCase)) return null;
            var specPath = path.Substring(0, dot) + "_spec.m3g";
            if (!_specs.TryGetValue(specPath, out var mask))
                _specs[specPath] = mask = _files.Exists(specPath) ? _textures.GetFile(specPath) : null;
            if (mask == null) return null;
            BuildCubes();
            var env = Path.GetFileName(path).IndexOf("env_", StringComparison.OrdinalIgnoreCase) >= 0;
            var cube = env ? _envCube : _charCube;
            if (cube == null) return null;
            return (mask, cube, env ? 1f : 0.5f);
        }

        private void BuildCubes()
        {
            if (_cubesBuilt) return;
            _cubesBuilt = true;
            _envCube = Cube(EnvCube, EnvFaces);
            _charCube = Cube(CharCube, CharFaces);
        }

        private Cubemap Cube(string prefix, string[] faces)
        {
            Cubemap cube = null;
            for (var f = 0; f < faces.Length; f++)
            {
                var face = CubemapFace.PositiveX + f;
                var path = prefix + faces[f] + ".m3g";
                if (!_files.Exists(path)) return Release(cube);
                var image = M3gFile.Parse(_files.ReadAllBytes(path)).OfType<M3gImage2D>().FirstOrDefault(i => !i.IsPlaceholder && i.Pixels != null);
                if (image == null) return Release(cube);
                var decoded = DecodedImage.FromM3g(image);
                if (cube == null)
                    cube = new Cubemap(decoded.Width, TextureFormat.RGBA32, mipChain: true) { name = prefix.TrimEnd('_'), wrapMode = TextureWrapMode.Clamp };
                if (decoded.Width != cube.width || decoded.Height != cube.width) return Release(cube);
                cube.SetPixelData(decoded.Rgba, 0, face);
            }
            cube?.Apply(updateMipmaps: true, makeNoLongerReadable: true);
            return cube;
        }

        private static Cubemap Release(Cubemap cube)
        {
            if (cube != null) Destroy(cube);
            return null;
        }

        public void Dispose()
        {
            if (_envCube != null) Destroy(_envCube);
            if (_charCube != null) Destroy(_charCube);
            _specs.Clear();
        }

        private static void Destroy(UnityEngine.Object o)
        {
            if (Application.isPlaying) UnityEngine.Object.Destroy(o);
            else UnityEngine.Object.DestroyImmediate(o);
        }
    }
}
