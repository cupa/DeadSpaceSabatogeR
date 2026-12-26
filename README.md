# Dead Space SabatogeR

An unofficial, fan-made PC, Mac, Steam Deck, Android, iPhone and iPad runtime for the 2011 Android and iOS releases of *Dead Space* (mobile), built in Unity.

This repository contains **no game content**: no textures, models, sounds, music, text or levels. The game logic is an original C# reimplementation. To play, you supply your own legally obtained copy of the Android APK or the iOS IPA, and the game reads it at runtime. Nothing is extracted or redistributed.

If you have the iPad version, use it: it has the whole base game plus the iOS extras (the Heavy Pulse Rifle, Survival mode, Chapter Select) and HD textures.

See [FEATURES.md](FEATURES.md) for everything the port adds.

## Installing

Download the build for your system from [Releases](../../releases):

| System | File | How to run |
| --- | --- | --- |
| Windows 10/11 (64-bit) | `DeadSpaceSabatogeR-v*-Windows-x64.zip` | Unzip anywhere and run `Dead Space SabatogeR.exe`. |
| Linux / Steam Deck | `DeadSpaceSabatogeR-v*-Linux-x64.tar.gz` | Extract and run `DeadSpaceSabatogeR.x86_64`. On the Deck, add it to Steam as a non-Steam game to play in Game Mode. |
| macOS 12+ (Apple Silicon) | `DeadSpaceSabatogeR-v*-macOS-arm64.zip` | Unzip, then right-click `Dead Space SabatogeR.app` and choose **Open** the first time. See `README-macOS.txt` in the zip if macOS won't open it. |
| Android (64-bit ARM) | `DeadSpaceSabatogeR-v*-Android.apk` | Copy it to the phone, open it there and allow the install. |
| iPhone / iPad | `DeadSpaceSabatogeR-v*-iOS.ipa` | Unsigned: install it with a tool such as Sideloadly, which signs it with your own Apple ID. |

On first launch, pick your APK or IPA. You can change it later under **Extras → Game Files**.

The game is also listed for [RecompLauncher](https://recomplauncher.com), which asks for your APK or IPA and starts the game with it. Any launcher or shortcut can do the same: `--game <path to your .apk or .ipa>`.

## Building from source

- Unity **6000.4.7f1** with URP and the Input System. Add the Linux, Windows and Mac Build Support modules for the platforms you want.
- Open the project folder in Unity Hub, then open `Assets/DeadSpace/Scenes/Boot.unity` and press Play. The first run asks for your APK or IPA.
- Builds: **Dead Space → Build → Windows / Linux / macOS / Android / iOS**. **Dead Space → Build → Package Release** packs them into `Builds/Release`.

## Support

You can support me and my other projects on [Ko-fi](https://ko-fi.com/leafbuckets01).

## Contributing

Pull requests are welcome. Please keep game content out of the repository: no extracted textures, models, audio, text or decompiled code. Everything the game needs is read from the player's own copy at runtime.

## License

The source code is released under the [MIT License](LICENSE). It covers this repository's code only, not Dead Space or any of its content.

## Legal

*Dead Space* is a trademark of Electronic Arts Inc. This project is not affiliated with or endorsed by Electronic Arts. You must own the game to use this project.
