---
name: translate
description: Translate new or missing PvZ Fusion strings for any locale while enforcing canonical entity names, tag/placeholder safety, and repo rules.
---

# Translate

1. **Follow repo data rules:**
   - Keep all translations in JSON under `localization/<locale>/` (never hardcode ZH→target dicts in Python).
   - Never translate protected IDs/enums (e.g. `localization/<locale>/Strings/config/shooting_group_names.json`, `almanac_type_map.json`, `custom_iz_level_map.json`, `runtime_backing_strings.json`).
   - Regex rules in `translation_regexs.json` must use **1-based** capture groups (`{1}`, `{2}` or `$1`, `$2`) — never `{0}`.
   - Preserve Unity/TMP rich-text tags (`<color=...>`, `<size=...>`, `<nobr>`, etc.) and C# format placeholders (`{0}`, `{0:F0}`, etc.) 1-to-1.
   - English changelog lives in `localization/en/Strings/core/changelog.txt`, never in `translation_strings*.json`.

2. **Check canonical terminology first:**
   - Entity names come from `localization/<locale>/Almanac/LawnStringsTranslate.json` and `ZombieStringsTranslate.json` (`source.name` → `name`).
   - When translating prose/buffs/modifiers that mention a plant or zombie, use its exact canonical localized name.
   - Check `localization/<locale>/Strings/config/glossary_overrides.json` for `zh_aliases`, `allowed_variants`, and known bad `aliases` to avoid.
   - For machine translation of a new/updated locale, `scripts/tools/translate_locale.py` automatically pulls canonical names via `audit_names.get_zh_to_canonical_map()` and protects them with placeholders:
     ```powershell
     .venv\Scripts\python.exe scripts/tools/translate_locale.py --locale <locale>
     ```

3. **Apply targeted translations safely:**
   - Use `scripts/tools/apply_translation.py` for single/batch additions (validates placeholders, tags, regex groups, and protected IDs):
     ```powershell
     .venv\Scripts\python.exe scripts/tools/apply_translation.py --zh "<zh>" --en "<translated>" --file <target.json>
     ```
   - Put new game-version entries in the versioned file (e.g. `translation_strings-X_Y.json`).

4. **Audit name consistency after translating:**
   - Run the terminology auditor on the edited locale(s):
     ```powershell
     .venv\Scripts\python.exe scripts/tools/audit_names.py --locale <locale> --json-out reports/name_audit_<locale>.json
     ```
   - If a plant/zombie uses a shortened Chinese nickname or a new bad variant appears, add it to `localization/<locale>/Strings/config/glossary_overrides.json` (`zh_aliases` / `aliases`), preview with `--patch-out`, and apply reviewed fixes.
   - Accept intentional exceptions (e.g. plurals) via `--baseline-add` instead of editing `known_ok.json` directly.

5. **Validate, rebuild PC, and verify:**
   - Validate JSON, regex rules, and name consistency:
     ```powershell
     .venv\Scripts\python.exe scripts/tools/validate_localization.py
     .venv\Scripts\python.exe -m unittest discover -s tests
     ```
   - Rebuild PC for the edited locale (skip Android APKs and zip packaging unless explicitly requested):
     ```powershell
     .venv\Scripts\python.exe scripts/build_pc.py --locale <locale>
     ```
   - Commit and push changes to `origin/main` when verified.
