#!/usr/bin/env python3
"""Build Android English translation release for PvZ Fusion 4.2.

Pipeline:
1. Android Metadata: global-metadata.dat (aligned with Android base)
2. Android Unity Bundle: data.unity3d (mobile size tags, textures, font)
3. Package Unsigned APK: package_apk_payload.py
4. Sign APK: uber-apk-signer.jar (zipalign + v1/v2/v3 signing)
"""

from __future__ import annotations

import argparse
import shutil
import subprocess
import sys
import time
import zipfile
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


def run_command(cmd: list[str], desc: str) -> None:
    print(f"\n--> {desc}...")
    res = subprocess.run(cmd)
    if res.returncode != 0:
        raise RuntimeError(f"{desc} failed with exit code {res.returncode}")


def build_android(
    data_dir: Path,
    base_apk: Path,
    output_dir: Path,
    tools_dir: Path,
    variant: str = "lite",
) -> int:
    total_start = time.time()
    version_tag = extract_version_tag(base_apk.name, default="custom") or "custom"
    version_slug = version_to_slug(version_tag)
    variant_suffix = f"-{variant}" if variant != "lite" else ""

    print("=" * 70)
    print(f"PvZ Fusion {version_tag} ({variant}) — Android Translation Release Builder")
    print("=" * 70)

    py_exe = sys.executable
    scripts_dir = Path(__file__).resolve().parent

    android_output = output_dir / f"android-{version_slug}{variant_suffix}"
    android_output.mkdir(parents=True, exist_ok=True)

    meta_orig = android_output / "global-metadata.dat.orig"
    bundle_orig = android_output / "base-data.unity3d"
    res_orig = android_output / "base-resources.resource"

    need_res = variant == "enhanced"
    if not meta_orig.exists() or not bundle_orig.exists() or (need_res and not res_orig.exists()):
        if not base_apk.exists():
            raise FileNotFoundError(f"Base APK not found at {base_apk}")
        print(f"Extracting base data files from {base_apk}...")
        with zipfile.ZipFile(base_apk, "r") as zf:
            if not meta_orig.exists():
                meta_orig.write_bytes(zf.read("assets/bin/Data/Managed/Metadata/global-metadata.dat"))
                print(f"Extracted {meta_orig}")
            if not bundle_orig.exists():
                bundle_orig.write_bytes(zf.read("assets/bin/Data/data.unity3d"))
                print(f"Extracted {bundle_orig}")
            if need_res and not res_orig.exists():
                res_orig.write_bytes(zf.read("assets/bin/Data/resources.resource"))
                print(f"Extracted {res_orig}")

    # 1. Android Metadata
    meta_target = android_output / "global-metadata.dat"
    meta_report = android_output / "metadata-report.json"
    run_command(
        [
            py_exe,
            str(scripts_dir / "build_metadata_translation.py"),
            "--base", str(meta_orig),
            "--strings-dir", str(data_dir / "Strings"),
            "--output", str(meta_target),
            "--report", str(meta_report),
        ],
        "Building Android global-metadata.dat",
    )

    # 2. Android Unity Bundle
    bundle_target = android_output / "data.unity3d"
    bundle_report = android_output / "bundle-report.json"
    res_target = android_output / "resources.resource"
    cmd_bundle = [
        py_exe,
        str(scripts_dir / "build_bundle.py"),
        "--base-bundle", str(bundle_orig),
        "--data-dir", str(data_dir),
        "--output", str(bundle_target),
        "--report", str(bundle_report),
        "--platform", "android",
        "--variant", variant,
        "--packer", "lz4",
    ]
    if variant == "enhanced":
        cmd_bundle.extend(["--base-resources", str(res_orig), "--output-resources", str(res_target)])
    run_command(cmd_bundle, "Building Android data.unity3d")

    # 3. Package Unsigned APK
    unsigned_apk = android_output / f"unsigned-pvzrh{version_tag}.apk"
    pkg_report = android_output / "package-report.json"
    cmd_pkg = [
        py_exe,
        str(scripts_dir / "package_apk_payload.py"),
        "--base-apk", str(base_apk),
        "--data-bundle", str(bundle_target),
        "--metadata", str(meta_target),
        "--output", str(unsigned_apk),
        "--report", str(pkg_report),
    ]
    if variant == "enhanced" and res_target.exists():
        cmd_pkg.extend(["--resources", str(res_target)])
    run_command(cmd_pkg, "Packaging APK payload (data.unity3d + metadata)")

    # 4. Sign APK
    signer_jar = tools_dir / "uber-apk-signer.jar"
    if not signer_jar.exists():
        signer_jar = Path("temp/uber-apk-signer.jar")
    if not signer_jar.exists():
        raise FileNotFoundError(f"uber-apk-signer.jar not found in {tools_dir}")

    signed_dir = android_output / "signed"
    signed_dir.mkdir(parents=True, exist_ok=True)

    keystore_path = Path("docs/signing/pvz-fusion-release.keystore")
    cmd_sign = [
        "java", "-jar", str(signer_jar),
        "--apks", str(unsigned_apk),
        "--out", str(signed_dir),
    ]
    if keystore_path.exists():
        cmd_sign.extend(
            [
                "--ks", str(keystore_path),
                "--ksAlias", "androiddebugkey",
                "--ksPass", "android",
                "--ksKeyPass", "android",
            ]
        )

    run_command(cmd_sign, "Signing Android APK (v1, v2, v3)")

    # 5. Move and name final signed APK
    apk_suffix = "-Enhanced" if variant == "enhanced" else ""
    final_signed_path = android_output / f"PvZ-Fusion-{version_tag}-English{apk_suffix}-Android.apk"
    matched_apks = sorted(signed_dir.glob("*-aligned-*.apk"))
    if matched_apks:
        shutil.move(str(matched_apks[0]), str(final_signed_path))
        print(f"-> Signed APK ready: {final_signed_path}")
    else:
        raise RuntimeError(f"Could not locate signed APK in {signed_dir}")

    elapsed = round(time.time() - total_start, 2)
    print("\n" + "=" * 70)
    print(f"ANDROID BUILD COMPLETE in {elapsed}s!")
    print(f"Android APK: {final_signed_path}")
    print("=" * 70)
    return 0


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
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
        "--base-apk",
        type=Path,
        default=Path(f"build/pvzrh{DEFAULT_GAME_VERSION}.apk"),
        help=f"Path to clean official base Android APK (default: build/pvzrh{DEFAULT_GAME_VERSION}.apk)",
    )
    parser.add_argument(
        "--output-dir",
        type=Path,
        default=Path("build"),
        help="Base output build directory (default: build)",
    )
    parser.add_argument(
        "--tools-dir",
        type=Path,
        default=Path("build/tools"),
        help="Path to tools directory containing uber-apk-signer.jar (default: build/tools)",
    )
    parser.add_argument(
        "--variant",
        choices=("lite", "enhanced"),
        default="lite",
        help="Build variant: lite (English only) or enhanced (custom Almanac textures/audio)",
    )

    args = parser.parse_args()
    data_dir = args.data_dir if args.data_dir is not None else get_locale_dir(args.locale)
    try:
        return build_android(
            data_dir=data_dir,
            base_apk=args.base_apk,
            output_dir=args.output_dir,
            tools_dir=args.tools_dir,
            variant=args.variant,
        )
    except Exception as exc:
        print(f"Build failed: {exc}", file=sys.stderr)
        return 1


if __name__ == "__main__":
    sys.exit(main())
