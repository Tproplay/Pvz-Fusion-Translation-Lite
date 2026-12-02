#!/usr/bin/env python3
r"""Safe, atomic translation applicator for PvZ Fusion.

Adds exact string translations or regex rules to JSON dictionaries with:
- Placeholder validation ({0}, {1}, etc. matching 1-to-1)
- Rich-text tag balancing (<color>, <nobr>, etc.)
- Protected identifier guard (e.g. Rogue shooting enums)
- Automatic sync to translation_strings.json

Usage:
    python scripts/tools/apply_translation.py --zh "测试" --en "Test" --file odyssey_evolution.json
    python scripts/tools/apply_translation.py --regex "^第(\d+)页$" --repl "Page {1}"
    python scripts/tools/apply_translation.py --batch new_strings.json --file odyssey_evolution.json
"""

from __future__ import annotations

import argparse
import re
import sys
from pathlib import Path

SCRIPTS_DIR = Path(__file__).resolve().parent.parent
if str(SCRIPTS_DIR) not in sys.path:
    sys.path.insert(0, str(SCRIPTS_DIR))

from lib.common import (  # noqa: E402
    CSHARP_FORMAT_FIELD_RE as CSHARP_FORMAT_RE,
    configure_utf8_stdio,
    read_json,
    read_json_optional,
    resolve_data_file,
    write_json_atomic,
)

configure_utf8_stdio()

ROOT = SCRIPTS_DIR.parent
STRINGS_DIR = ROOT / "localization" / "en" / "Strings"

REGEX_TEMPLATE_RE = re.compile(r"\{(\d+)\}|\$(\d+)")
OPEN_TAG_RE = re.compile(r"<([a-zA-Z0-9]+)(?:=[^>]+)?>")
CLOSE_TAG_RE = re.compile(r"</([a-zA-Z0-9]+)>")

PROTECTED_NAMES_FILE = resolve_data_file(STRINGS_DIR, "shooting_group_names.json")
_protected_raw = read_json_optional(PROTECTED_NAMES_FILE, default=[], warn=False)
PROTECTED_NAMES: set[str] = set(_protected_raw) if isinstance(_protected_raw, list) else set()


def validate_format_placeholders(src: str, trans: str) -> None:
    src_indices = set(CSHARP_FORMAT_RE.findall(src))
    trans_indices = set(CSHARP_FORMAT_RE.findall(trans))
    if src_indices != trans_indices:
        raise ValueError(
            f"Placeholder mismatch:\n  Source has {sorted(src_indices)}\n"
            f"  Translation has {sorted(trans_indices)}"
        )


def validate_regex_templates(pattern: str, repl: str) -> None:
    try:
        compiled = re.compile(pattern)
    except re.error as exc:
        raise ValueError(f"Invalid regular expression {pattern!r}: {exc}") from exc

    num_groups = compiled.groups
    used_groups = [int(a or b) for a, b in REGEX_TEMPLATE_RE.findall(repl)]
    for group_idx in used_groups:
        if group_idx < 1 or group_idx > num_groups:
            raise ValueError(
                f"Regex template group {{{group_idx}}} out of range "
                f"(pattern has {num_groups} capture groups)"
            )


def validate_xml_tags(text: str) -> None:
    opens = [m.lower() for m in OPEN_TAG_RE.findall(text)]
    closes = [m.lower() for m in CLOSE_TAG_RE.findall(text)]
    opens = [t for t in opens if t not in ("br", "hr")]
    if sorted(opens) != sorted(closes):
        print(
            f"Warning: XML tag mismatch in {text!r} (opened {opens}, closed {closes})",
            file=sys.stderr,
        )


def apply_exact_translation(src: str, trans: str, target_filename: str) -> bool:
    if src in PROTECTED_NAMES:
        raise ValueError(f"Cannot translate protected code identifier {src!r}!")

    validate_format_placeholders(src, trans)
    validate_xml_tags(trans)

    target_path = resolve_data_file(STRINGS_DIR, target_filename)
    if not target_path.exists():
        raise FileNotFoundError(f"Target file does not exist: {target_path}")

    data = read_json(target_path)
    data[src] = trans
    write_json_atomic(target_path, data)

    if target_filename != "translation_strings.json":
        main_path = resolve_data_file(STRINGS_DIR, "translation_strings.json")
        main_data = read_json(main_path)
        main_data[src] = trans
        write_json_atomic(main_path, main_data)

    print(f"Applied exact translation: {src!r} -> {trans!r} in {target_filename}")
    return True


def apply_regex_rule(pattern: str, repl: str, target_filename: str = "translation_regexs.json") -> bool:
    validate_regex_templates(pattern, repl)

    target_path = resolve_data_file(STRINGS_DIR, target_filename)
    data = read_json(target_path)
    data[pattern] = repl
    write_json_atomic(target_path, data)

    print(f"Applied regex rule: {pattern!r} -> {repl!r} in {target_filename}")
    return True


def apply_batch(batch_path: Path, target_filename: str) -> int:
    batch_data = read_json(batch_path)
    count = 0
    for src, trans in batch_data.items():
        if isinstance(src, str) and isinstance(trans, str):
            apply_exact_translation(src, trans, target_filename)
            count += 1
    return count


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--zh", help="Chinese source text")
    parser.add_argument("--en", help="English translated text")
    parser.add_argument(
        "--file",
        default="odyssey_evolution.json",
        help="Target JSON file (default: odyssey_evolution.json)",
    )
    parser.add_argument("--regex", help="Regular expression pattern")
    parser.add_argument("--repl", help="Regular expression replacement template with {1}, {2}, etc.")
    parser.add_argument("--batch", type=Path, help="Path to JSON file with {zh: en} batch pairs")
    args = parser.parse_args()

    try:
        if args.batch:
            cnt = apply_batch(args.batch, args.file)
            print(f"Successfully applied {cnt} batch translations.")
        elif args.regex and args.repl:
            apply_regex_rule(
                args.regex,
                args.repl,
                args.file if "regex" in args.file else "translation_regexs.json",
            )
        elif args.zh and args.en:
            apply_exact_translation(args.zh, args.en, args.file)
        else:
            parser.print_help()
            return 1
    except Exception as exc:
        print(f"ERROR: {exc}", file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main())
