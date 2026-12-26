# Persian Localization (`fa`)

This directory contains the Persian translation for **Plants vs. Zombies: Fusion (v4.2+)**, maintained independently from the English (`en`) localization.

**Credits:** AmirHosein

## Directory Structure

- `locale.json` — Locale metadata (`code`, `name`, `native_name`, `font`, `game_version`)
- `Fonts/` — `Persian.ttf` (referenced by `locale.json`)
- `Strings/` — Core UI, buff, and regex translation JSONs (plus `changelog.txt`)
- `Almanac/` — Plant and zombie almanac translations (plant and zombie names in Persian). Name glossaries live in `Strings/config/plant_name_map.json` and `Strings/config/zombie_name_map.json`, applied globally with `scripts/tools/apply_persian_plant_names.py` and `scripts/tools/apply_persian_zombie_names.py`
- `Editor/` — Level creator / editor translations
- `Enums/` — Enum display-name translations
- `Textures/` — Localized UI textures (optional; falls back to `en` or base game if omitted)

## Building & Testing

Build the PC version with the Persian locale:

```powershell
python scripts/build_pc.py --locale fa
```

## Contributing

Please submit all `localization/fa/` updates via a **Pull Request** against `main`.
