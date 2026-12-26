# English Localization Pack (`localization/en/`)

Structured translation data for *Plants vs. Zombies: Fusion* (v4.2).

**Credits:** Tproplay, AmirHosein

## Folder Layout

```text
localization/en/
├── locale.json                            # Language pack metadata
├── Almanac/                               # Plant & Zombie Almanac + type tables
│   ├── LawnStringsTranslate.json          # Sorted by seedType
│   ├── ZombieStringsTranslate.json        # Sorted by theZombieType
│   ├── DetailStringsTranslate.json
│   ├── PlantType.json                     # Sorted by numeric ID
│   ├── ZombieType.json                    # Sorted by numeric ID
│   └── Rule.md
├── Editor/                                # Level Editor & Custom Level Converter data
│   ├── LevelCreatorHelpTranslate.json
│   └── eventnode_port_map.json
├── Strings/
│   ├── core/                              # Core exact strings, regexes & changelog
│   │   ├── translation_strings.json
│   │   ├── translation_regexs.json
│   │   └── changelog.txt
│   ├── modes/                             # Mode-specific dictionaries & level tips
│   │   ├── abyss_buffs.json
│   │   ├── odyssey_evolution.json
│   │   ├── travel_buffs.json
│   │   ├── parallel_universe_monos.json
│   │   ├── tips_fs.json
│   │   └── tips_iz.json
│   ├── android/                           # Android-specific overrides & fallbacks
│   │   ├── android_metadata_strings.json
│   │   ├── android_modifier_titles.json
│   │   └── android_required_overrides.json
│   └── config/                            # Internal maps, guards & overrides
│       ├── almanac_type_map.json
│       ├── custom_iz_level_map.json
│       ├── in_level_overrides.json
│       ├── runtime_backing_strings.json
│       └── shooting_group_names.json
├── Enums/                                 # Enum ID/name tables (preserves IL2CPP contiguous field order)
├── Fonts/                                 # English.ttf
└── Textures/                              # Game/, Logo/, Menu/, Particles/, Texture_TOC.json
```
