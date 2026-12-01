#!/usr/bin/env python3
"""Build and patch the Unity data.unity3d bundle for PvZ Fusion 4.2 (PC & Android).

Consumes clean translation data from translation-data/ directory:
1. Almanac TextAssets (LawnStrings, ZombieStrings, DetailStrings)
2. Serialized TextMesh Pro UI strings with proper 1-based regex group substitution
3. TrueType Font payloads (English.ttf into fzcq, fzjz, and 汉仪夏日体W)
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

if hasattr(sys.stdout, "reconfigure"):
    sys.stdout.reconfigure(encoding="utf-8")
if hasattr(sys.stderr, "reconfigure"):
    sys.stderr.reconfigure(encoding="utf-8")

import UnityPy
from UnityPy.enums import TextureFormat
from PIL import Image

CJK_RE = re.compile(r"[\u3400-\u9fff]")
SIZE_TAG_RE = re.compile(r"</?size(?:=[^>]+)?>")
NORMALIZE_PERCENT_SIZE_RE = re.compile(r"<size\s*=\s*(\d+%)>")
TEXT_OFFSET = 88




def read_tmp_text(raw: bytes) -> tuple[str, int] | None:
    if len(raw) < TEXT_OFFSET + 4:
        return None
    length = struct.unpack_from("<i", raw, TEXT_OFFSET)[0]
    if length < 0:
        return None
    start = TEXT_OFFSET + 4
    end = start + length
    if end > len(raw):
        return None
    padded_end = end + ((-length) & 3)
    if padded_end > len(raw):
        return None
    try:
        value = raw[start:end].decode("utf-8")
    except UnicodeDecodeError:
        return None
    return value, padded_end


def replace_tmp_text(raw: bytes, value: str) -> bytes:
    parsed = read_tmp_text(raw)
    if parsed is None:
        raise ValueError("object does not contain a supported TMP text field")
    _old, old_end = parsed
    encoded = value.encode("utf-8")
    field = struct.pack("<i", len(encoded)) + encoded
    field += b"\0" * ((-len(field)) & 3)
    return raw[:TEXT_OFFSET] + field + raw[old_end:]


UI_TEXT_OFFSET = 144


def read_ui_text(raw: bytes, valid_ids: set[int] | None = None) -> tuple[str, int] | None:
    if len(raw) < UI_TEXT_OFFSET + 4:
        return None
    try:
        _file_id, script_path_id = struct.unpack_from("<iq", raw, 16)
    except Exception:
        return None
    if valid_ids is not None:
        if script_path_id not in valid_ids:
            return None
    elif script_path_id not in (1568, 1574):
        return None
    length = struct.unpack_from("<i", raw, UI_TEXT_OFFSET)[0]
    if length < 0:
        return None
    start = UI_TEXT_OFFSET + 4
    end = start + length
    if end > len(raw):
        return None
    padded_end = end + ((-length) & 3)
    if padded_end > len(raw):
        return None
    try:
        value = raw[start:end].decode("utf-8")
    except UnicodeDecodeError:
        return None
    return value, padded_end


def replace_ui_text(raw: bytes, value: str, valid_ids: set[int] | None = None) -> bytes:
    parsed = read_ui_text(raw, valid_ids)
    if parsed is None:
        raise ValueError("object does not contain a supported UI.Text field")
    _old, old_end = parsed
    encoded = value.encode("utf-8")
    field = struct.pack("<i", len(encoded)) + encoded
    field += b"\0" * ((-len(field)) & 3)
    return raw[:UI_TEXT_OFFSET] + field + raw[old_end:]


def read_input_field_text(raw: bytes) -> tuple[int, str, int] | None:
    marker = struct.pack("<I", 0x3F40C0C1)
    idx = raw.find(marker)
    if idx == -1:
        return None
    pos = idx + 4
    if pos + 4 > len(raw):
        return None
    length = struct.unpack_from("<I", raw, pos)[0]
    if length > 500:
        return None
    start = pos + 4
    end = start + length
    padded_end = end + ((-length) & 3)
    if padded_end > len(raw):
        return None
    try:
        val = raw[start:end].decode("utf-8")
        return pos, val, padded_end
    except UnicodeDecodeError:
        return None


def replace_input_field_text(raw: bytes, value: str) -> bytes:
    parsed = read_input_field_text(raw)
    if parsed is None:
        return raw
    pos, _old, padded_end = parsed
    enc = value.encode("utf-8")
    field = struct.pack("<I", len(enc)) + enc
    field += b"\0" * ((-len(enc)) & 3)
    return raw[:pos] + field + raw[padded_end:]


def discover_ui_script_ids(env: UnityPy.Environment) -> tuple[set[int], set[int], set[int]]:
    tmp_ids = set()
    ui_text_ids = set()
    input_field_ids = set()
    for obj in env.objects:
        if obj.type.name == "MonoScript":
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
            except Exception:
                pass
    if not tmp_ids:
        tmp_ids = {2359, 3797, 2372, 3818}
    if not ui_text_ids:
        ui_text_ids = {1568, 1574}
    if not input_field_ids:
        input_field_ids = {779}
    return tmp_ids, ui_text_ids, input_field_ids


def serialized_string(value: str) -> bytes:
    encoded = value.encode("utf-8")
    field = struct.pack("<i", len(encoded)) + encoded
    return field + b"\0" * ((-len(field)) & 3)


def replace_runtime_backing_text(raw: bytes, backing_map: dict[str, str]) -> tuple[bytes, str, str] | None:
    for source, target in backing_map.items():
        source_field = serialized_string(source)
        if raw.endswith(source_field):
            return raw[: -len(source_field)] + serialized_string(target), source, target
    return None


def clean_size_tags(text: str, keep_percent: bool = False) -> str:
    if keep_percent:
        text = NORMALIZE_PERCENT_SIZE_RE.sub(r"<size=\1>", text)
        if re.search(r"<size=\d+%", text):
            return re.sub(r"<size=(?!\d+%)[^>]+>", "", text)
        return SIZE_TAG_RE.sub("", text)
    return SIZE_TAG_RE.sub("", text)


def render_regex_template(
    template: str,
    match: re.Match[str],
    exact_map: dict[str, str] | None = None,
) -> str:
    """Render regex replacement template using capture groups with 1-based or 0-based indices."""
    groups = match.groups()
    if not groups:
        return template

    def _trans_val(g: str | None) -> str:
        if g is None:
            return ""
        if exact_map and g in exact_map:
            return exact_map[g]
        if exact_map and g.strip() in exact_map:
            leading = g[: len(g) - len(g.lstrip())]
            trailing = g[len(g.rstrip()) :]
            return f"{leading}{exact_map[g.strip()]}{trailing}"
        if exact_map:
            tag_m = re.match(r"^((?:<[^>]+>)+)(.+?)((?:</[^>]+>)+)$", g)
            if tag_m:
                inner = tag_m.group(2)
                if inner in exact_map:
                    return f"{tag_m.group(1)}{exact_map[inner]}{tag_m.group(3)}"
                if inner.strip() in exact_map:
                    leading = inner[: len(inner) - len(inner.lstrip())]
                    trailing = inner[len(inner.rstrip()) :]
                    return f"{tag_m.group(1)}{leading}{exact_map[inner.strip()]}{trailing}{tag_m.group(3)}"
        return g

    translated_groups = [_trans_val(g) for g in groups]

    result = template
    has_zero = bool(re.search(r"\{0\}", result))

    for idx, val in enumerate(translated_groups):
        if has_zero:
            # 0-based indexing: {0} -> group 1, {1} -> group 2
            result = result.replace(f"{{{idx}}}", val)
        else:
            # 1-based indexing: {1} -> group 1, {2} -> group 2
            result = result.replace(f"{{{idx + 1}}}", val)
            result = result.replace(f"${idx + 1}", val)

    return result


def normalize_almanac_text(text: Any) -> str:
    """Normalize line endings and horizontal whitespace for exact almanac source matching."""
    if not isinstance(text, str):
        return ""
    return re.sub(r"[ \t]+", " ", text.replace("\r\n", "\n").replace("\r", "\n")).strip()


def _patch_almanac_text_asset(
    tree: dict[str, Any],
    list_key: str,
    id_key: str,
    fields: tuple[str, ...],
    trans_by_id: dict[Any, dict[str, Any]],
) -> tuple[int, int, list[dict[str, Any]]]:
    """Patch almanac entries per field only when the game's Chinese text matches `source`."""
    entries_updated = 0
    fields_updated = 0
    stale_fields: list[dict[str, Any]] = []

    for item in tree.get(list_key, []):
        item_id = item.get(id_key)
        t = trans_by_id.get(item_id)
        if not t:
            continue

        source = t.get("source")
        entry_touched = False

        for k in fields:
            trans_val = t.get(k)
            if not isinstance(trans_val, str):
                continue

            game_val = item.get(k, "")
            expected_cn = source.get(k) if isinstance(source, dict) else None

            if not isinstance(expected_cn, str) or normalize_almanac_text(game_val) != normalize_almanac_text(expected_cn):
                stale_fields.append({
                    "id": item_id,
                    "name": t.get("name") or item.get("name", ""),
                    "field": k,
                    "old_cn": expected_cn,
                    "new_cn": game_val,
                })
                continue

            val = clean_size_tags(trans_val)
            if k == "cost" and val:
                val = val.lstrip("\r\n")
                if not val.endswith("\n"):
                    val = val + "\n"
            item[k] = val
            fields_updated += 1
            entry_touched = True

        if entry_touched:
            entries_updated += 1

    return entries_updated, fields_updated, stale_fields


def patch_text_assets(
    env: UnityPy.Environment,
    data_dir: Path,
    platform: str = "pc",
) -> dict[str, Any]:
    stats = {"patched_assets": []}
    almanac_dir = data_dir / "Almanac"
    strings_dir = data_dir / "Strings"

    with (almanac_dir / "LawnStringsTranslate.json").open("r", encoding="utf-8-sig") as f:
        lawn_trans = json.load(f)
    with (almanac_dir / "ZombieStringsTranslate.json").open("r", encoding="utf-8-sig") as f:
        zombie_trans = json.load(f)
    with (almanac_dir / "DetailStringsTranslate.json").open("r", encoding="utf-8-sig") as f:
        detail_trans = json.load(f)
    with (strings_dir / "translation_strings.json").open("r", encoding="utf-8-sig") as f:
        exact_strings = json.load(f)

    for extra_fname in ("odyssey_evolution.json", "travel_buffs.json", "abyss_buffs.json"):
        extra_p = strings_dir / extra_fname
        if extra_p.is_file():
            try:
                exact_strings.update(json.load(extra_p.open("r", encoding="utf-8-sig")))
            except Exception:
                pass

    regex_map = {}
    with (strings_dir / "translation_regexs.json").open("r", encoding="utf-8-sig") as f:
        regex_map.update(json.load(f))
    compiled_regexs = []
    for pat, repl in regex_map.items():
        try:
            compiled_regexs.append((re.compile(pat), repl))
        except Exception:
            pass

    almanac_type_map = {}
    if (strings_dir / "almanac_type_map.json").is_file():
        with (strings_dir / "almanac_type_map.json").open("r", encoding="utf-8") as f:
            almanac_type_map = json.load(f)

    custom_iz_level_map = {}
    if (strings_dir / "custom_iz_level_map.json").is_file():
        with (strings_dir / "custom_iz_level_map.json").open("r", encoding="utf-8") as f:
            custom_iz_level_map = json.load(f)

    tips_iz = {}
    if (strings_dir / "tips_iz.json").is_file():
        with (strings_dir / "tips_iz.json").open("r", encoding="utf-8") as f:
            tips_iz = json.load(f)

    tips_fs = {}
    if (strings_dir / "tips_fs.json").is_file():
        with (strings_dir / "tips_fs.json").open("r", encoding="utf-8") as f:
            tips_fs = json.load(f)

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
            stats["patched_assets"].append({
                "name": name,
                f"{list_key}_updated": updated,
                "fields_updated": fields_updated,
                "stale_count": len(stale_fields),
                "stale_fields": stale_fields,
            })

        elif name == "DetailStrings":
            data = obj.read()
            tree = json.loads(data.m_Script)
            updated = 0
            for d in tree.get("details", []):
                orig_title = d.get("title", "")
                if orig_title in detail_trans:
                    text_val = detail_trans[orig_title]
                    if isinstance(text_val, str):
                        text_val = clean_size_tags(text_val)
                    d["text"] = text_val
                d["type"] = almanac_type_map.get(d.get("type"), d.get("type"))
                if orig_title in exact_strings:
                    d["title"] = exact_strings[orig_title]
                updated += 1
            data.m_Script = json.dumps(tree, ensure_ascii=False, indent=4)
            data.save()
            stats["patched_assets"].append({"name": name, "details_updated": updated})

        elif name == "PlantEvolutionData":
            data = obj.read()
            tree = json.loads(data.m_Script)
            updated = 0
            for item in tree.get("plants", []):
                val = item.get("value", {})
                for r in val.get("routes", []):
                    rn = r.get("routeName")
                    if rn in exact_strings:
                        r["routeName"] = exact_strings[rn]
                        updated += 1
            data.m_Script = json.dumps(tree, ensure_ascii=False, indent=4)
            data.save()
            stats["patched_assets"].append({"name": name, "routes_updated": updated})

        elif name == "ShootingAlmanacIndex":
            data = obj.read()
            tree = json.loads(data.m_Script)
            updated_entries = 0
            for e in tree.get("entries", []):
                for field in ("title", "description", "condition", "group"):
                    val = e.get(field)
                    if not val:
                        continue
                    if val in exact_strings:
                        e[field] = exact_strings[val]
                    elif CJK_RE.search(val):
                        for regex, repl in compiled_regexs:
                            m = regex.search(val)
                            if m:
                                try:
                                    e[field] = render_regex_template(repl, m, exact_strings)
                                    break
                                except Exception:
                                    pass
                updated_entries += 1

            for p in tree.get("plants", []):
                for b in p.get("buffs", []):
                    desc = b.get("descriptionOverride")
                    if not desc:
                        continue
                    if desc in exact_strings:
                        b["descriptionOverride"] = exact_strings[desc]
                    elif CJK_RE.search(desc):
                        for regex, repl in compiled_regexs:
                            m = regex.search(desc)
                            if m:
                                try:
                                    b["descriptionOverride"] = render_regex_template(repl, m, exact_strings)
                                    break
                                except Exception:
                                    pass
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
            for t in tree.get("talentDatas", []):
                if t.get("name") in exact_strings:
                    t["name"] = exact_strings[t["name"]]
                if t.get("description") in exact_strings:
                    t["description"] = exact_strings[t["description"]]
                updated += 1
            data.m_Script = json.dumps(tree, ensure_ascii=False, indent=4)
            data.save()
            stats["patched_assets"].append({"name": name, "talents_updated": updated})

        elif name == "LevelCreatorHelp":
            help_trans_path = almanac_dir / "LevelCreatorHelpTranslate.json"
            if help_trans_path.is_file():
                data = obj.read()
                with help_trans_path.open("r", encoding="utf-8") as f:
                    help_json = json.load(f)
                    data.m_Script = json.dumps(help_json, ensure_ascii=False, indent=2)
                data.save()
                stats["patched_assets"].append({
                    "name": name,
                    "help_topics_updated": len(help_json.get("topics", [])),
                    "help_nodes_updated": len(help_json.get("nodes", []))
                })

        else:
            orig_name = name
            is_renamed = False
            new_name = custom_iz_level_map.get(orig_name, orig_name)
            if new_name != orig_name:
                is_renamed = True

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
                if isinstance(tree, dict) and "tips" in tree and tree["tips"]:
                    tip_val = tree["tips"]
                    if not tip_trans and isinstance(tip_val, str) and CJK_RE.search(tip_val):
                        for regex, repl in compiled_regexs:
                            m = regex.search(tip_val)
                            if m:
                                try:
                                    tip_trans = render_regex_template(repl, m, exact_strings)
                                    break
                                except Exception:
                                    pass
                    if tip_trans and tip_trans != tip_val:
                        tree["tips"] = tip_trans
                        data.m_Script = json.dumps(tree, ensure_ascii=False)
                        modified = True
                        stats["tips_updated"] = stats.get("tips_updated", 0) + 1
            except Exception:
                pass

            if modified and data is not None:
                data.save()

    # Update ResourceManager container for renamed CustomIZ assets and UI assets
    for obj in env.objects:
        if obj.type.name == "ResourceManager":
            rm = obj.read()
            # In-place replace CustomIZ entries to prevent duplicate Resources.LoadAll returns
            updated_container = []
            renamed_iz_count = 0
            for k, v in rm.m_Container:
                renamed_k = None
                for old_name, new_name in custom_iz_level_map.items():
                    old_suffix = old_name.lower()
                    if k.lower().endswith(old_suffix):
                        prefix = k[: -len(old_suffix)]
                        renamed_k = prefix + new_name.lower()
                        break
                if renamed_k is not None:
                    updated_container.append((renamed_k, v))
                    renamed_iz_count += 1
                else:
                    updated_container.append((k, v))

            existing_entries = {(k.lower(), getattr(v, "path_id", 0)) for k, v in updated_container}
            new_entries = []

            for k, v in updated_container:
                pid = getattr(v, "path_id", 0)
                if k.lower().startswith("ui/travelrogue/"):
                    sub = k[len("ui/travelrogue/"):]
                    trans = exact_strings.get(sub)
                    if trans:
                        clean_trans = re.sub(r"<[^>]+>", "", trans).strip().lower()
                        new_k = f"ui/travelrogue/{clean_trans}"
                        if (new_k, pid) not in existing_entries:
                            new_entries.append((new_k, v))
                            existing_entries.add((new_k, pid))

            # Explicit wrench aliases to ensure BOTH wrench sprite (15441) and texture (1946) always resolve
            for k, v in list(updated_container):
                if k.lower() in ("ui/travelrogue/扳手", "ui/travelrogue/wrench"):
                    pid = getattr(v, "path_id", 0)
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
                            new_entries.append((alias, v))
                            existing_entries.add((alias, pid))

            rm.m_Container = updated_container + new_entries
            # CRITICAL: ResourceManager.m_Container MUST be sorted alphabetically by key
            # because Unity engine uses std::lower_bound (binary search) to lookup resources.
            # An unsorted m_Container breaks binary search and causes Resources.Load to return null!
            rm.m_Container.sort(key=lambda x: x[0])
            rm.save()
            stats["resource_manager_entries_added"] = len(new_entries) + renamed_iz_count
            print(f"Updated ResourceManager: {renamed_iz_count} CustomIZ entries renamed in-place, {len(new_entries)} aliases added (sorted)")
            break

    return stats


def patch_ui_strings(
    env: UnityPy.Environment,
    data_dir: Path,
    platform: str = "pc",
) -> dict[str, Any]:
    stats = {
        "exact_matches": 0,
        "regex_matches": 0,
        "backing_fields": 0,
        "total_cjk_seen": 0,
    }

    strings_dir = data_dir / "Strings"
    dumps_dir = data_dir / "Dumps"
    almanac_dir = data_dir / "Almanac"

    exact_map = {}
    with (strings_dir / "translation_strings.json").open("r", encoding="utf-8-sig") as f:
        exact_map.update(json.load(f))

    # Add plant and zombie names to UI exact map
    if (dumps_dir / "LawnStrings.json").exists() and (almanac_dir / "LawnStringsTranslate.json").exists():
        with (dumps_dir / "LawnStrings.json").open("r", encoding="utf-8-sig") as f:
            d_lawn = json.load(f)
        with (almanac_dir / "LawnStringsTranslate.json").open("r", encoding="utf-8-sig") as f:
            t_lawn = json.load(f)
        trans_plants = {p["seedType"]: p for p in t_lawn.get("plants", []) if "seedType" in p}
        for d in d_lawn.get("plants", []):
            t = trans_plants.get(d.get("seedType"))
            if t:
                cn, en = d.get("name"), t.get("name")
                if cn and en and cn not in exact_map:
                    exact_map[cn] = en

    if (dumps_dir / "ZombieStrings.json").exists() and (almanac_dir / "ZombieStringsTranslate.json").exists():
        with (dumps_dir / "ZombieStrings.json").open("r", encoding="utf-8-sig") as f:
            d_zomb = json.load(f)
        with (almanac_dir / "ZombieStringsTranslate.json").open("r", encoding="utf-8-sig") as f:
            t_zomb = json.load(f)
        trans_zomb = {z["theZombieType"]: z for z in t_zomb.get("zombies", []) if "theZombieType" in z}
        for d in d_zomb.get("zombies", []):
            t = trans_zomb.get(d.get("theZombieType"))
            if t:
                cn, en = d.get("name"), t.get("name")
                if cn and en and cn not in exact_map:
                    exact_map[cn] = en

    backing_file = strings_dir / "runtime_backing_strings.json"
    runtime_backing = json.load(backing_file.open("r", encoding="utf-8-sig")) if backing_file.is_file() else {}

    for fname in ["customlevel_strings.json", "abyss_buffs.json", "travel_buffs.json", "odyssey_evolution.json"]:
        extra_path = strings_dir / fname
        if extra_path.is_file():
            try:
                extra_data = json.loads(extra_path.read_text(encoding="utf-8-sig"))
                if isinstance(extra_data, dict):
                    exact_map.update({k: v for k, v in extra_data.items() if isinstance(v, str)})
            except Exception:
                pass

    regex_map = {}
    with (strings_dir / "translation_regexs.json").open("r", encoding="utf-8-sig") as f:
        regex_map.update(json.load(f))
    if (strings_dir / "customlevel_regexs.json").is_file():
        with (strings_dir / "customlevel_regexs.json").open("r", encoding="utf-8") as f:
            regex_map.update(json.load(f))

    compiled_regexs = []
    for pat, repl in regex_map.items():
        try:
            compiled_regexs.append((re.compile(pat), repl))
        except Exception:
            pass

    exact_map_norm = {k.replace("\r", "").strip(): v for k, v in exact_map.items()}

    tmp_script_ids, ui_text_script_ids, input_field_script_ids = discover_ui_script_ids(env)
    print(f"Discovered UI script IDs: TMP={tmp_script_ids}, UI.Text={ui_text_script_ids}, InputField={input_field_script_ids}")

    for obj in env.objects:
        if obj.type.name != "MonoBehaviour":
            continue
        raw = bytes(obj.get_raw_data())
        if len(raw) < 28:
            continue
        try:
            _file_id, script_path_id = struct.unpack_from("<iq", raw, 16)
        except Exception:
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
                norm_text = text.replace("\r", "").strip()
                val = exact_map_norm.get(norm_text)
                if val is not None:
                    if "\r\r\n" in text:
                        val = val.replace("\r\n", "\n").replace("\n", "\r\r\n")
                    elif "\r\n" in text:
                        val = val.replace("\r\n", "\n").replace("\n", "\r\n")

            if val is not None:
                if "Credits" in val and "蓝飘飘fly" in val:
                    clean_val = clean_size_tags(val)
                    if platform == "pc":
                        val = f"<size=80%>{clean_val}</size>"
                    else:
                        val = f"<size=16>{clean_val}</size>"
                elif is_ui_text:
                    val = clean_size_tags(val, keep_percent=False)
                elif platform == "pc":
                    val = clean_size_tags(val, keep_percent=True)
                else:
                    val = NORMALIZE_PERCENT_SIZE_RE.sub(r"<size=\1>", val)
                new_raw = replacer(new_raw, val)
                stats["exact_matches"] += 1
                text_modified = True
            else:
                norm_text = text.replace("\r", "").strip()
                for regex, repl in compiled_regexs:
                    m = regex.search(text)
                    if not m:
                        m = regex.search(norm_text)
                    if m:
                        try:
                            translated_text = render_regex_template(repl, m, exact_map)
                            if "Credits" in translated_text and "蓝飘飘fly" in translated_text:
                                clean_credits = clean_size_tags(translated_text)
                                if platform == "pc":
                                    translated_text = f"<size=80%>{clean_credits}</size>"
                                else:
                                    translated_text = f"<size=16>{clean_credits}</size>"
                            elif is_ui_text:
                                translated_text = clean_size_tags(translated_text, keep_percent=False)
                            elif platform == "pc":
                                translated_text = clean_size_tags(translated_text, keep_percent=True)
                            else:
                                translated_text = NORMALIZE_PERCENT_SIZE_RE.sub(r"<size=\1>", translated_text)
                            new_raw = replacer(new_raw, translated_text)
                            stats["regex_matches"] += 1
                            text_modified = True
                            break
                        except Exception:
                            pass

        backing_res = replace_runtime_backing_text(new_raw, runtime_backing)
        if backing_res is not None:
            new_raw, _s, _t = backing_res
            stats["backing_fields"] += 1
            text_modified = True

        if text_modified:
            obj.set_raw_data(new_raw)

    # Patch HoverGardenConfig quality tiers (PathID 195430 or by signature)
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
                    pad = (4 - (tlen % 4)) % 4
                    pos += 4 + tlen + pad

                serialized_tiers = bytearray()
                replaced_names = []
                for orig_tier in orig_tiers:
                    trans = exact_map.get(orig_tier, orig_tier)
                    trans_with_space = f"{trans} " if not trans.endswith(" ") else trans
                    replaced_names.append(trans_with_space)
                    t_bytes = trans_with_space.encode("utf-8")
                    serialized_tiers.extend(struct.pack("<i", len(t_bytes)))
                    serialized_tiers.extend(t_bytes)
                    pad = (4 - (len(t_bytes) % 4)) % 4
                    serialized_tiers.extend(b"\x00" * pad)

                new_raw = raw[:528] + serialized_tiers + raw[pos:]
                obj.set_raw_data(bytes(new_raw))
                stats["hover_garden_config_tiers"] = replaced_names
                print(f"Patched HoverGardenConfig quality tiers (PathID {obj.path_id}): {replaced_names}")
                break

    # Patch Parallel Universe (NewPVZ) MonoBehaviour strings from JSON
    pu_path = data_dir / "Strings" / "parallel_universe_monos.json"
    if pu_path.exists():
        pu_map = json.loads(pu_path.read_text(encoding="utf-8-sig"))
        pu_patched_objects = 0
        pu_patched_strings = 0
        for obj in env.objects:
            if obj.type.name != "MonoBehaviour":
                continue
            raw = bytes(obj.get_raw_data())
            # Quick pre-filter: skip if no CJK bytes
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
                                en_bytes = pu_map[s].encode("utf-8")
                                out_buf.extend(struct.pack("<i", len(en_bytes)))
                                out_buf.extend(en_bytes)
                                pad = (-len(en_bytes)) % 4
                                if pad:
                                    out_buf.extend(b"\x00" * pad)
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
        print(f"Patched Parallel Universe MonoBehaviours: {pu_patched_objects} objects, {pu_patched_strings} strings")

    game_object_name_map = {
        name: exact_map[name] for name in ("铅笔", "橡皮") if name in exact_map
    }
    for obj in env.objects:
        if obj.type.name == "GameObject":
            try:
                data = obj.read()
                if data.m_Name in game_object_name_map:
                    data.m_Name = game_object_name_map[data.m_Name]
                    data.save()
            except Exception:
                pass

    for obj in env.objects:
        if obj.path_id in (15441, 1946) and obj.type.name in ("Sprite", "Texture2D"):
            try:
                data = obj.read()
                data.m_Name = "Wrench"
                data.save()
                print(f"Patched {obj.type.name} {obj.path_id} name to Wrench")
            except Exception as e:
                print(f"Warning patching {obj.path_id}: {e}")

    # Patch Plant/Buff and Zombie Almanac RectTransforms dynamically by hierarchy path
    # (avoids hardcoded PathIDs breaking across game updates like 4.1 -> 4.2)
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
            except Exception:
                pass
        elif obj.type.name in ("RectTransform", "Transform"):
            try:
                d = obj.read()
                rt_to_go[obj.path_id] = d.m_GameObject.path_id
                rt_father[obj.path_id] = d.m_Father.path_id
            except Exception:
                pass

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
                    # VerticalLayoutGroup has 84+ bytes and is not a TMP text component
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
                print(f"Patched {almanac_scroll_rts[obj.path_id]} InroduceScroll RectTransform (PathID {obj.path_id}: pos.x=-2.2, size.x=265.0)")
        elif obj.path_id in almanac_plant_desc_rts and obj.type.name in ("RectTransform", "Transform"):
            raw = bytearray(obj.get_raw_data())
            if len(raw) >= 100:
                # Add 20px right margin while preserving left margin (pos.x: 1.5 -> -8.5, size.x: 246.5 -> 226.5)
                struct.pack_into("<f", raw, 84, -8.5)
                struct.pack_into("<f", raw, 92, 226.5)
                obj.set_raw_data(bytes(raw))
                stats[f"patched_almanac_desc_{obj.path_id}"] = True
                print(f"Patched {almanac_plant_desc_rts[obj.path_id]} Description RectTransform (PathID {obj.path_id}: pos.x=-8.5, size.x=226.5)")
        elif obj.path_id in almanac_buff_desc_rts and obj.type.name in ("RectTransform", "Transform"):
            raw = bytearray(obj.get_raw_data())
            if len(raw) >= 108:
                struct.pack_into("<f", raw, 68, 0.0)
                struct.pack_into("<f", raw, 72, 0.0)
                struct.pack_into("<f", raw, 76, 0.0)
                struct.pack_into("<f", raw, 80, 0.0)
                struct.pack_into("<f", raw, 84, 0.0)
                struct.pack_into("<f", raw, 88, 0.0)
                struct.pack_into("<f", raw, 92, 223.0)
                struct.pack_into("<f", raw, 100, 0.5)
                struct.pack_into("<f", raw, 104, 1.0)
                obj.set_raw_data(bytes(raw))
                stats[f"patched_almanac_desc_{obj.path_id}"] = True
                print(f"Patched {almanac_buff_desc_rts[obj.path_id]} Description RectTransform (PathID {obj.path_id}: size.x=223.0)")
        elif obj.path_id in almanac_buff_vlg_pids and obj.type.name == "MonoBehaviour":
            # AlmanacBuffMenu Content VerticalLayoutGroup: add 14px left padding and 28px right padding, enable childControlWidth
            raw = bytearray(obj.get_raw_data())
            if len(raw) >= 84:
                struct.pack_into("<i", raw, 32, 14)  # m_Padding.m_Left = 14
                struct.pack_into("<i", raw, 36, 28)  # m_Padding.m_Right = 28
                struct.pack_into("<i", raw, 40, 10)  # m_Padding.m_Top = 10
                struct.pack_into("<i", raw, 56, 1)   # m_ChildForceExpandWidth = 1
                struct.pack_into("<i", raw, 64, 1)   # m_ChildControlWidth = 1
                obj.set_raw_data(bytes(raw))
                stats["patched_almanac_buff_vlg"] = True
                print(f"Patched AlmanacBuffMenu Content VerticalLayoutGroup (PathID {obj.path_id}: padding=(L:14, R:28, T:10), controlWidth=1)")
        elif obj.path_id in almanac_buff_tmp_pids and obj.type.name == "MonoBehaviour":
            # AlmanacBuffMenu Description TextMeshProUGUI: change font size from 24 to 18 (matching Plant/Zombie Almanac)
            # Retain any translated text already patched in obj.data rather than reading unpatched raw bytes
            raw = bytearray(getattr(obj, "data", None) or obj.get_raw_data())
            parsed = read_tmp_text(bytes(raw))
            if parsed is not None:
                font_offset = parsed[1] + 192
                if len(raw) >= font_offset + 8:
                    struct.pack_into("<f", raw, font_offset, 18.0)      # m_fontSize = 18.0f
                    struct.pack_into("<f", raw, font_offset + 4, 18.0)  # m_fontSizeBase = 18.0f
                    obj.set_raw_data(bytes(raw))
                    stats["patched_almanac_buff_tmp_font"] = True
                    print(f"Patched AlmanacBuffMenu Description TextMeshProUGUI (PathID {obj.path_id}: fontSize=18.0 at offset {font_offset})")
        elif obj.path_id in almanac_zombie_desc_rts and obj.type.name in ("RectTransform", "Transform"):
            raw = bytearray(obj.get_raw_data())
            if len(raw) >= 100:
                # Add 20px right margin while preserving left margin (pos.x: 1.0 -> -9.0, size.x: 240.0 -> 220.0)
                struct.pack_into("<f", raw, 84, -9.0)
                struct.pack_into("<f", raw, 92, 220.0)
                obj.set_raw_data(bytes(raw))
                stats[f"patched_almanac_zombie_desc_{obj.path_id}"] = True
                print(f"Patched {almanac_zombie_desc_rts[obj.path_id]} Description RectTransform (PathID {obj.path_id}: pos.x=-9.0, size.x=220.0)")

    return stats


def patch_fonts(
    env: UnityPy.Environment,
    data_dir: Path,
) -> dict[str, Any]:
    stats = {"fonts_replaced": []}
    ttf_path = data_dir / "Fonts" / "English.ttf"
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


def patch_textures(
    env: UnityPy.Environment,
    data_dir: Path,
    platform: str = "pc",
) -> dict[str, Any]:
    stats = {"textures_replaced": []}
    textures_dir = data_dir / "Textures"
    if not textures_dir.is_dir():
        return stats

    texture_files: dict[str, Path] = {}
    for ext in ("*.png", "*.jpg"):
        for p in textures_dir.rglob(ext):
            texture_files[p.stem] = p

    for obj in env.objects:
        if obj.type.name != "Texture2D":
            continue
        name = obj.peek_name()
        if name in texture_files:
            file_path = texture_files[name]
            try:
                img = Image.open(file_path).convert("RGBA")
                data = obj.read()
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
                    {"name": name, "size": list(img.size), "source": str(file_path.name)}
                )
            except Exception as e:
                print(f"Warning: failed to patch texture {name}: {e}")

    # Patch Sprite 'thanks' by name if thanks texture was replaced with 2800x1200
    if "thanks" in texture_files:
        try:
            thanks_img = Image.open(texture_files["thanks"])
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
                        print(f"Patched Sprite thanks ({obj.path_id}) to {tw}x{th} (pixelsToUnits=200.0)")
                        stats["sprite_thanks_patched"] = True
                        break
        except Exception as e:
            print(f"Warning: failed to patch Sprite thanks: {e}")

    return stats


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--base-bundle", required=True, type=Path)
    parser.add_argument("--data-dir", default=Path("translation-data"), type=Path)
    parser.add_argument("--output", required=True, type=Path)
    parser.add_argument("--report", required=True, type=Path)
    parser.add_argument("--platform", choices=("pc", "android"), default="pc")
    parser.add_argument("--packer", choices=("original", "lz4", "none"), default="lz4")
    args = parser.parse_args()

    start_time = time.time()
    print(f"Loading bundle {args.base_bundle}...")
    env = UnityPy.load(str(args.base_bundle))

    print(f"Patching TextAssets for {args.platform}...")
    text_stats = patch_text_assets(env, args.data_dir, args.platform)

    print("Patching serialized TextMesh Pro UI strings (with 1-based regex formatting)...")
    ui_stats = patch_ui_strings(env, args.data_dir, args.platform)

    print("Patching Fonts (English.ttf)...")
    font_stats = patch_fonts(env, args.data_dir)

    print("Patching textures...")
    tex_stats = patch_textures(env, args.data_dir, args.platform)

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
        "duration_seconds": round(duration, 2),
        "text_asset_stats": text_stats,
        "ui_stats": ui_stats,
        "font_stats": font_stats,
        "texture_stats": tex_stats,
    }
    args.report.parent.mkdir(parents=True, exist_ok=True)
    args.report.write_text(json.dumps(report, indent=2, ensure_ascii=False), encoding="utf-8")
    print(f"Build complete in {duration:.2f}s! Report written to {args.report}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
