#!/usr/bin/env python3
"""Build a deterministic translated IL2CPP global-metadata.dat for PvZ Fusion 4.3.

The tool always starts from a clean metadata file, rebuilds the string-literal
database once at EOF, and rewrites the literal lookup table. It deliberately
does not patch an already-patched output, preventing the repeated file growth
seen in older Android translation builds.
"""

from __future__ import annotations

import argparse
import json
import sys
from pathlib import Path

if str(Path(__file__).resolve().parent) not in sys.path:
    sys.path.insert(0, str(Path(__file__).resolve().parent))

from lib.common import (  # noqa: E402
    CJK_RE,
    configure_utf8_stdio,
    find_dumps_dir,
    read_json_optional,
    read_json_with_english_fallback,
    resolve_data_file,
    resolve_english_base_dir,
    sha256_bytes as sha256,
    write_json_atomic,
)
from lib.il2cpp_metadata import (  # noqa: E402
    MAGIC,
    build_metadata,
    parse_definition_layout,
    parse_metadata,
    read_definition_string,
    resolve_contiguous_enum_fields,
    translate_inspector_name_attributes,
    translate_validated_enum_fields,
)
from lib.metadata_modifiers import (  # noqa: E402
    EXCLUDE_MODIFIER_PREFIXES,
    METADATA_IN_LEVEL_OVERRIDES,
    MODIFIER_CATEGORY_PREFIXES,
    PLACEHOLDER_LEAK_RE,
    ROUGE_SHOOTING_GROUP_NAMES,
    SP_EVOLUTION_SOURCE_TITLE,
    SP_EVOLUTION_TRANSLATED_TITLE,
    _load_default_json_data,
    _travel_buff_source_matches,
    aligned_string_pairs,
    clean_modifier_source_title,
    load_modifier_sources,
    load_protected_shooting_group_names,
    modifier_source_reason,
    normalize_modifier_translation,
)
from lib.metadata_translations import (  # noqa: E402
    EXACT_FILES,
    REGEX_FILES,
    STRUCTURED_PAIR_FILES,
    _merge_reference_mappings,
    _validate_metadata_output,
    load_pc_translations,
    observed_translations,
    observed_translations_report,
    translate_csharp_template_with_pc_regex,
    translate_literal,
)
from lib.rtl_shaping import shape_rtl_for_unity  # noqa: E402

configure_utf8_stdio()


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

        translated_text = translated_text.replace("\u2014", "-")
        if modifier_reason is not None and "：" in translated_text:
            delim = "：\n" if "：\n" in translated_text else "："
            mod_title, mod_body = translated_text.split(delim, 1)
            translated_text = (
                f"{shape_rtl_for_unity(mod_title)}{delim}"
                f"{shape_rtl_for_unity(mod_body, wrap_width=38, align_right=True)}"
            )
        else:
            translated_text = shape_rtl_for_unity(translated_text)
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
    inspector_names_map = read_json_with_english_fallback(
        args.strings_dir, "inspector_names.json", default=None, warn=False
    )
    inspector_attr_changes: list[dict[str, object]] = []
    if isinstance(inspector_names_map, dict) and inspector_names_map:
        definition_patched_base, inspector_attr_changes = translate_inspector_name_attributes(
            definition_patched_base, inspector_names_map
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
        "inspector_name_attributes": {
            "strategy": "validated single-string FieldDef attribute rebuild at EOF",
            "changed_count": len(inspector_attr_changes),
            "changes": inspector_attr_changes,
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
