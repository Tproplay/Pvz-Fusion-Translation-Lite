#!/usr/bin/env python3
"""Quick translation auditor for PvZ Fusion.

Checks:
1. Pending untranslated screenshots in translation-data/untranslated_screenshot/
2. Health and integrity of translation JSON files (valid JSON syntax, placeholder checks)
3. Build status: timestamp and CJK counts in the PC build

Usage:
    python scripts/tools/quick_audit.py
"""

from __future__ import annotations

import argparse
import json
import sys
from pathlib import Path

SCRIPTS_DIR = Path(__file__).resolve().parent.parent
if str(SCRIPTS_DIR) not in sys.path:
    sys.path.insert(0, str(SCRIPTS_DIR))

from lib.common import (  # noqa: E402
    CJK_RE,
    CSHARP_FORMAT_FIELD_RE as CSHARP_FORMAT_RE,
    DEFAULT_GAME_VERSION,
    configure_utf8_stdio,
    read_json,
)
from lib.il2cpp_metadata import read_metadata_literals  # noqa: E402

configure_utf8_stdio()

ROOT = SCRIPTS_DIR.parent
SCREENSHOTS_DIR = ROOT / "localization" / "untranslated_screenshot"
STRINGS_DIR = ROOT / "localization" / "en" / "Strings"


def _detect_pc_build_dir() -> Path:
    for version in (DEFAULT_GAME_VERSION, "4.1", "4.0.5"):
        candidate = ROOT / f"build/PC_PVZ-Fusion-{version}"
        if candidate.is_dir():
            return candidate
    return ROOT / f"build/PC_PVZ-Fusion-{DEFAULT_GAME_VERSION}"


PC_BUILD_DIR = _detect_pc_build_dir()


def audit_screenshots() -> list[Path]:
    if not SCREENSHOTS_DIR.is_dir():
        return []
    return sorted(
        list(SCREENSHOTS_DIR.rglob("*.png")) + list(SCREENSHOTS_DIR.rglob("*.jpg"))
    )


def audit_json_files(strings_dir: Path = STRINGS_DIR) -> dict:
    results = {}
    if not strings_dir.is_dir():
        return results
    for jf in sorted(strings_dir.glob("*.json")):
        try:
            data = read_json(jf)
            count = len(data) if isinstance(data, (dict, list)) else 0
            mismatches = 0
            if isinstance(data, dict) and "regex" not in jf.name:
                for k, v in data.items():
                    if isinstance(k, str) and isinstance(v, str):
                        if set(CSHARP_FORMAT_RE.findall(k)) != set(CSHARP_FORMAT_RE.findall(v)):
                            mismatches += 1
            results[jf.name] = {"count": count, "valid": True, "placeholder_mismatches": mismatches}
        except (OSError, json.JSONDecodeError) as exc:
            results[jf.name] = {"valid": False, "error": str(exc)}
    return results


def audit_build(pc_build_dir: Path = PC_BUILD_DIR) -> dict:
    meta_path = pc_build_dir / "PlantsVsZombiesRH_Data/il2cpp_data/Metadata/global-metadata.dat"
    bundle_path = pc_build_dir / "PlantsVsZombiesRH_Data/data.unity3d"
    res: dict[str, object] = {}
    if meta_path.is_file():
        literals = read_metadata_literals(meta_path)
        cjk_count = sum(1 for s in literals if CJK_RE.search(s))
        res["metadata"] = {"exists": True, "total_literals": len(literals), "cjk_literals": cjk_count}
    else:
        res["metadata"] = {"exists": False}

    if bundle_path.is_file():
        res["bundle"] = {"exists": True, "size_mb": round(bundle_path.stat().st_size / (1024 * 1024), 2)}
    else:
        res["bundle"] = {"exists": False}
    return res


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument(
        "--pc-dir",
        type=Path,
        default=PC_BUILD_DIR,
        help=f"PC build directory to inspect (default: {PC_BUILD_DIR})",
    )
    args = parser.parse_args()

    print("=" * 60)
    print("PvZ Fusion Translation — Quick Health & Status Audit")
    print("=" * 60)

    shots = audit_screenshots()
    print(f"\n[1] Pending Screenshots in translation-data/untranslated_screenshot/: {len(shots)}")
    for s in shots:
        print(f"  - {s.relative_to(SCREENSHOTS_DIR)}")
    if not shots:
        print("  (None — no pending screenshot work)")

    print("\n[2] Translation Dictionaries Integrity:")
    j_res = audit_json_files()
    all_ok = True
    for fname, info in j_res.items():
        if not info.get("valid"):
            print(f"  [FAIL] {fname}: {info.get('error')}")
            all_ok = False
        else:
            mismatches = info.get("placeholder_mismatches", 0)
            status = "OK" if mismatches == 0 else f"WARN ({mismatches} placeholder mismatches)"
            print(f"  [{status}] {fname}: {info['count']} entries")
    if all_ok:
        print("  All JSON files are structurally sound.")

    print("\n[3] Current PC Build Status:")
    b_res = audit_build(args.pc_dir)
    if b_res["metadata"]["exists"]:
        meta = b_res["metadata"]
        print(f"  global-metadata.dat: {meta['total_literals']} literals ({meta['cjk_literals']} CJK remaining)")
    else:
        print("  global-metadata.dat: NOT FOUND")

    if b_res["bundle"]["exists"]:
        print(f"  data.unity3d: {b_res['bundle']['size_mb']} MB")
    else:
        print("  data.unity3d: NOT FOUND")

    print("=" * 60)
    return 0


if __name__ == "__main__":
    sys.exit(main())
