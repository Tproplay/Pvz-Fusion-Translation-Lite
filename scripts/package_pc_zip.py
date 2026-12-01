#!/usr/bin/env python3
"""Package PC translated game files into PvZ-Fusion-<version>-English-PC.zip."""

from __future__ import annotations

import argparse
import os
import sys
import time
import zipfile
from pathlib import Path

if str(Path(__file__).resolve().parent) not in sys.path:
    sys.path.insert(0, str(Path(__file__).resolve().parent))

from lib.common import DEFAULT_GAME_VERSION, configure_utf8_stdio, extract_version_tag  # noqa: E402

configure_utf8_stdio()

EXCLUDED_SUFFIXES = (".orig", ".tmp", ".bak")


def detect_default_pc_dir() -> Path:
    """Detect the newest build/PC_PVZ-Fusion-* folder, defaulting to v4.2."""
    for version in (DEFAULT_GAME_VERSION, "4.1", "4.0.5"):
        candidate = Path(f"build/PC_PVZ-Fusion-{version}")
        if candidate.is_dir():
            return candidate
    return Path(f"build/PC_PVZ-Fusion-{DEFAULT_GAME_VERSION}")


def package_pc_zip(pc_dir: Path, output_zip: Path) -> Path:
    if not pc_dir.is_dir():
        raise FileNotFoundError(f"PC build directory not found: {pc_dir}")

    start = time.time()
    print(f"Creating {output_zip} from {pc_dir}...")
    output_zip.parent.mkdir(parents=True, exist_ok=True)
    temp_zip = output_zip.with_suffix(".tmp.zip")

    count = 0
    total_uncompressed = 0
    try:
        with zipfile.ZipFile(temp_zip, "w", compression=zipfile.ZIP_DEFLATED, compresslevel=6) as zf:
            for root, _dirs, files in os.walk(pc_dir):
                for file_name in sorted(files):
                    if file_name.endswith(EXCLUDED_SUFFIXES):
                        continue
                    file_path = Path(root) / file_name
                    arcname = file_path.relative_to(pc_dir).as_posix()
                    zf.write(file_path, arcname)
                    size = file_path.stat().st_size
                    total_uncompressed += size
                    count += 1
                    print(f"  + {arcname} ({size / (1024 * 1024):.2f} MB)")
        temp_zip.replace(output_zip)
    finally:
        if temp_zip.exists():
            temp_zip.unlink()

    compressed_size = output_zip.stat().st_size
    duration = time.time() - start
    print(f"\nCreated {output_zip.name} with {count} files in {duration:.1f}s.")
    print(
        f"Uncompressed: {total_uncompressed / (1024 * 1024):.2f} MB -> "
        f"Compressed: {compressed_size / (1024 * 1024):.2f} MB"
    )
    return output_zip


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument(
        "--pc-dir",
        type=Path,
        default=None,
        help=f"PC build folder to zip (default: auto-detect, e.g. build/PC_PVZ-Fusion-{DEFAULT_GAME_VERSION})",
    )
    parser.add_argument(
        "--output",
        type=Path,
        default=None,
        help="Destination ZIP path (default: build/PvZ-Fusion-<version>-English-PC.zip)",
    )
    args = parser.parse_args()

    pc_dir = args.pc_dir or detect_default_pc_dir()
    version_tag = extract_version_tag(pc_dir.name, default=DEFAULT_GAME_VERSION)
    output_zip = args.output or Path(f"build/PvZ-Fusion-{version_tag}-English-PC.zip")
    package_pc_zip(pc_dir, output_zip)
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
