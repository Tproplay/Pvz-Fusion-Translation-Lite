"""Modifier source loading, filtering, and normalization helpers for metadata translation."""

from __future__ import annotations

import re
from pathlib import Path
from typing import Any, Iterable

from lib.common import (
    CJK_RE,
    find_dumps_dir,
    normalize_almanac_text,
    read_json,
    read_json_optional,
    read_json_with_english_fallback,
    resolve_data_file,
)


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


