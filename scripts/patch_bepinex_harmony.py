#!/usr/bin/env python3
"""Patch BepInEx 0Harmony.dll to gracefully skip missing target methods instead of crashing plugin loads."""

from __future__ import annotations

import argparse
import shutil
import sys
from pathlib import Path


def patch_0harmony(dll_path: Path) -> bool:
    if not dll_path.is_file():
        print(f"File not found: {dll_path}", file=sys.stderr)
        return False

    bak_path = dll_path.with_suffix(".dll.orig")
    if not bak_path.exists():
        shutil.copy2(dll_path, bak_path)
        print(f"Created backup at {bak_path}")

    data = bytearray(dll_path.read_bytes())

    # Signature: ldstr "Undefined target method for patch method " (token 0x70000d65)
    sig = b"\x72\x65\x0d\x00\x70"
    idx = data.find(sig)
    if idx == -1:
        if b"\x2b\x2c" in data:
            print(f"{dll_path.name} appears to already be patched.")
            return True
        print(f"Could not find patch target signature in {dll_path}", file=sys.stderr)
        return False

    if idx + 31 >= len(data) or data[idx + 31] != 0x7A:  # 0x7a = throw
        found = hex(data[idx + 31]) if idx + 31 < len(data) else "EOF"
        print(f"Unexpected byte at throw position ({found}), aborting.", file=sys.stderr)
        return False

    # Replace throw sequence with `br.s 0x2c` (jump +44 bytes directly to MoveNext) followed by NOPs
    data[idx] = 0x2B
    data[idx + 1] = 0x2C
    for i in range(idx + 2, idx + 32):
        data[i] = 0x00

    dll_path.write_bytes(data)
    print(f"Successfully patched {dll_path}")
    return True


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument(
        "dll_path",
        type=Path,
        help="Path to BepInEx/core/0Harmony.dll",
    )
    args = parser.parse_args()
    return 0 if patch_0harmony(args.dll_path) else 1


if __name__ == "__main__":
    raise SystemExit(main())
