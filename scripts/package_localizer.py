#!/usr/bin/env python3
"""Package PvzFusionLocalizer v2.0 Windows release ZIPs for GitHub Dev Tools.

Produces:
- build/PvzFusionLocalizer-v2.0-win-x64-standalone.zip (self-contained single-file)
- build/PvzFusionLocalizer-v2.0-win-x64-net10.zip (lightweight framework-dependent)
"""

from __future__ import annotations

import argparse
import hashlib
import json
import shutil
import subprocess
import sys
import zipfile
from datetime import datetime, timezone
from pathlib import Path

if hasattr(sys.stdout, "reconfigure"):
    sys.stdout.reconfigure(encoding="utf-8")

REPO_ROOT = Path(__file__).resolve().parent.parent
CSPROJ_PATH = REPO_ROOT / "tools" / "PvzFusionLocalizer" / "PvzFusionLocalizer.csproj"


def sha256_file(path: Path) -> str:
    h = hashlib.sha256()
    with path.open("rb") as f:
        for chunk in iter(lambda: f.read(1024 * 1024), b""):
            h.update(chunk)
    return h.hexdigest()


def run_publish(out_dir: Path, self_contained: bool) -> None:
    if out_dir.exists():
        shutil.rmtree(out_dir)
    out_dir.mkdir(parents=True, exist_ok=True)

    cmd = [
        "dotnet",
        "publish",
        str(CSPROJ_PATH),
        "-c",
        "Release",
        "-r",
        "win-x64",
        "-o",
        str(out_dir),
    ]
    if self_contained:
        cmd.extend([
            "--self-contained",
            "true",
            "-p:PublishSingleFile=true",
            "-p:IncludeNativeLibrariesForSelfExtract=true",
            "-p:DebugType=none",
            "-p:DebugSymbols=false",
        ])
    else:
        cmd.extend([
            "--self-contained",
            "false",
            "-p:DebugType=none",
            "-p:DebugSymbols=false",
        ])

    print("Running:", " ".join(cmd))
    res = subprocess.run(cmd, cwd=REPO_ROOT)
    if res.returncode != 0:
        raise RuntimeError(f"dotnet publish failed with exit code {res.returncode}")


def zip_directory(src_dir: Path, zip_path: Path) -> None:
    if zip_path.exists():
        zip_path.unlink()
    zip_path.parent.mkdir(parents=True, exist_ok=True)

    with zipfile.ZipFile(zip_path, "w", compression=zipfile.ZIP_DEFLATED, compresslevel=9) as zf:
        for item in sorted(src_dir.rglob("*")):
            if not item.is_file() or item.suffix.lower() == ".pdb":
                continue
            zf.write(item, arcname=item.relative_to(src_dir).as_posix())

    digest = sha256_file(zip_path)
    size_mb = zip_path.stat().st_size / (1024 * 1024)
    print(f"Created {zip_path.name}: {size_mb:.2f} MB | SHA256={digest}")


def write_app_manifest(out_dir: Path, variant: str) -> None:
    payload = {
        "package_variant": variant,
        "built_at_utc": datetime.now(timezone.utc).isoformat(),
    }
    (out_dir / ".pvz-localizer-app.json").write_text(
        json.dumps(payload, indent=2) + "\n", encoding="utf-8"
    )


def package_localizer(output_dir: Path, version: str) -> list[Path]:
    net10_dir = output_dir / "PvzFusionLocalizer-net10"
    standalone_dir = output_dir / "PvzFusionLocalizer-standalone"

    run_publish(net10_dir, self_contained=False)
    write_app_manifest(net10_dir, "net10")
    net10_zip = output_dir / f"PvzFusionLocalizer-v{version}-win-x64-net10.zip"
    zip_directory(net10_dir, net10_zip)

    run_publish(standalone_dir, self_contained=True)
    write_app_manifest(standalone_dir, "standalone")
    standalone_zip = output_dir / f"PvzFusionLocalizer-v{version}-win-x64-standalone.zip"
    zip_directory(standalone_dir, standalone_zip)

    return [standalone_zip, net10_zip]


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--version", default="2.0", help="Localizer release version (default: 2.0)")
    parser.add_argument(
        "--output-dir",
        type=Path,
        default=REPO_ROOT / "build",
        help="Output directory (default: build/)",
    )
    args = parser.parse_args()
    package_localizer(args.output_dir, args.version)
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
