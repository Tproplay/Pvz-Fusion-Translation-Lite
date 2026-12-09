# Arabic Localization (`ar`)

This directory contains the Arabic translation for **Plants vs. Zombies: Fusion (v4.2+)**, maintained independently from the English (`en`) localization.

## Directory Structure

- `locale.json` — Locale metadata (`code`, `name`, `native_name`, `font`, `game_version`)
- `Fonts/` — Place the Arabic `.ttf` font here as `Arabic.ttf` (referenced by `locale.json`)
- `Strings/` — Core UI, buff, and regex translation JSONs (plus `changelog.txt`)
- `Almanac/` — Plant and zombie almanac translations
- `Editor/` — Level creator / editor translations
- `Enums/` — Enum display-name translations
- `Textures/` — Localized UI textures (optional; falls back to `en` or base game if omitted)

## Building & Testing

Build the PC version with the Arabic locale:

```powershell
python scripts/build_pc.py --locale ar
```

## Contributing

Please submit all `localization/ar/` updates via a **Pull Request** against `main`.
