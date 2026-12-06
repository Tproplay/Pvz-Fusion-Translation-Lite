#!/usr/bin/env python3
"""Build and patch the Unity data.unity3d bundle for PvZ Fusion 4.2 (PC & Android).

Consumes clean translation data from translation-data/ directory:
1. Almanac TextAssets (LawnStrings, ZombieStrings, DetailStrings)
2. Serialized TextMesh Pro UI strings with proper 1-based regex group substitution
3. TrueType Font payloads (English.ttf into fzcq, fzjz, 汉仪夏日体W, and 黑体)
4. Localized game, menu, and particle textures
"""

from __future__ import annotations

import argparse
import json
import re
import struct
import sys
import time
from pathlib import Path
from typing import Any

if str(Path(__file__).resolve().parent) not in sys.path:
    sys.path.insert(0, str(Path(__file__).resolve().parent))

from lib.common import (  # noqa: E402
    CJK_RE,
    DEFAULT_LOCALE,
    NORMALIZE_PERCENT_SIZE_RE,
    SIZE_TAG_RE,
    clean_size_tags,
    compile_regex_rules,
    configure_utf8_stdio,
    find_dumps_dir,
    find_shared_dir,
    get_locale_dir,
    load_almanac_name_map,
    normalize_almanac_text,
    read_json,
    read_json_optional,
    read_json_with_english_fallback,
    render_regex_template,
    resolve_data_file,
    resolve_english_base_dir,
    resolve_locale_font,
    write_json_atomic,
)
from lib.rtl_shaping import shape_rtl_for_unity  # noqa: E402
from lib.unity_binary import (  # noqa: E402
    TEXT_OFFSET,
    UI_TEXT_OFFSET,
    format_ui_text_for_platform,
    patch_almanac_text_asset as _patch_almanac_text_asset,
    read_input_field_text,
    read_tmp_text,
    read_ui_text,
    replace_input_field_text,
    replace_runtime_backing_text,
    replace_tmp_text,
    replace_ui_text,
    serialized_string,
)

configure_utf8_stdio()

import UnityPy  # noqa: E402
from PIL import Image  # noqa: E402
from UnityPy.enums import TextureFormat  # noqa: E402

RegexPair = tuple[re.Pattern[str], str]


def discover_ui_script_ids(env: UnityPy.Environment) -> tuple[set[int], set[int], set[int]]:
    """Discover MonoScript PathIDs for TMP, UnityEngine.UI.Text, and InputField components."""
    tmp_ids: set[int] = set()
    ui_text_ids: set[int] = set()
    input_field_ids: set[int] = set()
    for obj in env.objects:
        if obj.type.name != "MonoScript":
            continue
        try:
            data = obj.read()
            cls = getattr(data, "m_ClassName", "")
            ns = getattr(data, "m_Namespace", "")
            if cls in ("TextMeshPro", "TextMeshProUGUI"):
                tmp_ids.add(obj.path_id)
            elif cls == "Text" and ns == "UnityEngine.UI":
                ui_text_ids.add(obj.path_id)
            elif cls in ("TMP_InputField", "InputField"):
                input_field_ids.add(obj.path_id)
        except Exception as exc:
            print(f"Warning: skipped unreadable MonoScript {obj.path_id}: {exc}", file=sys.stderr)
    if not tmp_ids:
        tmp_ids = {2359, 3797, 2372, 3818}
    if not ui_text_ids:
        ui_text_ids = {1568, 1574}
    if not input_field_ids:
        input_field_ids = {779}
    return tmp_ids, ui_text_ids, input_field_ids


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


def _patch_resource_manager(
    env: UnityPy.Environment,
    custom_iz_level_map: dict[str, str],
    exact_strings: dict[str, str],
    stats: dict[str, Any],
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
            tree = json.loads(data.m_Script)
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
            tree = json.loads(data.m_Script)
            updated = 0
            for detail in tree.get("details", []):
                orig_title = detail.get("title", "")
                if orig_title in detail_trans:
                    text_val = detail_trans[orig_title]
                    if isinstance(text_val, str):
                        text_val = clean_size_tags(text_val)
                    detail["text"] = text_val
                detail["type"] = almanac_type_map.get(detail.get("type"), detail.get("type"))
                if orig_title in exact_strings:
                    detail["title"] = exact_strings[orig_title]
                updated += 1
            data.m_Script = json.dumps(tree, ensure_ascii=False, indent=4)
            data.save()
            stats["patched_assets"].append({"name": name, "details_updated": updated})

        elif name == "PlantEvolutionData":
            data = obj.read()
            tree = json.loads(data.m_Script)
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
            tree = json.loads(data.m_Script)
            updated_entries = 0
            for entry in tree.get("entries", []):
                for field in ("title", "description", "condition", "group"):
                    val = entry.get(field)
                    if not val:
                        continue
                    if val in exact_strings:
                        entry[field] = exact_strings[val]
                    elif CJK_RE.search(val):
                        rendered = _translate_with_regex(val, compiled_regexs, exact_strings)
                        if rendered is not None:
                            entry[field] = rendered
                updated_entries += 1

            for plant in tree.get("plants", []):
                for buff in plant.get("buffs", []):
                    desc = buff.get("descriptionOverride")
                    if not desc:
                        continue
                    if desc in exact_strings:
                        buff["descriptionOverride"] = exact_strings[desc]
                    elif CJK_RE.search(desc):
                        rendered = _translate_with_regex(desc, compiled_regexs, exact_strings)
                        if rendered is not None:
                            buff["descriptionOverride"] = rendered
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

        elif name == "LevelCreatorHelp":
            help_json = read_json_with_english_fallback(almanac_dir, "LevelCreatorHelpTranslate.json", default=None, warn=False)
            if isinstance(help_json, dict):
                for topic in help_json.get("topics", []):
                    if isinstance(topic, dict):
                        for k in ("title", "body"):
                            if isinstance(topic.get(k), str):
                                topic[k] = shape_rtl_for_unity(topic[k])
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
                tree = json.loads(data.m_Script)
            except (json.JSONDecodeError, TypeError, ValueError):
                tree = None

            if isinstance(tree, dict) and tree.get("tips"):
                tip_val = tree["tips"]
                if not tip_trans and isinstance(tip_val, str) and CJK_RE.search(tip_val):
                    tip_trans = _translate_with_regex(tip_val, compiled_regexs, exact_strings)
                if tip_trans and tip_trans != tip_val:
                    tree["tips"] = tip_trans
                    data.m_Script = json.dumps(tree, ensure_ascii=False)
                    modified = True
                    stats["tips_updated"] = stats.get("tips_updated", 0) + 1

            if modified and data is not None:
                data.save()

    _patch_resource_manager(env, custom_iz_level_map, exact_strings, stats)
    return stats


def _patch_hover_garden_config(
    env: UnityPy.Environment,
    exact_map: dict[str, str],
    stats: dict[str, Any],
) -> None:
    """Patch HoverGardenConfig quality tier strings by binary signature."""
    for obj in env.objects:
        if obj.type.name != "MonoBehaviour":
            continue
        raw = bytes(obj.get_raw_data())
        if len(raw) >= 588 and struct.unpack_from("<i", raw, 524)[0] == 5:
            if b"\xe6\x9c\xa8\xe5\xa4\xb4" in raw[528:544] and b"\xe7\x99\xbd\xe9\x93\xb6" in raw[540:556]:
                pos = 528
                orig_tiers = []
                for _ in range(5):
                    tlen = struct.unpack_from("<i", raw, pos)[0]
                    tstr = raw[pos + 4 : pos + 4 + tlen].decode("utf-8", "ignore")
                    orig_tiers.append(tstr)
                    pos += 4 + tlen + ((-tlen) & 3)

                serialized_tiers = bytearray()
                replaced_names = []
                for orig_tier in orig_tiers:
                    trans = exact_map.get(orig_tier, orig_tier)
                    trans_with_space = f"{trans} " if not trans.endswith(" ") else trans
                    replaced_names.append(trans_with_space)
                    serialized_tiers.extend(serialized_string(trans_with_space))

                new_raw = raw[:528] + bytes(serialized_tiers) + raw[pos:]
                obj.set_raw_data(new_raw)
                stats["hover_garden_config_tiers"] = replaced_names
                print(
                    f"Patched HoverGardenConfig quality tiers (PathID {obj.path_id}): {replaced_names}"
                )
                break


def _patch_parallel_universe_monos(
    env: UnityPy.Environment,
    data_dir: Path,
    stats: dict[str, Any],
) -> None:
    """Patch Parallel Universe (NewPVZ) MonoBehaviour strings from JSON."""
    pu_map = read_json_with_english_fallback(data_dir / "Strings", "parallel_universe_monos.json", default=None, warn=False)
    if not isinstance(pu_map, dict) or not pu_map:
        return

    pu_patched_objects = 0
    pu_patched_strings = 0
    for obj in env.objects:
        if obj.type.name != "MonoBehaviour":
            continue
        raw = bytes(obj.get_raw_data())
        if not any(b >= 0xE4 for b in raw):
            continue
        out_buf = bytearray()
        i = 0
        n = len(raw)
        changed = False
        while i + 4 <= n:
            ln = struct.unpack_from("<i", raw, i)[0]
            if 2 <= ln <= 2000 and i + 4 + ln <= n:
                padded_old = (ln + 3) & ~3
                if i + 4 + padded_old <= n:
                    try:
                        s = raw[i + 4 : i + 4 + ln].decode("utf-8")
                        if s in pu_map:
                            out_buf.extend(serialized_string(pu_map[s]))
                            i += 4 + padded_old
                            changed = True
                            pu_patched_strings += 1
                            continue
                    except UnicodeDecodeError:
                        pass
            out_buf.extend(raw[i : i + 4])
            i += 4
        if i < n:
            out_buf.extend(raw[i:])
        if changed:
            obj.set_raw_data(bytes(out_buf))
            pu_patched_objects += 1

    stats["parallel_universe_monos"] = {
        "objects": pu_patched_objects,
        "strings": pu_patched_strings,
    }
    print(
        f"Patched Parallel Universe MonoBehaviours: {pu_patched_objects} objects, "
        f"{pu_patched_strings} strings"
    )


def _patch_almanac_layout(env: UnityPy.Environment, stats: dict[str, Any]) -> None:
    """Patch Plant/Buff and Zombie Almanac RectTransforms dynamically by hierarchy path."""
    go_names: dict[int, str] = {}
    go_components: dict[int, list[int]] = {}
    rt_to_go: dict[int, int] = {}
    rt_father: dict[int, int] = {}
    obj_by_pid = {obj.path_id: obj for obj in env.objects}

    for obj in env.objects:
        if obj.type.name == "GameObject":
            try:
                d = obj.read()
                go_names[obj.path_id] = d.m_Name
                go_components[obj.path_id] = [c.component.path_id for c in d.m_Component]
            except Exception as exc:
                print(f"Warning: unreadable GameObject {obj.path_id}: {exc}", file=sys.stderr)
        elif obj.type.name in ("RectTransform", "Transform"):
            try:
                d = obj.read()
                rt_to_go[obj.path_id] = d.m_GameObject.path_id
                rt_father[obj.path_id] = d.m_Father.path_id
            except Exception as exc:
                print(f"Warning: unreadable {obj.type.name} {obj.path_id}: {exc}", file=sys.stderr)

    def _rt_path(rt_pid: int) -> str:
        parts: list[str] = []
        cur = rt_pid
        seen: set[int] = set()
        while cur and cur not in seen:
            seen.add(cur)
            parts.append(go_names.get(rt_to_go.get(cur, 0), "?"))
            cur = rt_father.get(cur, 0)
        return "/".join(reversed(parts))

    almanac_scroll_rts: dict[int, str] = {}
    almanac_plant_desc_rts: dict[int, str] = {}
    almanac_buff_desc_rts: dict[int, str] = {}
    almanac_zombie_desc_rts: dict[int, str] = {}
    almanac_buff_vlg_pids: set[int] = set()
    almanac_buff_tmp_pids: set[int] = set()

    for rt_pid, go_pid in rt_to_go.items():
        path = _rt_path(rt_pid)
        if path in (
            "AlmanacPlantMenu/Window/InroduceScroll",
            "AlmanacPlantWindow/InroduceScroll",
            "AlmanacBuffMenu/Window/InroduceScroll",
        ):
            almanac_scroll_rts[rt_pid] = path.split("/")[0]
        elif path in (
            "AlmanacPlantMenu/Window/InroduceScroll/Viewport/Content/Description",
            "AlmanacPlantWindow/InroduceScroll/Viewport/Content/Description",
        ):
            almanac_plant_desc_rts[rt_pid] = path.split("/")[0]
        elif path == "AlmanacBuffMenu/Window/InroduceScroll/Viewport/Content/Description":
            almanac_buff_desc_rts[rt_pid] = "AlmanacBuffMenu"
            for comp_pid in go_components.get(go_pid, []):
                comp_obj = obj_by_pid.get(comp_pid)
                if comp_obj is not None and comp_obj.type.name == "MonoBehaviour":
                    almanac_buff_tmp_pids.add(comp_pid)
        elif path == "AlmanacBuffMenu/Window/InroduceScroll/Viewport/Content":
            for comp_pid in go_components.get(go_pid, []):
                comp_obj = obj_by_pid.get(comp_pid)
                if comp_obj is not None and comp_obj.type.name == "MonoBehaviour":
                    raw_comp = bytes(comp_obj.get_raw_data())
                    if len(raw_comp) >= 84 and read_tmp_text(raw_comp) is None:
                        almanac_buff_vlg_pids.add(comp_pid)
        elif path in (
            "AlmanacZombieMenu/Window/InroduceScroll/Viewport/Content/Description",
            "AlmanacZombieWindow/InroduceScroll/Viewport/Content/Description",
        ):
            almanac_zombie_desc_rts[rt_pid] = path.split("/")[0]

    for obj in env.objects:
        if obj.path_id in almanac_scroll_rts and obj.type.name in ("RectTransform", "Transform"):
            raw = bytearray(obj.get_raw_data())
            if len(raw) >= 120:
                struct.pack_into("<f", raw, 108, -2.2)
                struct.pack_into("<f", raw, 116, 265.0)
                obj.set_raw_data(bytes(raw))
                stats[f"patched_almanac_scroll_{obj.path_id}"] = True
                print(
                    f"Patched {almanac_scroll_rts[obj.path_id]} InroduceScroll RectTransform "
                    f"(PathID {obj.path_id}: pos.x=-2.2, size.x=265.0)"
                )
        elif obj.path_id in almanac_plant_desc_rts and obj.type.name in ("RectTransform", "Transform"):
            raw = bytearray(obj.get_raw_data())
            if len(raw) >= 100:
                struct.pack_into("<f", raw, 84, -8.5)
                struct.pack_into("<f", raw, 92, 226.5)
                obj.set_raw_data(bytes(raw))
                stats[f"patched_almanac_desc_{obj.path_id}"] = True
                print(
                    f"Patched {almanac_plant_desc_rts[obj.path_id]} Description RectTransform "
                    f"(PathID {obj.path_id}: pos.x=-8.5, size.x=226.5)"
                )
        elif obj.path_id in almanac_buff_desc_rts and obj.type.name in ("RectTransform", "Transform"):
            raw = bytearray(obj.get_raw_data())
            if len(raw) >= 108:
                struct.pack_into("<6f", raw, 68, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0)
                struct.pack_into("<f", raw, 92, 223.0)
                struct.pack_into("<2f", raw, 100, 0.5, 1.0)
                obj.set_raw_data(bytes(raw))
                stats[f"patched_almanac_desc_{obj.path_id}"] = True
                print(
                    f"Patched {almanac_buff_desc_rts[obj.path_id]} Description RectTransform "
                    f"(PathID {obj.path_id}: size.x=223.0)"
                )
        elif obj.path_id in almanac_buff_vlg_pids and obj.type.name == "MonoBehaviour":
            raw = bytearray(obj.get_raw_data())
            if len(raw) >= 84:
                struct.pack_into("<3i", raw, 32, 14, 28, 10)  # padding: L=14, R=28, T=10
                struct.pack_into("<i", raw, 56, 1)  # m_ChildForceExpandWidth = 1
                struct.pack_into("<i", raw, 64, 1)  # m_ChildControlWidth = 1
                obj.set_raw_data(bytes(raw))
                stats["patched_almanac_buff_vlg"] = True
                print(
                    f"Patched AlmanacBuffMenu Content VerticalLayoutGroup "
                    f"(PathID {obj.path_id}: padding=(L:14, R:28, T:10), controlWidth=1)"
                )
        elif obj.path_id in almanac_buff_tmp_pids and obj.type.name == "MonoBehaviour":
            raw = bytearray(getattr(obj, "data", None) or obj.get_raw_data())
            parsed = read_tmp_text(bytes(raw))
            if parsed is not None:
                font_offset = parsed[1] + 192
                if len(raw) >= font_offset + 8:
                    struct.pack_into("<2f", raw, font_offset, 18.0, 18.0)
                    obj.set_raw_data(bytes(raw))
                    stats["patched_almanac_buff_tmp_font"] = True
                    print(
                        f"Patched AlmanacBuffMenu Description TextMeshProUGUI "
                        f"(PathID {obj.path_id}: fontSize=18.0 at offset {font_offset})"
                    )
        elif obj.path_id in almanac_zombie_desc_rts and obj.type.name in ("RectTransform", "Transform"):
            raw = bytearray(obj.get_raw_data())
            if len(raw) >= 100:
                struct.pack_into("<f", raw, 84, -9.0)
                struct.pack_into("<f", raw, 92, 220.0)
                obj.set_raw_data(bytes(raw))
                stats[f"patched_almanac_zombie_desc_{obj.path_id}"] = True
                print(
                    f"Patched {almanac_zombie_desc_rts[obj.path_id]} Description RectTransform "
                    f"(PathID {obj.path_id}: pos.x=-9.0, size.x=220.0)"
                )


def patch_ui_strings(
    env: UnityPy.Environment,
    data_dir: Path,
    platform: str = "pc",
) -> dict[str, Any]:
    stats: dict[str, Any] = {
        "exact_matches": 0,
        "regex_matches": 0,
        "backing_fields": 0,
        "total_cjk_seen": 0,
    }

    strings_dir = data_dir / "Strings"
    dumps_dir = find_dumps_dir(strings_dir)
    almanac_dir = data_dir / "Almanac"

    exact_map: dict[str, str] = {
        k: v
        for k, v in (read_json_with_english_fallback(strings_dir, "translation_strings.json", default={}) or {}).items()
        if isinstance(k, str) and isinstance(v, str) and v.strip()
    }
    almanac_names, _ = load_almanac_name_map(dumps_dir, almanac_dir, cjk_only=False)
    for cn, en in almanac_names.items():
        exact_map.setdefault(cn, en)

    runtime_backing = read_json_with_english_fallback(strings_dir, "runtime_backing_strings.json", default={}, warn=False) or {}
    protected_names = frozenset(
        read_json_with_english_fallback(strings_dir, "shooting_group_names.json", default=[], warn=False) or []
    )
    exact_map.update(
        _load_extra_string_maps(
            strings_dir,
            ("customlevel_strings.json", "abyss_buffs.json", "travel_buffs.json", "odyssey_evolution.json"),
        )
    )
    for protected in protected_names:
        exact_map.pop(protected, None)

    cn_changelog_path = dumps_dir / "changelog.txt"
    en_changelog_path = resolve_data_file(strings_dir, "changelog.txt")
    en_changelog = en_changelog_path.read_text(encoding="utf-8-sig") if en_changelog_path.is_file() else ""
    if not en_changelog.strip():
        en_strings_dir = resolve_english_base_dir(strings_dir)
        if en_strings_dir is not None:
            fallback_changelog_path = resolve_data_file(en_strings_dir, "changelog.txt")
            if fallback_changelog_path.is_file():
                en_changelog = fallback_changelog_path.read_text(encoding="utf-8-sig")
    if cn_changelog_path.is_file() and en_changelog.strip():
        cn_changelog = cn_changelog_path.read_text(encoding="utf-8-sig")
        if cn_changelog.strip():
            exact_map[cn_changelog] = en_changelog

    compiled_regexs = _load_compiled_regex_pairs(
        strings_dir, ("translation_regexs.json", "customlevel_regexs.json")
    )
    exact_map_norm = {k.replace("\r", "").strip(): v for k, v in exact_map.items()}

    tmp_script_ids, ui_text_script_ids, input_field_script_ids = discover_ui_script_ids(env)
    print(
        f"Discovered UI script IDs: TMP={tmp_script_ids}, "
        f"UI.Text={ui_text_script_ids}, InputField={input_field_script_ids}"
    )

    for obj in env.objects:
        if obj.type.name != "MonoBehaviour":
            continue
        raw = bytes(obj.get_raw_data())
        if len(raw) < 28:
            continue
        try:
            _file_id, script_path_id = struct.unpack_from("<iq", raw, 16)
        except struct.error:
            continue

        if script_path_id in tmp_script_ids:
            parsed = read_tmp_text(raw)
            is_ui_text = False
            is_input_field = False
        elif script_path_id in ui_text_script_ids:
            parsed = read_ui_text(raw, ui_text_script_ids)
            is_ui_text = True
            is_input_field = False
        elif script_path_id in input_field_script_ids:
            if_parsed = read_input_field_text(raw)
            parsed = (if_parsed[1], if_parsed[2]) if if_parsed is not None else None
            is_ui_text = False
            is_input_field = True
        else:
            continue

        if parsed is None:
            continue

        text, _end = parsed
        new_raw = raw
        text_modified = False

        if text not in protected_names:
            has_cjk = bool(CJK_RE.search(text))
            norm_text = text.replace("\r", "").strip()
            if has_cjk or text in exact_map or norm_text in exact_map_norm:
                if has_cjk:
                    stats["total_cjk_seen"] += 1
                if is_input_field:
                    replacer = replace_input_field_text
                elif is_ui_text:
                    replacer = lambda r, v: replace_ui_text(r, v, ui_text_script_ids)
                else:
                    replacer = replace_tmp_text

                val = exact_map.get(text)
                if val is None:
                    val = exact_map_norm.get(norm_text)
                    if val is not None:
                        if "\r\r\n" in text:
                            val = val.replace("\r\n", "\n").replace("\n", "\r\r\n")
                        elif "\r\n" in text:
                            val = val.replace("\r\n", "\n").replace("\n", "\r\n")

                if val is not None:
                    val = format_ui_text_for_platform(val, platform=platform, is_ui_text=is_ui_text)
                    new_raw = replacer(new_raw, val)
                    stats["exact_matches"] += 1
                    text_modified = True
                else:
                    for regex, repl in compiled_regexs:
                        match = regex.search(text) or regex.search(norm_text)
                        if match:
                            try:
                                translated_text = render_regex_template(repl, match, exact_map)
                                translated_text = format_ui_text_for_platform(
                                    translated_text, platform=platform, is_ui_text=is_ui_text
                                )
                                new_raw = replacer(new_raw, translated_text)
                                stats["regex_matches"] += 1
                                text_modified = True
                                break
                            except (ValueError, IndexError) as exc:
                                print(
                                    f"Warning: UI regex render failed ({regex.pattern!r}): {exc}",
                                    file=sys.stderr,
                                )

        backing_res = replace_runtime_backing_text(new_raw, runtime_backing)
        if backing_res is not None:
            new_raw, _s, _t = backing_res
            stats["backing_fields"] += 1
            text_modified = True

        if text_modified:
            obj.set_raw_data(new_raw)

    _patch_hover_garden_config(env, exact_map, stats)
    _patch_parallel_universe_monos(env, data_dir, stats)

    game_object_name_map = {
        name: exact_map[name] for name in ("铅笔", "橡皮") if name in exact_map
    }
    for obj in env.objects:
        if obj.type.name == "GameObject" and game_object_name_map:
            try:
                data = obj.read()
                if data.m_Name in game_object_name_map:
                    data.m_Name = game_object_name_map[data.m_Name]
                    data.save()
            except Exception as exc:
                print(f"Warning: failed to rename GameObject {obj.path_id}: {exc}", file=sys.stderr)
        elif obj.type.name in ("Sprite", "Texture2D") and (
            obj.peek_name() == "扳手" or obj.path_id in (15441, 1946)
        ):
            try:
                data = obj.read()
                data.m_Name = "Wrench"
                data.save()
                print(f"Patched {obj.type.name} {obj.path_id} name to Wrench")
            except Exception as exc:
                print(f"Warning patching {obj.path_id}: {exc}", file=sys.stderr)

    _patch_almanac_layout(env, stats)
    return stats


def patch_fonts(
    env: UnityPy.Environment,
    data_dir: Path,
) -> dict[str, Any]:
    stats: dict[str, Any] = {"fonts_replaced": []}
    ttf_path = resolve_locale_font(data_dir)
    if not ttf_path.is_file():
        print(f"Warning: font file {ttf_path} not found. Skipping font payload injection.")
        return stats

    ttf_data = ttf_path.read_bytes()
    for obj in env.objects:
        if obj.type.name == "Font":
            data = obj.read()
            name = data.m_Name
            if name in ("fzcq", "fzjz", "汉仪夏日体W", "黑体"):
                data.m_FontData = ttf_data
                obj.save_typetree(data)
                stats["fonts_replaced"].append(
                    {"name": name, "path_id": obj.path_id, "size": len(ttf_data)}
                )

    return stats


def _load_scoped_texture_targets(manifest_path: Path) -> dict[str, dict[str, Any]]:
    """Load optional texture_targets.json with size/path_id scoping."""
    target_manifest = read_json_optional(manifest_path, default={}) or {}
    if not target_manifest:
        return {}
    if not isinstance(target_manifest, dict):
        raise ValueError(f"Texture target manifest must be an object: {manifest_path}")

    scoped_targets: dict[str, dict[str, Any]] = {}
    for texture_name, spec in target_manifest.items():
        if not isinstance(texture_name, str) or not isinstance(spec, dict):
            raise ValueError(f"Invalid texture target in {manifest_path}: {texture_name!r}")

        source = spec.get("source")
        expected_size = spec.get("expected_size")
        expected_source_size = spec.get("expected_source_size")
        path_ids = spec.get("path_ids")

        if not isinstance(source, str):
            raise ValueError(f"Missing 'source' for {texture_name!r} in {manifest_path}")
        if (
            not isinstance(expected_size, list)
            or len(expected_size) != 2
            or not all(isinstance(value, int) and value > 0 for value in expected_size)
        ):
            raise ValueError(f"Invalid 'expected_size' for {texture_name!r} in {manifest_path}")

        parsed_source_size: tuple[int, int] | None = None
        if expected_source_size is not None:
            if (
                not isinstance(expected_source_size, list)
                or len(expected_source_size) != 2
                or not all(isinstance(value, int) and value > 0 for value in expected_source_size)
            ):
                raise ValueError(f"Invalid 'expected_source_size' for {texture_name!r} in {manifest_path}")
            parsed_source_size = (expected_source_size[0], expected_source_size[1])

        parsed_path_ids: frozenset[int] | None = None
        if path_ids is not None:
            if not isinstance(path_ids, list) or not path_ids or not all(isinstance(pid, int) for pid in path_ids):
                raise ValueError(f"Invalid 'path_ids' for {texture_name!r} in {manifest_path}")
            parsed_path_ids = frozenset(path_ids)

        source_path = manifest_path.parent / source
        if not source_path.is_file():
            raise FileNotFoundError(f"Missing scoped texture source for {texture_name!r}: {source_path}")

        scoped_targets[texture_name] = {
            "path_ids": parsed_path_ids,
            "source": source_path,
            "expected_size": (expected_size[0], expected_size[1]),
            "expected_source_size": parsed_source_size,
        }
    return scoped_targets


def patch_textures(
    env: UnityPy.Environment,
    data_dir: Path,
    platform: str = "pc",
    variant: str = "lite",
    *,
    include_base_textures: bool = True,
    include_enhanced_textures: bool | None = None,
) -> dict[str, Any]:
    use_enhanced = (variant == "enhanced") if include_enhanced_textures is None else include_enhanced_textures
    stats: dict[str, Any] = {
        "variant": variant,
        "include_base_textures": include_base_textures,
        "include_enhanced_textures": use_enhanced,
        "textures_replaced": [],
    }
    texture_files: dict[str, Path] = {}
    if include_base_textures:
        en_base = resolve_english_base_dir(data_dir)
        if en_base is not None:
            en_textures_dir = en_base / "Textures"
            if en_textures_dir.is_dir():
                for ext in ("*.png", "*.jpg"):
                    for p in en_textures_dir.rglob(ext):
                        texture_files[p.stem] = p
        textures_dir = data_dir / "Textures"
        if textures_dir.is_dir():
            for ext in ("*.png", "*.jpg"):
                for p in textures_dir.rglob(ext):
                    texture_files[p.stem] = p

    scoped_targets: dict[str, dict[str, Any]] = {}
    if use_enhanced:
        enhanced_tex_dir = find_shared_dir(data_dir, "Enhanced", "Textures")
        if enhanced_tex_dir.is_dir():
            for ext in ("*.png", "*.jpg"):
                for p in enhanced_tex_dir.rglob(ext):
                    texture_files[p.stem] = p
            for manifest_path in sorted(enhanced_tex_dir.rglob("texture_targets.json")):
                scoped_targets.update(_load_scoped_texture_targets(manifest_path))

    if not texture_files and not scoped_targets:
        return stats

    patched_scoped_targets: set[str] = set()
    for obj in env.objects:
        if obj.type.name != "Texture2D":
            continue
        name = obj.peek_name()
        scoped_target = scoped_targets.get(name)
        if scoped_target is not None:
            if scoped_target["path_ids"] is not None and obj.path_id not in scoped_target["path_ids"]:
                continue
            file_path = scoped_target["source"]
        elif name in texture_files:
            file_path = texture_files[name]
        else:
            continue

        try:
            with Image.open(file_path) as opened_img:
                img = opened_img.convert("RGBA")
            if scoped_target is not None and img.size != scoped_target["expected_size"]:
                raise ValueError(
                    f"expected {scoped_target['expected_size']}, got {img.size}"
                )
            data = obj.read()
            if (
                scoped_target is not None
                and scoped_target["expected_source_size"] is not None
                and (data.m_Width, data.m_Height) != scoped_target["expected_source_size"]
            ):
                continue
            if platform == "pc" and name in (
                "SelectorScreen_WoodSign1",
                "SelectorScreen_WoodSign2",
                "SelectorScreen_WoodSign2_press",
                "thanks",
            ):
                data.m_TextureFormat = TextureFormat.RGBA32
            data.image = img
            data.save()
            stats["textures_replaced"].append(
                {
                    "name": name,
                    "path_id": obj.path_id,
                    "size": list(img.size),
                    "source": str(file_path.relative_to(data_dir)) if file_path.is_relative_to(data_dir) else str(file_path),
                }
            )
            if scoped_target is not None:
                patched_scoped_targets.add(name)
        except Exception as exc:
            print(f"Warning: failed to patch texture {name}: {exc}", file=sys.stderr)

    missing_scoped_targets = sorted(set(scoped_targets) - patched_scoped_targets)
    if missing_scoped_targets:
        raise RuntimeError(
            "Scoped texture target(s) were not patched: " + ", ".join(missing_scoped_targets)
        )
    if scoped_targets:
        stats["scoped_texture_targets"] = sorted(scoped_targets)

    # Patch Sprite 'thanks' by name if thanks texture was replaced with 2800x1200
    if "thanks" in texture_files:
        try:
            with Image.open(texture_files["thanks"]) as thanks_img:
                tw, th = thanks_img.size
            if (tw, th) == (2800, 1200):
                for obj in env.objects:
                    if obj.type.name == "Sprite" and obj.peek_name() == "thanks":
                        sp = obj.read()
                        sp.m_Rect.width = float(tw)
                        sp.m_Rect.height = float(th)
                        sp.m_PixelsToUnits = 200.0
                        if hasattr(sp, "m_RD") and sp.m_RD:
                            sp.m_RD.textureRect.width = float(tw)
                            sp.m_RD.textureRect.height = float(th)
                            if hasattr(sp.m_RD, "uvTransform"):
                                sp.m_RD.uvTransform.x = 200.0
                                sp.m_RD.uvTransform.y = 1400.0
                                sp.m_RD.uvTransform.z = 200.0
                                sp.m_RD.uvTransform.w = 600.0
                        sp.save()
                        print(
                            f"Patched Sprite thanks ({obj.path_id}) to {tw}x{th} (pixelsToUnits=200.0)"
                        )
                        stats["sprite_thanks_patched"] = True
                        break
        except Exception as exc:
            print(f"Warning: failed to patch Sprite thanks: {exc}", file=sys.stderr)

    return stats


def patch_audio(
    env: UnityPy.Environment,
    data_dir: Path,
    platform: str = "pc",
    variant: str = "lite",
    base_resources: Path | None = None,
    output_resources: Path | None = None,
    *,
    enabled: bool | None = None,
) -> dict[str, Any]:
    """Replace matching AudioClips from Enhanced/Audio AssetBundle when enabled."""
    use_audio = (variant == "enhanced") if enabled is None else enabled
    stats: dict[str, Any] = {"variant": variant, "enabled": use_audio, "audio_replaced": []}
    if not use_audio:
        return stats

    ab_name = "musicAB_android" if platform == "android" else "musicAB_windows"
    ab_path = find_shared_dir(data_dir, "Enhanced", "Audio", ab_name)
    if not ab_path.is_file():
        print(f"Note: enhanced audio AssetBundle not found at {ab_path}; skipping audio patch.")
        return stats
    if base_resources is None or output_resources is None or not base_resources.is_file():
        raise FileNotFoundError(
            f"Enhanced audio requires valid --base-resources and --output-resources (got {base_resources})"
        )

    ab_env = UnityPy.load(str(ab_path))
    ab_res_bytes: bytes | None = None
    for fobj in ab_env.files.values():
        if hasattr(fobj, "files"):
            for cab_name, cab_file in fobj.files.items():
                if cab_name.endswith(".resource") and hasattr(cab_file, "bytes"):
                    ab_res_bytes = bytes(cab_file.bytes)
                    break
        if ab_res_bytes is not None:
            break
    if ab_res_bytes is None:
        raise RuntimeError(f"Could not find .resource stream inside {ab_path}")

    ab_clips: dict[str, Any] = {}
    for obj in ab_env.objects:
        if obj.type.name == "AudioClip":
            clip = obj.read()
            ab_clips[clip.m_Name.lower()] = clip

    out_res = bytearray(base_resources.read_bytes())
    copy_fields = (
        "m_LoadType",
        "m_Channels",
        "m_Frequency",
        "m_BitsPerSample",
        "m_Length",
        "m_IsTrackerFormat",
        "m_Ambisonic",
        "m_SubsoundIndex",
        "m_PreloadAudioData",
        "m_LoadInBackground",
        "m_Legacy3D",
        "m_CompressionFormat",
    )

    for obj in env.objects:
        if obj.type.name != "AudioClip":
            continue
        clip_name = obj.peek_name()
        ab_clip = ab_clips.get(clip_name.lower())
        if ab_clip is None:
            continue

        ab_res = getattr(ab_clip, "m_Resource", None)
        if ab_res is None or not ab_res.m_Size:
            continue

        pad = (-len(out_res)) % 32
        if pad:
            out_res.extend(b"\x00" * pad)
        new_offset = len(out_res)
        fsb_slice = ab_res_bytes[ab_res.m_Offset : ab_res.m_Offset + ab_res.m_Size]
        if len(fsb_slice) != ab_res.m_Size:
            raise ValueError(f"Truncated FSB5 slice for AudioClip {clip_name}")
        out_res.extend(fsb_slice)

        game_clip = obj.read()
        for field in copy_fields:
            if hasattr(ab_clip, field) and hasattr(game_clip, field):
                setattr(game_clip, field, getattr(ab_clip, field))
        game_clip.m_Resource.m_Source = "resources.resource"
        game_clip.m_Resource.m_Offset = new_offset
        game_clip.m_Resource.m_Size = len(fsb_slice)
        game_clip.save()

        stats["audio_replaced"].append(
            {
                "name": clip_name,
                "path_id": obj.path_id,
                "offset": new_offset,
                "size": len(fsb_slice),
                "frequency": game_clip.m_Frequency,
                "channels": game_clip.m_Channels,
                "length": round(float(game_clip.m_Length), 3),
            }
        )

    output_resources.parent.mkdir(parents=True, exist_ok=True)
    temp_res = output_resources.with_suffix(".resource.tmp")
    temp_res.write_bytes(out_res)
    temp_res.replace(output_resources)
    stats["resources_output_size"] = len(out_res)
    print(
        f"Patched {len(stats['audio_replaced'])} AudioClip(s) from {ab_path.name} "
        f"-> {output_resources} ({len(out_res) / (1024 * 1024):.2f} MB)"
    )
    return stats


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--base-bundle", required=True, type=Path)
    parser.add_argument("--locale", default=DEFAULT_LOCALE, help=f"Locale folder under localization/ (default: {DEFAULT_LOCALE})")
    parser.add_argument("--data-dir", default=None, type=Path)
    parser.add_argument("--output", required=True, type=Path)
    parser.add_argument("--report", required=True, type=Path)
    parser.add_argument("--platform", choices=("pc", "android"), default="pc")
    parser.add_argument(
        "--variant",
        choices=("lite", "enhanced"),
        default=None,
        help="Deprecated: use --enhanced-textures and --enhanced-audio instead",
    )
    parser.add_argument("--base-resources", default=None, type=Path)
    parser.add_argument("--output-resources", default=None, type=Path)
    parser.add_argument("--skip-strings", action="store_true", help="Skip TextAssets, UI strings, and Fonts")
    parser.add_argument("--skip-textures", action="store_true", help="Skip base localized textures")
    parser.add_argument("--enhanced-textures", action="store_true", help="Include enhanced Almanac textures")
    parser.add_argument("--enhanced-audio", action="store_true", help="Include enhanced audio tracks")
    parser.add_argument("--packer", choices=("original", "lz4", "none"), default="lz4")
    args = parser.parse_args()
    if args.data_dir is None:
        args.data_dir = get_locale_dir(args.locale)

    include_strings = not args.skip_strings
    include_base_textures = not args.skip_textures
    include_enhanced_textures = args.enhanced_textures or (args.variant == "enhanced")
    include_enhanced_audio = args.enhanced_audio or (args.variant == "enhanced")

    start_time = time.time()
    print(f"Loading bundle {args.base_bundle}...")
    env = UnityPy.load(str(args.base_bundle))

    if include_strings:
        print(f"Patching TextAssets for {args.platform}...")
        text_stats = patch_text_assets(env, args.data_dir, args.platform)

        print("Patching serialized TextMesh Pro UI strings (with 1-based regex formatting)...")
        ui_stats = patch_ui_strings(env, args.data_dir, args.platform)

        print(f"Patching Fonts ({resolve_locale_font(args.data_dir).name})...")
        font_stats = patch_fonts(env, args.data_dir)
    else:
        print("Skipping TextAssets, UI strings, and Fonts (--skip-strings)...")
        text_stats = {"skipped": True}
        ui_stats = {"skipped": True}
        font_stats = {"skipped": True}

    print(
        f"Patching textures (base={include_base_textures}, enhanced={include_enhanced_textures})..."
    )
    tex_stats = patch_textures(
        env,
        args.data_dir,
        args.platform,
        args.variant,
        include_base_textures=include_base_textures,
        include_enhanced_textures=include_enhanced_textures,
    )

    print(f"Patching audio (enhanced_audio={include_enhanced_audio})...")
    audio_stats = patch_audio(
        env,
        args.data_dir,
        args.platform,
        args.variant,
        args.base_resources,
        args.output_resources,
        enabled=include_enhanced_audio,
    )

    print(f"Saving output bundle to {args.output} (packer={args.packer})...")
    args.output.parent.mkdir(parents=True, exist_ok=True)
    temp_output = args.output.with_suffix(".tmp")
    with temp_output.open("wb") as out_f:
        out_f.write(env.file.save(packer=args.packer))
    if temp_output.exists():
        temp_output.replace(args.output)

    duration = time.time() - start_time
    report = {
        "base_bundle": str(args.base_bundle),
        "output_bundle": str(args.output),
        "platform": args.platform,
        "variant": args.variant,
        "duration_seconds": round(duration, 2),
        "text_asset_stats": text_stats,
        "ui_stats": ui_stats,
        "font_stats": font_stats,
        "texture_stats": tex_stats,
        "audio_stats": audio_stats,
    }
    write_json_atomic(args.report, report)
    print(f"Build complete in {duration:.2f}s! Report written to {args.report}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
