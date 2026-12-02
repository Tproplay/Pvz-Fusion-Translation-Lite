#!/usr/bin/env python3
"""Dump all untranslated Chinese strings from global-metadata.dat and data.unity3d.

Extracts player-facing strings that still contain Chinese characters and
exports them into a structured JSON dictionary ready for translation.
"""

from __future__ import annotations

import argparse
import sys
from pathlib import Path

if str(Path(__file__).resolve().parent) not in sys.path:
    sys.path.insert(0, str(Path(__file__).resolve().parent))

import UnityPy  # noqa: E402

from lib.common import (  # noqa: E402
    CJK_RE,
    compile_regex_rules,
    configure_utf8_stdio,
    read_json_optional,
    resolve_data_file,
    write_json_atomic,
)
from lib.il2cpp_metadata import read_metadata_literals  # noqa: E402
from lib.unity_binary import read_tmp_text  # noqa: E402

configure_utf8_stdio()


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--metadata", required=True, type=Path)
    parser.add_argument("--bundle", required=True, type=Path)
    parser.add_argument("--strings-dir", required=True, type=Path)
    parser.add_argument("--output", required=True, type=Path)
    args = parser.parse_args()

    known_translated: set[str] = set()
    exact_data = read_json_optional(resolve_data_file(args.strings_dir, "translation_strings.json"), default={})
    if isinstance(exact_data, dict):
        known_translated.update(exact_data.keys())

    regex_data = read_json_optional(resolve_data_file(args.strings_dir, "translation_regexs.json"), default={})
    compiled_regexes = (
        [compiled for _p, _t, compiled, _runs in compile_regex_rules(regex_data, source_label="translation_regexs.json")]
        if isinstance(regex_data, dict)
        else []
    )

    untranslated_metadata: set[str] = set()
    untranslated_ui: set[str] = set()

    print(f"Scanning metadata {args.metadata}...")
    for lit in read_metadata_literals(args.metadata):
        if not CJK_RE.search(lit) or lit in known_translated:
            continue
        if any(r.search(lit) for r in compiled_regexes):
            continue
        if "\\" in lit or "/" in lit or lit.startswith("CS$") or "::" in lit:
            continue
        untranslated_metadata.add(lit)

    print(f"Scanning bundle {args.bundle}...")
    env = UnityPy.load(str(args.bundle))
    for obj in env.objects:
        if obj.type.name == "MonoBehaviour":
            parsed = read_tmp_text(bytes(obj.get_raw_data()))
            if parsed is None:
                continue
            text, _end = parsed
            if text and CJK_RE.search(text):
                if text not in known_translated and not any(r.search(text) for r in compiled_regexes):
                    untranslated_ui.add(text)

    all_untranslated = sorted(untranslated_metadata | untranslated_ui)
    dump_payload = {
        "summary": {
            "metadata_untranslated_count": len(untranslated_metadata),
            "ui_untranslated_count": len(untranslated_ui),
            "total_unique_untranslated": len(all_untranslated),
        },
        "strings": {s: "" for s in all_untranslated},
    }

    write_json_atomic(args.output, dump_payload)
    print(
        f"Dump complete! Found {len(all_untranslated)} untranslated strings "
        f"({len(untranslated_metadata)} from metadata, {len(untranslated_ui)} from UI). "
        f"Saved to {args.output}"
    )
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
