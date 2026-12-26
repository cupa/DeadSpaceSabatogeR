using System;
using DeadSpace.Core;

namespace DeadSpace.DataSource
{
    [Serializable]
    public sealed class GameDataSettings
    {
        /// <summary>The Android release (.apk), or empty.</summary>
        public string apkPath = "";

        /// <summary>The iOS release (iPhone or iPad .ipa), or empty. Its extra content is added to the game.</summary>
        public string ipaPath = "";
    }

    /// <summary>
    /// Owns the "where is the player's game data" decision: the Android release, the iOS release, or both. Remembers
    /// the chosen paths, validates them and opens the game file system. UI talks to this; nothing else needs to know
    /// about paths.
    /// </summary>
    public sealed class GameDataLocator
    {
        private readonly JsonFileStore<GameDataSettings> _store = new("gamedata.json", playerSave: false);
        private GameDataSettings _settings;

        public GameDataLocator()
        {
            _settings = _store.Load();
            _settings.apkPath ??= "";
            _settings.ipaPath ??= "";
            _settings.apkPath = FilePicking.PhoneGameFiles.Find(_settings.apkPath, FilePicking.PhoneGameFiles.Folder);
            _settings.ipaPath = FilePicking.PhoneGameFiles.Find(_settings.ipaPath, FilePicking.PhoneGameFiles.Folder);
        }

        public string SavedApkPath => _settings.apkPath;

        public string SavedIpaPath => _settings.ipaPath;

        /// <summary>Valid when at least one saved release is usable.</summary>
        public ApkValidationResult ValidateSaved()
        {
            var apk = ApkValidator.Validate(_settings.apkPath);
            if (apk.IsValid) return apk;
            var ipa = IpaValidator.Validate(_settings.ipaPath);
            if (ipa.IsValid) return ipa;
            return string.IsNullOrWhiteSpace(_settings.apkPath) && !string.IsNullOrWhiteSpace(_settings.ipaPath) ? ipa : apk;
        }

        /// <summary>
        /// Validates a game file (an .apk or an .ipa, told apart by what is inside) and remembers it if valid, in the
        /// slot for its release.
        /// </summary>
        public ApkValidationResult TrySetGameFile(string path)
        {
            var apk = ApkValidator.Validate(path);
            if (apk.IsValid)
            {
                _settings.apkPath = path;
                _store.Save(_settings);
                return apk;
            }
            var ipa = IpaValidator.Validate(path);
            if (ipa.IsValid)
            {
                _settings.ipaPath = path;
                _store.Save(_settings);
                return ipa;
            }
            if (apk.Status is ApkValidationStatus.NoPathSet or ApkValidationStatus.FileNotFound or ApkValidationStatus.NotAnArchive) return apk;
            return new ApkValidationResult(ApkValidationStatus.WrongGame,
                "This file doesn't look like Dead Space for Android (.apk) or for iPhone / iPad (.ipa).");
        }

        /// <summary>
        /// The game file a launcher handed over (--game): an .apk or an .ipa, which becomes the only release used, as
        /// one picked in Game Files. Nothing changes if it isn't a usable copy of the game.
        /// </summary>
        public ApkValidationResult TryUseGameFile(string path)
        {
            path = (path ?? "").Trim().Trim('"');
            if (ApkValidator.Validate(path).IsValid) return TrySetFiles(path, "");
            if (IpaValidator.Validate(path).IsValid) return TrySetFiles("", path);
            return TrySetGameFile(path);
        }

        /// <summary>Validates <paramref name="apkPath"/> and remembers it if valid.</summary>
        public ApkValidationResult TrySetApkPath(string apkPath)
        {
            var result = ApkValidator.Validate(apkPath);
            if (result.IsValid)
            {
                _settings.apkPath = apkPath;
                _store.Save(_settings);
            }
            return result;
        }

        /// <summary>Validates an iOS release and remembers it if valid; an empty path removes it.</summary>
        public ApkValidationResult TrySetIpaPath(string ipaPath)
        {
            if (string.IsNullOrWhiteSpace(ipaPath))
            {
                if (!ApkValidator.Validate(_settings.apkPath).IsValid)
                    return new ApkValidationResult(ApkValidationStatus.WrongGame,
                        "The iOS file is the only game data given, so it can't be removed.");
                _settings.ipaPath = "";
                _store.Save(_settings);
                return new ApkValidationResult(ApkValidationStatus.NoPathSet, "iOS content removed.");
            }
            var result = IpaValidator.Validate(ipaPath);
            if (result.IsValid)
            {
                _settings.ipaPath = ipaPath;
                _store.Save(_settings);
            }
            return result;
        }

        /// <summary>
        /// Sets both releases at once (Game Files): an empty path leaves that release out, but at least one must be
        /// given and valid. Nothing is saved unless every path given is valid.
        /// </summary>
        public ApkValidationResult TrySetFiles(string apkPath, string ipaPath)
        {
            apkPath = (apkPath ?? "").Trim().Trim('"');
            ipaPath = (ipaPath ?? "").Trim().Trim('"');
            if (apkPath.Length == 0 && ipaPath.Length == 0)
                return new ApkValidationResult(ApkValidationStatus.NoPathSet, "Select your Dead Space .apk or .ipa.");
            if (apkPath.Length > 0)
            {
                var apk = ApkValidator.Validate(apkPath);
                if (!apk.IsValid) return apk;
            }
            if (ipaPath.Length > 0)
            {
                var ipa = IpaValidator.Validate(ipaPath);
                if (!ipa.IsValid) return ipa;
            }
            _settings.apkPath = apkPath;
            _settings.ipaPath = ipaPath;
            _store.Save(_settings);
            return new ApkValidationResult(ApkValidationStatus.Valid, "OK");
        }

        /// <summary>Opens whichever saved releases are valid. Call only after <see cref="ValidateSaved"/> succeeded.</summary>
        public IGameFileSystem Open()
        {
            IGameFileSystem apk = null;
            IpaFileSystem ipa = null;
            if (ApkValidator.Validate(_settings.apkPath).IsValid) apk = new ApkFileSystem(_settings.apkPath);
            if (IpaValidator.Validate(_settings.ipaPath).IsValid)
            {
                try { ipa = new IpaFileSystem(_settings.ipaPath); }
                catch (Exception) when (apk != null) { ipa = null; }
            }
            return new LayeredFileSystem(apk, ipa);
        }
    }
}
