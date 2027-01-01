# Plants vs. Zombies: Fusion v4.3 — English Release (PC & Android)

An initial English translation release of **Plants vs. Zombies: Fusion (植物大战僵尸: 融合版) v4.3** for both Windows PC and Android (available in **Lite** and **Enhanced** editions).

> [!NOTE]
> **Early v4.3 Release:** This release may still contain some untranslated Chinese text. Please report any untranslated text or visual issues on [Discord](https://discord.gg/mDeAWbfnKP) or via GitHub Issues so they can be fixed in upcoming hotfixes.

---

## 🚨 Hotfix 1 (Jan 1, 2027)
- **World Whack Z & Rebirth Shop Translations (`en`)**:
  - Translated **33** additional World Whack Z, Rebirth Shop, endgame, color-tagged, ready/upgrade/radius, and fullwidth-parenthesis strings (`1cceffa`, `26cf55a`, `2cec969`, `0af5834`).
  - Translated `红眼` and Precision Strike Giga strings (`d59638b`).
- **Release Pipeline**:
  - Switched base game downloads in [build-release.yml](../../.github/workflows/build-release.yml) to authenticated `rclone backend copyid` to avoid Google Drive anonymous download quotas (`7157e07`).
  - Guarded `rclone` installation so it is skipped when already installed (`30cfc21`).

---

## 🌟 What's New in v4.3

- **Updated to Official PvZ Fusion v4.3**:
  - Initial English translation support for newly added v4.3 plants, zombies, modes, modifiers, and UI strings.
- **22 New Plants & 12 New Zombies**:
  - Added all **22 new plants** and **12 new zombies** to `LawnStringsTranslate.json`, `ZombieStringsTranslate.json`, and `PlantType.json` (`6e592d1`, `601443a`).
  - Synced all updated v4.3 Almanac fields, entity renames, and **9 mini-boss** Almanac entries (`899f80f`, `5767372`, `7b2ad64`).
  - Updated **Dreadnought Cattail** and **Wall-nut XXXXL** condition label from `Mystery Mode` to `Harvest Mode` (`601443a`).
- **New Modes, UI & Textures**:
  - Translated **World Whack Z** (`HammerSimulatorText`), **Rebirth Shop**, **Parallel Universe** plant/zombie names and `ParallelTimeOpening` storybook, **Rogue Shooting** cards, **Shooting Almanac** tactic group labels, **Odyssey / Ascension / Molten** modifiers, and `Adventure Expanded` header/description.
  - Renamed `雪皇` label to **Iceborg** (`fbf7ce3`, `1dc9fce`) and patched `PlantCategory` `InspectorName` attributes (`ea5e408`).
  - Patched `SelectorScreen_Sandbox` button and highlight textures (`f4ec399`) and added `English.ttf` missing glyphs / bullet replacements (`d6a9a27`, `a5cb50b`).
- **Pipeline & Maintenance**:
  - Stripped UTF-8 BOM in [bundle_text_assets.py](../../scripts/lib/bundle_text_assets.py) and [extract_text_assets.py](../../scripts/extract_text_assets.py) for v4.3 `LawnStrings` compatibility (`6e592d1`).
  - Updated [build-release.yml](../../.github/workflows/build-release.yml) to target v4.3 base files and `Version 4.3` Drive folders (`601443a`).

---

## 📦 Downloads & Verification

| Platform | File | Size | SHA-256 Checksum | Google Drive Mirror |
| :--- | :--- | :--- | :--- | :--- |
| **PC (Windows — Lite)** | [`PvZ-Fusion-4.3-English-PC.zip`](https://github.com/Tproplay/Pvz-Fusion-Translation-Lite/releases/download/v4.3/PvZ-Fusion-4.3-English-PC.zip) | 534.52 MB | `d25f10195fdf86f744fcaef015903b625c546cd2486efb9c7466024afef7726a` | [Releases Folder](https://pvz-fusion-gdrive-counter.gdrive-counter.workers.dev/releases-folder) |
| **PC (Windows — Enhanced)** | [`PvZ-Fusion-4.3-English-Enhanced-PC.zip`](https://github.com/Tproplay/Pvz-Fusion-Translation-Lite/releases/download/v4.3/PvZ-Fusion-4.3-English-Enhanced-PC.zip) | 605.01 MB | `cbf60cacedab6cf3dcc6edf53852acac09897564df5b5e22d6c91b77faaa80ee` | [Releases Folder](https://pvz-fusion-gdrive-counter.gdrive-counter.workers.dev/releases-folder) |
| **Android (Lite)** | [`PvZ-Fusion-4.3-English-Android.apk`](https://github.com/Tproplay/Pvz-Fusion-Translation-Lite/releases/download/v4.3/PvZ-Fusion-4.3-English-Android.apk) | 682.96 MB | `9405a2e64fb1ee28f882b7b06fa1e3d68052e0dbf84e7270bfdaa7175044a03f` | [Releases Folder](https://pvz-fusion-gdrive-counter.gdrive-counter.workers.dev/releases-folder) |
| **Android (Enhanced)** | [`PvZ-Fusion-4.3-English-Enhanced-Android.apk`](https://github.com/Tproplay/Pvz-Fusion-Translation-Lite/releases/download/v4.3/PvZ-Fusion-4.3-English-Enhanced-Android.apk) | 753.82 MB | `0a7b0ac0e2cbdf17a992a2bc5e927d3deb5138bcdc3a67e5b7197b3c67758e7d` | [Releases Folder](https://pvz-fusion-gdrive-counter.gdrive-counter.workers.dev/releases-folder) |

### 🌐 Google Drive Release Folder
- [PvZ Fusion Translation Releases Folder](https://pvz-fusion-gdrive-counter.gdrive-counter.workers.dev/releases-folder) (`Version 4.3/English/`)
- 🔐 **Archive Password**: `Tproplay` (Google Drive `.7z` archives use header encryption to avoid automated Drive checks — extract with 7-Zip, WinRAR, or ZArchiver using this password).
