---
name: version-update
description: Refresh game dumps, versioned string files, and script banners for a new PvZ Fusion game version.
---

# Version Update

1. **Snapshot current glossary before updating:** save each active locale's canonical plant/zombie names so renamed entities are auto-detected later:
   ```powershell
   .venv\Scripts\python.exe scripts/tools/audit_names.py --locale en --snapshot-out reports/snapshot_en_prev.json
   .venv\Scripts\python.exe scripts/tools/audit_names.py --locale fa --snapshot-out reports/snapshot_fa_prev.json
   .venv\Scripts\python.exe scripts/tools/audit_names.py --locale it --snapshot-out reports/snapshot_it_prev.json
   ```
2. Update script docstrings and console banners in `scripts/*.py` to the new version.
3. Create a new versioned string file `localization/<locale>/Strings/translation_strings-X_Y.json` for the new version's translations (instead of adding a section marker to `translation_strings.json`).
4. Re-extract bundle TextAssets (`DetailStrings.json`, `LawnStrings.json`, `LevelCreatorHelp.json`, `PlantEvolutionData.json`, `ShootingAlmanacIndex.json`, `TalentData.json`, `ZombieStrings.json`) from `data.unity3d.orig` into `localization/Dumps/` via `scripts/extract_text_assets.py` (plus any updated metadata dumps) before auditing or translating.
5. **Audit entity-name consistency & detect renames** after updating Almanac entries and translating new strings (`--compare-to` accepts either a snapshot file or a git ref like `HEAD~1`):
   ```powershell
   .venv\Scripts\python.exe scripts/tools/audit_names.py --locale en --compare-to reports/snapshot_en_prev.json --json-out reports/name_audit_en.json
   .venv\Scripts\python.exe scripts/tools/audit_names.py --locale fa --compare-to reports/snapshot_fa_prev.json --json-out reports/name_audit_fa.json
   .venv\Scripts\python.exe scripts/tools/audit_names.py --locale it --compare-to reports/snapshot_it_prev.json --json-out reports/name_audit_it.json
   ```
6. **Review & fix name drift:**
   - Add newly discovered bad translations/variants to `localization/<locale>/Strings/config/glossary_overrides.json` (`aliases`, `allowed_variants`, `zh_aliases`, `ignore`, `extra_terms`; template at `scripts/tools/glossary_overrides.template.json`).
   - Preview safe high-confidence fixes as a patch first:
     ```powershell
     .venv\Scripts\python.exe scripts/tools/audit_names.py --locale en --compare-to reports/snapshot_en_prev.json --patch-out reports/fixes_en.patch
     ```
   - Apply reviewed fixes (requires a clean git tree, or `git apply reports/fixes_en.patch`), then re-run to catch repeated matches in multi-entity strings:
     ```powershell
     .venv\Scripts\python.exe scripts/tools/audit_names.py --locale en --compare-to reports/snapshot_en_prev.json --fix
     ```
   - Accept intentional exceptions (e.g., plurals or prose exceptions) via CLI—never edit `known_ok.json` directly:
     ```powershell
     .venv\Scripts\python.exe scripts/tools/audit_names.py --locale en --baseline-add "<rel_file>" "<key>" "<entity_id>" --baseline-reason "<note>"
     ```
7. **Validate before committing:** run `.venv\Scripts\python.exe scripts/tools/validate_localization.py` (warning-only by default; add `--strict` to fail on non-baseline `high`-confidence name drift) and confirm unit tests pass (`.venv\Scripts\python.exe -m unittest discover -s tests`).
