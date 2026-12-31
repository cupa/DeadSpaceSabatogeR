# Dead Space SabatogeR: feature list

A PC, Mac, Steam Deck, Android, iPhone and iPad runtime for the 2011 mobile *Dead Space*. You bring your own APK or IPA. No game content is shipped. This list covers only what the port adds; everything the original game had is there too.

## Your own copy

- Plays straight from your Android APK or your iOS IPA. Nothing is extracted or redistributed.
- Choose the IPA for the iOS release's content: the Heavy Pulse Rifle, Survival mode, Chapter Select and the iOS audio.
- With the iPad IPA, the iPad HD models and textures can be used, including their reflective materials.
- macOS build for Apple Silicon Macs (macOS 12+): everything is inside the app, nothing to install. Browse opens the Mac's own file dialog.
- RecompLauncher support: releases carry a `recomplauncher.json`, so the launcher asks for your APK or IPA and starts the game with it (`--game <file>` works from any launcher or shortcut).
- The game window takes the icon of the copy you supplied.
- Switch to a different copy any time from Extras > Game Files; the game reloads in place.
- The Game Files screen has a dark console look of its own, and uses the menus' font once your copy is loaded.

## Graphics

- Any resolution and aspect ratio, including widescreen, windowed, borderless or fullscreen.
- High frame rates: uncapped, or a frame cap (30, 45, 60, 120, 144 or 240) that holds with VSync on or off.
- Upscalers: DLSS, FSR 2, STP and FSR 1, plus an Auto setting, each with quality modes. FSR 1 has a sharpness slider.
- Render scale and MSAA.
- Reflections can be turned off while keeping the iPad HD textures.
- Anisotropic filtering at 8x or 16x.
- Texture upscaling at 2x or 4x, with an HD textures toggle alongside it.
- Super enemy skins (Graphics, under HD textures): brutes and lurkers can wear the "super" skins that ship unused with the iPad HD art. Off by default.
- Language option (Gameplay): the game's own text in English, German, Spanish, French, Italian, Japanese, Korean or Simplified Chinese, whichever the loaded game data has. Japanese, Korean and Chinese use the game's Unicode fonts from the APK, or the system's CJK fonts with only the iPad release (its Japanese text is blank, so Japanese needs the APK).
- Texture overrides: drop PNG or JPG replacements into a folder, and export the originals to start from.
- Field of view from 50 to 90 (the original is fixed at 60).
- Optional effects: bloom, ambient occlusion, motion blur, film grain, vignette and chromatic aberration.

## Camera and aiming

- **Free look camera**: an option to look around freely while Vandal moves, instead of the original camera that stays behind him (the default).
- **Shoulder swap**: D-pad up or V moves the camera over Vandal's other shoulder to see round the other side, with Vandal mirrored to match.
- **Crosshair "When needed"**: the crosshair stays out of the way and only appears when it has something to tell you (green when a zero-G jump is ready, a red flash when a jump or shot can't be made). The original crosshair is the default.

## Controls

- **Mouse and keyboard**, with defaults laid out like the Dead Space remake.
- **Gamepad**, laid out like Dead Space (2023).
- Full rebinding, with a reset.
- Prompts, tutorials and loading hints name the buttons, or show the icons, of whichever device you last used.
- Quick turn on Q or D-pad down.
- Clicking the stick latches running.
- Mouse wheel and number keys switch weapons.
- Zero-G jump has its own key.
- Sensitivity and invert Y.
- **Gyro aiming** on phones, tablets, the Steam Deck, and PlayStation and Switch Pro controllers on PC, at 1x, 2x or 3x. Off by default.
- **Vibration** for shots, hits and explosions, on controllers, phones and the Steam Deck. Off by default.
- Touch controls on touchscreens, with a mirrored layout option and an option to turn touch off.

## Accessibility

For left-handed players, each a setting of its own:

- Camera shoulder: swap with the button, or always right, or always left.
- Stick layouts: Default, Southpaw, Legacy and Legacy Southpaw.
- Swap triggers and bumpers.
- Touch layout mirrored (move on the right).
- Mirror menus: the pause / RIG menu and the weapon icons change sides.
- Subtitles, with their size and backing box.

## Steam Deck

- Native Linux build.
- Tilt alt fire uses the Deck's own motion sensor, and shake to jump is tuned to it.
- Touchscreen play in Game Mode and Desktop Mode, including in menus and on the loading screen. No Steam Input setting needed: the game turns on the Deck's native touch itself.

## Android, iPhone and iPad

- Android build (64-bit ARM).
- iPhone and iPad build, unsigned: you sign it with your own Apple ID, using a tool such as Sideloadly.

## Quality of life

- The loading screen stays responsive. You can scroll its hints while the level builds.
- Enemies and the final boss load behind the loading screen, so there are no hitches when they first appear.
- A separate voice volume.
- Wallpapers save to your Pictures folder.
- Pausing also pauses voice lines.
- **Unlock All** on the difficulty screen opens Hard and Nightmare before you have finished the game, and **Reset Unlock** takes them away again. Once you have earned them by finishing the game, the button is gone.

## Fixes over the original

- The camera no longer slides into walls or door frames.
- Gaps around door frames are closed.
- The camera eases into zero-G landings instead of snapping.
- Rooms out of sight are culled, so levels run fast.
- Vandal's own action sounds always get a sound channel.

---

*Dead Space* is a trademark of Electronic Arts Inc. This project is not affiliated with or endorsed by Electronic Arts. You must own the game to use it.
