using System;
using System.IO;
using System.IO.Compression;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace DeadSpace.Editor
{
    /// <summary>
    /// Readies the builds for a GitHub release that RecompLauncher can install. Each build gets
    /// recomplauncher.json (kept at the repository root) at its top, next to the executable (the launcher only reads the copy inside a
    /// release). "Package Release" then packs Builds/Linux, Builds/Windows and Builds/macOS into Builds/Release with
    /// the names the launcher picks a player's download by: DeadSpaceSabatogeR-v1.0-Linux-x64.tar.gz, ...-Windows-x64.zip
    /// and ...-macOS-arm64.zip. The Linux archive is a tar and the macOS zip carries Unix modes, so executables keep
    /// their execute bit. Nothing here holds game data.
    /// </summary>
    public static class ReleasePackaging
    {
        private const string Manifest = "recomplauncher.json";
        private const string VersionFile = "Packaging/VERSION";

        /// <summary>The release version (Packaging/VERSION, e.g. 1.0.0): the archives' names and every build's own.</summary>
        public static string Version => File.Exists(VersionFile) ? File.ReadAllText(VersionFile).Trim() : PlayerSettings.bundleVersion;

        /// <summary>Gives the build about to be made the release version (shown by the OS and in Player.log).</summary>
        public static void ApplyVersion()
        {
            if (PlayerSettings.bundleVersion != Version) PlayerSettings.bundleVersion = Version;
        }
        private const string ReleaseDir = "Builds/Release";
        private const string BaseName = "DeadSpaceSabatogeR";

        // Linux files that must run.
        private static readonly string[] LinuxExecutables =
            { "DeadSpaceSabatogeR.x86_64", "UnityPlayer.so", "libdecor-0.so.0", "libdecor-cairo.so" };

        /// <summary>Copies the launcher manifest into a finished build's folder.</summary>
        public static void CopyManifest(string buildDir)
        {
            if (!File.Exists(Manifest))
            {
                Debug.LogWarning($"[Release] {Manifest} is missing; the build has no RecompLauncher manifest.");
                return;
            }
            File.Copy(Manifest, Path.Combine(buildDir, "recomplauncher.json"), overwrite: true);
        }

        [MenuItem("Dead Space/Build/Package Release")]
        public static void Package()
        {
            Directory.CreateDirectory(ReleaseDir);
            var version = $"v{Version}";
            var packed = 0;
            if (Directory.Exists("Builds/Linux"))
            {
                CopyManifest("Builds/Linux");
                WriteTarGz("Builds/Linux", Path.Combine(ReleaseDir, $"{BaseName}-{version}-Linux-x64.tar.gz"));
                packed++;
            }
            if (Directory.Exists("Builds/Windows"))
            {
                CopyManifest("Builds/Windows");
                WriteZip("Builds/Windows", Path.Combine(ReleaseDir, $"{BaseName}-{version}-Windows-x64.zip"));
                packed++;
            }
            if (Directory.Exists(BuildMac.OutputDir))
            {
                CopyManifest(BuildMac.OutputDir);
                WriteMacReadme(BuildMac.OutputDir);
                WriteMacZip(BuildMac.OutputDir, Path.Combine(ReleaseDir, $"{BaseName}-{version}-macOS-arm64.zip"));
                packed++;
            }
            Debug.Log($"[Release] Packed {packed} build(s) into {ReleaseDir}.");
        }

        public const string MacReadmeName = "README-macOS.txt";

        /// <summary>How to open the app when it isn't signed (a build straight from Windows).</summary>
        public static void WriteMacReadme(string buildDir) => File.WriteAllText(Path.Combine(buildDir, MacReadmeName),
            "Dead Space SabatogeR for macOS (Apple Silicon)\n" +
            "==============================================\n\n" +
            "You need your own copy of Dead Space: the Android .apk or the iPhone / iPad .ipa. The game asks for it\n" +
            "on first launch.\n\n" +
            "Releases are signed on GitHub's Mac before they are published, but not by a registered Apple developer.\n" +
            "The first time, right-click (or Control-click) " + BuildMac.AppName + " and choose Open, then Open again.\n" +
            "If macOS says it is damaged or can't be opened, run these two lines in Terminal from this folder:\n\n" +
            "    xattr -cr \"" + BuildMac.AppName + "\"\n" +
            "    codesign --force --deep --sign - \"" + BuildMac.AppName + "\"\n\n" +
            "Saves and settings are kept in ~/Library/Application Support/DeadspaceMobile/Dead Space SabatogeR.\n");

        // What never goes in a release: Unity's debug symbols folder and the player's own texture overrides.
        private static bool Skipped(string relative) =>
            relative.Contains("_DoNotShip") || relative.StartsWith("TextureOverrides", StringComparison.OrdinalIgnoreCase);

        private static string[] Files(string root)
        {
            var files = Directory.GetFiles(root, "*", SearchOption.AllDirectories);
            Array.Sort(files, StringComparer.Ordinal);
            return files;
        }

        private static string Relative(string root, string file) => Path.GetRelativePath(root, file).Replace('\\', '/');

        private static void WriteZip(string root, string target)
        {
            if (File.Exists(target)) File.Delete(target);
            using var zip = ZipFile.Open(target, ZipArchiveMode.Create);
            foreach (var file in Files(root))
            {
                var relative = Relative(root, file);
                if (!Skipped(relative)) zip.CreateEntryFromFile(file, relative, System.IO.Compression.CompressionLevel.Optimal);
            }
        }

        /// <summary>
        /// A zip whose entries carry Unix modes (made by "Unix", external attributes mode &lt;&lt; 16): the app's own
        /// executable and native libraries 0755, the rest 0644. A plain zip from Windows would lose the execute bit and
        /// the app would not start once unzipped.
        /// </summary>
        private static void WriteMacZip(string root, string target)
        {
            if (File.Exists(target)) File.Delete(target);
            using (var zip = ZipFile.Open(target, ZipArchiveMode.Create))
            {
                foreach (var file in Files(root))
                {
                    var relative = Relative(root, file);
                    if (Skipped(relative)) continue;
                    var entry = zip.CreateEntryFromFile(file, relative, System.IO.Compression.CompressionLevel.Optimal);
                    var executable = relative.Contains(".app/Contents/MacOS/") || relative.EndsWith(".dylib", StringComparison.Ordinal) ||
                                     relative.EndsWith(".bundle", StringComparison.Ordinal);
                    entry.ExternalAttributes = (executable ? 0x81ED : 0x81A4) << 16; // regular file, 0755 / 0644
                }
            }
            MarkMadeByUnix(target);
        }

        /// <summary>Sets each central directory entry's "version made by" host to 3 (Unix) so unzip reads the modes.</summary>
        private static void MarkMadeByUnix(string path)
        {
            var bytes = File.ReadAllBytes(path);
            var eocd = -1;
            for (var i = bytes.Length - 22; i >= Math.Max(0, bytes.Length - 22 - 65535); i--)
                if (BitConverter.ToUInt32(bytes, i) == 0x06054b50) { eocd = i; break; }
            if (eocd < 0) throw new IOException($"No end of central directory in {path}");
            var count = BitConverter.ToUInt16(bytes, eocd + 10);
            var offset = (int)BitConverter.ToUInt32(bytes, eocd + 16);
            for (var n = 0; n < count; n++)
            {
                if (BitConverter.ToUInt32(bytes, offset) != 0x02014b50) throw new IOException($"Bad central directory entry in {path}");
                bytes[offset + 4] = 63; // spec version 6.3
                bytes[offset + 5] = 3;  // Unix
                offset += 46 + BitConverter.ToUInt16(bytes, offset + 28) + BitConverter.ToUInt16(bytes, offset + 30) +
                          BitConverter.ToUInt16(bytes, offset + 32);
            }
            File.WriteAllBytes(path, bytes);
        }

        /// <summary>A plain ustar archive, gzipped, with the Linux executables marked 0755.</summary>
        private static void WriteTarGz(string root, string target)
        {
            using var output = File.Create(target);
            using var gzip = new GZipStream(output, System.IO.Compression.CompressionLevel.Optimal);
            var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            foreach (var file in Files(root))
            {
                var relative = Relative(root, file);
                if (Skipped(relative)) continue;
                var executable = Array.IndexOf(LinuxExecutables, relative) >= 0;
                var data = File.ReadAllBytes(file);
                gzip.Write(TarHeader(relative, data.Length, executable ? 0x1ED : 0x1A4, now));
                gzip.Write(data);
                var pad = (512 - data.Length % 512) % 512;
                if (pad > 0) gzip.Write(new byte[pad]);
            }
            gzip.Write(new byte[1024]);
        }

        private static byte[] TarHeader(string path, long size, int mode, long mtime)
        {
            var header = new byte[512];
            var prefix = "";
            var name = path;
            if (Encoding.UTF8.GetByteCount(name) > 100)
            {
                var split = path.LastIndexOf('/', Math.Min(path.Length - 1, 155));
                if (split <= 0 || Encoding.UTF8.GetByteCount(path.Substring(split + 1)) > 100)
                    throw new IOException($"Path too long for the release archive: {path}");
                prefix = path.Substring(0, split);
                name = path.Substring(split + 1);
            }
            Put(header, 0, 100, name);
            Put(header, 100, 8, Convert.ToString(mode, 8).PadLeft(7, '0'));
            Put(header, 108, 8, "0000000");
            Put(header, 116, 8, "0000000");
            Put(header, 124, 12, Convert.ToString(size, 8).PadLeft(11, '0'));
            Put(header, 136, 12, Convert.ToString(mtime, 8).PadLeft(11, '0'));
            for (var i = 148; i < 156; i++) header[i] = (byte)' ';
            header[156] = (byte)'0';
            Put(header, 257, 6, "ustar");
            Put(header, 263, 2, "00");
            Put(header, 345, 155, prefix);
            var sum = 0;
            foreach (var b in header) sum += b;
            Put(header, 148, 7, Convert.ToString(sum, 8).PadLeft(6, '0'));
            header[154] = 0;
            return header;
        }

        private static void Put(byte[] header, int offset, int length, string text)
        {
            var bytes = Encoding.UTF8.GetBytes(text);
            Array.Copy(bytes, 0, header, offset, Math.Min(bytes.Length, length));
        }
    }
}
