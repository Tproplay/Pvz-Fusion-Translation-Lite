# TranslationLiteRuntimeText

Single, build-once, version-independent runtime text replacement mod for **PvZ Fusion Translation Lite**.

## What It Does
- Patches only stable Unity / TextMeshPro rendering setters (`TMPro.TMP_Text.set_text`, `SetText`, `UnityEngine.UI.Text.set_text`) via reflection — **zero game-specific class dependencies**, so one compiled DLL works across game updates.
- Reads the embedded `TranslationLiteRuntimeText` `TextAsset` directly from `data.unity3d` via `Resources.Load<TextAsset>("TranslationLiteRuntimeText")` (works identically on PC and Android).
- **Dev override (PC only):** if a loose `TranslationLiteRuntimeText.json` sits next to the game executable, it takes priority and auto-reloads when modified.
- Applies rules in order: `exact` (`O(1)`) → compiled 1-based `regex` (`{1}`, `{2}`) → literal `replace` tokens, gated by a CJK/trigger-char fast path and a bounded LRU cache.

## Build

### BepInEx 6 (IL2CPP)
```powershell
dotnet build tools/TranslationLiteRuntimeText/TranslationLiteRuntimeText.csproj -c BepInEx
```
Output: `tools/TranslationLiteRuntimeText/bin/BepInEx/net6.0/TranslationLiteRuntimeText.BepInEx.dll`

### MelonLoader (IL2CPP)
Point `MelonLoaderDir` at your game's `MelonLoader/net6` directory:
```powershell
dotnet build tools/TranslationLiteRuntimeText/TranslationLiteRuntimeText.csproj -c MelonLoader -p:MelonLoaderDir="C:\path\to\game\MelonLoader\net6"
```
Output: `tools/TranslationLiteRuntimeText/bin/MelonLoader/net6.0/TranslationLiteRuntimeText.MelonLoader.dll`

## Rule Source
Edit `localization/<locale>/Strings/config/runtime_text.json` and rebuild the bundle (`scripts/build_pc.py` / `scripts/build_android.py`) — **no DLL rebuild is ever needed** when rules change.
