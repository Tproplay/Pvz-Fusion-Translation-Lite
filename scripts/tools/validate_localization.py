"""Validate localization JSON syntax and regex rules across all locales."""

from __future__ import annotations

import argparse
import json
import re
import sys
from pathlib import Path

REPO_ROOT = Path(__file__).resolve().parent.parent.parent
LOCALIZATION_DIR = REPO_ROOT / "localization"

SCRIPTS_DIR = REPO_ROOT / "scripts"
if str(SCRIPTS_DIR) not in sys.path:
    sys.path.insert(0, str(SCRIPTS_DIR))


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


def check_name_consistency(localization_dir: Path = LOCALIZATION_DIR) -> tuple[list[str], int]:
    """Run warning-only entity-name audit across active locales.

    Returns (warning_lines, high_confidence_non_baseline_count).
    """
    from tools.audit_names import audit_locale  # noqa: E402

    warnings: list[str] = []
    high_total = 0
    if not localization_dir.is_dir():
        return warnings, high_total

    for child in sorted(localization_dir.iterdir()):
        if not child.is_dir():
            continue
        if not (child / "Almanac" / "LawnStringsTranslate.json").is_file():
            continue
        report = audit_locale(child.name, localization_dir)
        bc = report["summary"]["by_confidence_non_baseline"]
        high_total += bc["high"]
        if bc["high"] or bc["low"] or bc["info"]:
            warnings.append(
                f"{child.name}: name drift high={bc['high']}, low={bc['low']}, info={bc['info']} "
                f"(non-baseline)"
            )
    return warnings, high_total


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument(
        "--strict",
        action="store_true",
        help="Fail (exit 1) if any non-baseline high-confidence entity-name drift is found",
    )
    parser.add_argument(
        "--skip-names",
        action="store_true",
        help="Skip the warning-only entity-name audit hook",
    )
    args = parser.parse_args(argv)

    json_count = sum(1 for _ in LOCALIZATION_DIR.rglob("*.json")) if LOCALIZATION_DIR.is_dir() else 0
    errors = validate_all()
    if errors:
        print(f"Localization validation failed with {len(errors)} error(s):", file=sys.stderr)
        for err in errors:
            print(f"  - {err}", file=sys.stderr)
        return 1

    if not args.skip_names:
        warnings, high_count = check_name_consistency()
        for w in warnings:
            print(f"WARN: {w}", file=sys.stderr)
        if args.strict and high_count > 0:
            print(
                f"Localization validation failed (--strict): {high_count} high-confidence name drift finding(s).",
                file=sys.stderr,
            )
            return 1

    print(f"Validated {json_count} JSON file(s) under localization/ with 0 errors.")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
