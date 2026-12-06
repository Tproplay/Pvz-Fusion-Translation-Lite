"""Translation loading, literal matching, and metadata validation helpers."""

from __future__ import annotations

import re
from pathlib import Path
from typing import Any

from lib.common import (
    CJK_RE,
    CSHARP_FORMAT_FIELD_RE,
    NON_CJK_UI_SYMBOL_RE,
    compile_regex_rules,
    csharp_format,
    find_dumps_dir,
    load_almanac_name_map,
    read_json,
    read_json_optional,
    read_json_with_english_fallback,
    resolve_data_file,
    resolve_english_base_dir,
    translate_regex_group,
)
from lib.il2cpp_metadata import (
    DefinitionLayout,
    Literal,
    MetadataLayout,
    read_definition_string,
)
from lib.metadata_modifiers import (
    EXCLUDE_MODIFIER_PREFIXES,
    MODIFIER_CATEGORY_PREFIXES,
    PLACEHOLDER_LEAK_RE,
    SP_EVOLUTION_SOURCE_TITLE,
    _travel_buff_source_matches,
    clean_modifier_source_title,
    METADATA_IN_LEVEL_OVERRIDES,
    ROUGE_SHOOTING_GROUP_NAMES,
    aligned_string_pairs,
    load_modifier_sources,
    load_protected_shooting_group_names,
    modifier_source_reason,
    normalize_modifier_translation,
)
from lib.rtl_shaping import shape_rtl_for_unity


EXACT_FILES = (
    "translation_strings.json",
    "customlevel_strings.json",
    "abyss_buffs.json",
    "odyssey_evolution.json",
)
REGEX_FILES = ("translation_regexs.json", "customlevel_regexs.json")
STRUCTURED_PAIR_FILES = ("travel_buffs.json", "tips_fs.json", "tips_iz.json")


def load_pc_translations(
    strings_dir: Path,
    *,
    stale_travel_buffs: list[dict[str, object]] | None = None,
) -> tuple[
    dict[str, str],
    set[str],
    list[RegexEntry],
    dict[str, int],
    set[str],
]:
    """Load exact dictionaries, structured pairs, Almanac names, regexes, and Android overrides."""
    exact: dict[str, str] = {}
    regex_entries: list[RegexEntry] = []
    counts: dict[str, int] = {}

    for filename in EXACT_FILES:
        payload = read_json_with_english_fallback(strings_dir, filename, default=None, warn=False)
        if payload is None:
            continue
        if not isinstance(payload, dict):
            raise ValueError(f"{filename} must contain a JSON object")
        added = 0
        for source, translated in payload.items():
            if (
                isinstance(source, str)
                and isinstance(translated, str)
                and translated.strip()
                and (CJK_RE.search(source) or NON_CJK_UI_SYMBOL_RE.search(source))
                and not source.startswith("-------")
            ):
                exact[source] = translated
                added += 1
        counts[filename] = added

    dumps_dir = find_dumps_dir(strings_dir)
    for filename in STRUCTURED_PAIR_FILES:
        source_path = dumps_dir / filename
        translated_payload = read_json_with_english_fallback(strings_dir, filename, default=None, warn=False)
        if not source_path.exists() or translated_payload is None:
            continue
        source_payload = read_json(source_path)
        added = 0
        if filename == "travel_buffs.json" and isinstance(source_payload, dict) and isinstance(translated_payload, dict):
            for section, source_records in source_payload.items():
                translated_records = translated_payload.get(section)
                if not isinstance(source_records, dict) or not isinstance(translated_records, dict):
                    continue
                for record_id, source_record in source_records.items():
                    translated_record = translated_records.get(record_id)
                    if not isinstance(source_record, dict) or not isinstance(translated_record, dict):
                        continue
                    source_desc = source_record.get("desc")
                    translated_name = translated_record.get("name")
                    translated_desc = translated_record.get("desc")
                    if not _travel_buff_source_matches(source_record, translated_record):
                        if stale_travel_buffs is not None:
                            source_meta = translated_record.get("source")
                            stale_travel_buffs.append({
                                "section": section,
                                "id": record_id,
                                "name": translated_name or "",
                                "old_cn": source_meta.get("desc") if isinstance(source_meta, dict) else None,
                                "new_cn": source_desc,
                            })
                        continue
                    for source, translated in aligned_string_pairs(source_record, translated_record):
                        if CJK_RE.search(source) and translated and source != translated and source not in exact:
                            exact[source] = translated
                            added += 1
                    if all(
                        isinstance(value, str) and value
                        for value in (source_desc, translated_name, translated_desc)
                    ) and CJK_RE.search(source_desc):
                        exact[source_desc] = f"{translated_name}：\n{translated_desc}"
                        added += 1
        else:
            for source, translated in aligned_string_pairs(source_payload, translated_payload):
                if CJK_RE.search(source) and translated and source != translated and source not in exact:
                    exact[source] = translated
                    added += 1
        counts[f"structured:{filename}"] = added

    almanac_dir = strings_dir.parent / "Almanac"
    almanac_names, almanac_counts = load_almanac_name_map(dumps_dir, almanac_dir, cjk_only=True)
    for cn, en in almanac_names.items():
        exact.setdefault(cn, en)
    counts.update(almanac_counts)

    for filename in REGEX_FILES:
        payload = read_json_with_english_fallback(strings_dir, filename, default=None, warn=False)
        if payload is None:
            continue
        if not isinstance(payload, dict):
            raise ValueError(f"{filename} must contain a JSON object")
        compiled = compile_regex_rules(payload, flags=re.DOTALL, source_label=filename)
        regex_entries.extend(compiled)
        counts[filename] = len(compiled)

    pc_exact_sources = set(exact)

    android_confirmed = read_json_with_english_fallback(strings_dir, "android_metadata_strings.json", default={}, warn=False)
    overrides_raw = read_json_with_english_fallback(strings_dir, "android_required_overrides.json", default=[], warn=False)
    android_overrides = set(overrides_raw) if isinstance(overrides_raw, (list, set)) else set()

    fallback_added = 0
    community_preferred = 0
    if isinstance(android_confirmed, dict):
        for source, target in android_confirmed.items():
            if source in android_overrides:
                exact[source] = target
            elif source in exact:
                community_preferred += 1
            else:
                exact[source] = target
                fallback_added += 1
    counts["android_confirmed_exact"] = len(android_confirmed) if isinstance(android_confirmed, dict) else 0
    counts["android_required_overrides"] = len(android_overrides)
    counts["android_fallbacks_added"] = fallback_added
    counts["android_fallbacks_superseded_by_pc"] = community_preferred

    return exact, pc_exact_sources, regex_entries, counts, android_overrides


def observed_translations(
    label: str, base_path: Path, translated_path: Path
) -> tuple[dict[str, str], dict[str, object]]:
    _, base_literals = parse_metadata(base_path.read_bytes())
    _, translated_literals = parse_metadata(translated_path.read_bytes())
    if len(base_literals) != len(translated_literals):
        raise ValueError(
            f"reference pair {label!r} has different literal counts: "
            f"{len(base_literals)} vs {len(translated_literals)}"
        )

    mapping: dict[str, str] = {}
    conflicts = 0
    changed = 0
    accepted = 0
    for source, target in zip(base_literals, translated_literals):
        if source.raw == target.raw:
            continue
        changed += 1
        if not CJK_RE.search(source.text) or CJK_RE.search(target.text) or not target.text:
            continue
        previous = mapping.get(source.text)
        if previous is not None and previous != target.text:
            conflicts += 1
            continue
        mapping[source.text] = target.text
        accepted += 1

    stats: dict[str, object] = {
        "label": label,
        "base": str(base_path.resolve()),
        "translated": str(translated_path.resolve()),
        "changed_literal_occurrences": changed,
        "accepted_occurrences": accepted,
        "unique_mappings": len(mapping),
        "conflicts": conflicts,
    }
    return mapping, stats


def observed_translations_report(
    label: str, report_path: Path
) -> tuple[dict[str, str], dict[str, object]]:
    """Load previously validated exact Android mappings from a build report."""
    payload = read_json(report_path)
    if not isinstance(payload, dict) or not isinstance(payload.get("changes"), list):
        raise ValueError(f"reference report {label!r} has no changes list: {report_path}")

    choices: dict[str, set[str]] = {}
    accepted_occurrences = 0
    for change in payload["changes"]:
        if not isinstance(change, dict):
            continue
        source = change.get("source")
        target = change.get("translation")
        if (
            not isinstance(source, str)
            or not isinstance(target, str)
            or not target
            or not CJK_RE.search(source)
            or CJK_RE.search(target)
            or source == target
        ):
            continue
        choices.setdefault(source, set()).add(target)
        accepted_occurrences += 1

    conflicts = {source: values for source, values in choices.items() if len(values) != 1}
    mapping = {
        source: next(iter(values))
        for source, values in choices.items()
        if len(values) == 1
    }
    stats: dict[str, object] = {
        "label": label,
        "report": str(report_path.resolve()),
        "accepted_occurrences": accepted_occurrences,
        "unique_mappings": len(mapping),
        "conflicts": len(conflicts),
    }
    return mapping, stats


def translate_csharp_template_with_pc_regex(
    text: str,
    regex_entries: list[RegexEntry],
) -> str | None:
    """Bridge PC runtime regexes to Android's compiled C# format strings."""
    fields = list(CSHARP_FORMAT_FIELD_RE.finditer(text))
    if not fields:
        return None

    original_fields: dict[int, str] = {}
    sentinels: dict[int, str] = {}
    for field in fields:
        index = int(field.group(1))
        original = field.group(0)
        previous = original_fields.get(index)
        if previous is not None and previous != original:
            return None
        original_fields[index] = original
        sentinels[index] = f"927401{index:03d}683"

    sample = CSHARP_FORMAT_FIELD_RE.sub(
        lambda match: sentinels[int(match.group(1))], text
    )
    candidates: set[str] = set()
    for _pattern, template, compiled, cjk_runs in regex_entries:
        if cjk_runs and not any(run in sample for run in cjk_runs):
            continue
        match = compiled.search(sample)
        if match is None or match.span() != (0, len(sample)):
            continue
        rendered = csharp_format(template, match.groups())
        for index, sentinel in sentinels.items():
            rendered = rendered.replace(sentinel, original_fields[index])
        if rendered != text and not CJK_RE.search(rendered):
            candidates.add(rendered)

    if len(candidates) == 1:
        return candidates.pop()
    return None


def translate_literal(
    text: str,
    exact: dict[str, str],
    pc_exact_sources: set[str],
    observed: dict[str, tuple[str, str]],
    regex_entries: list[RegexEntry],
    required_overrides: set[str] | None = None,
    protected_names: frozenset[str] | None = None,
) -> tuple[str, str | None]:
    """Translate a single IL2CPP string literal while honoring protected enum names."""
    active_protected = ROUGE_SHOOTING_GROUP_NAMES if protected_names is None else protected_names

    def resolve_chain(value: str) -> str:
        seen = {value}
        for _ in range(8):
            if not CJK_RE.search(value):
                break
            if value in exact:
                next_value = exact[value]
            elif value in observed:
                next_value = observed[value][0]
            else:
                break
            if next_value == value or next_value in seen:
                break
            value = next_value
            seen.add(value)
        return value

    if not CJK_RE.search(text) and not (text in exact and NON_CJK_UI_SYMBOL_RE.search(text)):
        return text, None
    if text in active_protected:
        return text, None
    if text in exact:
        method = (
            "pc_exact"
            if text in pc_exact_sources
            and (required_overrides is None or text not in required_overrides)
            else "android_confirmed_exact"
        )
        return resolve_chain(exact[text]), method
    if text in observed:
        translated, label = observed[text]
        return resolve_chain(translated), f"reference:{label}"

    for _pattern, template, compiled, cjk_runs in regex_entries:
        if cjk_runs and not any(run in text for run in cjk_runs):
            continue
        match = compiled.search(text)
        if match is None:
            continue
        dynamic = [translate_regex_group(group, exact, observed) for group in match.groups()]
        result = resolve_chain(csharp_format(template, dynamic))
        if result != text:
            return result, "pc_regex"

    template_result = translate_csharp_template_with_pc_regex(text, regex_entries)
    if template_result is not None:
        return resolve_chain(template_result), "pc_regex_csharp_template"
    return text, None


def _merge_reference_mappings(
    exact: dict[str, str],
    reference_reports: list[list[str]],
    reference_pairs: list[list[str]],
) -> tuple[dict[str, tuple[str, str]], list[dict[str, object]], list[dict[str, str]]]:
    observed: dict[str, tuple[str, str]] = {}
    reference_stats: list[dict[str, object]] = []
    reference_conflicts: list[dict[str, str]] = []

    def _ingest(label: str, mapping: dict[str, str], stats: dict[str, object]) -> None:
        reference_stats.append(stats)
        for source, target in mapping.items():
            if source in exact:
                continue
            if source in observed and observed[source][0] != target:
                reference_conflicts.append(
                    {
                        "source": source,
                        "kept_label": observed[source][1],
                        "kept_translation": observed[source][0],
                        "discarded_label": label,
                        "discarded_translation": target,
                    }
                )
                continue
            observed.setdefault(source, (target, label))

    for label, report_name in reference_reports:
        mapping, stats = observed_translations_report(label, Path(report_name))
        _ingest(label, mapping, stats)
    for label, base_name, translated_name in reference_pairs:
        mapping, stats = observed_translations(label, Path(base_name), Path(translated_name))
        _ingest(label, mapping, stats)

    return observed, reference_stats, reference_conflicts


def _validate_metadata_output(
    literals: list[Literal],
    output_literals: list[Literal],
    translated_bytes: list[bytes],
    exact: dict[str, str],
    pc_exact_sources: set[str],
    protected_names: frozenset[str],
    preserved_new_39_indexes: set[int],
    modifier_records: list[dict[str, object]],
    modifier_sources: set[str],
    in_level_overrides: dict[str, str],
    final_methods: list[str | None],
    previous_literal_texts: set[str],
    previous_version_enabled: bool,
) -> list[dict[str, object]]:
    """Run all post-build self-validation invariants and return SP Evolution audit records."""
    if [item.raw for item in output_literals] != translated_bytes:
        raise RuntimeError("self-validation failed: output literals do not match generated data")

    pc_exact_remnants = [
        {"index": index, "source": item.text, "expected": exact[item.text]}
        for index, item in enumerate(output_literals)
        if CJK_RE.search(item.text)
        and item.text in pc_exact_sources
        and item.text not in protected_names
        and exact[item.text] != item.text
        and index not in preserved_new_39_indexes
    ]
    if pc_exact_remnants:
        preview = json.dumps(pc_exact_remnants[:10], ensure_ascii=False)
        raise RuntimeError(
            "self-validation failed: translated output still contains PC exact source keys: "
            f"{preview}"
        )

    recognized_modifier_indexes = {int(record["index"]) for record in modifier_records}
    escaped_category_modifiers = [
        {"index": index, "source": literal.text}
        for index, literal in enumerate(literals)
        if clean_modifier_source_title(literal.text).startswith(MODIFIER_CATEGORY_PREFIXES)
        and index not in recognized_modifier_indexes
    ]
    if escaped_category_modifiers:
        preview = json.dumps(escaped_category_modifiers[:10], ensure_ascii=False)
        raise RuntimeError(
            "self-validation failed: categorized modifiers escaped final parsing: "
            f"{preview}"
        )

    malformed_modifier_outputs: list[dict[str, object]] = []
    for record in modifier_records:
        if bool(record.get("preserved_new_39_chinese")):
            if record["translation"] != record["source"]:
                malformed_modifier_outputs.append(record)
            continue
        translated = str(record["translation"])
        parts = translated.split("：\n", 1) if "：\n" in translated else translated.split("：", 1)
        if len(parts) != 2:
            malformed_modifier_outputs.append(record)
            continue
        plain_title = re.sub(r"<[^>]+>", "", parts[0]).strip()
        body = parts[1].lstrip()
        title_variants = {plain_title}
        for separator in (": ", " - "):
            if separator in plain_title:
                title_variants.add(plain_title.rsplit(separator, 1)[-1].strip())
        preferred_title = record.get("preferred_title")
        if (
            not plain_title
            or not body
            or (
                isinstance(preferred_title, str)
                and preferred_title.strip().rstrip(":：").strip() != plain_title
            )
            or PLACEHOLDER_LEAK_RE.search(plain_title) is not None
            or PLACEHOLDER_LEAK_RE.search(body) is not None
            or any(
                re.match(
                    rf"^{re.escape(title_variant)}\s*[:：]",
                    body,
                    flags=re.IGNORECASE,
                )
                for title_variant in title_variants
            )
            or re.match(r"^.{1,24}\?*\s*:\s*(?:\n|$)", body)
        ):
            malformed_modifier_outputs.append(record)
    if malformed_modifier_outputs:
        preview = json.dumps(malformed_modifier_outputs[:10], ensure_ascii=False)
        raise RuntimeError(
            "self-validation failed: modifier title text leaked into a description: "
            f"{preview}"
        )

    missing_structured_modifier_records = [
        {"index": index, "source": literal.text}
        for index, literal in enumerate(literals)
        if literal.text in modifier_sources
        and literal.text not in in_level_overrides
        and index not in recognized_modifier_indexes
    ]
    if missing_structured_modifier_records:
        preview = json.dumps(missing_structured_modifier_records[:10], ensure_ascii=False)
        raise RuntimeError(
            "self-validation failed: structured PC modifier records escaped normalization: "
            f"{preview}"
        )

    sp_evolution_records: list[dict[str, object]] = [
        {
            "index": index,
            "source": literals[index].text,
            "translation": output_literals[index].text,
            "method": final_methods[index],
            "new_39": (
                literals[index].text not in previous_literal_texts
                if previous_version_enabled
                else None
            ),
        }
        for index in range(len(literals))
        if SP_EVOLUTION_SOURCE_TITLE in literals[index].text
    ]
    if len(sp_evolution_records) < 4 or any(
        (
            record["new_39"] is True
            and record["translation"] != record["source"]
            and not (
                isinstance(record["method"], str)
                and str(record["method"]).startswith("pc_")
                and CJK_RE.search(str(record["translation"])) is None
            )
        )
        for record in sp_evolution_records
    ):
        raise RuntimeError(
            "self-validation failed: a new SP Evolution recipe did not follow PC-or-Chinese policy"
        )
    return sp_evolution_records


