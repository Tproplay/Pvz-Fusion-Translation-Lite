# TranslationLite Runtime Mod

`TranslationLite` is a **build-once, version-independent** optional PC runtime mod for **PvZ Fusion Translation Lite**.

It translates strings that cannot be safely patched statically in `global-metadata.dat` or `data.unity3d` — such as protected enum/lookup display names, runtime-concatenated labels, and online server-loaded custom level strings — **without ever modifying game logic or requiring a DLL rebuild when game versions update**.

---

## Why Use It?

Static translation patches (`global-metadata.dat` / `data.unity3d`) cover almost the entire game on both PC and Android. However, a few categories cannot be safely altered at rest:

1. **Protected lookup/enum display names** — e.g. Shooting Almanac group tags (`爆炸保护` → `Blast Protection`, `裂空` → `Skystrider`, `战锤` → `Hammer`).
2. **Runtime-concatenated / dynamic strings** — e.g. `CherryDamage` → `Cherry Damage`, `TridentDamage` → `Trident Damage`, `2转` → `Rebirth 2`.
3. **Server-loaded online custom level strings** — titles, tips, and dynamic popup messages loaded from the custom level server after boot.

`TranslationLite` hooks only stable Unity/TextMeshPro rendering setters (`TMPro.TMP_Text.set_text`, `SetText`, `UnityEngine.UI.Text.set_text`) via reflection, so the backing IDs/enums stay intact in memory and the same `.dll` keeps working across game updates.

---

## Installation (PC)

### BepInEx 6 (IL2CPP)
1. Download `TranslationLite.BepInEx.dll` from the GitHub Release.
2. Place it in:
   ```text
   <Game Folder>/BepInEx/plugins/TranslationLite.BepInEx.dll
   ```
3. Launch the game. Check `BepInEx/LogOutput.log` for:
   ```text
   [Info   :TranslationLite] Installed 3 runtime text hook(s).
   [Info   :TranslationLite] TranslationLite v1.0.0 initialized.
   [Info   :TranslationLite] Loaded <N> runtime text rule(s) for locale 'en' from embedded TextAsset 'TranslationLiteRuntimeText'.
   ```

### MelonLoader (IL2CPP)
1. Download `TranslationLite.MelonLoader.dll` from the GitHub Release.
2. Place it in:
   ```text
   <Game Folder>/Mods/TranslationLite.MelonLoader.dll
   ```
3. Launch the game. Check the MelonLoader console/log for the same initialization lines above.

> **Note:** On unpatched/vanilla games without the embedded `TranslationLiteRuntimeText` asset, the mod logs a single warning and stays inert — it will never crash the game.

---

## How Rule Loading Works

1. **Embedded `data.unity3d` payload (default — PC & Android compatible):**
   - `scripts/build_pc.py` and `scripts/build_android.py` embed a `TextAsset` named **`TranslationLiteRuntimeText`** into `resources.assets` and register `translationliteruntimetext` in sorted `ResourceManager.m_Container`.
   - At runtime, `TranslationLite` lazily loads it on the first UI text call via `Resources.Load<TextAsset>("TranslationLiteRuntimeText")`.
2. **Optional PC dev override:**
   - Place a loose `TranslationLiteRuntimeText.json` next to `PlantsVsZombiesRH.exe`.
   - It takes priority over the embedded asset and automatically hot-reloads when the file timestamp changes (great for rapid testing without rebuilding `data.unity3d`).

---

## Rule Schema & Sources

The bundle builder (`scripts/lib/bundle_text_assets.py`) constructs `TranslationLiteRuntimeText` from:

- `localization/<locale>/Strings/config/runtime_text.json` *(base schema, `exact`, `replace`, `regex`, `exclude_objects`)*
- `localization/<locale>/Strings/modes/customlevel_strings.json` *(merged into `exact` without overriding explicit entries in `runtime_text.json`)*
- `localization/<locale>/Strings/modes/customlevel_regexs.json` *(merged into `regex`)*

```json
{
  "schema_version": 1,
  "locale": "en",
  "exact": {
    "裂空": "Skystrider",
    "爆炸保护": "Blast Protection"
  },
  "replace": {
    "CherryDamage": "Cherry Damage",
    "TridentDamage": "Trident Damage"
  },
  "regex": [
    {
      "pattern": "(\\d+)转",
      "replacement": "Rebirth {1}"
    }
  ],
  "exclude_objects": [
    "InputField",
    "SearchInput"
  ]
}
```

### Matching Pipeline (`RuntimeTextMatcher.cs`)
1. **Exact lookup (`O(1)`):** Checks `exact` first (covers protected Chinese display names directly).
2. **Fast-path gate:** Immediately skips strings containing no CJK characters and no replacement trigger character (zero overhead on numeric timers/ASCII UI).
3. **Regex rules:** Runs compiled rules with **1-based** capture groups (`{1}`, `{2}`, never `{0}`) and a 50ms timeout guard.
4. **Literal token replacements:** Applies `replace` longest-key-first.
5. **Bounded cache:** Stores up to 2,048 dynamic results to avoid repeated regex work.
6. **Object exclusion:** Skips UI components whose `GameObject.name` matches any substring in `exclude_objects`.

---

## Building from Source

Source lives in [`tools/TranslationLite/`](../tools/TranslationLite/README.md). Zero game-specific interop DLLs are required at compile time.

```powershell
# BepInEx 6 (IL2CPP)
dotnet build tools/TranslationLite/TranslationLite.csproj -c BepInEx

# MelonLoader (IL2CPP)
dotnet build tools/TranslationLite/TranslationLite.csproj -c MelonLoader -p:MelonLoaderDir="C:\path\to\game\MelonLoader\net6"
```

---

## Updating Translations (No DLL Rebuild Needed)

To add or update runtime rules:
1. Edit `localization/<locale>/Strings/config/runtime_text.json`, `modes/customlevel_strings.json`, or `modes/customlevel_regexs.json`.
2. Run `.venv\Scripts\python.exe scripts/tools/validate_localization.py`.
3. Rebuild the bundle (`scripts/build_pc.py` / `scripts/build_android.py`).

`TranslationLite.BepInEx.dll` stays pinned and untouched across updates.
