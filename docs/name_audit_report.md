# Name Audit Report Schema (`schema_version: "1.0"`)

This document defines the frozen JSON data contract produced by `scripts/tools/audit_names.py --json-out <path>` and consumed by `tools/PvzFusionLocalizer`.

Default output path: `reports/name_audit_<locale>.json`.

---

## Exit Codes

| Code | Meaning |
|---:|---|
| `0` | Audit completed successfully (warnings/info may be present unless `--strict` is used) |
| `1` | `--strict` mode found one or more non-baseline `high`-confidence findings |
| `2` | CLI, configuration, JSON, or git-cleanliness error |

Use `--quiet` when calling from another program (suppresses human-readable console output; still writes `--json-out` and returns the exit code).

---

## Top-Level Structure

```json
{
  "schema_version": "1.0",
  "tool_version": "1.0.0",
  "generated_at": "2026-12-29T14:00:00Z",
  "locale": "en",
  "compare_to": null,
  "almanac_ids_stable": true,
  "auto_ignored": [],
  "rename_diff": null,
  "entities": [],
  "findings": [],
  "string_terms": [],
  "summary": {}
}
```

### Run Metadata

| Field | Type | Description |
|---|---|---|
| `schema_version` | `string` | Contract version. Currently `"1.0"`. |
| `tool_version` | `string` | Version of `scripts/tools/audit_names.py`. |
| `generated_at` | `string` | UTC ISO-8601 timestamp (`""` if `--deterministic`). Never placed inside `findings`. |
| `locale` | `string` | Locale code audited (e.g. `"en"`, `"fa"`, `"it"`). |
| `compare_to` | `string \| null` | Git ref or snapshot file passed via `--compare-to`, or `null`. |
| `almanac_ids_stable` | `bool` | `true` when Almanac entries carry stable numeric IDs (`seedType` / `theZombieType`). |
| `auto_ignored` | `array` | Entities ignored automatically or by override (`{entity_id, zh, canonical, reason}`). |
| `rename_diff` | `object \| null` | Present only when `--compare-to` is used: `{renamed: [...], added: [...], removed: [...]}`. |

---

## `entities[]`

Sorted by `id`. Single source of truth derived dynamically from `localization/<locale>/Almanac/LawnStringsTranslate.json`, `ZombieStringsTranslate.json`, and optional `Strings/config/glossary_overrides.json`.

| Field | Type | Description |
|---|---|---|
| `id` | `string` | Stable entity ID: `"plant:<seedType>"`, `"zombie:<theZombieType>"`, or `"extra:<slug>"`. |
| `zh` | `string` | Canonical Chinese name (`source.name`). |
| `zh_aliases` | `string[]` | Extra short Chinese forms from `glossary_overrides.json`. |
| `canonical` | `string` | Canonical localized name. |
| `allowed_variants` | `string[]` | Accepted alternate/short localized forms. |
| `aliases` | `string[]` | Known bad/old localized names (includes auto-derived rename aliases from `--compare-to`). |
| `kind` | `string` | `"plant"` \| `"zombie"` \| `"extra"`. |
| `ignored` | `bool` | Whether this entity is excluded from checks and `string_terms`. |
| `ignore_reason` | `string \| null` | `"short_zh"` \| `"high_frequency"` \| `"override_ignore"` \| `null`. |

---

## `findings[]`

Sorted deterministically by `(file, key, entity_id, kind, span.start, span.end)`.

| Field | Type | Description |
|---|---|---|
| `file` | `string` | POSIX path relative to `localization/<locale>/`, e.g. `"Strings/core/translation_strings.json"`. |
| `key` | `string` | Exact JSON key string (matches the workbench row identity). |
| `entity_id` | `string` | ID of the referenced entity in `entities[]`. |
| `kind` | `string` | `"alias_found"` \| `"name_missing"` \| `"case_mismatch"`. |
| `confidence` | `string` | `"high"` \| `"low"` \| `"info"`. |
| `found_text` | `string` | Substring in raw value that triggered the finding (`""` for `name_missing`). |
| `expected` | `string` | Canonical localized name. |
| `span` | `object` | `{ "start": int, "end": int }` — 0-based character offsets in the **raw** `original_value` (`0..0` for `name_missing`). |
| `original_value` | `string` | Exact raw string value read from disk (used by consumers for staleness checks). |
| `suggested_value` | `string \| null` | Full replacement string only for safe `high`-confidence fixes (not tag-split); otherwise `null`. |
| `reason` | `string` | Human-readable explanation suitable for tooltips and logs. |
| `in_baseline` | `bool` | `true` if `(file, key, entity_id)` is present in `localization/<locale>/Strings/config/known_ok.json`. |

### Confidence Semantics

- `en`:
  - `high`: known alias / old renamed name found (word-boundary match).
  - `low`: canonical name (and all `allowed_variants`) absent from value. Never fails `--strict`.
  - `info`: canonical name present with different casing only (`case_mismatch`).
- `it` / `fa`:
  - Findings default to `info` confidence to account for articles, inflections, plurals, and Persian attached suffixes (ZWNJ `U+200C`, plural markers).

---

## `string_terms[]`

Sorted by `(file, key)`. Contains every scanned string whose Chinese source key matches at least one non-ignored entity (after longest-match-first span masking).

Consumers (such as the WPF workbench) should read this directly for term hint chips instead of reimplementing Chinese masking.

```json
{
  "file": "Strings/core/translation_strings.json",
  "key": "发现究极樱桃战神",
  "entity_ids": ["plant:903"]
}
```

---

## `summary`

```json
{
  "total_strings_scanned": 8500,
  "total_findings": 42,
  "total_non_baseline_findings": 40,
  "by_confidence": { "high": 5, "low": 30, "info": 7 },
  "by_confidence_non_baseline": { "high": 5, "low": 28, "info": 7 },
  "by_kind": { "alias_found": 5, "name_missing": 30, "case_mismatch": 7 },
  "by_file": { "Strings/core/translation_strings.json": 42 },
  "entities_count": 1005,
  "ignored_entities_count": 120,
  "fixable_count": 4,
  "tag_split_skipped_count": 1
}
```

---

## Baseline File (`known_ok.json`)

Path: `localization/<locale>/Strings/config/known_ok.json`.

Managed via CLI (`--baseline-add <file> <key> <entity_id>`); external tools must **not** edit this file directly.

```json
{
  "schema_version": "1.0",
  "exceptions": [
    {
      "file": "Strings/core/translation_strings.json",
      "key": "example key",
      "entity_id": "plant:903",
      "reason": "Optional note"
    }
  ]
}
```

---

## Overrides File (`glossary_overrides.json`)

Optional path: `localization/<locale>/Strings/config/glossary_overrides.json`.
See `scripts/tools/glossary_overrides.template.json` for a starting template.
