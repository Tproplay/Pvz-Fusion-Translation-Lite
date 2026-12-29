#!/usr/bin/env python3
"""Terminology / entity-name consistency auditor for PvZ Fusion localization.

Builds a canonical ZH -> localized name glossary directly from each locale's
Almanac JSON files (LawnStringsTranslate.json, ZombieStringsTranslate.json) plus
optional Strings/config/glossary_overrides.json. Audits Strings/**/*.json for
known alias drifts, case mismatches, and missing canonical names using
longest-match-first ZH span masking and tag-aware offset mapping.

Schema contract: docs/name_audit_report.md (schema_version: "1.0").
"""

from __future__ import annotations

import argparse
import difflib
import json
import re
import subprocess
import sys
from dataclasses import dataclass, field
from datetime import datetime, timezone
from pathlib import Path
from typing import Any

REPO_ROOT = Path(__file__).resolve().parent.parent.parent
LOCALIZATION_DIR = REPO_ROOT / "localization"
DEFAULT_REPORTS_DIR = REPO_ROOT / "reports"

SCRIPTS_DIR = REPO_ROOT / "scripts"
if str(SCRIPTS_DIR) not in sys.path:
    sys.path.insert(0, str(SCRIPTS_DIR))

from lib.common import configure_utf8_stdio  # noqa: E402

SCHEMA_VERSION = "1.0"
TOOL_VERSION = "1.0.0"

# Unity / TMP rich-text tags (kept aligned with translate_locale.py).
TMP_TAG_RE = re.compile(
    r"</?(?:color|size|b|i|u|sup|sub|nobr|alpha|align|margin|voffset|space|"
    r"indent|line-height|cspace|mspace|pos|mark|s|lowercase|uppercase|smallcaps|"
    r"sprite|link|style|page|br|hr)(?:=[^>]*)?>",
    re.I,
)

# Common Persian attached suffixes allowed right after a canonical name
# (including ZWNJ U+200C).
FA_SUFFIXES = (
    r"(?:\u200c?(?:ها|های|هایی|هایش|هایم|هایت|هایمان|هایتان|هایشان|"
    r"ی|یی|ان|ترین|تر|ام|ات|اش|مان|تان|شان))?"
)

ARTICLE_RE = re.compile(r"\b(a|an)(\s+)$", re.IGNORECASE)

VOWEL_SOUND_PREFIXES = ("a", "e", "i", "o", "u")
SILENT_H_WORDS = ("honest", "honor", "honour", "hour", "heir")
HARD_U_PREFIXES = ("uni", "use", "usu", "eur", "one", "once")

SKIP_REL_SUBDIRS = {"config"}
SKIP_FILENAMES = {"translation_regexs.json"}


@dataclass
class GlossaryEntity:
    """Canonical entity entry derived from Almanac files + overrides."""

    id: str
    zh: str
    canonical: str
    kind: str  # "plant" | "zombie" | "extra"
    zh_aliases: list[str] = field(default_factory=list)
    allowed_variants: list[str] = field(default_factory=list)
    aliases: list[str] = field(default_factory=list)
    ignored: bool = False
    ignore_reason: str | None = None

    def to_report_dict(self) -> dict[str, Any]:
        return {
            "id": self.id,
            "zh": self.zh,
            "zh_aliases": sorted(set(self.zh_aliases)),
            "canonical": self.canonical,
            "allowed_variants": sorted(set(self.allowed_variants)),
            "aliases": sorted(set(self.aliases)),
            "kind": self.kind,
            "ignored": self.ignored,
            "ignore_reason": self.ignore_reason,
        }


def _read_json_utf8(path: Path) -> Any:
    return json.loads(path.read_text(encoding="utf-8-sig"))


def _detect_json_style(raw: str) -> tuple[int | str, bool, str]:
    """Return (indent, has_trailing_newline, newline_char)."""
    newline = "\r\n" if "\r\n" in raw else "\n"
    has_trailing_nl = raw.endswith("\n")
    indent: int | str = 2
    for line in raw.splitlines()[1:20]:
        stripped = line.lstrip(" \t")
        if stripped and stripped != line:
            ws = line[: len(line) - len(stripped)]
            if "\t" in ws:
                indent = "\t"
            else:
                indent = len(ws)
            break
    return indent, has_trailing_nl, newline


def _write_json_preserving_style(path: Path, data: Any, original_raw: str) -> str:
    indent, has_trailing_nl, newline = _detect_json_style(original_raw)
    text = json.dumps(data, ensure_ascii=False, indent=indent)
    if has_trailing_nl:
        text += "\n"
    if newline == "\r\n":
        text = text.replace("\n", "\r\n")
    path.write_text(text, encoding="utf-8", newline="")
    return text


def _load_almanac_entities_from_dicts(
    lawn_data: dict[str, Any] | None,
    zombie_data: dict[str, Any] | None,
) -> tuple[dict[str, GlossaryEntity], bool]:
    """Build entity map from parsed LawnStringsTranslate & ZombieStringsTranslate."""
    entities: dict[str, GlossaryEntity] = {}
    all_have_stable_ids = True

    specs = (
        (lawn_data, "plants", "seedType", "plant"),
        (zombie_data, "zombies", "theZombieType", "zombie"),
    )
    for data, array_key, id_key, kind in specs:
        if not isinstance(data, dict):
            continue
        items = data.get(array_key, [])
        if not isinstance(items, list):
            continue
        for idx, item in enumerate(items):
            if not isinstance(item, dict):
                continue
            src = item.get("source")
            zh = src.get("name", "").strip() if isinstance(src, dict) and isinstance(src.get("name"), str) else ""
            canonical = item.get("name", "").strip() if isinstance(item.get("name"), str) else ""
            raw_id = item.get(id_key)
            if isinstance(raw_id, int) and not isinstance(raw_id, bool):
                ent_id = f"{kind}:{raw_id}"
            else:
                all_have_stable_ids = False
                ent_id = f"{kind}:idx_{idx}"
            if not zh or not canonical:
                continue
            entities[ent_id] = GlossaryEntity(
                id=ent_id,
                zh=zh,
                canonical=canonical,
                kind=kind,
            )

    return entities, all_have_stable_ids


def _resolve_override_target(
    ref: str,
    entities: dict[str, GlossaryEntity],
) -> GlossaryEntity | None:
    if ref in entities:
        return entities[ref]
    for ent in entities.values():
        if ent.zh == ref or ent.canonical == ref:
            return ent
    return None


def load_glossary(
    locale_dir: Path,
    overrides_path: Path | None = None,
) -> tuple[dict[str, GlossaryEntity], bool]:
    """Load canonical entities from a locale directory and optional overrides file."""
    almanac_dir = locale_dir / "Almanac"
    lawn_path = almanac_dir / "LawnStringsTranslate.json"
    zombie_path = almanac_dir / "ZombieStringsTranslate.json"

    lawn_data = _read_json_utf8(lawn_path) if lawn_path.is_file() else None
    zombie_data = _read_json_utf8(zombie_path) if zombie_path.is_file() else None

    entities, ids_stable = _load_almanac_entities_from_dicts(lawn_data, zombie_data)

    if overrides_path is None:
        overrides_path = locale_dir / "Strings" / "config" / "glossary_overrides.json"
    if overrides_path.is_file():
        overrides = _read_json_utf8(overrides_path)
        if isinstance(overrides, dict):
            # Extra terms first so subsequent fields can reference them.
            for extra in overrides.get("extra_terms", []) or []:
                if not isinstance(extra, dict):
                    continue
                zh = str(extra.get("zh", "")).strip()
                canonical = str(extra.get("canonical", "")).strip()
                if not zh or not canonical:
                    continue
                ent_id = str(extra.get("id") or f"extra:{zh}")
                entities[ent_id] = GlossaryEntity(
                    id=ent_id,
                    zh=zh,
                    canonical=canonical,
                    kind="extra",
                    zh_aliases=[str(x).strip() for x in extra.get("zh_aliases", []) or [] if str(x).strip()],
                    allowed_variants=[
                        str(x).strip() for x in extra.get("allowed_variants", []) or [] if str(x).strip()
                    ],
                    aliases=[str(x).strip() for x in extra.get("aliases", []) or [] if str(x).strip()],
                )

            for field_name in ("aliases", "zh_aliases", "allowed_variants"):
                mapping = overrides.get(field_name, {}) or {}
                if not isinstance(mapping, dict):
                    continue
                for ref, vals in mapping.items():
                    ent = _resolve_override_target(str(ref), entities)
                    if ent is None or not isinstance(vals, list):
                        continue
                    target_list: list[str] = getattr(ent, field_name)
                    for val in vals:
                        s = str(val).strip()
                        if s and s != ent.canonical and s not in target_list:
                            target_list.append(s)

            for ref in overrides.get("ignore", []) or []:
                ent = _resolve_override_target(str(ref), entities)
                if ent is not None:
                    ent.ignored = True
                    ent.ignore_reason = "override_ignore"

    return entities, ids_stable


def get_zh_to_canonical_map(
    locale_dir: Path,
    include_ignored: bool = False,
    short_zh_limit: int = 2,
) -> dict[str, str]:
    """Reusable glossary lookup: ZH name/alias -> canonical localized name.

    Suitable for import by translate_locale.py and update workflows.
    """
    entities, _ = load_glossary(locale_dir)
    result: dict[str, str] = {}
    for ent in entities.values():
        if not include_ignored:
            if ent.ignored or len(ent.zh) <= short_zh_limit:
                continue
        result[ent.zh] = ent.canonical
        for z_alias in ent.zh_aliases:
            if include_ignored or len(z_alias) > short_zh_limit:
                result.setdefault(z_alias, ent.canonical)
    return result


def strip_tags_with_map(raw: str) -> tuple[str, list[int]]:
    """Strip TMP/Unity rich-text tags while keeping a char offset map back to raw.

    Returns (stripped_text, index_map) where index_map[i] is the raw index of
    stripped_text[i].
    """
    stripped_chars: list[str] = []
    index_map: list[int] = []
    pos = 0
    for m in TMP_TAG_RE.finditer(raw):
        start, end = m.span()
        for i in range(pos, start):
            stripped_chars.append(raw[i])
            index_map.append(i)
        pos = end
    for i in range(pos, len(raw)):
        stripped_chars.append(raw[i])
        index_map.append(i)
    return "".join(stripped_chars), index_map


def _raw_span_from_stripped(
    raw_len: int,
    index_map: list[int],
    stripped_start: int,
    stripped_end: int,
) -> tuple[int, int]:
    if stripped_start >= stripped_end or not index_map:
        return 0, 0
    raw_start = index_map[stripped_start]
    raw_end = index_map[stripped_end - 1] + 1
    return raw_start, min(raw_end, raw_len)


def _match_zh_entities(
    zh_key: str,
    entities: dict[str, GlossaryEntity],
    include_ignored: bool = True,
) -> list[str]:
    """Longest-match-first span-masked entity extraction on a Chinese source key."""
    tokens: list[tuple[str, str]] = []
    for ent in entities.values():
        if not include_ignored and ent.ignored:
            continue
        tokens.append((ent.zh, ent.id))
        for alias in ent.zh_aliases:
            tokens.append((alias, ent.id))

    # Longest token first, then deterministic by id.
    tokens.sort(key=lambda t: (-len(t[0]), t[1]))
    used = [False] * len(zh_key)
    found: set[str] = set()

    for tok, ent_id in tokens:
        if not tok:
            continue
        start = 0
        tok_len = len(tok)
        while True:
            idx = zh_key.find(tok, start)
            if idx == -1:
                break
            end = idx + tok_len
            if not any(used[idx:end]):
                for i in range(idx, end):
                    used[i] = True
                found.add(ent_id)
            start = idx + 1

    return sorted(found)


def _build_name_pattern(term: str, locale: str, case_sensitive: bool = False) -> re.Pattern[str]:
    """Compile a locale-aware boundary pattern for matching a localized name."""
    escaped = re.escape(term)
    flags = 0 if case_sensitive else re.IGNORECASE

    if locale == "fa":
        # Persian: Unicode-aware boundaries; no ASCII \b; allow attached suffixes/ZWNJ.
        left = r"(?<![\w\u200c])"
        right = FA_SUFFIXES + r"(?![\w\u200c])"
        return re.compile(left + escaped + right, flags)
    if locale == "en":
        # English: strict ASCII alphanumeric boundaries so hyphens/apostrophes stay intact.
        return re.compile(r"(?<![A-Za-z0-9])" + escaped + r"(?![A-Za-z0-9])", flags)
    # Other Latin locales (e.g. it): Unicode word boundaries.
    return re.compile(r"(?<!\w)" + escaped + r"(?!\w)", flags)


def _needs_an(word: str) -> bool:
    clean = word.lstrip(" '\"“‘(<[").lower()
    if not clean:
        return False
    for silent in SILENT_H_WORDS:
        if clean.startswith(silent):
            return True
    for hard_u in HARD_U_PREFIXES:
        if clean.startswith(hard_u):
            return False
    return clean[0] in VOWEL_SOUND_PREFIXES


def _fix_article_before_replacement(prefix: str, replacement: str) -> str:
    m = ARTICLE_RE.search(prefix)
    if not m:
        return prefix
    article, spaces = m.group(1), m.group(2)
    desired = "an" if _needs_an(replacement) else "a"
    if article[0].isupper():
        desired = desired.capitalize()
    if desired == article:
        return prefix
    return prefix[: m.start(1)] + desired + spaces


def _apply_safe_replacement(
    raw: str,
    raw_start: int,
    raw_end: int,
    canonical: str,
    locale: str,
) -> str | None:
    """Replace raw[raw_start:raw_end] with canonical, fixing English a/an & casing.

    Returns None if the matched span contains a Unity/TMP tag (split by tags).
    """
    matched = raw[raw_start:raw_end]
    if TMP_TAG_RE.search(matched):
        return None

    replacement = canonical
    if matched.isupper() and len(matched) > 2:
        replacement = canonical.upper()

    prefix = raw[:raw_start]
    suffix = raw[raw_end:]
    if locale == "en":
        prefix = _fix_article_before_replacement(prefix, replacement)

    return prefix + replacement + suffix


def _find_best_alias_match(
    stripped: str,
    aliases: list[str],
    canonical: str,
    locale: str,
) -> tuple[str, int, int] | None:
    """Return longest-first alias match (alias, stripped_start, stripped_end) or None."""
    sorted_aliases = sorted(
        (a for a in aliases if a and a.lower() != canonical.lower()),
        key=len,
        reverse=True,
    )
    for alias in sorted_aliases:
        pat = _build_name_pattern(alias, locale, case_sensitive=False)
        m = pat.search(stripped)
        if m:
            return alias, m.start(), m.end()
    return None


def load_baseline(baseline_path: Path) -> set[tuple[str, str, str]]:
    """Load accepted (file, key, entity_id) exceptions from known_ok.json."""
    if not baseline_path.is_file():
        return set()
    data = _read_json_utf8(baseline_path)
    out: set[tuple[str, str, str]] = set()
    if isinstance(data, dict):
        for exc in data.get("exceptions", []) or []:
            if isinstance(exc, dict):
                f = str(exc.get("file", ""))
                k = str(exc.get("key", ""))
                e = str(exc.get("entity_id", ""))
                if f and k and e:
                    out.add((f, k, e))
    return out


def baseline_add(
    baseline_path: Path,
    rel_file: str,
    key: str,
    entity_id: str,
    reason: str = "",
) -> bool:
    """Atomically append an exception to known_ok.json. Returns True if newly added."""
    rel_file = rel_file.replace("\\", "/")
    if baseline_path.is_file():
        data = _read_json_utf8(baseline_path)
        if not isinstance(data, dict):
            data = {"schema_version": SCHEMA_VERSION, "exceptions": []}
    else:
        data = {"schema_version": SCHEMA_VERSION, "exceptions": []}

    exceptions: list[dict[str, str]] = data.setdefault("exceptions", [])
    for exc in exceptions:
        if exc.get("file") == rel_file and exc.get("key") == key and exc.get("entity_id") == entity_id:
            return False

    entry: dict[str, str] = {
        "file": rel_file,
        "key": key,
        "entity_id": entity_id,
    }
    if reason:
        entry["reason"] = reason
    exceptions.append(entry)
    exceptions.sort(key=lambda x: (x.get("file", ""), x.get("key", ""), x.get("entity_id", "")))

    baseline_path.parent.mkdir(parents=True, exist_ok=True)
    baseline_path.write_text(json.dumps(data, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    return True


def save_snapshot(path: Path, locale: str, entities: dict[str, GlossaryEntity]) -> None:
    """Save current glossary snapshot for future --compare-to rename detection."""
    payload = {
        "schema_version": SCHEMA_VERSION,
        "locale": locale,
        "entities": [
            {
                "id": ent.id,
                "zh": ent.zh,
                "canonical": ent.canonical,
                "kind": ent.kind,
            }
            for ent in sorted(entities.values(), key=lambda e: e.id)
        ],
    }
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(json.dumps(payload, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")


def _load_previous_entities(compare_to: str, locale: str) -> dict[str, GlossaryEntity]:
    """Load previous glossary from a snapshot JSON file or a git ref."""
    candidate = Path(compare_to)
    if candidate.is_file():
        data = _read_json_utf8(candidate)
        out: dict[str, GlossaryEntity] = {}
        for item in data.get("entities", []) or []:
            if not isinstance(item, dict):
                continue
            ent_id = str(item.get("id", ""))
            zh = str(item.get("zh", ""))
            canonical = str(item.get("canonical", ""))
            kind = str(item.get("kind", "plant"))
            if ent_id and zh and canonical:
                out[ent_id] = GlossaryEntity(id=ent_id, zh=zh, canonical=canonical, kind=kind)
        return out

    # Otherwise treat as a git ref.
    def _git_show_json(rel_path: str) -> dict[str, Any] | None:
        try:
            proc = subprocess.run(
                ["git", "show", f"{compare_to}:{rel_path}"],
                cwd=REPO_ROOT,
                capture_output=True,
                text=True,
                encoding="utf-8",
                check=False,
            )
            if proc.returncode != 0:
                return None
            return json.loads(proc.stdout.lstrip("\ufeff"))
        except (OSError, json.JSONDecodeError):
            return None

    lawn = _git_show_json(f"localization/{locale}/Almanac/LawnStringsTranslate.json")
    zombie = _git_show_json(f"localization/{locale}/Almanac/ZombieStringsTranslate.json")
    if lawn is None and zombie is None:
        raise ValueError(f"Could not load previous glossary from snapshot or git ref: {compare_to!r}")
    entities, _ = _load_almanac_entities_from_dicts(lawn, zombie)
    return entities


def apply_rename_diff(
    current: dict[str, GlossaryEntity],
    previous: dict[str, GlossaryEntity],
) -> dict[str, list[dict[str, str]]]:
    """Compare current glossary against previous; auto-add old canonicals as aliases."""
    renamed: list[dict[str, str]] = []
    added: list[dict[str, str]] = []
    removed: list[dict[str, str]] = []

    for ent_id in sorted(current.keys()):
        cur = current[ent_id]
        prev = previous.get(ent_id)
        if prev is None:
            added.append({"id": ent_id, "zh": cur.zh, "canonical": cur.canonical})
            continue
        if prev.canonical != cur.canonical:
            if prev.canonical not in cur.aliases:
                cur.aliases.append(prev.canonical)
            renamed.append(
                {
                    "id": ent_id,
                    "zh": cur.zh,
                    "old_zh": prev.zh,
                    "old_canonical": prev.canonical,
                    "new_canonical": cur.canonical,
                }
            )

    for ent_id in sorted(previous.keys()):
        if ent_id not in current:
            prev = previous[ent_id]
            removed.append({"id": ent_id, "zh": prev.zh, "canonical": prev.canonical})

    return {"renamed": renamed, "added": added, "removed": removed}


def _iter_scannable_string_files(locale_dir: Path) -> list[tuple[str, Path]]:
    strings_dir = locale_dir / "Strings"
    if not strings_dir.is_dir():
        return []
    files: list[tuple[str, Path]] = []
    for path in sorted(strings_dir.rglob("*.json")):
        rel = path.relative_to(locale_dir).as_posix()
        parts = path.relative_to(strings_dir).parts
        if parts and parts[0] in SKIP_REL_SUBDIRS:
            continue
        if path.name in SKIP_FILENAMES:
            continue
        files.append((rel, path))
    return files


def _is_git_clean(cwd: Path = REPO_ROOT) -> bool:
    try:
        proc = subprocess.run(
            ["git", "status", "--porcelain"],
            cwd=cwd,
            capture_output=True,
            text=True,
            check=False,
        )
        return proc.returncode == 0 and proc.stdout.strip() == ""
    except OSError:
        return False


def audit_locale(
    locale: str,
    localization_dir: Path = LOCALIZATION_DIR,
    *,
    compare_to: str | None = None,
    short_zh_limit: int = 2,
    max_freq_pct: float = 5.0,
    deterministic: bool = False,
) -> dict[str, Any]:
    """Run terminology audit for a single locale and return the full report dict."""
    locale_dir = localization_dir / locale
    if not locale_dir.is_dir():
        raise FileNotFoundError(f"Locale directory not found: {locale_dir}")

    entities, ids_stable = load_glossary(locale_dir)
    rename_diff: dict[str, list[dict[str, str]]] | None = None
    if compare_to:
        prev_entities = _load_previous_entities(compare_to, locale)
        rename_diff = apply_rename_diff(entities, prev_entities)

    baseline = load_baseline(locale_dir / "Strings" / "config" / "known_ok.json")
    scannable_files = _iter_scannable_string_files(locale_dir)

    # First pass: read files and compute entity ZH frequencies for auto-ignore.
    loaded_entries: list[tuple[str, str, str]] = []
    for rel_file, path in scannable_files:
        data = _read_json_utf8(path)
        if not isinstance(data, dict):
            continue
        for key, value in data.items():
            if isinstance(key, str) and isinstance(value, str):
                loaded_entries.append((rel_file, key, value))

    total_strings = len(loaded_entries)

    # Seed short-ZH ignores before counting frequency.
    for ent in entities.values():
        if not ent.ignored and len(ent.zh.strip()) <= short_zh_limit:
            ent.ignored = True
            ent.ignore_reason = "short_zh"

    # Match all non-override-ignored entities first to compute frequency.
    freq_counts: dict[str, int] = {}
    pre_matches: list[list[str]] = []
    for _rel_file, key, _value in loaded_entries:
        matched_ids = _match_zh_entities(key, entities, include_ignored=False)
        pre_matches.append(matched_ids)
        for ent_id in matched_ids:
            freq_counts[ent_id] = freq_counts.get(ent_id, 0) + 1

    if total_strings > 0 and max_freq_pct < 100.0:
        threshold = (max_freq_pct / 100.0) * total_strings
        for ent_id, count in freq_counts.items():
            ent = entities[ent_id]
            if not ent.ignored and count > threshold:
                ent.ignored = True
                ent.ignore_reason = "high_frequency"

    auto_ignored = [
        {
            "entity_id": ent.id,
            "zh": ent.zh,
            "canonical": ent.canonical,
            "reason": ent.ignore_reason,
        }
        for ent in sorted(entities.values(), key=lambda e: e.id)
        if ent.ignored
    ]

    # Longest-first canonical+alias index for checking values.
    findings: list[dict[str, Any]] = []
    string_terms: list[dict[str, Any]] = []
    fixable_count = 0
    tag_split_skipped_count = 0

    for (rel_file, key, raw_value), matched_ids in zip(loaded_entries, pre_matches):
        active_ids = [eid for eid in matched_ids if not entities[eid].ignored]
        if not active_ids:
            continue

        string_terms.append(
            {
                "file": rel_file,
                "key": key,
                "entity_ids": active_ids,
            }
        )

        stripped_val, index_map = strip_tags_with_map(raw_value)

        # Build claimed spans in stripped value for longer entities' canonical names
        # (so e.g. Zombizilla doesn't falsely affect Cherrizilla).
        for ent_id in active_ids:
            ent = entities[ent_id]
            in_base = (rel_file, key, ent.id) in baseline

            # 1. Check known aliases / renamed old names first.
            alias_hit = _find_best_alias_match(stripped_val, ent.aliases, ent.canonical, locale)
            if alias_hit is not None:
                alias_text, s_start, s_end = alias_hit
                r_start, r_end = _raw_span_from_stripped(len(raw_value), index_map, s_start, s_end)
                raw_found = raw_value[r_start:r_end]
                suggested = _apply_safe_replacement(raw_value, r_start, r_end, ent.canonical, locale)
                if suggested is None:
                    tag_split_skipped_count += 1
                    reason = (
                        f"Expected '{ent.canonical}', found alias '{raw_found}' "
                        "(split by tag, fix manually)"
                    )
                else:
                    fixable_count += 1
                    reason = f"Expected '{ent.canonical}', found alias '{raw_found}'"
                confidence = "high" if locale == "en" else "info"
                findings.append(
                    {
                        "file": rel_file,
                        "key": key,
                        "entity_id": ent.id,
                        "kind": "alias_found",
                        "confidence": confidence,
                        "found_text": raw_found,
                        "expected": ent.canonical,
                        "span": {"start": r_start, "end": r_end},
                        "original_value": raw_value,
                        "suggested_value": suggested if confidence == "high" else None,
                        "reason": reason,
                        "in_baseline": in_base,
                    }
                )
                continue

            # 2. Check exact canonical or allowed_variants (case-sensitive).
            accepted = [ent.canonical, *ent.allowed_variants]
            if any(_build_name_pattern(term, locale, case_sensitive=True).search(stripped_val) for term in accepted):
                continue

            # 3. Check case-insensitive match -> case_mismatch (info).
            ci_match = None
            for term in accepted:
                m = _build_name_pattern(term, locale, case_sensitive=False).search(stripped_val)
                if m is not None:
                    ci_match = m
                    break
            if ci_match is not None:
                r_start, r_end = _raw_span_from_stripped(len(raw_value), index_map, ci_match.start(), ci_match.end())
                raw_found = raw_value[r_start:r_end]
                findings.append(
                    {
                        "file": rel_file,
                        "key": key,
                        "entity_id": ent.id,
                        "kind": "case_mismatch",
                        "confidence": "info",
                        "found_text": raw_found,
                        "expected": ent.canonical,
                        "span": {"start": r_start, "end": r_end},
                        "original_value": raw_value,
                        "suggested_value": None,
                        "reason": f"Expected '{ent.canonical}', found '{raw_found}' (case mismatch)",
                        "in_baseline": in_base,
                    }
                )
                continue

            # 4. Canonical name absent -> name_missing (low for en, info for it/fa).
            confidence = "low" if locale == "en" else "info"
            findings.append(
                {
                    "file": rel_file,
                    "key": key,
                    "entity_id": ent.id,
                    "kind": "name_missing",
                    "confidence": confidence,
                    "found_text": "",
                    "expected": ent.canonical,
                    "span": {"start": 0, "end": 0},
                    "original_value": raw_value,
                    "suggested_value": None,
                    "reason": f"Expected '{ent.canonical}' for '{ent.zh}', not found",
                    "in_baseline": in_base,
                }
            )

    findings.sort(
        key=lambda f: (
            f["file"],
            f["key"],
            f["entity_id"],
            f["kind"],
            f["span"]["start"],
            f["span"]["end"],
        )
    )
    string_terms.sort(key=lambda t: (t["file"], t["key"]))

    by_conf = {"high": 0, "low": 0, "info": 0}
    by_conf_nb = {"high": 0, "low": 0, "info": 0}
    by_kind = {"alias_found": 0, "name_missing": 0, "case_mismatch": 0}
    by_file: dict[str, int] = {}
    non_baseline = 0

    for f in findings:
        by_conf[f["confidence"]] += 1
        by_kind[f["kind"]] += 1
        by_file[f["file"]] = by_file.get(f["file"], 0) + 1
        if not f["in_baseline"]:
            non_baseline += 1
            by_conf_nb[f["confidence"]] += 1

    generated_at = "" if deterministic else datetime.now(timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ")

    return {
        "schema_version": SCHEMA_VERSION,
        "tool_version": TOOL_VERSION,
        "generated_at": generated_at,
        "locale": locale,
        "compare_to": compare_to,
        "almanac_ids_stable": ids_stable,
        "auto_ignored": auto_ignored,
        "rename_diff": rename_diff,
        "entities": [ent.to_report_dict() for ent in sorted(entities.values(), key=lambda e: e.id)],
        "findings": findings,
        "string_terms": string_terms,
        "summary": {
            "total_strings_scanned": total_strings,
            "total_findings": len(findings),
            "total_non_baseline_findings": non_baseline,
            "by_confidence": by_conf,
            "by_confidence_non_baseline": by_conf_nb,
            "by_kind": by_kind,
            "by_file": dict(sorted(by_file.items())),
            "entities_count": len(entities),
            "ignored_entities_count": len(auto_ignored),
            "fixable_count": fixable_count,
            "tag_split_skipped_count": tag_split_skipped_count,
        },
    }


def apply_fixes(
    report: dict[str, Any],
    localization_dir: Path = LOCALIZATION_DIR,
    *,
    write_in_place: bool = False,
    patch_out: Path | None = None,
) -> tuple[int, str]:
    """Compute (and optionally write) high-confidence alias fixes.

    Returns (change_count, unified_diff_text).
    """
    locale = report["locale"]
    locale_dir = localization_dir / locale

    # Group fixable high-confidence non-baseline findings by file -> key.
    updates_by_file: dict[str, list[dict[str, Any]]] = {}
    for f in report["findings"]:
        if (
            f["confidence"] == "high"
            and f["kind"] == "alias_found"
            and not f["in_baseline"]
            and f.get("suggested_value") is not None
        ):
            updates_by_file.setdefault(f["file"], []).append(f)

    diff_chunks: list[str] = []
    change_count = 0

    for rel_file, items in sorted(updates_by_file.items()):
        path = locale_dir / rel_file
        if not path.is_file():
            continue
        original_raw = path.read_text(encoding="utf-8-sig")
        data = json.loads(original_raw)
        if not isinstance(data, dict):
            continue

        file_changed = False
        seen_keys: set[str] = set()
        for f in items:
            key = f["key"]
            if key in seen_keys:
                continue
            current_val = data.get(key)
            if current_val != f["original_value"]:
                continue
            suggested = f["suggested_value"]
            if suggested != current_val:
                data[key] = suggested
                seen_keys.add(key)
                file_changed = True
                change_count += 1

        if not file_changed:
            continue

        indent, has_trailing_nl, newline = _detect_json_style(original_raw)
        new_text = json.dumps(data, ensure_ascii=False, indent=indent)
        if has_trailing_nl:
            new_text += "\n"
        if newline == "\r\n":
            new_text = new_text.replace("\n", "\r\n")

        rel_from_repo = path.relative_to(REPO_ROOT).as_posix() if path.is_relative_to(REPO_ROOT) else rel_file
        diff = difflib.unified_diff(
            original_raw.splitlines(keepends=True),
            new_text.splitlines(keepends=True),
            fromfile=f"a/{rel_from_repo}",
            tofile=f"b/{rel_from_repo}",
        )
        diff_chunks.extend(diff)

        if write_in_place and patch_out is None:
            path.write_text(new_text, encoding="utf-8", newline="")

    diff_text = "".join(diff_chunks)
    if patch_out is not None:
        patch_out.parent.mkdir(parents=True, exist_ok=True)
        patch_out.write_text(diff_text, encoding="utf-8")

    return change_count, diff_text


def _print_report_summary(report: dict[str, Any]) -> None:
    s = report["summary"]
    print(f"=== Name Audit Report: {report['locale']} (schema v{report['schema_version']}) ===")
    print(f"Almanac stable IDs: {report['almanac_ids_stable']}")
    print(
        f"Entities: {s['entities_count']} total, {s['ignored_entities_count']} ignored "
        f"(short_zh / high_frequency / override_ignore)"
    )
    print(
        f"Strings scanned: {s['total_strings_scanned']} | "
        f"Findings: {s['total_findings']} ({s['total_non_baseline_findings']} non-baseline)"
    )
    bc = s["by_confidence_non_baseline"]
    print(f"By confidence (non-baseline): high={bc['high']}, low={bc['low']}, info={bc['info']}")
    bk = s["by_kind"]
    print(
        f"By kind: alias_found={bk['alias_found']}, "
        f"name_missing={bk['name_missing']}, case_mismatch={bk['case_mismatch']}"
    )
    if report["rename_diff"] is not None:
        rd = report["rename_diff"]
        print(
            f"Rename diff: renamed={len(rd['renamed'])}, "
            f"added={len(rd['added'])}, removed={len(rd['removed'])}"
        )


def main(argv: list[str] | None = None) -> int:
    configure_utf8_stdio()
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--locale", default="en", help="Locale code to audit (default: en)")
    parser.add_argument(
        "--localization-dir",
        type=Path,
        default=LOCALIZATION_DIR,
        help="Root localization directory",
    )
    parser.add_argument(
        "--json-out",
        type=Path,
        default=None,
        help="Write JSON report to PATH (default: reports/name_audit_<locale>.json)",
    )
    parser.add_argument(
        "--compare-to",
        default=None,
        help="Git ref or snapshot JSON path to detect renamed canonical names",
    )
    parser.add_argument(
        "--snapshot-out",
        type=Path,
        default=None,
        help="Save current glossary snapshot JSON to PATH",
    )
    parser.add_argument(
        "--short-zh-limit",
        type=int,
        default=2,
        help="Auto-ignore ZH names with length <= N (default: 2)",
    )
    parser.add_argument(
        "--max-freq-pct",
        type=float,
        default=5.0,
        help="Auto-ignore entities occurring in > N%% of scanned strings (default: 5.0)",
    )
    parser.add_argument("--strict", action="store_true", help="Exit 1 if non-baseline high-confidence findings exist")
    parser.add_argument("--fix", action="store_true", help="Apply safe high-confidence alias fixes (requires clean git tree unless --patch-out)")
    parser.add_argument("--patch-out", type=Path, default=None, help="Write unified diff patch file instead of editing in place")
    parser.add_argument("--deterministic", action="store_true", help="Omit timestamp in generated_at for diffable reports")
    parser.add_argument("--quiet", action="store_true", help="Suppress human-readable stdout output")
    parser.add_argument(
        "--baseline-add",
        nargs=3,
        metavar=("FILE", "KEY", "ENTITY_ID"),
        default=None,
        help="Add an accepted exception to localization/<locale>/Strings/config/known_ok.json and exit",
    )
    parser.add_argument(
        "--baseline-reason",
        default="",
        help="Optional reason note used with --baseline-add",
    )
    args = parser.parse_args(argv)

    try:
        locale_dir = args.localization_dir / args.locale
        if args.baseline_add is not None:
            rel_file, key, entity_id = args.baseline_add
            b_path = locale_dir / "Strings" / "config" / "known_ok.json"
            added = baseline_add(b_path, rel_file, key, entity_id, reason=args.baseline_reason)
            if not args.quiet:
                status = "Added" if added else "Already present"
                print(f"{status}: ({rel_file}, {key!r}, {entity_id}) in {b_path}")
            return 0

        if args.snapshot_out is not None:
            entities, _ = load_glossary(locale_dir)
            save_snapshot(args.snapshot_out, args.locale, entities)
            if not args.quiet:
                print(f"Saved glossary snapshot ({len(entities)} entities) to {args.snapshot_out}")

        report = audit_locale(
            args.locale,
            args.localization_dir,
            compare_to=args.compare_to,
            short_zh_limit=args.short_zh_limit,
            max_freq_pct=args.max_freq_pct,
            deterministic=args.deterministic,
        )

        json_out = args.json_out or (DEFAULT_REPORTS_DIR / f"name_audit_{args.locale}.json")
        json_out.parent.mkdir(parents=True, exist_ok=True)
        json_out.write_text(json.dumps(report, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")

        if args.fix or args.patch_out is not None:
            if args.fix and args.patch_out is None and not _is_git_clean():
                print(
                    "ERROR: --fix requires a clean git working tree (or use --patch-out PATH).",
                    file=sys.stderr,
                )
                return 2
            count, diff_text = apply_fixes(
                report,
                args.localization_dir,
                write_in_place=(args.fix and args.patch_out is None),
                patch_out=args.patch_out,
            )
            if not args.quiet:
                if args.patch_out is not None:
                    print(f"Wrote {count} fix(es) as patch to {args.patch_out}")
                elif args.fix:
                    print(f"Applied {count} high-confidence fix(es).")
                elif diff_text:
                    print(diff_text)

        if not args.quiet:
            _print_report_summary(report)
            print(f"Report written to: {json_out}")

        if args.strict and report["summary"]["by_confidence_non_baseline"]["high"] > 0:
            return 1
        return 0
    except Exception as exc:
        print(f"ERROR: {exc}", file=sys.stderr)
        return 2


if __name__ == "__main__":
    raise SystemExit(main())
