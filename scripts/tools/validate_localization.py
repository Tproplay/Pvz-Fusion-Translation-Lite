"""Validate localization JSON syntax and regex rules across all locales."""

from __future__ import annotations

import json
import re
import sys
from pathlib import Path

REPO_ROOT = Path(__file__).resolve().parent.parent.parent
LOCALIZATION_DIR = REPO_ROOT / "localization"


def validate_all(localization_dir: Path = LOCALIZATION_DIR) -> list[str]:
    """Return a list of validation error messages (empty if all pass)."""
    errors: list[str] = []
    if not localization_dir.is_dir():
        return [f"Missing localization directory: {localization_dir}"]

    json_files = sorted(localization_dir.rglob("*.json"))
    for path in json_files:
        rel = path.relative_to(REPO_ROOT).as_posix()
        try:
            data = json.loads(path.read_text(encoding="utf-8-sig"))
        except Exception as exc:
            errors.append(f"{rel}: invalid JSON ({exc})")
            continue

        if path.name == "translation_regexs.json":
            if not isinstance(data, dict):
                errors.append(f"{rel}: expected JSON object, got {type(data).__name__}")
                continue
            for pattern, replacement in data.items():
                try:
                    re.compile(pattern)
                except re.error as exc:
                    errors.append(f"{rel}: invalid regex {pattern!r} ({exc})")
                if isinstance(replacement, str) and "{0}" in replacement:
                    errors.append(
                        f"{rel}: replacement for {pattern!r} uses forbidden '{{0}}' (must be 1-based '{{1}}'/'$1')"
                    )

    return errors


def main() -> int:
    json_count = sum(1 for _ in LOCALIZATION_DIR.rglob("*.json")) if LOCALIZATION_DIR.is_dir() else 0
    errors = validate_all()
    if errors:
        print(f"Localization validation failed with {len(errors)} error(s):", file=sys.stderr)
        for err in errors:
            print(f"  - {err}", file=sys.stderr)
        return 1
    print(f"Validated {json_count} JSON file(s) under localization/ with 0 errors.")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
