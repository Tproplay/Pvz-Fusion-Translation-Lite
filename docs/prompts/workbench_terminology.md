# Task: Integrate Terminology / Entity-Name Audit into PvzFusionLocalizer

You own the C# WPF (.NET 10) workbench at `tools/PvzFusionLocalizer`.
The Python audit backend (`scripts/tools/audit_names.py`) and its frozen JSON report contract (`docs/name_audit_report.md`, `schema_version: "1.0"`) are already built and tested. Your job is to integrate that report into the workbench UI and services.

---

## Ground Rules

- **Build cleanly:** `dotnet build` must succeed with **0 warnings and 0 errors**.
- **No new NuGet packages** (use `System.Text.Json`, built-in WPF controls, and existing helpers).
- **Theme resources only** (no hardcoded hex colors). Must remain legible in both `Themes/DarkTheme.xaml` and `Themes/LightTheme.xaml`.
- **Semantic color rule:**
  - Purple = primary / active / focus
  - Green = success / commit only
  - Red = destructive
  - Blue = informational text only
- **Do NOT reimplement Chinese longest-match masking in C#.** Read `string_terms[]` directly from the report JSON for term hints.
- **Do NOT edit `known_ok.json` directly.** Call `scripts/tools/audit_names.py --baseline-add` via `Process`.
- **Build and sanity check after each step.**

---

## Existing Pieces to Reuse

- `Models/AppSettings.cs` & `Services/SettingsService.cs` — persist new settings with graceful defaults.
- `Models/TranslationEntry.cs` — row `HasWarning` + warning icon + tooltip text.
- `Models/GlossaryEntry.cs` — existing glossary model (check where the Glossary toolbar button loads from).
- `Models/ZenFieldCard.cs` — Zen mode Field Cards (English reference next to the editor, collapsed Chinese strip).
- `Services/EntryUndoService.cs` — per-entry undo history.
- `Services/TranslationLinter.cs` — existing lint/warning integration.
- `Views/ConfirmDialog.xaml` — batch fix confirmation dialog.
- `Views/LengthChip.xaml` — visual chip pattern to mirror for term hint chips.
- `Views/MainWindow.xaml` & `ViewModels/MainViewModel.cs` — Entry Inspector, status bar warning count, DataGrid warning icon, Search & Replace page, Glossary toolbar button.
- `Helpers/BulkObservableCollection.cs` — keep large report lists responsive; use UI virtualization (`VirtualizingStackPanel.IsVirtualizing="True"`) for findings lists.

---

## Python CLI & Report Contract (`schema_version: "1.0"`)

Full schema docs: `docs/name_audit_report.md`.
Default report path: `reports/name_audit_<locale>.json`.

### CLI Commands

```text
# Run audit (writes JSON report)
<python> scripts/tools/audit_names.py --locale <locale> --json-out <path> --quiet

# Optional rename detection against a git ref or previous snapshot
<python> scripts/tools/audit_names.py --locale <locale> --compare-to <ref-or-snapshot> --json-out <path> --quiet

# Add accepted exception to localization/<locale>/Strings/config/known_ok.json
<python> scripts/tools/audit_names.py --locale <locale> --baseline-add <file> <key> <entity_id> --baseline-reason "<note>" --quiet
```

### Exit Codes

| Code | Meaning |
|---:|---|
| `0` | Success (warnings/info may be present) |
| `1` | `--strict` mode failed (non-baseline `high`-confidence findings exist) |
| `2` | CLI, config, JSON, or git-cleanliness error |

### Sample Report Excerpt (real `en` output)

```json
{
  "schema_version": "1.0",
  "tool_version": "1.0.0",
  "generated_at": "2026-12-29T14:01:00Z",
  "locale": "en",
  "compare_to": null,
  "almanac_ids_stable": true,
  "entities": [
    {
      "id": "plant:903",
      "zh": "究极樱桃战神",
      "zh_aliases": [],
      "canonical": "Cherrizilla",
      "allowed_variants": [],
      "aliases": [],
      "kind": "plant",
      "ignored": false,
      "ignore_reason": null
    }
  ],
  "findings": [
    {
      "file": "Strings/core/translation_strings.json",
      "key": "<color=#800080>【我是传奇】</color>：\n<color=red>究极樱桃战神</color>和<color=red>究极黑曜石高坚果</color>同时在场时：前者不再有血量上限，后者额外获得90%减伤\n<color=red>究极毒蒜战神、究极黑曜石土豆坚果</color>共享以上效果",
      "entity_id": "plant:903",
      "kind": "name_missing",
      "confidence": "low",
      "found_text": "",
      "expected": "Cherrizilla",
      "span": { "start": 0, "end": 0 },
      "original_value": "<color=#800080>[I Am Legend]</color>:\nWhen <color=red>Ultimate Cherry Chrrizilla</color> and <color=red>Ultimate Obsidian Tall-nut</color> are both on the field: the former has no Max HP cap, the latter gains an extra 90% damage reduction.\n<color=red>Ultimate Poison Garlic Chrrizilla, Ultimate Obsidian Potato-nut</color> share this effect.",
      "suggested_value": null,
      "reason": "Expected 'Cherrizilla' for '究极樱桃战神', not found",
      "in_baseline": false
    }
  ],
  "string_terms": [
    {
      "file": "Strings/core/translation_strings.json",
      "key": "<color=#800080>【我是传奇】</color>：\n<color=red>究极樱桃战神</color>和<color=red>究极黑曜石高坚果</color>同时在场时：前者不再有血量上限，后者额外获得90%减伤\n<color=red>究极毒蒜战神、究极黑曜石土豆坚果</color>共享以上效果",
      "entity_ids": ["plant:903", "plant:913", "plant:921", "plant:925"]
    }
  ],
  "summary": {
    "total_strings_scanned": 12022,
    "total_findings": 1275,
    "total_non_baseline_findings": 1275,
    "by_confidence": { "high": 0, "low": 1268, "info": 7 },
    "by_confidence_non_baseline": { "high": 0, "low": 1268, "info": 7 },
    "by_kind": { "alias_found": 0, "name_missing": 1268, "case_mismatch": 7 },
    "by_file": {
      "Strings/android/android_metadata_strings.json": 72,
      "Strings/core/translation_strings.json": 739,
      "Strings/modes/odyssey_evolution.json": 359,
      "Strings/modes/parallel_universe_monos.json": 20,
      "Strings/modes/tips_fs.json": 85
    },
    "entities_count": 1004,
    "ignored_entities_count": 21,
    "fixable_count": 0,
    "tag_split_skipped_count": 0
  }
}
```

### Key Field Notes

- `file`: POSIX path relative to `localization/<locale>/` (e.g. `"Strings/core/translation_strings.json"`). Match against the workbench table path after normalizing slashes.
- `key`: exact JSON key string (row identity).
- `span.start` / `span.end`: 0-based char offsets in **raw** `original_value` (use `0..0` for `name_missing`).
- `suggested_value`: non-null only for safe `high`-confidence `alias_found` fixes (not tag-split). Always check `currentValue == original_value` before applying.
- `in_baseline`: `true` if already accepted in `known_ok.json` (hide or dim by default).

---

## Features (in priority order)

1. **Import audit report**
   - File picker + **Reload** button, plus optional **Run audit** button that shells out to `scripts/tools/audit_names.py --locale <locale> --json-out <path> --quiet` using a configurable Python path.
   - Run off the UI thread with `CancellationToken` support and clean error surfacing for exit code `2`.
   - Validate `schema_version` starts with `"1."`.
   - Surface findings as row warnings on matching `TranslationEntry` rows:
     - `high` = Warn severity
     - `low` / `info` = muted informational indicator (only counted/shown according to the toggle)
     - Reuse the existing grid warning icon, tooltip text (using `finding.reason`, e.g. `"Expected 'Cherrizilla', found alias 'Ultimate Cherry Warlord'"`), and status bar warning count.

2. **Findings panel / page** (or dedicated tab/section)
   - Grouped by `entity_id` (display `zh → canonical`) then `file`.
   - Filterable by `confidence` (`high` / `low` / `info`), `kind` (`alias_found` / `name_missing` / `case_mismatch`), and `locale`.
   - **Include low-confidence** toggle (default: **off**).
   - Jump-to-row navigation (opens table, selects row, focuses editor).
   - Show counts (total, visible, high, fixable).
   - Virtualize the list (`VirtualizingStackPanel`) so reports with 2,500+ findings stay responsive.

3. **Quick-fix (single & batch)**
   - **Apply fix** button for findings where `suggested_value != null`.
   - Perform **staleness check** first: only apply if the row's current value equals `original_value`; otherwise skip and show a clear message prompting reload/re-run.
   - Route edits through `EntryUndoService`, mark the entry modified, and update Save All badges.
   - **Fix all high-confidence in this table**: behind `ConfirmDialog` showing count and sample before/after lines, recorded as a **single undoable batch**.

4. **Term hints in Entry Inspector & Zen Field Card**
   - Read `string_terms[]` for the active `(file, key)` and render small clickable chips under the Chinese strip (e.g. `究极樱桃战神 → Cherrizilla`).
   - Clicking a chip inserts the canonical name at the editor caret.
   - Live Warn indicator when the target text lacks `canonical` and all `allowed_variants` (simple TMP-tag-stripped, case-insensitive check using `entities[]` from the report; the Python audit remains authoritative on re-run).

5. **Ignore finding (baseline)**
   - **Ignore** action shells out to:
     `scripts/tools/audit_names.py --locale <locale> --baseline-add <file> <key> <entity_id> --quiet`
   - Never write `known_ok.json` from C#. On exit code `0`, mark `in_baseline = true` in memory and refresh counts/warning badges.

6. **Settings persistence**
   - Add to `AppSettings`:
     - `NameAuditReportPath` (`string`, default `""`)
     - `PythonExecutablePath` (`string`, default `"python"`)
     - `NameAuditIncludeLowConfidence` (`bool`, default `false`)
     - `NameAuditLastLocale` (`string`, default `""`)
   - Graceful defaults when keys are absent from existing settings JSON.

7. **Glossary toolbar button alignment**
   - Check whether the existing Glossary toolbar button loads from the same Almanac `source.name → name` source as `entities[]`.
   - If it does not, display the imported `entities[]` list (read-only view with search/filter is fine) or report the exact mismatch in your deliverables.

---

## Order of Work

1. Add report DTOs + `NameAuditService` (load/validate JSON, index findings by `(file, key)` and `string_terms` by `(file, key)`, shell out for Run audit & `--baseline-add`). Build and sanity check.
2. Add `AppSettings` keys with defaults. Build and sanity check.
3. Wire row `HasWarning` / tooltip / status bar count from imported findings. Build and sanity check.
4. Build virtualized Findings panel/page (grouping, filters, Include low-confidence toggle, jump-to-row). Build and sanity check.
5. Implement Quick-fix (stale check, `EntryUndoService`, Save All badges) and Batch fix via `ConfirmDialog`. Build and sanity check.
6. Add Term hint chips + live Warn check in Entry Inspector and Zen Field Card. Build and sanity check.
7. Align Glossary toolbar button (or document mismatch). Build and sanity check.
8. Verify Dark and Light themes and complete manual test checklist.

---

## Deliverables

In your final report, include:
1. Root causes of any mismatches found (especially Glossary button data source).
2. Files added/modified.
3. New `AppSettings` keys and defaults.
4. Assumptions and anything skipped.
5. Confirmation that `dotnet build` passed with **0 warnings, 0 errors**.

---

## Manual Test Checklist

- [ ] Import `reports/name_audit_en.json` and reload cleanly.
- [ ] Run audit against a locale with `glossary_overrides.json` / `--compare-to` containing the 3 cited `en` `Cherrizilla` lines: canonical passes; both `Ultimate Cherry Warlord` lines show high-confidence Warn icons and tooltips.
- [ ] Quick-fix replaces `Ultimate Cherry Warlord` → `Cherrizilla` (and `an` → `a` from `suggested_value`), marks row modified, and `Ctrl+Z` reverts cleanly.
- [ ] Edit a row manually after importing the report, then click Apply fix → skipped with a stale-value warning message.
- [ ] Batch "Fix all high-confidence in this table" shows `ConfirmDialog` with count + samples, applies all, and undoes as a single batch.
- [ ] Term hint chips appear under the Chinese strip in Entry Inspector and Zen Field Card; clicking inserts canonical name at caret; live Warn toggles as text changes.
- [ ] Ignore finding calls `--baseline-add`, updates `known_ok.json` via Python, marks finding baselined, and clears warning badge.
- [ ] "Include low-confidence" toggle (default off) shows/hides `low` findings without slowing down the UI.
- [ ] Both Dark and Light themes are crisp and legible (semantic colors respected).
- [ ] Large report (`reports/name_audit_it.json`, ~2,500 findings) scrolls and filters smoothly (virtualized).
