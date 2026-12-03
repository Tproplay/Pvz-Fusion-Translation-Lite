# PvZ Fusion Translation Project Rules

## Build & Release Protocol

### 1. Local Testing & Iterative Development
* **Default Target**: Build **only the PC version** to `build/PC_PVZ-Fusion-4.1/` using `scripts/build_pc.py`.
* **Constraint**: Do not build the Android APK during iterative testing or debugging unless explicitly asked by the user.
* **No ZIP Packaging During Testing**: Do not run `scripts/package_pc_zip.py` during iterative development. The user directly tests the game from `build/PC_PVZ-Fusion-4.1/PlantsVsZombiesRH.exe`. Only package ZIP files when explicitly preparing an official release for GitHub / Google Drive.
* **Rebuild, Commit & Push After Each Prompt**: During iterative development, rebuild the PC version, commit changes, and push to `origin/main` after each prompt.

### 2. Releasing to GitHub & Google Drive
* **Default Target**: Always build and package **both platforms**:
  * **PC Build**: Run `scripts/build_pc.py`, then package via `scripts/package_pc_zip.py` (`build/PvZ-Fusion-4.1-English-PC.zip`).
  * **Android Build**: Run `scripts/build_android.py` to compile mobile metadata/bundles, assemble the APK, and sign with `uber-apk-signer.jar` (`build/android-41/PvZ-Fusion-4.1-English-Android.apk`).
  * **Harmony Fix**: Package via `scripts/package_harmony_fix.py` (`build/BepInEx-Harmony-Fix-v4.1.zip`) if applicable.
  * **Custom Level Converter**: Regenerate `localization/en/Strings/eventnode_port_map.json` via `scripts/tools/generate_eventnode_map.py` and package `build/PvZ-Fusion-Custom-Level-Converter.zip` via `scripts/package_converter.py` for every version release.
* **Documentation & Verification**: Compute SHA256 checksums and file sizes, update release notes in `docs/release-notes/`, commit, and push to `origin/main`.
* **Distribution Mirrors**:
  * **Google Drive**: Update existing file IDs in-place using `gdrive mutate update`.
  * **GitHub Release**: Update release metadata and assets for `v4.1` using `scripts/publish_github_release.py`.

### 3. Translation Data & Integrity Rules
* **Strict JSON-Only Translations**: Never hardcode Chinese→English translations or dictionary mappings directly inside Python scripts. All translations must be stored in the appropriate JSON files under `localization/<locale>/Strings/` (e.g., `translation_strings.json`, `odyssey_evolution.json`, `abyss_buffs.json`) or structured files (`travel_buffs.json`, `tips_fs.json`). Scripts must only act as loaders/builders that read from these files.
* **Regex 1-Based Numbering**: In `translation_regexs.json`, all dynamic capture group replacements must strictly use 1-based indexing (`{1}`, `{2}` or `$1`, `$2`). Never use `{0}` as a group reference.
* **Screenshot Cleanup Policy**: When processing untranslated UI screenshots from `localization/untranslated_screenshot/`, delete only the processed `.png` files after verification. Never delete or remove the directories/subfolders themselves.
* **Protected Internal Enums**: Never translate enum names and identifiers that are parsed dynamically via reflection or `Enum.Parse()` (such as entries listed in `localization/en/Strings/shooting_group_names.json`), as translating them causes runtime crashes and corrupts save files.
* **Version Docstrings & Banners**: When updating the project to a new game version, update all script docstrings and console banners in `scripts/*.py` to reflect the new version number.
* **Version Section Markers**: When updating to a new game version, add a section marker in `localization/<locale>/Strings/translation_strings.json` in the format `"-------Version-4.2": "Version-4.2------"` (matching the new version number).
* **Dedicated Changelog File**: Do not store the version changelog in `translation_strings.json`. Store the English changelog in `localization/en/Strings/changelog.txt` (paired with `localization/Dumps/changelog.txt`).
* **Refresh Dumps on Every Update**: Whenever updating to a new game version or refreshing base game files, re-extract the bundle TextAssets (`DetailStrings.json`, `LawnStrings.json`, `LevelCreatorHelp.json`, `PlantEvolutionData.json`, `ShootingAlmanacIndex.json`, `TalentData.json`, `ZombieStrings.json`) from `data.unity3d.orig` into `localization/Dumps/` using `scripts/extract_text_assets.py` (and refresh any updated metadata dumps) before auditing or translating.
