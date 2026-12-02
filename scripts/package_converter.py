#!/usr/bin/env python3
"""Package the standalone PvZ Fusion Custom Level Converter ZIP for release.

Includes:
- convert_custom_level.py
- convert_level.bat
- eventnode_port_map.json
"""

from __future__ import annotations

import argparse
import sys
import zipfile
from pathlib import Path

if hasattr(sys.stdout, "reconfigure"):
    sys.stdout.reconfigure(encoding="utf-8")

REPO_ROOT = Path(__file__).resolve().parent.parent


def package_converter(output_zip: Path) -> Path:
    files = [
        (REPO_ROOT / "scripts" / "tools" / "convert_custom_level.py", "convert_custom_level.py"),
        (REPO_ROOT / "scripts" / "tools" / "convert_level.bat", "convert_level.bat"),
        (REPO_ROOT / "localization" / "en" / "Strings" / "eventnode_port_map.json", "eventnode_port_map.json"),
    ]
    for src, _ in files:
        if not src.is_file():
            raise FileNotFoundError(f"Missing required converter file: {src}")

    output_zip.parent.mkdir(parents=True, exist_ok=True)
    with zipfile.ZipFile(output_zip, "w", compression=zipfile.ZIP_DEFLATED) as zf:
        for src, arcname in files:
            zf.write(src, arcname=arcname)
            print(f"  + {arcname} ({src.stat().st_size:,} bytes)")

    print(f"Created {output_zip} ({output_zip.stat().st_size:,} bytes)")
    return output_zip


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument(
        "--output",
        type=Path,
        default=REPO_ROOT / "build" / "PvZ-Fusion-Custom-Level-Converter.zip",
        help="Output ZIP path (default: build/PvZ-Fusion-Custom-Level-Converter.zip)",
    )
    args = parser.parse_args()
    package_converter(args.output)
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
