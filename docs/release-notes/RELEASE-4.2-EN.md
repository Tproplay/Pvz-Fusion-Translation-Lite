# Plants vs. Zombies: Fusion v4.2 — English Release (PC & Android)

A complete English translation release of **Plants vs. Zombies: Fusion (植物大战僵尸: 融合版) v4.2** for both Windows PC and Android.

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
| **PC (Windows)** | [`PvZ-Fusion-4.2-English-PC.zip`](https://github.com/Tproplay/Pvz-Fusion-Translation-Lite/releases/tag/v4.2) | 491.93 MB | `0f45703febb81744d0afe49c826acf24d1bb30ff49b8c1d8cc3c27f85e343939` | [PC Drive Mirror](https://drive.google.com/file/d/144wpRsiN0O4dCPFkzwcwrfFgXONGgCq4/view?usp=sharing) |
| **Android** | [`PvZ-Fusion-4.2-English-Android.apk`](https://github.com/Tproplay/Pvz-Fusion-Translation-Lite/releases/tag/v4.2) | 639.19 MB | `9417d07c7ae8c0bfc0ed48418810aefafef2843788c9d6046d2db0e932576a13` | [Android Drive Mirror](https://drive.google.com/file/d/1xLQUsHAmRqggBsJV7WXIbdWJKRurUkSH/view?usp=sharing) |

### 🌐 Google Drive Release Folder
- [Version 4.2 Folder](https://drive.google.com/drive/folders/1wY730XxCc7oFpocK8AUOBmIa4r5t9MpB?usp=sharing)
