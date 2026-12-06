#!/usr/bin/env python3
"""Build PC English translation for PvZ Fusion 4.2.

Rebuilds:
1. IL2CPP string literal metadata (global-metadata.dat)
2. Unity data bundle (data.unity3d) including TextAssets, serialized UI, textures, and font
"""

from __future__ import annotations

import argparse
import shutil
import subprocess
import sys
import time
from pathlib import Path

if str(Path(__file__).resolve().parent) not in sys.path:
    sys.path.insert(0, str(Path(__file__).resolve().parent))

from lib.common import (  # noqa: E402
    DEFAULT_GAME_VERSION,
    DEFAULT_LOCALE,
    configure_utf8_stdio,
    extract_version_tag,
    get_locale_dir,
    version_to_slug,
)

configure_utf8_stdio()


def ensure_orig_backup(target: Path, orig: Path) -> None:
    if not orig.exists():
        if target.exists():
            shutil.copy2(target, orig)
            print(f"Created clean base backup: {orig}")
        else:
            raise FileNotFoundError(f"Neither {orig} nor {target} found.")


def build_pc(
    pc_dir: Path,
    data_dir: Path,
    output_dir: Path,
    skip_bundle: bool = False,
    skip_metadata: bool = False,
    variant: str | None = None,
    skip_strings: bool = False,
    skip_textures: bool = False,
    enhanced_textures: bool | None = None,
    enhanced_audio: bool | None = None,
    copy_artifacts: bool = False,
) -> int:
    use_enhanced_tex = (variant == "enhanced") if enhanced_textures is None else enhanced_textures
    use_enhanced_audio = (variant == "enhanced") if enhanced_audio is None else enhanced_audio
    display_variant = variant if variant is not None else ("enhanced" if (use_enhanced_tex or use_enhanced_audio) else "lite")
    run_metadata = (not skip_metadata) and (not skip_strings)

    start_time = time.time()
    version_tag = extract_version_tag(pc_dir.name, default=DEFAULT_GAME_VERSION)
    print("=" * 60)
    print(f"PvZ Fusion {version_tag} ({display_variant}) — PC Translation Builder")
    print("=" * 60)

    py_exe = sys.executable
    scripts_dir = Path(__file__).resolve().parent

    meta_target = pc_dir / "PlantsVsZombiesRH_Data/il2cpp_data/Metadata/global-metadata.dat"
    meta_orig = pc_dir / "PlantsVsZombiesRH_Data/il2cpp_data/Metadata/global-metadata.dat.orig"
    bundle_target = pc_dir / "PlantsVsZombiesRH_Data/data.unity3d"
    bundle_orig = pc_dir / "PlantsVsZombiesRH_Data/data.unity3d.orig"
    res_target = pc_dir / "PlantsVsZombiesRH_Data/resources.resource"
    res_orig = pc_dir / "PlantsVsZombiesRH_Data/resources.resource.orig"

    ensure_orig_backup(meta_target, meta_orig)
    ensure_orig_backup(bundle_target, bundle_orig)
    if use_enhanced_audio and res_target.exists():
        ensure_orig_backup(res_target, res_orig)

    output_dir.mkdir(parents=True, exist_ok=True)
    meta_report = output_dir / "metadata-report.json"
    bundle_report = output_dir / "bundle-report.json"

    if run_metadata:
        print("\n[1/2] Building PC global-metadata.dat...")
        cmd_meta = [
            py_exe,
            str(scripts_dir / "build_metadata_translation.py"),
            "--base", str(meta_orig),
            "--strings-dir", str(data_dir / "Strings"),
            "--output", str(meta_target),
            "--report", str(meta_report),
        ]
        res = subprocess.run(cmd_meta)
        if res.returncode != 0:
            print(f"ERROR: Metadata build failed with code {res.returncode}", file=sys.stderr)
            return res.returncode
        if copy_artifacts:
            shutil.copy2(meta_target, output_dir / "global-metadata.dat")
        print(f"-> Metadata built successfully: {meta_target}")
    else:
        print("\n[1/2] Skipping metadata build")

    if not skip_bundle:
        print("\n[2/2] Building PC data.unity3d...")
        cmd_bundle = [
            py_exe,
            str(scripts_dir / "build_bundle.py"),
            "--base-bundle", str(bundle_orig),
            "--data-dir", str(data_dir),
            "--output", str(bundle_target),
            "--report", str(bundle_report),
            "--platform", "pc",
            "--packer", "lz4",
        ]
        if skip_strings:
            cmd_bundle.append("--skip-strings")
        if skip_textures:
            cmd_bundle.append("--skip-textures")
        if use_enhanced_tex:
            cmd_bundle.append("--enhanced-textures")
        if use_enhanced_audio:
            cmd_bundle.append("--enhanced-audio")
            if res_orig.exists():
                cmd_bundle.extend(["--base-resources", str(res_orig), "--output-resources", str(res_target)])
        res = subprocess.run(cmd_bundle)
        if res.returncode != 0:
            print(f"ERROR: Bundle build failed with code {res.returncode}", file=sys.stderr)
            return res.returncode
        if copy_artifacts:
            shutil.copy2(bundle_target, output_dir / "data.unity3d")
            if use_enhanced_audio and res_target.exists():
                shutil.copy2(res_target, output_dir / "resources.resource")
        print(f"-> Bundle built successfully: {bundle_target}")
    else:
        print("\n[2/2] Skipping bundle build (--skip-bundle)")

    elapsed = round(time.time() - start_time, 2)
    print("\n" + "=" * 60)
    print(f"PC Build Complete in {elapsed}s!")
    print(f"PC Game Location: {pc_dir / 'PlantsVsZombiesRH.exe'}")
    if copy_artifacts:
        print(f"Artifacts Saved to: {output_dir}")
    else:
        print(f"Reports Saved to: {output_dir} (use --copy-artifacts to also copy patched game files)")
    print("=" * 60)
    return 0


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument(
        "--pc-dir",
        type=Path,
        default=Path(f"build/PC_PVZ-Fusion-{DEFAULT_GAME_VERSION}"),
        help=f"Path to PC game folder (default: build/PC_PVZ-Fusion-{DEFAULT_GAME_VERSION})",
    )
    parser.add_argument(
        "--locale",
        default=DEFAULT_LOCALE,
        help=f"Locale folder under localization/ (default: {DEFAULT_LOCALE})",
    )
    parser.add_argument(
        "--data-dir",
        type=Path,
        default=None,
        help="Path to locale directory (default: localization/<locale>)",
    )
    parser.add_argument(
        "--output-dir",
        type=Path,
        default=None,
        help="Path to output release artifacts directory (default: build/pc-<version> or build/patched_files)",
    )
    parser.add_argument("--skip-bundle", action="store_true", help="Skip rebuilding data.unity3d")
    parser.add_argument("--skip-metadata", action="store_true", help="Skip rebuilding global-metadata.dat")
    parser.add_argument("--skip-strings", action="store_true", help="Skip strings, metadata, and fonts")
    parser.add_argument("--skip-textures", action="store_true", help="Skip base localized textures")
    parser.add_argument("--enhanced-textures", action="store_true", help="Include enhanced Almanac textures")
    parser.add_argument("--enhanced-audio", action="store_true", help="Include enhanced audio tracks")
    parser.add_argument(
        "--copy-artifacts",
        action="store_true",
        help="Also copy patched game files into the artifact output directory (disabled by default)",
    )
    parser.add_argument(
        "--variant",
        choices=("lite", "enhanced"),
        default=None,
        help="Deprecated: use --enhanced-textures and --enhanced-audio instead",
    )

    args = parser.parse_args()
    data_dir = args.data_dir if args.data_dir is not None else get_locale_dir(args.locale)
    is_enhanced = (args.variant == "enhanced") or args.enhanced_textures or args.enhanced_audio
    output_dir = args.output_dir
    if output_dir is None:
        ver_tag = extract_version_tag(args.pc_dir.name)
        suffix = "-enhanced" if is_enhanced else ""
        output_dir = (
            Path(f"build/pc-{version_to_slug(ver_tag)}{suffix}")
            if ver_tag
            else Path(f"build/patched_files{suffix}")
        )
    return build_pc(
        pc_dir=args.pc_dir,
        data_dir=data_dir,
        output_dir=output_dir,
        skip_bundle=args.skip_bundle,
        skip_metadata=args.skip_metadata,
        variant=args.variant,
        skip_strings=args.skip_strings,
        skip_textures=args.skip_textures,
        enhanced_textures=True if args.enhanced_textures else None,
        enhanced_audio=True if args.enhanced_audio else None,
        copy_artifacts=args.copy_artifacts or (args.output_dir is not None),
    )


if __name__ == "__main__":
    sys.exit(main())
