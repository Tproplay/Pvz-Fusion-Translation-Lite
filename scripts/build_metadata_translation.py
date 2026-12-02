#!/usr/bin/env python3
"""Build a deterministic translated IL2CPP global-metadata.dat for PvZ Fusion 4.2.

The tool always starts from a clean metadata file, rebuilds the string-literal
database once at EOF, and rewrites the literal lookup table. It deliberately
does not patch an already-patched output, preventing the repeated file growth
seen in older Android translation builds.
"""

from __future__ import annotations

import argparse
import json
import re
import sys
from pathlib import Path
from typing import Any, Iterable

if str(Path(__file__).resolve().parent) not in sys.path:
    sys.path.insert(0, str(Path(__file__).resolve().parent))

from lib.common import (  # noqa: E402
    CJK_RE,
    CSHARP_FORMAT_FIELD_RE,
    NON_CJK_UI_SYMBOL_RE,
    compile_regex_rules,
    configure_utf8_stdio,
    csharp_format,
    find_dumps_dir,
    load_almanac_name_map,
    normalize_almanac_text,
    read_json,
    read_json_optional,
    read_json_with_english_fallback,
    resolve_data_file,
    resolve_english_base_dir,
    sha256_bytes as sha256,
    translate_regex_group,
    write_json_atomic,
)
from lib.rtl_shaping import shape_rtl_for_unity  # noqa: E402
from lib.il2cpp_metadata import (  # noqa: E402
    MAGIC,
    DefinitionLayout,
    Literal,
    MetadataLayout,
    build_metadata,
    parse_definition_layout,
    parse_metadata,
    read_definition_string,
    resolve_contiguous_enum_fields,
    translate_validated_enum_fields,
)

configure_utf8_stdio()

EXACT_FILES = (
    "translation_strings.json",
    "customlevel_strings.json",
    "abyss_buffs.json",
    "odyssey_evolution.json",
)
REGEX_FILES = ("translation_regexs.json", "customlevel_regexs.json")
STRUCTURED_PAIR_FILES = ("travel_buffs.json", "tips_fs.json", "tips_iz.json")

MODIFIER_CATEGORY_PREFIXES = ("祝福-", "诅咒-", "质变-")
SP_EVOLUTION_SOURCE_TITLE = "【SP进化】"
SP_EVOLUTION_TRANSLATED_TITLE = "[SP Evolution]"

EXCLUDE_MODIFIER_PREFIXES = (
    "\n", "===", "[", "UI", "IZ", "Tips", "Task", "http", "Path", "{",
    "路线", "波次", "抽取", "阶段", "当前", "出怪", "难度", "最后一击", "第",
    "结算", "总计", "普通", "银色", "金色", "钻石", "校验", "结论", "路径",
    "基础", "最多", "最大", "植物类型", "融合配方", "总伤害", "阳光", "金币",
    "诸神币", "冷却", "位置", "输入", "输出", "音游", "音符", "测试", "错误",
    "已", "未", "无法", "是否", "快捷键", "按键", "左键", "右键", "版本", "更新",
    "属性", "攻击", "修改", "读取", "设置",
)

PLACEHOLDER_LEAK_RE = re.compile(
    r"(?:description[_ -]?missing|translation[_ -]?missing|missing[_ -]?description|"
    r"\b(?:todo|tbd)\b|^\?+$)",
    re.IGNORECASE,
)


def _load_default_json_data(rel_path: str, default: Any) -> Any:
    en_root = Path(__file__).resolve().parent.parent / "localization" / "en"
    path = en_root / rel_path
    if not path.is_file():
        path = resolve_data_file(en_root, Path(rel_path).name)
    return read_json_optional(path, default=default, warn=False)


# Rogue Shooting group names used by ShootingGroupBuff to construct ShootingBuffType
# enum names via Enum.Parse. These literals MUST NEVER be translated.
ROUGE_SHOOTING_GROUP_NAMES: frozenset[str] = frozenset(
    _load_default_json_data("Strings/shooting_group_names.json", [])
)

# In-level display overrides: level titles displayed on 2 lines on menu cards,
# but should be a single line in-game during the level.
METADATA_IN_LEVEL_OVERRIDES: dict[str, str] = _load_default_json_data(
    "Strings/in_level_overrides.json", {}
)

ANDROID_CONFIRMED_EXACT: dict[str, str] = _load_default_json_data(
    "Strings/android_metadata_strings.json", {}
)
ANDROID_REQUIRED_OVERRIDE_SOURCES: set[str] = set(
    _load_default_json_data("Strings/android_required_overrides.json", [])
)
ANDROID_381_SYNERGY_ENUM_FIELDS: dict[str, str] = _load_default_json_data(
    "Enums/SynergyType.json", {}
)
ANDROID_381_INVEST_ENUM_FIELDS: dict[str, str] = _load_default_json_data(
    "Enums/InvestBuff.json", {}
)

RegexEntry = tuple[str, str, re.Pattern[str], tuple[str, ...]]


def load_protected_shooting_group_names(strings_dir: Path | None = None) -> frozenset[str]:
    """Load protected Shooting_* group names from *strings_dir* with module fallback."""
    if strings_dir is not None:
        data = read_json_with_english_fallback(strings_dir, "shooting_group_names.json", default=None, warn=False)
        if isinstance(data, list):
            return frozenset(str(x) for x in data)
    return ROUGE_SHOOTING_GROUP_NAMES


def aligned_string_pairs(source: object, translated: object) -> Iterable[tuple[str, str]]:
    if isinstance(source, str) and isinstance(translated, str):
        yield source, translated
    elif isinstance(source, dict) and isinstance(translated, dict):
        for key, value in source.items():
            if key in translated:
                yield from aligned_string_pairs(value, translated[key])
    elif isinstance(source, list) and isinstance(translated, list):
        for source_item, translated_item in zip(source, translated):
            yield from aligned_string_pairs(source_item, translated_item)


def clean_modifier_source_title(source: str) -> str:
    """Return the unformatted Chinese title before the runtime delimiter."""
    title = re.split(r"[:：]", source, maxsplit=1)[0]
    return re.sub(r"<[^>]+>", "", title).strip()


def _travel_buff_source_matches(source_record: dict[str, Any], translated_record: dict[str, Any]) -> bool:
    """Return True when a travel_buffs.json entry's inline `source` matches the dump."""
    source_meta = translated_record.get("source")
    if not isinstance(source_meta, dict):
        return False
    expected_desc = source_meta.get("desc")
    actual_desc = source_record.get("desc")
    if not isinstance(expected_desc, str) or not isinstance(actual_desc, str):
        return False
    return normalize_almanac_text(actual_desc) == normalize_almanac_text(expected_desc)


def load_modifier_sources(
    strings_dir: Path,
) -> tuple[set[str], dict[str, str], dict[str, str], dict[str, list[str]], set[str]]:
    """Return modifier sources plus source-title, exact-record, ambiguous, and reviewed maps."""
    sources: set[str] = set()
    title_translations: dict[str, str] = {}
    exact_title_translations: dict[str, str] = {}
    ambiguous_title_translations: dict[str, set[str]] = {}
    dumps_dir = find_dumps_dir(strings_dir)
    source_path = dumps_dir / "travel_buffs.json"
    if not source_path.exists():
        raise FileNotFoundError(f"missing travel modifier source dump: {source_path}")

    source_payload = read_json(source_path)
    translated_payload = read_json_with_english_fallback(strings_dir, "travel_buffs.json", default=None, warn=False)
    if not isinstance(translated_payload, dict):
        raise FileNotFoundError(f"missing travel modifier translation: {resolve_data_file(strings_dir, 'travel_buffs.json')}")
    for section, records in source_payload.items():
        if section == "investmentBuffs" or not isinstance(records, dict):
            continue
        translated_records = translated_payload.get(section, {})
        for record_id, record in records.items():
            if not isinstance(record, dict):
                continue
            description = record.get("desc")
            translated_record = translated_records.get(record_id, {})
            if isinstance(translated_record, dict) and "source" in translated_record and not _travel_buff_source_matches(record, translated_record):
                continue
            if isinstance(description, str) and ("：" in description or ":" in description):
                sources.add(description)
                translated_name = translated_record.get("name")
                if isinstance(translated_name, str) and translated_name:
                    source_title = clean_modifier_source_title(description)
                    prior_title = title_translations.get(source_title)
                    if prior_title is not None and prior_title != translated_name:
                        ambiguous_title_translations.setdefault(
                            source_title, {prior_title}
                        ).add(translated_name)
                        title_translations.pop(source_title, None)
                    elif source_title not in ambiguous_title_translations:
                        title_translations[source_title] = translated_name
                    exact_title_translations[description] = translated_name

    in_level_data = read_json_with_english_fallback(
        strings_dir, "in_level_overrides.json", default=METADATA_IN_LEVEL_OVERRIDES, warn=False
    )
    in_level_set = set(in_level_data.keys()) if isinstance(in_level_data, dict) else set()

    for extra_name in ("odyssey_evolution.json", "translation_strings.json"):
        extra_payload = read_json_with_english_fallback(strings_dir, extra_name, default=None, warn=False)
        if not isinstance(extra_payload, dict):
            continue
        for source, target in extra_payload.items():
            if (
                isinstance(source, str)
                and isinstance(target, str)
                and source not in in_level_set
                and not source.startswith(EXCLUDE_MODIFIER_PREFIXES)
                and not source.rstrip().endswith(("：", ":"))
                and "{" not in source
                and (
                    "：" in source
                    or ":\n" in source
                    or (extra_name == "odyssey_evolution.json" and ":" in source)
                )
                and (
                    ":\n" in target
                    or "：\n" in target
                    or ": " in target
                    or "：" in target
                    or ":" in target
                )
            ):
                source_title = clean_modifier_source_title(source)
                target_title = clean_modifier_source_title(target)
                if target_title and not target_title.startswith("\n") and 0 < len(source_title) <= 25:
                    sources.add(source)
                    exact_title_translations.setdefault(source, target_title)
                    if source_title not in ambiguous_title_translations:
                        title_translations.setdefault(source_title, target_title)

    android_confirmed = read_json_with_english_fallback(strings_dir, "android_metadata_strings.json", default={}, warn=False)
    titles_info = read_json_with_english_fallback(strings_dir, "android_modifier_titles.json", default={}, warn=False)
    android_39_titles = set(titles_info.get("titles", [])) if isinstance(titles_info, dict) else set()
    android_39_translations = (
        titles_info.get("translations", {}) if isinstance(titles_info, dict) else {}
    )

    if isinstance(android_confirmed, dict):
        for source, target in android_confirmed.items():
            if (
                not isinstance(source, str)
                or not isinstance(target, str)
                or "：" not in source
                or ": " not in target
                or source.rstrip().endswith(("：", ":"))
                or target.rstrip().endswith(("：", ":"))
            ):
                continue
            source_title = source.split("：", 1)[0]
            translated_title = target.split(": ", 1)[0]
            if (
                title_translations.get(source_title) == translated_title
                or source_title in android_39_titles
                or source_title.startswith(MODIFIER_CATEGORY_PREFIXES)
            ):
                sources.add(source)

    for source_title, translated_title in android_39_translations.items():
        if source_title not in ambiguous_title_translations:
            title_translations.setdefault(source_title, translated_title)

    title_translations[SP_EVOLUTION_SOURCE_TITLE] = SP_EVOLUTION_TRANSLATED_TITLE
    for source in sources:
        source_title = clean_modifier_source_title(source)
        if source_title in title_translations:
            exact_title_translations.setdefault(source, title_translations[source_title])

    return (
        sources,
        title_translations,
        exact_title_translations,
        {
            source_title: sorted(translated_titles)
            for source_title, translated_titles in sorted(ambiguous_title_translations.items())
        },
        android_39_titles,
    )


def modifier_source_reason(
    source: str,
    exact_sources: set[str],
    reviewed_titles: set[str] | None = None,
) -> str | None:
    """Classify combined modifier strings without matching unrelated task text."""
    if source.rstrip().endswith(("：", ":")):
        return None
    if source in exact_sources:
        return "exact_pc_or_reviewed_source"
    if "：" not in source and ":" not in source:
        return None
    source_title = clean_modifier_source_title(source)
    if source_title == SP_EVOLUTION_SOURCE_TITLE:
        return "sp_evolution"
    if source_title.startswith(MODIFIER_CATEGORY_PREFIXES):
        return "category_prefix"
    if reviewed_titles is not None and source_title in reviewed_titles:
        return "reviewed_android_title"
    return None


def normalize_modifier_translation(
    translated: str,
    preferred_title: str | None = None,
    source: str | None = None,
) -> tuple[str, bool]:
    """Preserve the runtime delimiter while matching source newline convention."""
    delimiter_index = translated.find("：")
    if delimiter_index < 0:
        delimiter_index = translated.find(":")
    if delimiter_index < 0:
        raise ValueError(f"modifier translation has no title delimiter: {translated!r}")
    title = translated[:delimiter_index]
    body = translated[delimiter_index + 1 :]
    title = re.sub(r"</?(?:nobr|size)(?:=[^>]+)?>", "", title.strip())
    title = re.sub(r"<[^>]+>", "", title).strip()
    if preferred_title:
        title = preferred_title.strip().rstrip(":：").strip()
    body = body.lstrip("\r\n ")
    title_variants = {title}
    for separator in (": ", " - "):
        if separator in title:
            title_variants.add(title.rsplit(separator, 1)[-1].strip())
    for title_variant in sorted(title_variants, key=len, reverse=True):
        redundant_heading = re.match(
            rf"^{re.escape(title_variant)}\s*[:：]\s*",
            body,
            flags=re.IGNORECASE,
        )
        if redundant_heading is not None:
            body = body[redundant_heading.end() :].lstrip("\r\n ")
            break
    if not title or not body:
        raise ValueError(f"modifier translation has an empty title or body: {translated!r}")
    shrink_title = len(title) > 24
    title_markup = f"<nobr>{title}</nobr>"
    if shrink_title:
        title_markup = f"<size=80%>{title_markup}</size>"
    had_newline = source is not None and ("：\n" in source or ":\n" in source)
    delim = "：\n" if had_newline else "："
    return f"{title_markup}{delim}{body}", shrink_title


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


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--base", required=True, type=Path, help="clean official global-metadata.dat")
    parser.add_argument(
        "--previous-version-base",
        type=Path,
        help=(
            "clean metadata from the preceding official release; when supplied, "
            "Chinese literals absent from it are treated as new content and may "
            "use current PC English only"
        ),
    )
    parser.add_argument("--strings-dir", required=True, type=Path, help="PC English Strings directory")
    parser.add_argument("--output", required=True, type=Path)
    parser.add_argument("--report", required=True, type=Path)
    parser.add_argument(
        "--reference-pair",
        action="append",
        nargs=3,
        metavar=("LABEL", "CHINESE_METADATA", "TRANSLATED_METADATA"),
        default=[],
        help="fallback mappings learned from a known Android Chinese/English pair; order sets priority",
    )
    parser.add_argument(
        "--reference-report",
        action="append",
        nargs=2,
        metavar=("LABEL", "METADATA_REPORT"),
        default=[],
        help=(
            "fallback exact mappings from a previously validated metadata build report; "
            "order sets priority after current PC/community translations"
        ),
    )
    args = parser.parse_args()

    base = args.base.read_bytes()
    layout, literals = parse_metadata(base)
    stale_travel_buffs: list[dict[str, object]] = []
    exact, pc_exact_sources, regex_entries, pc_counts, required_overrides = load_pc_translations(
        args.strings_dir,
        stale_travel_buffs=stale_travel_buffs,
    )
    if stale_travel_buffs:
        print(
            f"WARNING: travel_buffs.json has {len(stale_travel_buffs)} stale/modified modifier(s) "
            f"(left in Chinese; see metadata report):"
        )
        for sb in stale_travel_buffs[:10]:
            print(f"  - [{sb['section']}:{sb['id']}] {sb['name']}")
        if len(stale_travel_buffs) > 10:
            print(f"  ... and {len(stale_travel_buffs) - 10} more")
    protected_names = load_protected_shooting_group_names(args.strings_dir)
    in_level_overrides = read_json_with_english_fallback(
        args.strings_dir, "in_level_overrides.json", default=METADATA_IN_LEVEL_OVERRIDES, warn=False
    )
    if isinstance(in_level_overrides, dict):
        exact.update(in_level_overrides)
        pc_exact_sources.update(in_level_overrides)
    else:
        in_level_overrides = {}

    previous_base = None
    previous_literals: list[Literal] = []
    previous_literal_texts: set[str] = set()
    if args.previous_version_base is not None:
        previous_base = args.previous_version_base.read_bytes()
        _, previous_literals = parse_metadata(previous_base)
        previous_literal_texts = {literal.text for literal in previous_literals}

    (
        modifier_sources,
        modifier_title_translations,
        modifier_exact_title_translations,
        modifier_ambiguous_title_translations,
        modifier_reviewed_titles,
    ) = load_modifier_sources(args.strings_dir)

    observed, reference_stats, reference_conflicts = _merge_reference_mappings(
        exact, args.reference_report, args.reference_pair
    )

    translated_bytes: list[bytes] = []
    method_counts: dict[str, int] = {}
    changes: list[dict[str, object]] = []
    modifier_records: list[dict[str, object]] = []
    final_methods: list[str | None] = []
    new_39_audit: dict[str, dict[str, object]] = {}
    new_39_occurrences = 0
    new_39_pc_translated_occurrences = 0
    new_39_preserved_occurrences = 0
    preserved_new_39_indexes: set[int] = set()
    cjk_before = 0
    cjk_after = 0

    for index, literal in enumerate(literals):
        if CJK_RE.search(literal.text):
            cjk_before += 1
        translated_text, method = translate_literal(
            literal.text,
            exact,
            pc_exact_sources,
            observed,
            regex_entries,
            required_overrides,
            protected_names=protected_names,
        )
        is_new_39 = (
            args.previous_version_base is not None
            and CJK_RE.search(literal.text) is not None
            and literal.text not in previous_literal_texts
        )
        preserved_new_39 = False
        if is_new_39:
            new_39_occurrences += 1
            pc_authoritative = (
                method is not None
                and method.startswith("pc_")
                and CJK_RE.search(translated_text) is None
            )
            if pc_authoritative:
                new_39_pc_translated_occurrences += 1
                outcome = "pc_english"
            else:
                translated_text = literal.text
                method = "preserved_new_39_chinese"
                preserved_new_39 = True
                preserved_new_39_indexes.add(index)
                new_39_preserved_occurrences += 1
                outcome = "preserved_official_chinese"

            audit_record = new_39_audit.setdefault(
                literal.text,
                {
                    "source": literal.text,
                    "outcome": outcome,
                    "method": method,
                    "translation": translated_text,
                    "occurrences": 0,
                },
            )
            audit_record["occurrences"] = int(audit_record["occurrences"]) + 1

        modifier_reason = modifier_source_reason(
            literal.text, modifier_sources, modifier_reviewed_titles
        )
        if literal.text in in_level_overrides:
            modifier_reason = None
        if modifier_reason is not None and (
            not ("：" in translated_text or ":" in translated_text)
            or literal.text.rstrip().endswith(("：", ":"))
            or translated_text.rstrip().endswith(("：", ":"))
        ):
            modifier_reason = None
        if modifier_reason is not None and preserved_new_39:
            modifier_records.append(
                {
                    "index": index,
                    "source": literal.text,
                    "source_title": clean_modifier_source_title(literal.text),
                    "match_reason": modifier_reason,
                    "preferred_title": None,
                    "before": literal.text,
                    "translation": literal.text,
                    "title_shrunk": False,
                    "changed_by_final_parser": False,
                    "preserved_new_39_chinese": True,
                }
            )
        elif modifier_reason is not None:
            before_normalization = translated_text
            source_title = clean_modifier_source_title(literal.text)
            preferred_title = modifier_exact_title_translations.get(
                literal.text,
                modifier_title_translations.get(source_title),
            )
            translated_text, title_shrunk = normalize_modifier_translation(
                translated_text,
                preferred_title,
                source=literal.text,
            )
            modifier_records.append(
                {
                    "index": index,
                    "source": literal.text,
                    "source_title": source_title,
                    "match_reason": modifier_reason,
                    "preferred_title": preferred_title,
                    "before": before_normalization,
                    "translation": translated_text,
                    "title_shrunk": title_shrunk,
                    "changed_by_final_parser": translated_text != before_normalization,
                    "preserved_new_39_chinese": False,
                }
            )

        translated_text = shape_rtl_for_unity(translated_text.replace("\u2014", "-"))
        final_methods.append(method)
        if CJK_RE.search(translated_text):
            cjk_after += 1
        raw = translated_text.encode("utf-8")
        translated_bytes.append(raw)
        if method is not None and raw != literal.raw:
            method_counts[method] = method_counts.get(method, 0) + 1
            changes.append(
                {
                    "index": index,
                    "method": method,
                    "source": literal.text,
                    "translation": translated_text,
                }
            )

    enums_dir = args.strings_dir.parent / "Enums"
    en_enums_dir = resolve_english_base_dir(enums_dir)
    all_enum_fields: dict[int, tuple[str, str]] = {}
    synergy_fields: dict[int, tuple[str, str]] = {}
    invest_fields: dict[int, tuple[str, str]] = {}
    enum_name_set: set[str] = set()
    if enums_dir.is_dir():
        enum_name_set.update(p.name for p in enums_dir.glob("*.json"))
    if en_enums_dir is not None and en_enums_dir.is_dir():
        enum_name_set.update(p.name for p in en_enums_dir.glob("*.json"))
    enum_names: list[str] = sorted(enum_name_set)
    for enum_name in enum_names:
        enum_stem = Path(enum_name).stem
        enum_data = read_json_with_english_fallback(enums_dir, enum_name, default=None, warn=False)
        if enum_data:
            fields = resolve_contiguous_enum_fields(base, enum_data, enum_stem)
            all_enum_fields.update(fields)
            if enum_stem == "SynergyType":
                synergy_fields = fields
            elif enum_stem == "InvestBuff":
                invest_fields = fields

    definition_patched_base, display_enum_changes = translate_validated_enum_fields(
        base, all_enum_fields, "display enum"
    )
    synergy_enum_changes = [
        change for change in display_enum_changes if int(change["field_index"]) in synergy_fields
    ]
    invest_enum_changes = [
        change for change in display_enum_changes if int(change["field_index"]) in invest_fields
    ]

    output = build_metadata(definition_patched_base, layout, translated_bytes)
    output_layout, output_literals = parse_metadata(output)
    sp_evolution_records = _validate_metadata_output(
        literals=literals,
        output_literals=output_literals,
        translated_bytes=translated_bytes,
        exact=exact,
        pc_exact_sources=pc_exact_sources,
        protected_names=protected_names,
        preserved_new_39_indexes=preserved_new_39_indexes,
        modifier_records=modifier_records,
        modifier_sources=modifier_sources,
        in_level_overrides=in_level_overrides,
        final_methods=final_methods,
        previous_literal_texts=previous_literal_texts,
        previous_version_enabled=args.previous_version_base is not None,
    )

    args.output.parent.mkdir(parents=True, exist_ok=True)
    temp_meta = args.output.with_suffix(".tmp")
    temp_meta.write_bytes(output)
    if temp_meta.exists():
        temp_meta.replace(args.output)

    report = {
        "format_version": 1,
        "base": {
            "path": str(args.base.resolve()),
            "size": len(base),
            "sha256": sha256(base),
            "literal_count": len(literals),
            "literal_data_offset": layout.data_offset,
            "literal_data_size": layout.data_size,
            "cjk_literal_occurrences": cjk_before,
        },
        "output": {
            "path": str(args.output.resolve()),
            "size": len(output),
            "sha256": sha256(output),
            "literal_count": len(output_literals),
            "literal_data_offset": output_layout.data_offset,
            "literal_data_size": output_layout.data_size,
            "cjk_literal_occurrences": cjk_after,
        },
        "pc_translation_entries": pc_counts,
        "pc_exact_source_remnants": 0,
        "new_39_translation_policy": {
            "enabled": args.previous_version_base is not None,
            "rule": (
                "Use current PC English for content introduced in 3.9; otherwise preserve "
                "the official Chinese literal"
            ),
            "previous_version_base": None
            if args.previous_version_base is None
            else {
                "path": str(args.previous_version_base.resolve()),
                "size": len(previous_base or b""),
                "sha256": sha256(previous_base or b""),
                "literal_count": len(previous_literals),
                "unique_literal_count": len(previous_literal_texts),
            },
            "new_cjk_literal_occurrences": new_39_occurrences,
            "pc_english_occurrences": new_39_pc_translated_occurrences,
            "preserved_official_chinese_occurrences": new_39_preserved_occurrences,
            "unique_records": sorted(
                new_39_audit.values(),
                key=lambda record: str(record["source"]),
            ),
        },
        "android_affinity_enum": {
            "strategy": "validated field-name rename; enum values and all IL2CPP code unchanged",
            "changed_field_count": len(synergy_enum_changes),
            "changes": synergy_enum_changes,
        },
        "android_investment_enum": {
            "strategy": "validated field-name rename; enum values and all IL2CPP code unchanged",
            "changed_field_count": len(invest_enum_changes),
            "changes": invest_enum_changes,
        },
        "reference_pairs": reference_stats,
        "reference_conflicts": reference_conflicts,
        "modifier_almanac_parser": {
            "known_source_count": len(modifier_sources),
            "known_title_translation_count": len(modifier_title_translations),
            "known_exact_title_translation_count": len(modifier_exact_title_translations),
            "ambiguous_source_titles": modifier_ambiguous_title_translations,
            "parsed_literal_occurrences": len(modifier_records),
            "title_based_literal_occurrences": sum(
                record["match_reason"] != "exact_pc_or_reviewed_source"
                for record in modifier_records
            ),
            "preferred_title_occurrences": sum(
                record["preferred_title"] is not None for record in modifier_records
            ),
            "shrunk_title_occurrences": sum(
                bool(record["title_shrunk"]) for record in modifier_records
            ),
            "escaped_category_modifier_occurrences": 0,
            "changed_after_provenance_resolution": sum(
                bool(record["changed_by_final_parser"]) for record in modifier_records
            ),
            "records": modifier_records,
        },
        "sp_evolution_recipe_occurrences": len(sp_evolution_records),
        "sp_evolution_recipe_records": sp_evolution_records,
        "stale_travel_buffs_count": len(stale_travel_buffs),
        "stale_travel_buffs": stale_travel_buffs,
        "method_counts": dict(sorted(method_counts.items())),
        "changed_literal_occurrences": len(changes),
        "changes": changes,
    }
    write_json_atomic(args.report, report)
    print(
        json.dumps(
            {k: report[k] for k in ("base", "output", "method_counts", "changed_literal_occurrences")},
            ensure_ascii=False,
            indent=2,
        )
    )
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
