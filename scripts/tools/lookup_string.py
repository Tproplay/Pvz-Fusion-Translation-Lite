#!/usr/bin/env python3
"""High-speed string locator and diagnostic tool for PvZ Fusion translation.

Searches:
1. global-metadata.dat.orig (IL2CPP string literals)
2. translation-data/Strings/ (active translation dictionaries and regexes)
3. translation-data/Dumps/ (source data dumps)

Usage:
    python scripts/tools/lookup_string.py "进入商店"
    python scripts/tools/lookup_string.py "轮间商店" --json
"""

from __future__ import annotations

import argparse
import json
import re
import sys
from pathlib import Path

SCRIPTS_DIR = Path(__file__).resolve().parent.parent
if str(SCRIPTS_DIR) not in sys.path:
    sys.path.insert(0, str(SCRIPTS_DIR))

from lib.common import (  # noqa: E402
    CSHARP_FORMAT_FIELD_RE as CSHARP_FORMAT_RE,
    DEFAULT_GAME_VERSION,
    configure_utf8_stdio,
    read_json_optional,
)
from lib.il2cpp_metadata import read_metadata_literals as load_metadata_literals  # noqa: E402

configure_utf8_stdio()

ROOT = SCRIPTS_DIR.parent
STRINGS_DIR = ROOT / "localization" / "en" / "Strings"
DUMPS_DIR = ROOT / "localization" / "Dumps"
XML_TAG_RE = re.compile(r"<[^>]+>")


def _detect_default_metadata_path() -> Path:
    for version in (DEFAULT_GAME_VERSION, "4.1", "4.0.5"):
        candidate = (
            ROOT
            / f"build/PC_PVZ-Fusion-{version}/PlantsVsZombiesRH_Data/il2cpp_data/Metadata/global-metadata.dat.orig"
        )
        if candidate.is_file():
            return candidate
    return (
        ROOT
        / f"build/PC_PVZ-Fusion-{DEFAULT_GAME_VERSION}/PlantsVsZombiesRH_Data/il2cpp_data/Metadata/global-metadata.dat.orig"
    )


METADATA_PATH = _detect_default_metadata_path()


def load_all_json_files(directory: Path) -> dict[str, object]:
    res: dict[str, object] = {}
    if not directory.is_dir():
        return res
    for json_file in sorted(directory.glob("*.json")):
        payload = read_json_optional(json_file, default=None)
        if payload is not None:
            res[json_file.name] = payload
    return res


def analyze_placeholders(text: str) -> dict[str, object]:
    csharp_fields = set(CSHARP_FORMAT_RE.findall(text))
    xml_tags = XML_TAG_RE.findall(text)
    newlines = []
    if "\r\r\n" in text:
        newlines.append("CRCRLF")
    elif "\r\n" in text:
        newlines.append("CRLF")
    elif "\n" in text:
        newlines.append("LF")
    return {
        "format_placeholders": sorted(csharp_fields, key=int),
        "xml_tags": xml_tags,
        "newlines": newlines,
    }


def search_all(query: str, exact: bool = False, metadata_path: Path | None = None) -> dict:
    res = {
        "query": query,
        "metadata_matches": [],
        "strings_matches": {},
        "regex_matches": [],
        "dump_matches": {},
    }

    literals = load_metadata_literals(metadata_path or METADATA_PATH)
    seen_meta = set()
    for literal_text in literals:
        if (query == literal_text if exact else query in literal_text) and literal_text not in seen_meta:
            seen_meta.add(literal_text)
            res["metadata_matches"].append(
                {
                    "literal": literal_text,
                    "analysis": analyze_placeholders(literal_text),
                }
            )

    active_strings = load_all_json_files(STRINGS_DIR)
    for fname, payload in active_strings.items():
        if fname in ("translation_regexs.json", "customlevel_regexs.json") and isinstance(payload, dict):
            for pat, repl in payload.items():
                if not isinstance(pat, str) or not isinstance(repl, str):
                    continue
                if query in pat or query in repl:
                    res["regex_matches"].append({"file": fname, "pattern": pat, "replacement": repl})
                else:
                    try:
                        if re.search(pat, query):
                            res["regex_matches"].append(
                                {"file": fname, "pattern": pat, "replacement": repl, "matches_query": True}
                            )
                    except re.error as exc:
                        print(f"Warning: invalid regex in {fname}: {pat!r} ({exc})", file=sys.stderr)
        elif isinstance(payload, dict):
            matched_pairs = {}
            for k, v in payload.items():
                if isinstance(v, str):
                    if query == k if exact else (query in k or query in v):
                        matched_pairs[k] = v
                elif isinstance(v, dict):
                    for sub_k, sub_v in v.items():
                        if isinstance(sub_v, dict):
                            name = str(sub_v.get("name", ""))
                            desc = str(sub_v.get("desc", ""))
                            if (query in name or query in desc) if not exact else (query == name or query == desc):
                                matched_pairs[f"{sub_k}:{name}"] = desc
            if matched_pairs:
                res["strings_matches"][fname] = matched_pairs

    dumps = load_all_json_files(DUMPS_DIR)
    for fname, payload in dumps.items():
        serialized = json.dumps(payload, ensure_ascii=False)
        if query in serialized:
            res["dump_matches"][fname] = True

    return res


def print_human_report(res: dict) -> None:
    q = res["query"]
    print("=" * 60)
    print(f"STRING LOOKUP REPORT FOR: {q!r}")
    print("=" * 60)

    meta = res["metadata_matches"]
    print(f"\n[1] IL2CPP Metadata Literals ({len(meta)} found):")
    if not meta:
        print("  (None found)")
    else:
        for idx, m in enumerate(meta[:10], 1):
            s = m["literal"]
            analysis = m["analysis"]
            print(f"  {idx}. {s!r}")
            if analysis["format_placeholders"]:
                print(f"     Format parameters: {analysis['format_placeholders']}")
            if analysis["xml_tags"]:
                print(f"     XML tags: {analysis['xml_tags']}")
        if len(meta) > 10:
            print(f"  ... and {len(meta) - 10} more.")

    str_matches = res["strings_matches"]
    print(f"\n[2] Active Translations in Strings/ ({sum(len(v) for v in str_matches.values())} entries):")
    if not str_matches:
        print("  (None found — string is UNTRANSLATED in exact dictionaries)")
    else:
        for fname, entries in str_matches.items():
            print(f"  In {fname}:")
            for k, v in list(entries.items())[:5]:
                print(f"    - {k!r} -> {v!r}")
            if len(entries) > 5:
                print(f"    ... and {len(entries) - 5} more.")

    regexes = res["regex_matches"]
    print(f"\n[3] Matching Regexes ({len(regexes)} found):")
    if not regexes:
        print("  (None found)")
    else:
        for r in regexes:
            flag = " [MATCHES QUERY]" if r.get("matches_query") else ""
            print(f"  Pattern: {r['pattern']!r}{flag}")
            print(f"  Replacement: {r['replacement']!r}")

    dm = res["dump_matches"]
    print(f"\n[4] Found in Dumps: {', '.join(dm.keys()) if dm else '(None)'}")
    print("=" * 60)


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("query", help="Text to search for")
    parser.add_argument("--exact", action="store_true", help="Match exact text only")
    parser.add_argument("--json", action="store_true", help="Output as JSON")
    parser.add_argument(
        "--metadata",
        type=Path,
        default=METADATA_PATH,
        help="Path to global-metadata.dat.orig (auto-detected by default)",
    )
    args = parser.parse_args()

    res = search_all(args.query, exact=args.exact, metadata_path=args.metadata)
    if args.json:
        print(json.dumps(res, ensure_ascii=False, indent=2))
    else:
        print_human_report(res)
    return 0


if __name__ == "__main__":
    sys.exit(main())
