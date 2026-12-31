# PvZ Fusion Translation Rules

## Iterative Dev & Testing
- **PC Only**: Run `scripts/build_pc.py` → `build/PC_PVZ-Fusion-4.1/PlantsVsZombiesRH.exe`.
- **Skip**: Never build Android APKs or run `scripts/package_pc_zip.py` unless explicitly asked.
- **Per-Prompt Loop**: After applying fixes, rebuild PC, commit, and push to `origin/main`.
- **Releases / Version Bumps**: Use `/release` or `/version-update` workflows.

## Data & Integrity
- **JSON-Only**: Never hardcode ZH→EN strings/dicts in Python. Keep translations in `localization/<locale>/Strings/` (`translation_strings*.json`, `odyssey_evolution.json`, `abyss_buffs.json`, `travel_buffs.json`, `tips_fs.json`); scripts only load/build.
- **Regex**: Strictly 1-based groups (`{1}`, `{2}` or `$1`, `$2`) in `translation_regexs.json`. Never `{0}`.
- **Screenshots**: In `localization/untranslated_screenshot/`, delete only verified `.png` files—never subfolders.
- **Protected Enums**: Never translate `Enum.Parse()`/reflection IDs (e.g., `localization/en/Strings/shooting_group_names.json`).
- **Changelog**: Store English changelog in `localization/en/Strings/changelog.txt` (paired with `localization/Dumps/changelog.txt`), never in `translation_strings*.json`.
- **PR Descriptions**: Never pass inline markdown/backticks/newlines via PowerShell strings (`--body "..."`). Always write the body to a UTF-8 file and use `gh pr create --body-file <path>` / `gh pr edit --body-file <path>`.