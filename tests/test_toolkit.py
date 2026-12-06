"""Unit tests for the PvZ Fusion Translation Toolkit pure helpers and invariants."""

from __future__ import annotations

import py_compile
import re
import struct
import sys
import tempfile
import unittest
from pathlib import Path

REPO_ROOT = Path(__file__).resolve().parent.parent
SCRIPTS_DIR = REPO_ROOT / "scripts"
if str(SCRIPTS_DIR) not in sys.path:
    sys.path.insert(0, str(SCRIPTS_DIR))

from lib.common import (  # noqa: E402
    NON_CJK_UI_SYMBOL_RE,
    clean_size_tags,
    compile_regex_rules,
    csharp_format,
    extract_version_tag,
    merge_with_english_fallback,
    normalize_almanac_text,
    read_json_with_english_fallback,
    render_regex_template,
    resolve_data_file,
    resolve_english_base_dir,
    resolve_locale_font,
    translate_regex_group,
    version_to_slug,
)
from lib.il2cpp_metadata import (  # noqa: E402
    MAGIC,
    build_metadata,
    parse_metadata,
)
from lib.rtl_shaping import reshape_arabic_text, shape_rtl_for_unity  # noqa: E402
from lib.unity_binary import (  # noqa: E402
    TEXT_OFFSET,
    UI_TEXT_OFFSET,
    format_ui_text_for_platform,
    patch_almanac_text_asset,
    read_tmp_text,
    read_ui_text,
    replace_runtime_backing_text,
    replace_tmp_text,
    replace_ui_text,
    serialized_string,
)
import build_metadata_translation as bmt  # noqa: E402
from tools import apply_translation  # noqa: E402
from tools.convert_custom_level import LevelConverter  # noqa: E402


class TestCommonHelpers(unittest.TestCase):
    def test_csharp_format_1_based_and_dollar(self) -> None:
        self.assertEqual(csharp_format("Page {1} of {2}", ["3", "10"]), "Page 3 of 10")
        self.assertEqual(csharp_format("Attack Bonus $1", ["25%"]), "Attack Bonus 25%")
        self.assertEqual(csharp_format("{{escaped}} {1}", ["ok"]), "{escaped} ok")

    def test_csharp_format_legacy_0_based(self) -> None:
        self.assertEqual(csharp_format("Wave {0}/{1}", ["1", "5"]), "Wave 1/5")

    def test_render_regex_template_translates_groups_and_preserves_tags(self) -> None:
        exact = {"豌豆射手": "Peashooter", "阳光": "Sun"}
        pattern = re.compile(r"^种植(.+)需要(\d+)(.+)$")
        match = pattern.search("种植<color=yellow>豌豆射手</color>需要100 阳光 ")
        assert match is not None
        out = render_regex_template("Plant {1} costs {2}{3}", match, exact)
        self.assertEqual(out, "Plant <color=yellow>Peashooter</color> costs 100 Sun ")

    def test_translate_regex_group_none_and_whitespace(self) -> None:
        self.assertEqual(translate_regex_group(None, {"a": "b"}), "")
        self.assertEqual(translate_regex_group("  豌豆射手  ", {"豌豆射手": "Peashooter"}), "  Peashooter  ")

    def test_non_cjk_ui_symbol_regex(self) -> None:
        for sym in ("←", "→", "↓", "＋", "－"):
            self.assertIsNotNone(NON_CJK_UI_SYMBOL_RE.search(sym), f"Expected match for {sym}")
        self.assertIsNone(NON_CJK_UI_SYMBOL_RE.search("Normal ASCII +-"))

    def test_version_extraction(self) -> None:
        self.assertEqual(extract_version_tag("PC_PVZ-Fusion-4.2"), "4.2")
        self.assertEqual(extract_version_tag("pvzrh4.0.5.apk"), "4.0.5")
        self.assertIsNone(extract_version_tag("custom_folder"))
        self.assertEqual(version_to_slug("4.2"), "42")

    def test_clean_size_tags(self) -> None:
        self.assertEqual(clean_size_tags("<size=36>Hello</size>"), "Hello")
        self.assertEqual(clean_size_tags("<size = 80%>Hello</size>", keep_percent=True), "<size=80%>Hello</size>")
        self.assertEqual(clean_size_tags("<size=36><size=80%>Hi</size></size>", keep_percent=True), "<size=80%>Hi</size></size>")

    def test_compile_regex_rules_skips_invalid_gracefully(self) -> None:
        rules = compile_regex_rules({"^第(\\d+)页$": "Page {1}", "[unclosed": "bad"})
        self.assertEqual(len(rules), 1)
        self.assertEqual(rules[0][0], "^第(\\d+)页$")


class TestAlmanacAndBinaryHelpers(unittest.TestCase):
    def test_normalize_almanac_text(self) -> None:
        self.assertEqual(normalize_almanac_text("  a\r\n  b\t\tc  "), "a\n b c")
        self.assertEqual(normalize_almanac_text(None), "")

    def test_patch_almanac_text_asset_exact_source_matching_and_stale(self) -> None:
        tree = {
            "plants": [
                {
                    "seedType": 0,
                    "name": "豌豆射手",
                    "introduce": "基础射手",
                    "info": "发射豌豆",
                    "cost": "花费：100",
                },
                {
                    "seedType": 1,
                    "name": "向日葵",
                    "introduce": "已加强的新描述",
                    "info": "生产阳光",
                    "cost": "花费：50",
                },
            ]
        }
        trans_by_id = {
            0: {
                "seedType": 0,
                "name": "Peashooter",
                "introduce": "<size=36>Basic shooter</size>",
                "info": "Fires peas",
                "cost": "\r\nCost: 100",
                "source": {
                    "name": "豌豆射手",
                    "introduce": "基础射手",
                    "info": "发射豌豆",
                    "cost": "花费：100",
                },
            },
            1: {
                "seedType": 1,
                "name": "Sunflower",
                "introduce": "Old description",
                "info": "Produces sun",
                "cost": "Cost: 50\n",
                "source": {
                    "name": "向日葵",
                    "introduce": "旧描述",
                    "info": "生产阳光",
                    "cost": "花费：50",
                },
            },
        }
        entries, fields, stale = patch_almanac_text_asset(
            tree, "plants", "seedType", ("name", "introduce", "info", "cost"), trans_by_id
        )
        self.assertEqual(entries, 2)
        self.assertEqual(fields, 7)
        self.assertEqual(len(stale), 1)
        self.assertEqual(stale[0]["id"], 1)
        self.assertEqual(stale[0]["field"], "introduce")
        self.assertEqual(tree["plants"][1]["introduce"], "已加强的新描述")
        self.assertEqual(tree["plants"][0]["cost"], "Cost: 100\n")
        self.assertEqual(tree["plants"][0]["introduce"], "Basic shooter")

    def test_tmp_ui_and_backing_splicing(self) -> None:
        raw_tmp = b"\x00" * TEXT_OFFSET + serialized_string("开始游戏") + b"TAIL"
        parsed = read_tmp_text(raw_tmp)
        self.assertIsNotNone(parsed)
        self.assertEqual(parsed[0], "开始游戏")
        patched = replace_tmp_text(raw_tmp, "Start Game")
        self.assertEqual(read_tmp_text(patched)[0], "Start Game")
        self.assertTrue(patched.endswith(b"TAIL"))

        header = b"\x00" * 16 + struct.pack("<iq", 0, 1568)
        raw_ui = header + b"\x00" * (UI_TEXT_OFFSET - len(header)) + serialized_string("确定") + b"END"
        self.assertEqual(read_ui_text(raw_ui)[0], "确定")
        patched_ui = replace_ui_text(raw_ui, "Confirm")
        self.assertEqual(read_ui_text(patched_ui)[0], "Confirm")
        self.assertTrue(patched_ui.endswith(b"END"))

        raw_backing = b"DATA" + serialized_string("返回菜单")
        res = replace_runtime_backing_text(raw_backing, {"返回菜单": "Back to Menu"})
        self.assertIsNotNone(res)
        self.assertEqual(res[0], b"DATA" + serialized_string("Back to Menu"))

    def test_format_ui_text_for_platform(self) -> None:
        self.assertEqual(
            format_ui_text_for_platform("<size=36>Credits 蓝飘飘fly</size>", platform="pc", is_ui_text=False),
            "<size=80%>Credits 蓝飘飘fly</size>",
        )
        self.assertEqual(
            format_ui_text_for_platform("<size=36>Credits 蓝飘飘fly</size>", platform="android", is_ui_text=False),
            "<size=16>Credits 蓝飘飘fly</size>",
        )


class TestMetadataRoundTripAndRules(unittest.TestCase):
    def _make_minimal_metadata(self, strings: list[str]) -> bytes:
        header = bytearray(64)
        header[:4] = MAGIC
        struct.pack_into("<I", header, 4, 31)
        lookup_offset = len(header)
        lookup_size = len(strings) * 8
        data_offset = lookup_offset + lookup_size
        encoded = [s.encode("utf-8") for s in strings]
        lookup = bytearray()
        cursor = 0
        for raw in encoded:
            lookup.extend(struct.pack("<2I", len(raw), cursor))
            cursor += len(raw)
        data_blob = b"".join(encoded)
        struct.pack_into("<4I", header, 8, lookup_offset, lookup_size, data_offset, len(data_blob))
        return bytes(header + lookup + data_blob)

    def test_parse_and_build_metadata_roundtrip(self) -> None:
        base = self._make_minimal_metadata(["hello", "开始", "←"])
        layout, literals = parse_metadata(base)
        self.assertEqual([l.text for l in literals], ["hello", "开始", "←"])
        rebuilt = build_metadata(base, layout, [b"hello", b"Start", b"Left"])
        _, new_literals = parse_metadata(rebuilt)
        self.assertEqual([l.text for l in new_literals], ["hello", "Start", "Left"])

    def test_translate_literal_invariants(self) -> None:
        exact = {"←": "Left", "动物": "Animal", "攻击力：{0}\n": "Attack：{0}\n"}
        pc_sources = {"←", "攻击力：{0}\n"}
        protected = frozenset({"动物"})

        out, method = bmt.translate_literal("←", exact, pc_sources, {}, [], protected_names=protected)
        self.assertEqual((out, method), ("Left", "pc_exact"))

        out, method = bmt.translate_literal("动物", exact, pc_sources, {}, [], protected_names=protected)
        self.assertEqual((out, method), ("动物", None))

        out, method = bmt.translate_literal("攻击力：{0}\n", exact, pc_sources, {}, [], protected_names=protected)
        self.assertEqual(out, "Attack：{0}\n")

    def test_apply_translation_validators(self) -> None:
        apply_translation.validate_format_placeholders("伤害：{0}/{1}", "Damage: {0}/{1}")
        with self.assertRaises(ValueError):
            apply_translation.validate_format_placeholders("伤害：{0}", "Damage: {0}/{1}")
        apply_translation.validate_regex_templates(r"^第(\d+)页$", "Page {1}")
        apply_translation.validate_regex_templates(r"^第(\d+)页$", "Page $1")
        with self.assertRaises(ValueError):
            apply_translation.validate_regex_templates(r"^第(\d+)页$", "Page {2}")

    def test_level_converter_roundtrip(self) -> None:
        conv = LevelConverter(direction="cn2en")
        payload = {
            "eventNodeGraph": {
                "connections": [{"sourcePortName": "触发", "targetPortName": "执行"}],
                "nodes": [{"inputDefaults": [{"portName": "行"}], "trigger_PortName": "完成"}],
            }
        }
        conv.convert_payload(payload)
        self.assertEqual(payload["eventNodeGraph"]["connections"][0]["sourcePortName"], "Trigger")
        self.assertEqual(payload["eventNodeGraph"]["connections"][0]["targetPortName"], "Execute")
        self.assertEqual(payload["eventNodeGraph"]["nodes"][0]["inputDefaults"][0]["portName"], "Row")
        self.assertEqual(payload["eventNodeGraph"]["nodes"][0]["trigger_PortName"], "On Complete")

    def test_travel_buff_source_matching(self) -> None:
        fresh = {
            "name": "Call to Arms",
            "desc": "Interval 30s -> 10s",
            "source": {"name": "", "desc": "撒豆成兵：\r\n间隔从30秒降至10秒"},
        }
        stale = {
            "name": "Overkill",
            "desc": "Old desc",
            "source": {"name": "", "desc": "旧描述：伤害×2"},
        }
        self.assertTrue(
            bmt._travel_buff_source_matches(
                {"desc": "撒豆成兵：\n间隔从30秒降至10秒 "}, fresh
            )
        )
        self.assertFalse(
            bmt._travel_buff_source_matches(
                {"desc": "新描述：伤害×3"}, stale
            )
        )
        self.assertFalse(
            bmt._travel_buff_source_matches(
                {"desc": "任意"}, {"name": "NoSource", "desc": "Test"}
            )
        )

    def test_english_fallback_merge_and_read(self) -> None:
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp) / "localization"
            en_strings = root / "en" / "Strings" / "core"
            fa_strings = root / "fa" / "Strings" / "core"
            en_almanac = root / "en" / "Almanac"
            fa_almanac = root / "fa" / "Almanac"
            for d in (en_strings, fa_strings, en_almanac, fa_almanac):
                d.mkdir(parents=True, exist_ok=True)

            (en_strings / "translation_strings.json").write_text(
                '{"开始": "Start", "设置": "Settings"}', encoding="utf-8"
            )
            (fa_strings / "translation_strings.json").write_text(
                '{"开始": "شروع", "设置": ""}', encoding="utf-8"
            )
            (en_almanac / "LawnStringsTranslate.json").write_text(
                '{"plants": [{"seedType": 0, "name": "Peashooter", "info": "Shoots peas"}]}',
                encoding="utf-8",
            )
            (fa_almanac / "LawnStringsTranslate.json").write_text(
                '{"plants": [{"seedType": 0, "name": "نخودفرنگی", "info": ""}]}',
                encoding="utf-8",
            )

            self.assertEqual(resolve_english_base_dir(root / "fa" / "Strings"), root / "en" / "Strings")
            self.assertIsNone(resolve_english_base_dir(root / "en" / "Strings"))

            merged_strings = read_json_with_english_fallback(root / "fa" / "Strings", "translation_strings.json")
            self.assertEqual(merged_strings, {"开始": "شروع", "设置": "Settings"})

            merged_almanac = read_json_with_english_fallback(fa_almanac, "LawnStringsTranslate.json")
            self.assertEqual(
                merged_almanac["plants"][0],
                {"seedType": 0, "name": "نخودفرنگی", "info": "Shoots peas"},
            )

            nested = merge_with_english_fallback(
                {"section": {"0": {"name": "Buff A", "desc": "English desc"}}},
                {"section": {"0": {"name": "باف الف", "desc": ""}}},
            )
            self.assertEqual(nested["section"]["0"], {"name": "باف الف", "desc": "English desc"})

            # Categorized subdir (Strings/core) must take precedence over stale flat Strings/ file
            stale_flat = root / "fa" / "Strings" / "translation_strings.json"
            stale_flat.write_text('{"开始": "OLD"}', encoding="utf-8")
            self.assertEqual(
                resolve_data_file(root / "fa" / "Strings", "translation_strings.json"),
                fa_strings / "translation_strings.json",
            )

    def test_resolve_locale_font_prefers_custom_ttf(self) -> None:
        with tempfile.TemporaryDirectory() as tmp:
            fa_dir = Path(tmp) / "localization" / "fa"
            fonts = fa_dir / "Fonts"
            fonts.mkdir(parents=True)
            (fonts / "English.ttf").write_bytes(b"en")
            (fonts / "Vazirmatn.ttf").write_bytes(b"fa")
            (fa_dir / "locale.json").write_text('{"code":"fa","font":"Fonts/English.ttf"}', encoding="utf-8")
            self.assertEqual(resolve_locale_font(fa_dir).name, "Vazirmatn.ttf")

    def test_rtl_shaping_and_tag_preservation(self) -> None:
        # Pure ASCII/Latin passes through unchanged
        self.assertEqual(shape_rtl_for_unity("Peashooter 20/1.5s"), "Peashooter 20/1.5s")

        # Persian text shapes joined letters into Presentation Forms, keeps isolated base
        # codepoints intact, and reorders visually LTR
        shaped = shape_rtl_for_unity("نخود")
        self.assertNotEqual(shaped, "نخود")
        self.assertEqual(shaped[0], "\u062F")  # isolated 'د' uses base codepoint
        self.assertTrue(all(("\uFB50" <= ch <= "\uFEFF") or ("\u0600" <= ch <= "\u06FF") for ch in shaped))

        # Lam-Alef ligature (trailing isolated 'م' preserves base codepoint)
        self.assertEqual(reshape_arabic_text("سلام"), "\uFEB3\uFEFC\u0645")

        # Rich-text tags stay balanced (<open> before </close>) and {0} stays intact
        tagged = shape_rtl_for_unity("<color=#F87171>آسیب:</color> {0}")
        self.assertIn("{0}", tagged)
        self.assertLess(tagged.index("<color=#F87171>"), tagged.index("</color>"))

        # <align=right> and multi-line <size=36>...</size> stay at line boundaries
        multi = shape_rtl_for_unity("<size=36><align=right><color=black>آسیب:</color>\n<color=black>محدوده:</color></size>")
        l1, l2 = multi.split("\n")
        self.assertTrue(l1.startswith("<size=36><align=right>"))
        self.assertTrue(l2.endswith("</size>"))


class TestAllScriptsCompile(unittest.TestCase):
    def test_all_python_files_compile_cleanly(self) -> None:
        py_files = sorted(SCRIPTS_DIR.rglob("*.py"))
        self.assertGreaterEqual(len(py_files), 20)
        for py_file in py_files:
            with self.subTest(file=str(py_file.relative_to(REPO_ROOT))):
                py_compile.compile(str(py_file), doraise=True)


if __name__ == "__main__":
    unittest.main()
