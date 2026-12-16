using System;
using System.IO;
using System.IO.Compression;

namespace DeadSpace.DataSource
{
    public enum ApkValidationStatus
    {
        Valid,
        NoPathSet,
        FileNotFound,
        NotAnArchive,
        WrongGame,
    }

    public readonly struct ApkValidationResult
    {
        public readonly ApkValidationStatus Status;
        public readonly string Message;

        public ApkValidationResult(ApkValidationStatus status, string message)
        {
            Status = status;
            Message = message;
        }

        public bool IsValid => Status == ApkValidationStatus.Valid;
    }

    /// <summary>Checks that a file is a Dead Space (Android) APK containing the data this port needs.</summary>
    public static class ApkValidator
    {
        // Files every supported release ships with. Missing any of these means it's the wrong APK.
        private static readonly string[] RequiredEntries =
        {
            ApkFileSystem.AssetRoot + "data/level_index.sb",
            ApkFileSystem.AssetRoot + "maps/01_gov_01.scene.sb",
            ApkFileSystem.AssetRoot + "models/boss.m3g",
        };

        public static ApkValidationResult Validate(string apkPath)
        {
            if (string.IsNullOrWhiteSpace(apkPath))
                return new ApkValidationResult(ApkValidationStatus.NoPathSet, "No game file selected.");
            if (!File.Exists(apkPath))
                return new ApkValidationResult(ApkValidationStatus.FileNotFound, $"File not found:\n{apkPath}");

            try
            {
                using var zip = ZipFile.OpenRead(apkPath);
                foreach (var required in RequiredEntries)
                {
                    if (zip.GetEntry(required) == null)
                        return new ApkValidationResult(ApkValidationStatus.WrongGame,
                            "This APK doesn't look like Dead Space for Android.");
                }
            }
            catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException)
            {
                return new ApkValidationResult(ApkValidationStatus.NotAnArchive, $"Couldn't read the file: {e.Message}");
            }

            return new ApkValidationResult(ApkValidationStatus.Valid, "OK");
        }
    }

    /// <summary>
    /// Checks that a file is a Dead Space iOS release (iPhone or iPad .ipa). What extra content it brings (the Heavy
    /// Pulse Rifle, Survival) is decided by what it holds, not by its version.
    /// </summary>
    public static class IpaValidator
    {
        private static readonly string[] RequiredFiles =
        {
            "data/level_index.sb",
            "maps/01_gov_01.scene.sb",
            "models/boss.m3g",
        };

        /// <summary>True if the file is the iPad release (it has the HD folders); false for iPhone or unreadable.</summary>
        public static bool IsIpadRelease(string ipaPath)
        {
            try
            {
                using var zip = ZipFile.OpenRead(ipaPath);
                foreach (var entry in zip.Entries)
                    if (entry.FullName.IndexOf("/published_ipad", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            }
            catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException or ArgumentException) { }
            return false;
        }

        public static ApkValidationResult Validate(string ipaPath)
        {
            if (string.IsNullOrWhiteSpace(ipaPath))
                return new ApkValidationResult(ApkValidationStatus.NoPathSet, "No iOS game file selected.");
            if (!File.Exists(ipaPath))
                return new ApkValidationResult(ApkValidationStatus.FileNotFound, $"File not found:\n{ipaPath}");
            try
            {
                using var zip = ZipFile.OpenRead(ipaPath);
                var found = new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var entry in zip.Entries)
                {
                    var key = IpaFileSystem.MapEntry(entry.FullName);
                    if (key != null) found.Add(key);
                }
                foreach (var required in RequiredFiles)
                {
                    if (!found.Contains(required))
                        return new ApkValidationResult(ApkValidationStatus.WrongGame,
                            "This file doesn't look like Dead Space for iPhone or iPad.");
                }
            }
            catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException)
            {
                return new ApkValidationResult(ApkValidationStatus.NotAnArchive, $"Couldn't read the file: {e.Message}");
            }
            return new ApkValidationResult(ApkValidationStatus.Valid, "OK");
        }
    }
}
