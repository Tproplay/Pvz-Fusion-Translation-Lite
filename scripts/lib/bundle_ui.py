"""UI MonoBehaviour, Almanac layout, and TMP string patching helpers."""

from __future__ import annotations

import re
import struct
import sys
from pathlib import Path
from typing import Any

import UnityPy

from lib.bundle_text_assets import (
    RegexPair,
    _load_compiled_regex_pairs,
    _load_extra_string_maps,
    _translate_with_regex,
)
from lib.common import (
    CJK_RE,
    NORMALIZE_PERCENT_SIZE_RE,
    SIZE_TAG_RE,
    clean_size_tags,
    compile_regex_rules,
    find_dumps_dir,
    load_almanac_name_map,
    read_json_optional,
    read_json_with_english_fallback,
    render_regex_template,
    resolve_data_file,
    resolve_english_base_dir,
)
from lib.rtl_shaping import shape_rtl_for_unity
from lib.unity_binary import (
    TEXT_OFFSET,
    UI_TEXT_OFFSET,
    format_ui_text_for_platform,
    read_input_field_text,
    read_tmp_text,
    read_ui_text,
    replace_input_field_text,
    replace_runtime_backing_text,
    replace_tmp_text,
    replace_ui_text,
    serialized_string,
)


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
    almanac_names: dict[str, str] | None = None,
) -> None:
    """Patch Parallel Universe (NewPVZ) MonoBehaviour strings from JSON."""
    pu_map = read_json_with_english_fallback(data_dir / "Strings", "parallel_universe_monos.json", default=None, warn=False)
    if not isinstance(pu_map, dict):
        pu_map = {}
    if not pu_map and not almanac_names:
        return

    # v4.3 Parallel Universe PlantData / ZombieData ScriptableObject script IDs
    pu_entity_script_ids = {10295036608514, 9844065042434}

    pu_patched_objects = 0
    pu_patched_strings = 0
    for obj in env.objects:
        if obj.type.name != "MonoBehaviour":
            continue
        raw = bytes(obj.get_raw_data())
        if not any(b >= 0xE4 for b in raw):
            continue
        is_pu_entity = (
            bool(almanac_names)
            and len(raw) >= 28
            and struct.unpack_from("<q", raw, 16)[0] in pu_entity_script_ids
        )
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
                        translated = pu_map.get(s)
                        if translated is None and is_pu_entity and almanac_names:
                            translated = almanac_names.get(s)
                        if translated is not None:
                            is_desc = ("\n" in translated) or len(translated) > 25 or translated.endswith((".", "!"))
                            out_buf.extend(
                                serialized_string(
                                    shape_rtl_for_unity(
                                        translated,
                                        wrap_width=38 if is_desc else None,
                                        align_right=is_desc,
                                    )
                                )
                            )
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
                    # Keep the Adventure Expanded menu button wrapped on two lines while
                    # leaving the runtime metadata header on a single line.
                    if obj.path_id == 247158 and val == "Adventure Mode: Expanded":
                        val = "<size=70%>Adventure Mode:\nExpanded</size>"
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
    _patch_parallel_universe_monos(env, data_dir, stats, almanac_names=almanac_names)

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


