#!/usr/bin/env python3
"""Package BepInEx Harmony Compatibility Fix into a standalone distribution zip."""

from __future__ import annotations

import argparse
import os
import shutil
import sys
import zipfile
from pathlib import Path

if str(Path(__file__).resolve().parent) not in sys.path:
    sys.path.insert(0, str(Path(__file__).resolve().parent))

from lib.common import DEFAULT_GAME_VERSION, configure_utf8_stdio  # noqa: E402

configure_utf8_stdio()


def create_harmony_fix_zip(
    harmony_dll: Path,
    compat_dll: Path | None = None,
    version: str = DEFAULT_GAME_VERSION,
    output_zip: Path | None = None,
) -> Path:
    if not harmony_dll.is_file():
        raise FileNotFoundError(
            f"0Harmony.dll not found at {harmony_dll}. "
            "Pass --harmony-dll or set PVZ_MODDED_DIR."
        )

    pkg_dir = Path("build/bepinex_harmony_fix")
    if pkg_dir.exists():
        shutil.rmtree(pkg_dir)
    pkg_dir.mkdir(parents=True, exist_ok=True)

    core_dir = pkg_dir / "BepInEx" / "core"
    plugins_dir = pkg_dir / "BepInEx" / "plugins"
    core_dir.mkdir(parents=True, exist_ok=True)
    plugins_dir.mkdir(parents=True, exist_ok=True)

    patch_script = Path(__file__).resolve().parent / "patch_bepinex_harmony.py"

    shutil.copy2(harmony_dll, core_dir / "0Harmony.dll")
    if compat_dll is not None and compat_dll.is_file():
        shutil.copy2(compat_dll, plugins_dir / "Fusion.Android.Compatibility.dll")
    shutil.copy2(patch_script, pkg_dir / "patch_bepinex_harmony.py")

    readme_content = f"""========================================================================
 Plants vs. Zombies: Fusion {version} - BepInEx Mod Compatibility Fix
========================================================================

WHY IS THIS NEEDED?
In PvZ Fusion 4.0+, internal placement check methods were refactored
(e.g., CreatePlant.MixBombCheck was moved to PlaceRule.MixBombRule.Check).
Many community mods created for earlier versions (such as BigSuperGatling,
BloodMoonPhantomCabbage, PVZCustomization, MoonlightNightGodCabbage, etc.)
still attempt to patch CreatePlant.MixBombCheck without a Prepare() guard.
Standard HarmonyX throws a fatal ArgumentException when a target method is
missing, causing BepInEx to abort loading the entire mod.

WHAT DOES THIS FIX DO?
1. Patched 0Harmony.dll:
   Gracefully skips missing patch target methods instead of crashing plugin
   loading. All working patches (attacks, almanac, visual effects, buffs)
   continue running smoothly.
2. Fusion.Android.Compatibility.dll:
   Supplies a missing compatibility bridge for mods ported from Android.

HOW TO INSTALL:
Option A (Easiest - Drag & Drop):
  Extract the contents of this zip directly into your modded game folder
  (where PlantsVsZombiesRH.exe is located), overwriting when prompted.
  (It replaces BepInEx/core/0Harmony.dll).

Option B (Using the Python Patcher Script):
  Run `python patch_bepinex_harmony.py "path/to/BepInEx/core/0Harmony.dll"`
========================================================================
"""
    (pkg_dir / "README.txt").write_text(readme_content, encoding="utf-8")

    zip_out = output_zip or Path(f"build/BepInEx-Harmony-Fix-v{version}.zip")
    zip_out.parent.mkdir(parents=True, exist_ok=True)
    with zipfile.ZipFile(zip_out, "w", zipfile.ZIP_DEFLATED, compresslevel=9) as zf:
        for root, _dirs, files in os.walk(pkg_dir):
            for fname in sorted(files):
                fp = Path(root) / fname
                arc = fp.relative_to(pkg_dir).as_posix()
                zf.write(fp, arc)
                print(f"  + {arc} ({fp.stat().st_size} bytes)")

    print(f"\nCreated {zip_out} ({zip_out.stat().st_size / 1024:.1f} KB)")
    return zip_out


def main() -> int:
    modded_base = Path(os.environ.get("PVZ_MODDED_DIR", "build/modded"))
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument(
        "--harmony-dll",
        type=Path,
        default=modded_base / "BepInEx" / "core" / "0Harmony.dll",
        help="Path to patched 0Harmony.dll (or set PVZ_MODDED_DIR)",
    )
    parser.add_argument(
        "--compat-dll",
        type=Path,
        default=modded_base / "BepInEx" / "plugins" / "Fusion.Android.Compatibility.dll",
        help="Optional path to Fusion.Android.Compatibility.dll",
    )
    parser.add_argument(
        "--version",
        default=DEFAULT_GAME_VERSION,
        help=f"Target PvZ Fusion version label (default: {DEFAULT_GAME_VERSION})",
    )
    parser.add_argument(
        "--output",
        type=Path,
        default=None,
        help=f"Output ZIP path (default: build/BepInEx-Harmony-Fix-v{DEFAULT_GAME_VERSION}.zip)",
    )
    args = parser.parse_args()
    create_harmony_fix_zip(
        harmony_dll=args.harmony_dll,
        compat_dll=args.compat_dll,
        version=args.version,
        output_zip=args.output,
    )
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
