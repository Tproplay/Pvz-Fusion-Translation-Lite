# Plants vs. Zombies: Fusion v4.2 — English & Persian Release (PC & Android)

A complete English and Persian translation release of **Plants vs. Zombies: Fusion (植物大战僵尸: 融合版) v4.2** for both Windows PC and Android (available in **Lite** and **Enhanced** editions).

---

## 🚨 Hotfix 8 (Dec 30, 2026)
- **English Localization (`en`)**:
  - Added the entity-name consistency audit system (`scripts/tools/audit_names.py`) with `glossary_overrides.json` and standardized drifted plant/zombie names to `high=0` (including **Cherrizilla**, **Kaledera Eruptor**, and **Maelonstorm**).
  - Matched the exact `global-metadata.dat` key for the **Photon Splitter** / **Axion Orbiter** unlock string (`0ddebf5`).
- **Persian Localization (`fa`)**:
  - Matched the exact `global-metadata.dat` key for the **Photon Splitter** / **Axion Orbiter** unlock string (PR #28).
  - Added Persian (`fa`) support and port map to the Custom Level Converter.
- **Italian Localization (`it`)**:
  - Added base Italian (`it`) localization scaffold with Teyliu 4.2 overlay and translated changelog/port map (not yet included in release binaries).
- **Dev Tools & Automation**:
  - Integrated terminology audit reports and `parallel_universe_monos.json` table into `PvzFusionLocalizer`.
  - Updated `build-release.yml` to automatically increment the release title's hotfix number after a successful build.

---

## 🚨 Hotfix 7 (Dec 26, 2026)
- **English Localization (`en`)**:
  - Restored missing stats, traits, mechanics, and tips across **171** Zombie Almanac entries (`ZombieStringsTranslate.json`, PR #27).
  - Reverted plant `Zombizilla` references back to `Cherrizilla` across strings, travel buffs, and almanac entries (PR #26).
  - Aligned `Photon Splitter` / `Axion Orbiter` unlock key spacing and names.
- **Persian Localization (`fa`)**:
  - Added full **Persian (`fa`)** PC & Android release builds (Lite and Enhanced), merged via PR #22.
  - Restored missing stats, traits, mechanics, and fixed translation errors across **140** Zombie Almanac entries and **391** Plant Almanac entries (PR #27).
- **Android Enhanced Audio Fix**:
  - Switched Android Enhanced replacement music clips from `Streaming` to `CompressedInMemory` (`scripts/lib/bundle_media.py`) to eliminate in-game music glitches and stalls.
- **Credits & Release Pipeline**:
  - Added Language Credits (**English:** Tproplay, AmirHosein; **Persian:** AmirHosein) in `README.md` and locale READMEs.
  - Encrypted Google Drive release uploads as header-encrypted `.7z` archives and added download tracking (`download-stats` branch).

---

## 🚨 Hotfix 6 (Dec 14, 2026)
- **Plant Naming & Unlock Fixes**:
  - Renamed `Ultimate Gatling Turret` → `Apeacalypse Minigun`, `Ultimate Laser Turret` → `Apeacalypse Railgun`, `Ultimate Vulcan Bouncy-shroom` → `Napalm-shroom`, and `Ultimate Vulcan Sticky-shroom` → `Magma-shroom` across `translation_strings.json` and `odyssey_evolution.json`.
  - Fixed the `Photon Splitter` / `Axion Orbiter` Odyssey unlock key spacing in `odyssey_evolution.json` so it matches `global-metadata.dat` in-game.
- **Almanac, Strings & Textures**:
  - Translated `护盾保护` as `Shield Protection`, updated `LawnStringsTranslate.json` and `PlantType.json`, and updated localized `Menu` textures.
  - Removed 15 protected enum identifier entries from `translation_strings.json` (kept in `shooting_group_names.json`).
- **Multi-Language Support**:
  - Added the `localization/ar/` Arabic localization scaffold.

---

## 🚨 Hotfix 5 (Dec 3, 2026)
- **Enhanced Edition (PC & Android)**:
  - Added official **Enhanced** builds alongside **Lite**, bundling custom Almanac textures (`plant.png`, `Almanac_PlantCard.png`, `Almanac_ZombieBack.png`, `Almanac_ZombieCard.png`, `Almanac_ZombieWindow.png`, `Almanac_ZombieWindow2.png`, `SeedChooser_Background.png`) and `19` enhanced `AudioClip` tracks.
  - Updated `texture_targets.json` to map `plant.png` (`1920×1080`) directly to the game's `plant` texture and removed unused pool ground overrides.
- **Almanac, Travel Buffs & Mode Stat Accuracy**:
  - Audited all gameplay info entries against the live v4.2 Chinese bundle (`data.unity3d.orig`), updating outdated stats, cooldowns, radii, and mechanics across **156 Plant Almanac** entries (`LawnStringsTranslate.json`) and **41 Zombie Almanac** entries (`ZombieStringsTranslate.json`).
  - Fixed **17** stat/mechanic discrepancies in `travel_buffs.json`, added **27** missing evolution route names in `odyssey_evolution.json`, added missing `WhileLoopNode` help in `LevelCreatorHelpTranslate.json`, cleaned up redundant tags in `tips_iz.json`, and translated remaining Credits/Shortcuts rules in `translation_regexs.json`.
- **Pipeline & Validation**:
  - Refreshed `localization/Dumps/` from the live v4.2 bundle and added CI validation (`.github/workflows/validate.yml` + `scripts/tools/validate_localization.py`).

---

## 🚨 Hotfix 4 (Dec 1, 2026)
- **Font, Arrow & Formatting Fixes**:
  - Merged native arrow glyphs (`←`, `↑`, `→`, `↓`, `↔`) and fullwidth `＋`/`－` mappings into `English.ttf`, restoring crisp native arrows across modifiers, Almanac entries, and Nutris buttons.
  - Replaced unsupported `◆` glyphs and `\t` tabs with clean formatting, replaced `|` separators with newlines in `travel_buffs.json`, and highlighted all plant names in red (`<color=red>`) across Odyssey & Transmutation modifiers.
  - Brightened dark hex colors in `DetailStringsTranslate.json` (`#FF4D4D`, `#38BDF8`, `#4ADE80`, `#C084FC`, `#FACC15`) for better readability.
  - Restored `thanks.png` to `2800×1200` and matched Sprite `thanks` by name.
- **UI, Modifier & Almanac Fixes**:
  - Fixed the empty **Combat Stats** panel in the `H`-hotkey **Plant Info** (`PlantDataMenu`) menu by preserving the fullwidth `：` delimiter and trailing `\n` in `GetPlantInfo()` stat strings.
  - Fixed the **Perpetual Motion** (`永动机`) modifier showing `$5` by anchoring `^(\d+)分$` in `translation_regexs.json` and adding the exact v4.2 string.
  - Synced plant names (`Doominator`, `Thornminator`, `Buckshot Commando`, `Napalm-shroom`), updated Pea-shroom series attack intervals (`/2.25s` → `/1.5s`), translated `动物`/`空军` route labels, and updated Parade Float & Dolphin Gargantuar flavor texts.
- **Pipeline & Maintenance**:
  - Added per-field exact Chinese `source` matching with stale-field reporting for `LawnStrings`, `ZombieStrings`, and `travel_buffs.json`.
  - Moved the v4.2 changelog into dedicated `translation-data/Strings/changelog.txt` (`Disclaimer` scaled to `160%`), refactored `scripts/` with `scripts/lib/` and `18` unit tests (`tests/test_toolkit.py`), and merged PR #8 with dynamic version detection.

---

## 🚨 Hotfix 3 (Nov 30, 2026)
- **Nutris & Modifier Console Button Rendering**:
  - Fixed `load_pc_translations` in [build_metadata_translation.py](../../scripts/build_metadata_translation.py) so non-CJK UI symbol keys (`←`, `→`, `↓`, `＋`, `－`) are loaded and translated in `global-metadata.dat` (`Left`, `Right`, `Down`, `+`, `-`), fixing blank Nutris directional buttons and blank `+`/`-` buttons in the Fruit Ninja Modifier Console.
- **Additional UI & Console Translations**:
  - Translated `无` -> `None`, `植物类型` -> `Plant Type`, `僵尸类型` -> `Zombie Type`, and `僵尸词条` -> `Zombie Modifier` (removed from `shooting_group_names.json`).
  - Added missing strings: Railgun HUD (`[1]Railgun: `, `Railgun cooldown reset`), `Precision Strike · `, Execution Log (`Start Recording`, `Clear`, `Clear Log`), `All card cooldowns cleared`, standalone `Cautious` lane descriptions, and modifier console error messages (`Name does not exist or is not unique...`, `Invalid command format...`).
  - Standardized `The Gods: Evolution` -> `The Gods: Evolved`.
- **Tools & Build**:
  - Updated `build_pc.py` defaults to `v4.2` and released updated `PvZ-Fusion-Custom-Level-Converter.zip` (`272` nodes, `657` ports).

---

## 🚨 Hotfix 2 (Nov 29, 2026)
- **Nutris & Mini-Game UI Fixes**:
  - Updated `build_metadata_translation.py` to translate Unicode arrow literals (`←`, `→`, `↓`) in `global-metadata.dat` into `Left`, `Right`, and `Down` so Nutris directional buttons render properly.
  - Added missing Fruit Ninja / Nutris modifier, command placeholder, and screen-edge unlock strings (`Unlock from top/left/right side of screen`, `Greatblade hit radius increased by {0}%`, `Command, e.g.: add Nut Guard / set Power 10 / remove Ricochet 1`).
- **The Gods: Evolved & Naming Fixes**:
  - Protected additional internal enum/spawn-plan keys (`僵尸类型`, `僵尸词条`, `无`, `植物类型`) in `shooting_group_names.json` to ensure wave spawning works reliably.
  - Renamed `God of War` -> `Chrrizilla` across Odyssey/Almanac files.
  - Added missing UI strings (`Zombies entered your house!`, `changelog.txt` trailing padding, and Shooting route names).

---

## 🚨 Hotfix 1 (Nov 29, 2026)
- **The Gods: Evolved Wave Fix**:
  - Protected `Shooting_*` enum group keys (`动物`, `空军`, `慎行`, `护盾保护`, `爆炸保护`, `系统`) in `shooting_group_names.json` to fix `Enum.Parse` crashes preventing zombie waves from starting in "The Gods: Evolved" levels.
- **UI & Almanac Fixes**:
  - Resized `thanks.png` to native `1400×600` so the credits screen is no longer zoomed in.
  - Removed `<u>` / `</u>` tags from Zombie Almanac entries.
  - Wrapped `The Gods: Evolution\n- Purgatory` onto two lines on the menu button.
  - Added missing UI strings (`boss刷怪池：` -> **Boss Spawn Pool: **, `落下` -> **Drop**, and Fork Protection requirement lines).

---

## 🌟 What's New in v4.2

- **Updated to Official PvZ Fusion v4.2**:
  - Full English translation support for all newly added v4.2 plants, zombies, modes, modifiers, and UI strings.
- **New Adventure Mode: Parallel Universe (`平行时空`)**:
  - Translated the standalone Parallel Universe Almanac stored in `MonoBehaviour` assets via [parallel_universe_monos.json](../../localization/en/Strings/modes/parallel_universe_monos.json) (**29 Plants**, **11 Zombies**, and tutorial dialogues).
  - Translated Parallel Universe UI & Quick Fusion strings (`View Fusions ({0})`, `Unlocked`, `Unlock {0} Plants of Your Choice`, `Confirm {0}/{1}`, `Upgrade: Attract`, etc.).
- **20 New Plants**:
  - **Standard Series**: `Hypno Spikeweed`, `Potted Squash`, `Doom Spikeweed`, `Umbrella Spikeweed`, `Silver Spikeweed`, `Gold Spikeweed`, `Sun Threepeater`, `Triple Magnet-shroom`, `Triple Puff-shroom`, `Silver Threepeater`, `Gold Threepeater`, `Triple Hypno-shroom`, `Star Threepeater`, `Sky Threepeater`, `Triple Chomper`, `Triple Sea-shroom`, `Lumino-Squash`.
  - **Odyssey & Mystery Mode**: `Dreadnought Cattail`, `Titan Doom-nut`, `Titan Doom Spikeweed`.
- **4 New Zombies**:
  - `Buckethead Pole Vaulter`, `Parade Float`, `Dolphin Gargantuar`, `Zombie Dolphin`.
- **New Mini-Games & Mode Updates**:
  - **The Gods: Evolution — Fruit Ninja** (`诸神进化：水果忍者`): Full support for Melon Ninja modifier cards (`FruitBuffType.json`), exclusive melon upgrades, Railgun Nuke Melon, and modifier console.
  - **The Gods: Evolution — It Takes Two** (`诸神进化：双人成行`): Translated match recording, past-self co-op prompts, and storage UI.
  - **Nutris** (`坚果俄罗斯方块`): Translated Wall-nut Tetris HUD, controls, and score/line counters.
- **New Buffs, Synergies & Modifiers**:
  - **Odyssey & Synergies**: `Tidal Surge`, `Fight Fire with Fire`, `Cherry Sky-Strike`, `Mycelial Synergy`, `Ember Spirit`, `Supermassive`, `Trinity`, `Focused Laser`, `Biting Frost`, `Perpetual Motion`, `Obsidian Bastion`, `Magnetic Shield`, `Mag-Tech`, `Detonation Arsenal`, `Charged Strike`, `Snowballing`.
  - **Travel & Cursed Difficulty Modifiers**: `Pride`, `Envy`, `Destroy to Rebuild`, `Clown Party`, `Imp Mischief`, `Bully the Weak`, `In Droves`, `Self-Defense`, `Shifting Stars`, `Lone Wolf`, `Reanimation`, `Inflation Crisis`, `Hero's Exit`, `Leader Crisis`, `Bolt from the Blue`, `Luck Loan`, `Fickle Fate`, `Polarization`, `Budget Taste`, `Refined Taste`, and `Cycle 1 / 2 / 3 Enhancement`.
  - **God Evolution**: Added Blessings & Curses (`Competitive Spirit`, `Forged in Fire`, `1437`, `Share the Spoils`), Tactics/Groups, Infinity Stone Transmutations, and `Hyper-Transmutation: Infinity`.
- **Almanac & Build Improvements**:
  - Updated 6 modified `DetailStrings` entries (`Gameplay: Shovel`, `Plant Mechanics: Chill & Freeze`, `Plant Mechanics: Kelp Value`, `Plant Mechanics: Warp Status`, `Travel: Cursed Difficulty`, `Misc: Card Unlocks II`).
  - Updated [build_bundle.py](../../scripts/build_bundle.py) to patch length-prefixed UTF-8 strings in Parallel Universe `MonoBehaviour` objects.
  - Updated [build_metadata_translation.py](../../scripts/build_metadata_translation.py) to exclude `in_level_overrides` entries from modifier normalization validation.

---

## 📦 Downloads & Verification

| Platform | File | Size | SHA-256 Checksum | Google Drive Mirror |
| :--- | :--- | :--- | :--- | :--- |
| **PC (Windows — Lite)** | [`PvZ-Fusion-4.2-English-PC.zip`](https://github.com/Tproplay/Pvz-Fusion-Translation-Lite/releases/download/v4.2/PvZ-Fusion-4.2-English-PC.zip) | 496.62 MB | `2191f7e652b25f932c4b3491a1a111679fb2c7c4ddb2740aced0d276d98780df` | [PC Lite Drive Mirror](https://pvz-fusion-gdrive-counter.gdrive-counter.workers.dev/v4.2-pc-lite) |
| **PC (Windows — Enhanced)** | [`PvZ-Fusion-4.2-English-Enhanced-PC.zip`](https://github.com/Tproplay/Pvz-Fusion-Translation-Lite/releases/download/v4.2/PvZ-Fusion-4.2-English-Enhanced-PC.zip) | 566.90 MB | `5abda6b7b969c601018c5109b82d4e25118472cb89cbb31a6e33b7766f30aa5f` | [PC Enhanced Drive Mirror](https://pvz-fusion-gdrive-counter.gdrive-counter.workers.dev/v4.2-pc-enhanced) |
| **Android (Lite)** | [`PvZ-Fusion-4.2-English-Android.apk`](https://github.com/Tproplay/Pvz-Fusion-Translation-Lite/releases/download/v4.2/PvZ-Fusion-4.2-English-Android.apk) | 642.52 MB | `089ef74d76ed18e4311b53faf1ba55cc1d4a7f9f3a00317e16f6684f872589c1` | [Android Lite Drive Mirror](https://pvz-fusion-gdrive-counter.gdrive-counter.workers.dev/v4.2-android-lite) |
| **Android (Enhanced)** | [`PvZ-Fusion-4.2-English-Enhanced-Android.apk`](https://github.com/Tproplay/Pvz-Fusion-Translation-Lite/releases/download/v4.2/PvZ-Fusion-4.2-English-Enhanced-Android.apk) | 713.44 MB | `a2b7e0367e5e96194548f7f5253497bfae45e4e4a044f05cb4ef33f5b36c9217` | [Android Enhanced Drive Mirror](https://pvz-fusion-gdrive-counter.gdrive-counter.workers.dev/v4.2-android-enhanced) |
| **Custom Level Converter** | [`PvZ-Fusion-Custom-Level-Converter.zip`](https://github.com/Tproplay/Pvz-Fusion-Translation-Lite/releases/download/v4.2/PvZ-Fusion-Custom-Level-Converter.zip) | 26.22 KB | `58dab7bc19a64d71ddbab30fcc25a3af26ec5889525ec38b10980f08c16508c9` | [Converter Drive Mirror](https://pvz-fusion-gdrive-counter.gdrive-counter.workers.dev/v4.2-converter) |

### 🌐 Google Drive Release Folder
- [Version 4.2 Folder](https://pvz-fusion-gdrive-counter.gdrive-counter.workers.dev/v4.2-folder)
- [PvZ Fusion Translation Releases Folder](https://pvz-fusion-gdrive-counter.gdrive-counter.workers.dev/releases-folder)
