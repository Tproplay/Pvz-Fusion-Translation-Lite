"""TextAsset and ResourceManager patching helpers for Unity bundle builds."""

from __future__ import annotations

import copy
import json
import re
import struct
import sys
from pathlib import Path
from typing import Any

import UnityPy

from lib.common import (
    CJK_RE,
    clean_size_tags,
    compile_regex_rules,
    find_dumps_dir,
    load_almanac_name_map,
    normalize_almanac_text,
    read_json_optional,
    read_json_with_english_fallback,
    render_regex_template,
    resolve_data_file,
    resolve_english_base_dir,
)
from lib.rtl_shaping import shape_rtl_for_unity
from lib.unity_binary import (
    format_ui_text_for_platform,
    patch_almanac_text_asset as _patch_almanac_text_asset,
)

RegexPair = tuple[re.Pattern[str], str]


def _load_extra_string_maps(strings_dir: Path, filenames: tuple[str, ...]) -> dict[str, str]:
    merged: dict[str, str] = {}
    for filename in filenames:
        payload = read_json_with_english_fallback(strings_dir, filename, default=None, warn=False)
        if isinstance(payload, dict):
            merged.update({k: v for k, v in payload.items() if isinstance(k, str) and isinstance(v, str) and v.strip()})
    return merged


def _load_compiled_regex_pairs(strings_dir: Path, filenames: tuple[str, ...]) -> list[RegexPair]:
    regex_map: dict[str, str] = {}
    for filename in filenames:
        payload = read_json_with_english_fallback(strings_dir, filename, default=None, warn=False)
        if isinstance(payload, dict):
            regex_map.update({k: v for k, v in payload.items() if isinstance(k, str) and isinstance(v, str) and v.strip()})
    compiled = compile_regex_rules(regex_map, source_label=", ".join(filenames))
    return [(pattern, repl) for _raw, repl, pattern, _runs in compiled]


def _translate_with_regex(
    value: str,
    compiled_regexs: list[RegexPair],
    exact_map: dict[str, str],
) -> str | None:
    for regex, repl in compiled_regexs:
        match = regex.search(value)
        if match:
            try:
                return render_regex_template(repl, match, exact_map)
            except (ValueError, IndexError) as exc:
                print(
                    f"Warning: regex template render failed for pattern {regex.pattern!r}: {exc}",
                    file=sys.stderr,
                )
    return None


def _encode_text_asset_raw(name: str, script: str) -> bytes:
    """Encode a Unity TextAsset binary payload (4-byte aligned length-prefixed UTF-8 strings)."""
    def _pack_str(val: str) -> bytes:
        raw = val.encode("utf-8")
        pad = (4 - (len(raw) % 4)) % 4
        return struct.pack("<i", len(raw)) + raw + (b"\x00" * pad)

    return _pack_str(name) + _pack_str(script)


def _inject_runtime_text_asset(
    env: UnityPy.Environment,
    strings_dir: Path,
    stats: dict[str, Any],
) -> tuple[str, int] | None:
    """Embed runtime_text.json as a new TextAsset named 'TranslationLiteRuntimeText' inside data.unity3d."""
    payload = read_json_with_english_fallback(strings_dir, "config/runtime_text.json", default=None, warn=False)
    if not isinstance(payload, dict):
        return None

    # Merge custom-level online server strings & regex rules into the embedded payload
    # so TranslationLite stays data-blind and requires zero DLL rebuilds.
    merged_exact = dict(payload.get("exact") or {})
    cl_strings = read_json_with_english_fallback(strings_dir, "modes/customlevel_strings.json", default=None, warn=False)
    if isinstance(cl_strings, dict):
        for k, v in cl_strings.items():
            if isinstance(k, str) and isinstance(v, str) and v and k not in merged_exact:
                merged_exact[k] = v

    merged_regex = list(payload.get("regex") or [])
    existing_patterns = {r.get("pattern") for r in merged_regex if isinstance(r, dict)}
    cl_regexs = read_json_with_english_fallback(strings_dir, "modes/customlevel_regexs.json", default=None, warn=False)
    if isinstance(cl_regexs, dict):
        for pattern, repl in cl_regexs.items():
            if isinstance(pattern, str) and isinstance(repl, str) and pattern not in existing_patterns:
                merged_regex.append({"pattern": pattern, "replacement": repl})
                existing_patterns.add(pattern)

    payload = {
        "schema_version": payload.get("schema_version", 1),
        "locale": payload.get("locale", "en"),
        "exact": merged_exact,
        "replace": dict(payload.get("replace") or {}),
        "regex": merged_regex,
        "exclude_objects": list(payload.get("exclude_objects") or []),
    }

    asset_name = "TranslationLiteRuntimeText"
    container_key = asset_name.lower()
    script_text = json.dumps(payload, ensure_ascii=False, separators=(",", ":"))
    raw = _encode_text_asset_raw(asset_name, script_text)

    # Reuse an existing TextAsset in resources.assets (prefer LawnStrings) as the clone template.
    template_obj = None
    existing_obj = None
    for obj in env.objects:
        if obj.type.name != "TextAsset" or obj.assets_file.name != "resources.assets":
            continue
        peek = obj.peek_name()
        if peek == asset_name:
            existing_obj = obj
            break
        if peek == "LawnStrings" and template_obj is None:
            template_obj = obj
        elif template_obj is None:
            template_obj = obj

    if existing_obj is not None:
        existing_obj.set_raw_data(raw)
        if hasattr(existing_obj.assets_file, "mark_changed"):
            existing_obj.assets_file.mark_changed()
        stats["runtime_text_asset"] = {
            "name": asset_name,
            "path_id": existing_obj.path_id,
            "bytes": len(script_text.encode("utf-8")),
            "action": "updated",
        }
        print(f"Updated embedded TextAsset '{asset_name}' (PathID {existing_obj.path_id}, {len(script_text.encode('utf-8'))} bytes)")
        return (container_key, existing_obj.path_id)

    if template_obj is None:
        print(f"Warning: could not find a TextAsset template to embed '{asset_name}'", file=sys.stderr)
        return None

    af = template_obj.assets_file
    new_pid = max(af.objects.keys()) + 1
    new_obj = copy.copy(template_obj)
    new_obj.path_id = new_pid
    new_obj.data = raw
    new_obj.byte_size = len(raw)
    new_obj.is_destroyed = False
    new_obj.set_raw_data(raw)
    af.objects[new_pid] = new_obj
    if hasattr(af, "mark_changed"):
        af.mark_changed()

    stats["runtime_text_asset"] = {
        "name": asset_name,
        "path_id": new_pid,
        "bytes": len(script_text.encode("utf-8")),
        "action": "created",
    }
    print(f"Embedded TextAsset '{asset_name}' (PathID {new_pid}, {len(script_text.encode('utf-8'))} bytes)")
    return (container_key, new_pid)


def _patch_resource_manager(
    env: UnityPy.Environment,
    custom_iz_level_map: dict[str, str],
    exact_strings: dict[str, str],
    stats: dict[str, Any],
    runtime_text_entry: tuple[str, int] | None = None,
) -> None:
    """Update ResourceManager container for renamed CustomIZ assets and TravelRogue aliases."""
    for obj in env.objects:
        if obj.type.name != "ResourceManager":
            continue
        rm = obj.read()
        updated_container = []
        renamed_iz_count = 0
        for key, value in rm.m_Container:
            renamed_key = None
            key_lower = key.lower()
            for old_name, new_name in custom_iz_level_map.items():
                old_suffix = old_name.lower()
                if key_lower.endswith(old_suffix):
                    prefix = key[: -len(old_suffix)]
                    renamed_key = prefix + new_name.lower()
                    break
            if renamed_key is not None:
                updated_container.append((renamed_key, value))
                renamed_iz_count += 1
            else:
                updated_container.append((key, value))

        existing_entries = {(k.lower(), getattr(v, "path_id", 0)) for k, v in updated_container}
        new_entries = []

        for key, value in updated_container:
            pid = getattr(value, "path_id", 0)
            if key.lower().startswith("ui/travelrogue/"):
                sub = key[len("ui/travelrogue/") :]
                trans = exact_strings.get(sub)
                if trans:
                    clean_trans = re.sub(r"<[^>]+>", "", trans).strip().lower()
                    new_k = f"ui/travelrogue/{clean_trans}"
                    if (new_k, pid) not in existing_entries:
                        new_entries.append((new_k, value))
                        existing_entries.add((new_k, pid))

        # Explicit wrench aliases to ensure both wrench Sprite and Texture2D resolve
        for key, value in list(updated_container):
            if key.lower() in ("ui/travelrogue/扳手", "ui/travelrogue/wrench"):
                pid = getattr(value, "path_id", 0)
                for alias in (
                    "ui/travelrogue/wrench",
                    "ui/travelrogue/Wrench",
                    "UI/TravelRogue/wrench",
                    "UI/TravelRogue/Wrench",
                    "ui/travelrogue/disassembly wrench",
                    "ui/travelrogue/wrenches",
                    "wrench",
                    "Wrench",
                    "disassembly wrench",
                ):
                    if (alias, pid) not in existing_entries:
                        new_entries.append((alias, value))
                        existing_entries.add((alias, pid))

        if runtime_text_entry is not None:
            rt_key, rt_pid = runtime_text_entry
            if not any(k.lower() == rt_key for k, _ in existing_entries):
                # Copy PPtr from an existing resources.assets TextAsset entry (prefer 'lawnstrings')
                template_pptr = None
                for k, v in updated_container:
                    if k.lower() == "lawnstrings":
                        template_pptr = v
                        break
                if template_pptr is not None:
                    rt_pptr = copy.copy(template_pptr)
                    rt_pptr.m_PathID = rt_pid
                    new_entries.append((rt_key, rt_pptr))
                    existing_entries.add((rt_key, rt_pid))
                else:
                    print(
                        f"Warning: could not find 'lawnstrings' PPtr in ResourceManager to register '{rt_key}'",
                        file=sys.stderr,
                    )

        rm.m_Container = updated_container + new_entries
        # CRITICAL: ResourceManager.m_Container MUST be sorted alphabetically by key
        # because Unity uses std::lower_bound (binary search) to look up resources.
        rm.m_Container.sort(key=lambda x: x[0])
        rm.save()
        stats["resource_manager_entries_added"] = len(new_entries) + renamed_iz_count
        print(
            f"Updated ResourceManager: {renamed_iz_count} CustomIZ entries renamed in-place, "
            f"{len(new_entries)} aliases added (sorted)"
        )
        break


def patch_text_assets(
    env: UnityPy.Environment,
    data_dir: Path,
    platform: str = "pc",
) -> dict[str, Any]:
    stats: dict[str, Any] = {"patched_assets": []}
    almanac_dir = data_dir / "Almanac"
    strings_dir = data_dir / "Strings"

    lawn_trans = read_json_with_english_fallback(almanac_dir, "LawnStringsTranslate.json", default={"plants": []})
    zombie_trans = read_json_with_english_fallback(almanac_dir, "ZombieStringsTranslate.json", default={"zombies": []})
    detail_trans = read_json_with_english_fallback(almanac_dir, "DetailStringsTranslate.json", default={})

    exact_strings: dict[str, str] = {
        k: v
        for k, v in (read_json_with_english_fallback(strings_dir, "translation_strings.json", default={}) or {}).items()
        if isinstance(k, str) and isinstance(v, str) and v.strip()
    }
    exact_strings.update(
        _load_extra_string_maps(
            strings_dir, ("odyssey_evolution.json", "travel_buffs.json", "abyss_buffs.json")
        )
    )
    compiled_regexs = _load_compiled_regex_pairs(strings_dir, ("translation_regexs.json",))

    almanac_type_map = read_json_with_english_fallback(strings_dir, "almanac_type_map.json", default={}, warn=False) or {}
    shooting_almanac_groups = read_json_with_english_fallback(strings_dir, "shooting_almanac_groups.json", default={}, warn=False) or {}
    custom_iz_level_map = read_json_with_english_fallback(strings_dir, "custom_iz_level_map.json", default={}, warn=False) or {}
    tips_iz = read_json_with_english_fallback(strings_dir, "tips_iz.json", default={}, warn=False) or {}
    tips_fs = read_json_with_english_fallback(strings_dir, "tips_fs.json", default={}, warn=False) or {}

    trans_plants_by_id = {p["seedType"]: p for p in lawn_trans["plants"]}
    trans_zombies_by_id = {z["theZombieType"]: z for z in zombie_trans["zombies"]}

    for obj in env.objects:
        if obj.type.name != "TextAsset":
            continue
        name = obj.peek_name()

        if name in ("LawnStrings", "ZombieStrings"):
            data = obj.read()
            tree = json.loads(data.m_Script.lstrip("\ufeff"))
            if name == "LawnStrings":
                list_key, id_key, fields, trans_by_id = (
                    "plants",
                    "seedType",
                    ("name", "introduce", "info", "cost"),
                    trans_plants_by_id,
                )
            else:
                list_key, id_key, fields, trans_by_id = (
                    "zombies",
                    "theZombieType",
                    ("name", "introduce", "info"),
                    trans_zombies_by_id,
                )
            updated, fields_updated, stale_fields = _patch_almanac_text_asset(
                tree, list_key, id_key, fields, trans_by_id
            )
            data.m_Script = json.dumps(tree, ensure_ascii=False, indent=4)
            data.save()
            if stale_fields:
                print(
                    f"WARNING: {name} has {len(stale_fields)} stale/modified field(s) "
                    f"(left in Chinese; see bundle-report.json):"
                )
                for sf in stale_fields[:10]:
                    print(f"  - [{sf['id']}] {sf['name']}.{sf['field']}")
                if len(stale_fields) > 10:
                    print(f"  ... and {len(stale_fields) - 10} more")
            stats["patched_assets"].append(
                {
                    "name": name,
                    f"{list_key}_updated": updated,
                    "fields_updated": fields_updated,
                    "stale_count": len(stale_fields),
                    "stale_fields": stale_fields,
                }
            )

        elif name == "DetailStrings":
            data = obj.read()
            tree = json.loads(data.m_Script.lstrip("\ufeff"))
            updated = 0
            for detail in tree.get("details", []):
                orig_title = detail.get("title", "")
                if orig_title in detail_trans:
                    text_val = detail_trans[orig_title]
                    if isinstance(text_val, str):
                        text_val = shape_rtl_for_unity(clean_size_tags(text_val), wrap_width=88, align_right=True)
                    detail["text"] = text_val
                detail_type = almanac_type_map.get(detail.get("type"), detail.get("type"))
                if isinstance(detail_type, str):
                    detail_type = shape_rtl_for_unity(detail_type)
                detail["type"] = detail_type
                if orig_title in exact_strings:
                    detail["title"] = shape_rtl_for_unity(exact_strings[orig_title])
                updated += 1
            data.m_Script = json.dumps(tree, ensure_ascii=False, indent=4)
            data.save()
            stats["patched_assets"].append({"name": name, "details_updated": updated})

        elif name == "PlantEvolutionData":
            data = obj.read()
            tree = json.loads(data.m_Script.lstrip("\ufeff"))
            updated = 0
            for item in tree.get("plants", []):
                for route in item.get("value", {}).get("routes", []):
                    rn = route.get("routeName")
                    if rn in exact_strings:
                        route["routeName"] = exact_strings[rn]
                        updated += 1
            data.m_Script = json.dumps(tree, ensure_ascii=False, indent=4)
            data.save()
            stats["patched_assets"].append({"name": name, "routes_updated": updated})

        elif name == "ShootingAlmanacIndex":
            data = obj.read()
            tree = json.loads(data.m_Script.lstrip("\ufeff"))
            updated_entries = 0
            for entry in tree.get("entries", []):
                for field in ("title", "description", "condition", "group"):
                    val = entry.get(field)
                    if not val:
                        continue
                    if field == "group" and val in shooting_almanac_groups:
                        entry[field] = shape_rtl_for_unity(shooting_almanac_groups[val], wrap_width=52, align_right=True)
                    elif val in exact_strings:
                        entry[field] = shape_rtl_for_unity(exact_strings[val], wrap_width=52, align_right=True)
                    elif CJK_RE.search(val):
                        rendered = _translate_with_regex(val, compiled_regexs, exact_strings)
                        if rendered is not None:
                            entry[field] = shape_rtl_for_unity(rendered, wrap_width=52, align_right=True)
                updated_entries += 1

            for plant in tree.get("plants", []):
                for buff in plant.get("buffs", []):
                    desc = buff.get("descriptionOverride")
                    if not desc:
                        continue
                    if desc in exact_strings:
                        buff["descriptionOverride"] = shape_rtl_for_unity(exact_strings[desc], wrap_width=52, align_right=True)
                    elif CJK_RE.search(desc):
                        rendered = _translate_with_regex(desc, compiled_regexs, exact_strings)
                        if rendered is not None:
                            buff["descriptionOverride"] = shape_rtl_for_unity(rendered, wrap_width=52, align_right=True)
            data.m_Script = json.dumps(tree, ensure_ascii=False, indent=4)
            data.save()
            stats["patched_assets"].append({"name": name, "entries_updated": updated_entries})

        elif name == "Goods":
            data = obj.read()
            tree = json.loads(data.m_Script.lstrip("\ufeff"))
            updated = 0
            for item in tree.get("datas", []):
                desc = item.get("description")
                if desc in exact_strings:
                    item["description"] = exact_strings[desc]
                    updated += 1
            data.m_Script = json.dumps(tree, ensure_ascii=False, indent=4)
            data.save()
            stats["patched_assets"].append({"name": name, "goods_updated": updated})

        elif name == "TalentData":
            data = obj.read()
            tree = json.loads(data.m_Script.lstrip("\ufeff"))
            updated = 0
            for talent in tree.get("talentDatas", []):
                if talent.get("name") in exact_strings:
                    talent["name"] = exact_strings[talent["name"]]
                if talent.get("description") in exact_strings:
                    talent["description"] = exact_strings[talent["description"]]
                updated += 1
            data.m_Script = json.dumps(tree, ensure_ascii=False, indent=4)
            data.save()
            stats["patched_assets"].append({"name": name, "talents_updated": updated})

        elif name == "ParallelTimeOpening":
            opening_path = strings_dir / "modes" / "parallel_universe_opening.txt"
            if opening_path.is_file():
                data = obj.read()
                data.m_Script = opening_path.read_text(encoding="utf-8")
                data.save()
                stats["patched_assets"].append({"name": name, "chars_written": len(data.m_Script)})

        elif name == "LevelCreatorHelp":
            help_json = read_json_with_english_fallback(almanac_dir, "LevelCreatorHelpTranslate.json", default=None, warn=False)
            if isinstance(help_json, dict):
                for topic in help_json.get("topics", []):
                    if isinstance(topic, dict):
                        for k in ("title", "body"):
                            if isinstance(topic.get(k), str):
                                topic[k] = shape_rtl_for_unity(
                                    topic[k],
                                    wrap_width=64 if k == "body" else None,
                                    align_right=(k == "body"),
                                )
                data = obj.read()
                data.m_Script = json.dumps(help_json, ensure_ascii=False, indent=2)
                data.save()
                stats["patched_assets"].append(
                    {
                        "name": name,
                        "help_topics_updated": len(help_json.get("topics", [])),
                        "help_nodes_updated": len(help_json.get("nodes", [])),
                    }
                )

        else:
            orig_name = name
            new_name = custom_iz_level_map.get(orig_name, orig_name)
            is_renamed = new_name != orig_name

            tip_trans = (
                tips_iz.get(orig_name)
                or tips_iz.get(new_name)
                or tips_fs.get(orig_name)
                or tips_fs.get(new_name)
            )

            data = None
            modified = False
            if is_renamed:
                data = obj.read()
                data.m_Name = new_name
                modified = True
                stats["patched_assets"].append({"name": orig_name, "renamed_to": new_name})

            try:
                if data is None:
                    data = obj.read()
                tree = json.loads(data.m_Script.lstrip("\ufeff"))
            except (json.JSONDecodeError, TypeError, ValueError):
                tree = None

            if isinstance(tree, dict) and tree.get("tips"):
                tip_val = tree["tips"]
                if not tip_trans and isinstance(tip_val, str) and CJK_RE.search(tip_val):
                    tip_trans = _translate_with_regex(tip_val, compiled_regexs, exact_strings)
                if tip_trans and tip_trans != tip_val:
                    tree["tips"] = shape_rtl_for_unity(tip_trans, wrap_width=56)
                    data.m_Script = json.dumps(tree, ensure_ascii=False)
                    modified = True
                    stats["tips_updated"] = stats.get("tips_updated", 0) + 1

            if modified and data is not None:
                data.save()

    runtime_text_entry = _inject_runtime_text_asset(env, strings_dir, stats)
    _patch_resource_manager(env, custom_iz_level_map, exact_strings, stats, runtime_text_entry=runtime_text_entry)
    return stats


