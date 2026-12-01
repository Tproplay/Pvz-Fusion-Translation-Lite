# Plants vs. Zombies: Fusion v4.2 — English Release (PC & Android)

A complete English translation release of **Plants vs. Zombies: Fusion (植物大战僵尸: 融合版) v4.2** for both Windows PC and Android.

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
  - Fixed `load_pc_translations` in [build_metadata_translation.py](file:///c:/Users/Tproplay/Desktop/Programming/Pvz%20Fusion%20Translation/scripts/build_metadata_translation.py) so non-CJK UI symbol keys (`←`, `→`, `↓`, `＋`, `－`) are loaded and translated in `global-metadata.dat` (`Left`, `Right`, `Down`, `+`, `-`), fixing blank Nutris directional buttons and blank `+`/`-` buttons in the Fruit Ninja Modifier Console.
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
  - Translated the standalone Parallel Universe Almanac stored in `MonoBehaviour` assets via [parallel_universe_monos.json](file:///c:/Users/Tproplay/Desktop/Programming/Pvz%20Fusion%20Translation/translation-data/Strings/parallel_universe_monos.json) (**29 Plants**, **11 Zombies**, and tutorial dialogues).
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
  - Updated [build_bundle.py](file:///c:/Users/Tproplay/Desktop/Programming/Pvz%20Fusion%20Translation/scripts/build_bundle.py) to patch length-prefixed UTF-8 strings in Parallel Universe `MonoBehaviour` objects.
  - Updated [build_metadata_translation.py](file:///c:/Users/Tproplay/Desktop/Programming/Pvz%20Fusion%20Translation/scripts/build_metadata_translation.py) to exclude `in_level_overrides` entries from modifier normalization validation.

---

## 📦 Downloads & Verification

| Platform | File | Size | SHA-256 Checksum | Google Drive Mirror |
| :--- | :--- | :--- | :--- | :--- |
| **PC (Windows)** | [`PvZ-Fusion-4.2-English-PC.zip`](https://github.com/Tproplay/Pvz-Fusion-Translation-Lite/releases/tag/v4.2) | 494.51 MB | `fc8062a8a736047ea07c503af7e393c5b60e4c38845f1c30bd9f7cab3252aedf` | [PC Drive Mirror](https://drive.google.com/file/d/144wpRsiN0O4dCPFkzwcwrfFgXONGgCq4/view?usp=sharing) |
| **Android** | [`PvZ-Fusion-4.2-English-Android.apk`](https://github.com/Tproplay/Pvz-Fusion-Translation-Lite/releases/tag/v4.2) | 640.18 MB | `daf3e5469ce794e3008ceefcc27d07a0fd1d16f072968988711099e5f2cc82cb` | [Android Drive Mirror](https://drive.google.com/file/d/1xLQUsHAmRqggBsJV7WXIbdWJKRurUkSH/view?usp=sharing) |
| **Custom Level Converter** | [`PvZ-Fusion-Custom-Level-Converter.zip`](https://github.com/Tproplay/Pvz-Fusion-Translation-Lite/releases/download/v4.2/PvZ-Fusion-Custom-Level-Converter.zip) | 34.46 KB | `4b5ee4c6c42e5b75f711d2f3124a664327253782fd91f2fc9988f28283a78df8` | [Converter Drive Mirror](https://drive.google.com/file/d/1-IDkf0dmqLkaIBYpWeSGc36VwwVnNsDd/view?usp=sharing) |

### 🌐 Google Drive Release Folder
- [Version 4.2 Folder](https://drive.google.com/drive/folders/1wY730XxCc7oFpocK8AUOBmIa4r5t9MpB?usp=sharing)
