# Android Persistent Music Selector (Reference Notes)

Notes from inspecting `build/References/PvZ-Fusion-4.2-English-prerelease9.apk` for future reference when implementing a persistent in-game music switcher.

## Overview

The reference Android APK implements a persistent music toggle (`Music: Original` / `Music: Blooms`) across all levels using a native C++ IL2CPP hook library rather than modifying C# game scripts directly.

## Architecture (`libpvzfenglish.so`)

- **Native Library**: `lib/arm64-v8a/libpvzfenglish.so` and `lib/armeabi-v7a/libpvzfenglish.so`
- **Entry Point**: `JNI_OnLoad`
- **Hooking Framework**: **Dobby** (`DobbyHook`, `DobbyCodePatch`)

## Key Hooks & Behavior

1. **Settings UI Injection**
   - Injects a custom `EnglishMusicSelector` button into the Settings menu (`Settings: separate music/display controls, old fixed-resolution handler disabled`).
   - Toggles between `Music: Original` and `Music: Blooms`.
   - Persists the selected state (`saveMusic`) so it remains active across all levels and restarts.

2. **Music Playback Interception**
   - Hooks `GameAPP` (`Update`, `PlayMusic`, `StopMusic`).
   - Loads replacement audio resources from `englishmusic/` (e.g., `englishmusic/original/`) via Unity `Resources` / `UIResourcesLoader`.
   - Releases inactive decoded clip references (`Decoded music: released %u inactive references; %zu current clips`) and falls back to the official clip if a custom resource is missing (`Music resource unavailable; retaining official clip: %s`).

## Future Windows Equivalent

When ready to implement the same feature on Windows (PC), a **BepInEx IL2CPP C# plugin** can mirror this behavior without native C++ hooking:
- Hook Settings menu initialization to add the music toggle button.
- Persist the selection via `PlayerPrefs` or BepInEx config.
- Hook `GameAPP.PlayMusic` / `StopMusic` to swap `AudioClip`s based on the saved preference.
