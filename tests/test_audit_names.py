"""Unit tests for scripts/tools/audit_names.py."""

from __future__ import annotations

import json
import sys
import tempfile
import unittest
from pathlib import Path

REPO_ROOT = Path(__file__).resolve().parent.parent
SCRIPTS_DIR = REPO_ROOT / "scripts"
if str(SCRIPTS_DIR) not in sys.path:
    sys.path.insert(0, str(SCRIPTS_DIR))

from tools import audit_names  # noqa: E402


def _write_json(path: Path, data: object, indent: int = 2) -> None:
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(json.dumps(data, ensure_ascii=False, indent=indent) + "\n", encoding="utf-8")


def _make_fixture_locale(
    root: Path,
    locale: str,
    plants: list[dict],
    zombies: list[dict],
    strings: dict[str, str],
    overrides: dict | None = None,
) -> Path:
    loc_dir = root / locale
    _write_json(loc_dir / "Almanac" / "LawnStringsTranslate.json", {"plants": plants})
    _write_json(loc_dir / "Almanac" / "ZombieStringsTranslate.json", {"zombies": zombies})
    _write_json(loc_dir / "Strings" / "core" / "translation_strings.json", strings)
    if overrides is not None:
        _write_json(loc_dir / "Strings" / "config" / "glossary_overrides.json", overrides)
    return loc_dir


class TestAuditNames(unittest.TestCase):
    def _base_almanac(self) -> tuple[list[dict], list[dict]]:
        plants = [
            {
                "seedType": 903,
                "name": "Cherrizilla",
                "source": {"name": "究极樱桃战神"},
            },
            {
                "seedType": 999,
                "name": "Cherry Warlord",
                "source": {"name": "樱桃战神"},
            },
            {
                "seedType": 3,
                "name": "Nut",
                "source": {"name": "坚果"},
            },
        ]
        zombies = [
            {
                "theZombieType": 135,
                "name": "Zombizilla",
                "source": {"name": "樱桃战神僵尸"},
            },
            {
                "theZombieType": 0,
                "name": "Zombie",
                "source": {"name": "僵尸"},
            },
        ]
        return plants, zombies

    def test_cited_cherrizilla_examples_and_longest_match_zombie_collision(self) -> None:
        plants, zombies = self._base_almanac()
        strings = {
            "究极樱桃战神": "Cherrizilla",
            "发现究极樱桃战神": "Discover Ultimate Cherry Warlord",
            "对局开始时，在第7列放置究极樱桃战神，但他回血效率只有1%": (
                "At match start, places an Ultimate Cherry Warlord on column 7, "
                "but its healing efficiency is only 1%"
            ),
            "樱桃战神僵尸": "Zombizilla",
        }
        overrides = {
            "aliases": {
                "plant:903": ["Ultimate Cherry Warlord", "Cherry war lord"],
            }
        }
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            _make_fixture_locale(root, "en", plants, zombies, strings, overrides)
            report = audit_names.audit_locale(
                "en",
                localization_dir=root,
                max_freq_pct=100.0,
                deterministic=True,
            )

            self.assertTrue(report["almanac_ids_stable"])
            self.assertEqual(report["generated_at"], "")

            by_key = {(f["key"], f["entity_id"]): f for f in report["findings"]}
            # Canonical line must pass cleanly.
            self.assertNotIn(("究极樱桃战神", "plant:903"), by_key)
            # 樱桃战神僵尸 must NOT trigger 樱桃战神 or 究极樱桃战神.
            self.assertNotIn(("樱桃战神僵尸", "plant:999"), by_key)
            self.assertNotIn(("樱桃战神僵尸", "plant:903"), by_key)
            self.assertNotIn(("樱桃战神僵尸", "zombie:135"), by_key)

            # Verify both drift lines are high-confidence alias_found.
            f1 = by_key[("发现究极樱桃战神", "plant:903")]
            self.assertEqual(f1["kind"], "alias_found")
            self.assertEqual(f1["confidence"], "high")
            self.assertEqual(f1["found_text"], "Ultimate Cherry Warlord")
            self.assertEqual(f1["suggested_value"], "Discover Cherrizilla")

            f2 = by_key[("对局开始时，在第7列放置究极樱桃战神，但他回血效率只有1%", "plant:903")]
            self.assertEqual(f2["kind"], "alias_found")
            self.assertEqual(f2["confidence"], "high")
            # Verifies a/an correction: "an Ultimate Cherry Warlord" -> "a Cherrizilla"
            self.assertEqual(
                f2["suggested_value"],
                "At match start, places a Cherrizilla on column 7, but its healing efficiency is only 1%",
            )

            # string_terms should only map 樱桃战神僵尸 -> zombie:135
            terms_by_key = {t["key"]: t["entity_ids"] for t in report["string_terms"]}
            self.assertEqual(terms_by_key["樱桃战神僵尸"], ["zombie:135"])

    def test_tag_wrapped_and_tag_split_names(self) -> None:
        plants, zombies = self._base_almanac()
        strings = {
            "解锁究极樱桃战神": "Unlock <color=red>Ultimate Cherry Warlord</color>!",
            "获得究极樱桃战神": "Gain <color=red>Ultimate Cherry</color> Warlord!",
        }
        overrides = {"aliases": {"plant:903": ["Ultimate Cherry Warlord"]}}
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            _make_fixture_locale(root, "en", plants, zombies, strings, overrides)
            report = audit_names.audit_locale("en", localization_dir=root, max_freq_pct=100.0)
            by_key = {f["key"]: f for f in report["findings"]}

            wrapped = by_key["解锁究极樱桃战神"]
            self.assertEqual(wrapped["found_text"], "Ultimate Cherry Warlord")
            self.assertEqual(
                wrapped["original_value"][wrapped["span"]["start"] : wrapped["span"]["end"]],
                "Ultimate Cherry Warlord",
            )
            self.assertEqual(wrapped["suggested_value"], "Unlock <color=red>Cherrizilla</color>!")

            split = by_key["获得究极樱桃战神"]
            self.assertEqual(split["confidence"], "high")
            self.assertIsNone(split["suggested_value"])
            self.assertIn("split by tag", split["reason"])

    def test_persian_attached_suffix(self) -> None:
        plants = [
            {"seedType": 903, "name": "چریزیلا", "source": {"name": "究极樱桃战神"}},
        ]
        strings = {
            "究极樱桃战神1": "پنج چریزیلاها را ارسال کنید",
            "究极樱桃战神2": "پنج چریزیلا\u200cها را ارسال کنید",
        }
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            _make_fixture_locale(root, "fa", plants, [], strings)
            report = audit_names.audit_locale("fa", localization_dir=root, max_freq_pct=100.0)
            self.assertEqual(report["findings"], [])

    def test_rename_detection_against_snapshot(self) -> None:
        plants, zombies = self._base_almanac()
        strings = {
            "发现究极樱桃战神": "Discover Old Cherrizilla Name",
        }
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            _make_fixture_locale(root, "en", plants, zombies, strings)
            snap_path = root / "prev_snapshot.json"
            _write_json(
                snap_path,
                {
                    "schema_version": "1.0",
                    "locale": "en",
                    "entities": [
                        {"id": "plant:903", "zh": "究极樱桃战神", "canonical": "Old Cherrizilla Name", "kind": "plant"},
                        {"id": "zombie:999", "zh": "已移除僵尸", "canonical": "Removed Zombie", "kind": "zombie"},
                    ],
                },
            )
            report = audit_names.audit_locale(
                "en",
                localization_dir=root,
                compare_to=str(snap_path),
                max_freq_pct=100.0,
            )
            rd = report["rename_diff"]
            self.assertIsNotNone(rd)
            self.assertEqual(len(rd["renamed"]), 1)
            self.assertEqual(rd["renamed"][0]["old_canonical"], "Old Cherrizilla Name")
            self.assertEqual(rd["renamed"][0]["new_canonical"], "Cherrizilla")
            self.assertEqual([x["id"] for x in rd["removed"]], ["zombie:999"])
            self.assertTrue(any(f["kind"] == "alias_found" and f["confidence"] == "high" for f in report["findings"]))

    def test_fix_is_idempotent_and_preserves_formatting(self) -> None:
        plants, zombies = self._base_almanac()
        strings = {
            "发现究极樱桃战神": "Discover Ultimate Cherry Warlord",
            "究极樱桃战神": "Cherrizilla",
        }
        overrides = {"aliases": {"plant:903": ["Ultimate Cherry Warlord"]}}
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            loc_dir = _make_fixture_locale(root, "en", plants, zombies, strings, overrides)
            report1 = audit_names.audit_locale("en", localization_dir=root, max_freq_pct=100.0)
            changed1, diff1 = audit_names.apply_fixes(report1, localization_dir=root, write_in_place=True)
            self.assertEqual(changed1, 1)
            self.assertIn("-  \"发现究极樱桃战神\": \"Discover Ultimate Cherry Warlord\"", diff1)

            # Key order preserved
            updated = json.loads((loc_dir / "Strings" / "core" / "translation_strings.json").read_text("utf-8"))
            self.assertEqual(list(updated.keys()), ["发现究极樱桃战神", "究极樱桃战神"])
            self.assertEqual(updated["发现究极樱桃战神"], "Discover Cherrizilla")

            # Second run changes nothing
            report2 = audit_names.audit_locale("en", localization_dir=root, max_freq_pct=100.0)
            changed2, diff2 = audit_names.apply_fixes(report2, localization_dir=root, write_in_place=True)
            self.assertEqual(changed2, 0)
            self.assertEqual(diff2, "")

    def test_baseline_add_and_case_mismatch(self) -> None:
        plants, zombies = self._base_almanac()
        strings = {
            "发现究极樱桃战神": "Discover cherrizilla",
        }
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            loc_dir = _make_fixture_locale(root, "en", plants, zombies, strings)
            b_path = loc_dir / "Strings" / "config" / "known_ok.json"
            self.assertTrue(
                audit_names.baseline_add(b_path, "Strings/core/translation_strings.json", "发现究极樱桃战神", "plant:903", "ok")
            )
            self.assertFalse(
                audit_names.baseline_add(b_path, "Strings/core/translation_strings.json", "发现究极樱桃战神", "plant:903", "ok")
            )
            report = audit_names.audit_locale("en", localization_dir=root, max_freq_pct=100.0)
            self.assertEqual(len(report["findings"]), 1)
            f = report["findings"][0]
            self.assertEqual(f["kind"], "case_mismatch")
            self.assertEqual(f["confidence"], "info")
            self.assertTrue(f["in_baseline"])

    def test_reusable_glossary_helper(self) -> None:
        plants, zombies = self._base_almanac()
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            loc_dir = _make_fixture_locale(root, "en", plants, zombies, {})
            gmap = audit_names.get_zh_to_canonical_map(loc_dir)
            self.assertEqual(gmap["究极樱桃战神"], "Cherrizilla")
            self.assertEqual(gmap["樱桃战神僵尸"], "Zombizilla")
            # Short ZH names excluded by default
            self.assertNotIn("僵尸", gmap)
            self.assertNotIn("坚果", gmap)


if __name__ == "__main__":
    unittest.main()
