#!/usr/bin/env python3
"""Machine-translate a localization/<locale> directory from localization/en.

Uses bracketed numeric placeholders ([9900]+) to protect Unity/TMP rich-text
tags, regex replacement groups ({1}, $1), and optionally English plant/zombie
names so machine translation does not corrupt formatting.
"""

from __future__ import annotations

import argparse
import json
import re
import sys
import time
import urllib.parse
import urllib.request
from pathlib import Path

REPO_ROOT = Path(__file__).resolve().parent.parent.parent
LOCALIZATION_DIR = REPO_ROOT / "localization"

if str(REPO_ROOT / "scripts") not in sys.path:
    sys.path.insert(0, str(REPO_ROOT / "scripts"))

from lib.common import configure_utf8_stdio  # noqa: E402

configure_utf8_stdio()

TAG_RE = re.compile(
    r"</?(?:color|size|b|i|u|sup|sub|nobr|alpha|align|margin|voffset|space|"
    r"indent|line-height|cspace|mspace|pos|mark|s|lowercase|uppercase|smallcaps|"
    r"sprite|link|style|page|br)(?:=[^>]*)?>|\{\d+\}|\$\d+",
    re.I,
)

# Config/ID files that must stay identical to source locale (never translated)
VERBATIM_REL_PATHS = {
    "Strings/config/almanac_type_map.json",
    "Strings/config/custom_iz_level_map.json",
    "Strings/config/runtime_backing_strings.json",
    "Strings/config/shooting_group_names.json",
    "Strings/android/android_modifier_titles.json",
    "Strings/android/android_required_overrides.json",
    "Textures/Texture_TOC.json",
}

NAME_FILES = {
    "Almanac/PlantType.json",
    "Almanac/ZombieType.json",
}


def build_name_regex(source_dir: Path) -> re.Pattern[str] | None:
    """Build a longest-first regex of canonical plant and zombie names.

    Uses the shared Almanac glossary helper from audit_names.py first, then
    supplements with PlantType.json / ZombieType.json for completeness.
    """
    names: set[str] = set()
    try:
        from tools.audit_names import get_zh_to_canonical_map  # noqa: E402

        for canonical in get_zh_to_canonical_map(source_dir).values():
            if len(canonical.strip()) >= 3:
                names.add(canonical.strip())
    except Exception:
        pass
    for rel in NAME_FILES:
        path = source_dir / rel
        if not path.exists():
            continue
        data = json.loads(path.read_text(encoding="utf-8-sig"))
        if isinstance(data, dict):
            for val in data.values():
                if isinstance(val, str) and len(val.strip()) >= 3:
                    names.add(val.strip())
    if not names:
        return None
    sorted_names = sorted(names, key=len, reverse=True)
    return re.compile(r"\b(?:" + "|".join(re.escape(n) for n in sorted_names) + r")\b")


def protect_text(text: str, name_re: re.Pattern[str] | None) -> tuple[str, dict[str, str]]:
    """Replace tags, placeholders, and optional names with [99xx] tokens."""
    mapping: dict[str, str] = {}
    counter = [9900]

    def sub_fn(match: re.Match[str]) -> str:
        tok = f"[{counter[0]}]"
        counter[0] += 1
        mapping[tok] = match.group(0)
        return tok

    protected = TAG_RE.sub(sub_fn, text)
    if name_re is not None:
        protected = name_re.sub(sub_fn, protected)
    return protected, mapping


def restore_text(text: str, mapping: dict[str, str]) -> str:
    """Restore [99xx] tokens back to original tags/names."""
    cleaned = re.sub(r"\[\s*(\d{4,5})\s*\]", r"[\1]", text)
    for tok, orig in mapping.items():
        cleaned = cleaned.replace(tok, orig)
    return cleaned.replace("\r\n", "\n")


class MachineTranslator:
    """Resumable batch translator with Mozhi and Google Translate backends."""

    def __init__(
        self,
        source_lang: str,
        target_lang: str,
        engine: str,
        mozhi_engine: str,
        cache_path: Path,
        name_re: re.Pattern[str] | None,
        email: str = "",
    ) -> None:
        self.source_lang = source_lang
        self.target_lang = target_lang
        self.engine = engine
        self.mozhi_engine = mozhi_engine
        self.cache_path = cache_path
        self.name_re = name_re
        self.email = email
        self.cache: dict[str, str] = {}
        if cache_path.exists():
            self.cache = json.loads(cache_path.read_text(encoding="utf-8"))

    def save_cache(self) -> None:
        self.cache_path.parent.mkdir(parents=True, exist_ok=True)
        self.cache_path.write_text(json.dumps(self.cache, ensure_ascii=False), encoding="utf-8")

    def _request_raw(self, text: str) -> str:
        encoded = urllib.parse.quote(text)
        if self.engine == "mozhi":
            url = (
                f"https://mozhi.aryak.me/api/translate?engine={self.mozhi_engine}"
                f"&from={self.source_lang}&to={self.target_lang}&text={encoded}"
            )
            req = urllib.request.Request(url, headers={"User-Agent": "Mozilla/5.0"})
            with urllib.request.urlopen(req, timeout=20) as resp:
                data = json.loads(resp.read().decode("utf-8"))
            out = data.get("translated-text", "")
            if not out:
                raise RuntimeError("Empty translated-text from Mozhi")
            return out

        if self.engine == "mymemory":
            url = (
                f"https://api.mymemory.translated.net/get?q={encoded}"
                f"&langpair={self.source_lang}|{self.target_lang}"
            )
            if self.email:
                url += f"&de={urllib.parse.quote(self.email)}"
            req = urllib.request.Request(url, headers={"User-Agent": "Mozilla/5.0"})
            with urllib.request.urlopen(req, timeout=20) as resp:
                data = json.loads(resp.read().decode("utf-8"))
            out = data.get("responseData", {}).get("translatedText", "")
            if not out:
                raise RuntimeError("Empty translatedText from MyMemory")
            return out

        url = (
            f"https://translate.googleapis.com/translate_a/single?client=gtx"
            f"&sl={self.source_lang}&tl={self.target_lang}&dt=t&q={encoded}"
        )
        req = urllib.request.Request(url, headers={"User-Agent": "Mozilla/5.0"})
        with urllib.request.urlopen(req, timeout=20) as resp:
            data = json.loads(resp.read().decode("utf-8"))
        return "".join(seg[0] for seg in data[0] if seg and seg[0])

    def _translate_batch(self, protected_texts: list[str]) -> list[str]:
        parts = []
        for i, item in enumerate(protected_texts):
            if i > 0:
                parts.append(f"\n[{90000 + i}]\n")
            parts.append(item)
        payload = "".join(parts)

        for attempt in range(5):
            try:
                out = self._request_raw(payload)
                out = re.sub(r"\[\s*(\d{5})\s*\]", r"[\1]", out)
                results: list[str] = []
                cur = out
                for i in range(1, len(protected_texts)):
                    sep = f"[{90000 + i}]"
                    if sep not in cur:
                        raise RuntimeError("Batch separator dropped")
                    head, cur = cur.split(sep, 1)
                    results.append(head.strip("\n"))
                results.append(cur.strip("\n"))
                return results
            except Exception:
                if attempt == 4:
                    raise
                time.sleep(1.5 * (attempt + 1))
        return protected_texts

    def translate_single_uncached(self, text: str) -> str:
        """Translate one string without reading/writing cache (used for tag repair)."""
        if not text.strip():
            return text
        prot, mapping = protect_text(text, self.name_re)
        out = self._translate_batch([prot])[0]
        return restore_text(out, mapping)

    def _fix_tag_mismatch(self, source: str, translated: str) -> str:
        if len(TAG_RE.findall(source)) == len(TAG_RE.findall(translated)):
            return translated
        out_lines: list[str] = []
        for line in source.split("\n"):
            stripped = TAG_RE.sub("", line).strip()
            if not stripped or stripped in ("•", "-", ":"):
                out_lines.append(line)
                continue
            try:
                fa_line = self.translate_single_uncached(line)
            except Exception:
                fa_line = line
            if len(TAG_RE.findall(line)) != len(TAG_RE.findall(fa_line)):
                out_lines.append(line)
            else:
                out_lines.append(fa_line)
            time.sleep(0.1)
        return "\n".join(out_lines)

    def warm_cache(self, strings: list[str]) -> None:
        """Translate all uncached unique strings in batches and persist cache."""
        unique = [s for s in dict.fromkeys(strings) if s and s.strip() and s not in self.cache]
        if not unique:
            return
        print(f"Translating {len(unique)} unique string(s) via {self.engine}...")
        protected = [(s, *protect_text(s, self.name_re)) for s in unique]

        batch: list[tuple[str, str, dict[str, str]]] = []
        batch_len = 0
        done = 0
        max_batch_items = 1 if self.engine == "mymemory" else 10
        max_batch_chars = 450 if self.engine == "mymemory" else 1400
        for orig, prot, mapping in protected:
            enc_len = len(urllib.parse.quote(prot))
            if batch and (batch_len + enc_len > max_batch_chars or len(batch) >= max_batch_items):
                self._flush_batch(batch)
                done += len(batch)
                if done % 100 < 10:
                    print(f"  Progress: {done}/{len(protected)}", flush=True)
                    self.save_cache()
                batch = []
                batch_len = 0
            batch.append((orig, prot, mapping))
            batch_len += enc_len + 20

        if batch:
            self._flush_batch(batch)
            done += len(batch)
            self.save_cache()
        print(f"  Completed: {done}/{len(protected)}", flush=True)

    def _flush_batch(self, batch: list[tuple[str, str, dict[str, str]]]) -> None:
        prots = [b[1] for b in batch]
        try:
            outs = self._translate_batch(prots)
        except Exception:
            outs = []
            for p in prots:
                try:
                    outs.append(self._translate_batch([p])[0])
                except Exception:
                    outs.append(p)
                time.sleep(0.3)

        for (orig, _, mapping), out in zip(batch, outs):
            restored = restore_text(out, mapping)
            self.cache[orig] = self._fix_tag_mismatch(orig, restored)
        time.sleep(0.15)


def collect_translatable_strings(rel: str, data: object, keep_english_names: bool) -> list[str]:
    """Extract all strings that should be translated from a parsed JSON document."""
    out: list[str] = []
    if rel == "Almanac/LawnStringsTranslate.json" and isinstance(data, dict):
        for p in data.get("plants", []):
            for k in ("name", "introduce", "info", "cost"):
                if k == "name" and keep_english_names:
                    continue
                if isinstance(p.get(k), str) and p[k].strip():
                    out.append(p[k])
        return out

    if rel == "Almanac/ZombieStringsTranslate.json" and isinstance(data, dict):
        for z in data.get("zombies", []):
            for k in ("name", "introduce", "info"):
                if k == "name" and keep_english_names:
                    continue
                if isinstance(z.get(k), str) and z[k].strip():
                    out.append(z[k])
        return out

    if rel == "Editor/LevelCreatorHelpTranslate.json" and isinstance(data, dict):
        for t in data.get("topics", []):
            for k in ("title", "body"):
                if isinstance(t.get(k), str) and t[k].strip():
                    out.append(t[k])
        return out

    def walk(obj: object) -> None:
        if isinstance(obj, dict):
            for k, v in obj.items():
                if k == "source":
                    continue
                walk(v)
        elif isinstance(obj, list):
            for v in obj:
                walk(v)
        elif isinstance(obj, str) and obj.strip():
            out.append(obj)

    walk(data)
    return out


def apply_translations(rel: str, data: object, cache: dict[str, str], keep_english_names: bool) -> object:
    """Return a copy of data with strings replaced from cache."""
    if rel == "Almanac/LawnStringsTranslate.json" and isinstance(data, dict):
        for p in data.get("plants", []):
            for k in ("name", "introduce", "info", "cost"):
                if k == "name" and keep_english_names:
                    continue
                if isinstance(p.get(k), str) and p[k] in cache:
                    p[k] = cache[p[k]]
        return data

    if rel == "Almanac/ZombieStringsTranslate.json" and isinstance(data, dict):
        for z in data.get("zombies", []):
            for k in ("name", "introduce", "info"):
                if k == "name" and keep_english_names:
                    continue
                if isinstance(z.get(k), str) and z[k] in cache:
                    z[k] = cache[z[k]]
        return data

    if rel == "Editor/LevelCreatorHelpTranslate.json" and isinstance(data, dict):
        for t in data.get("topics", []):
            for k in ("title", "body"):
                if isinstance(t.get(k), str) and t[k] in cache:
                    t[k] = cache[t[k]]
        return data

    def walk(obj: object) -> object:
        if isinstance(obj, dict):
            return {k: (v if k == "source" else walk(v)) for k, v in obj.items()}
        if isinstance(obj, list):
            return [walk(v) for v in obj]
        if isinstance(obj, str):
            return cache.get(obj, obj)
        return obj

    return walk(data)


def main() -> int:
    parser = argparse.ArgumentParser(description="Machine-translate a localization/<locale> folder from English.")
    parser.add_argument("--locale", required=True, help="Target locale code (e.g. fa, es, fr, pt)")
    parser.add_argument("--source-locale", default="en", help="Source locale folder (default: en)")
    parser.add_argument("--engine", choices=("mozhi", "google", "mymemory"), default="mozhi", help="MT backend (default: mozhi)")
    parser.add_argument("--mozhi-engine", default="yandex", help="Mozhi sub-engine (default: yandex)")
    parser.add_argument("--email", default="", help="Optional email for MyMemory 50K chars/day free quota")
    parser.add_argument("--keep-english-names", action="store_true", help="Keep plant and zombie names in English")
    parser.add_argument("--only", default="", help="Comma-separated relative path prefixes to process")
    parser.add_argument("--overwrite", action="store_true", help="Overwrite existing target JSON files")
    parser.add_argument("--cache", default="", help="Path to resumable translation cache JSON")
    args = parser.parse_args()

    src_dir = LOCALIZATION_DIR / args.source_locale
    dst_dir = LOCALIZATION_DIR / args.locale
    if not src_dir.is_dir():
        print(f"Source locale directory not found: {src_dir}", file=sys.stderr)
        return 1

    prefixes = [p.strip().replace("\\", "/") for p in args.only.split(",") if p.strip()]
    cache_path = Path(args.cache) if args.cache else REPO_ROOT / "build" / f"mt_cache_{args.locale}.json"
    name_re = build_name_regex(src_dir) if args.keep_english_names else None

    translator = MachineTranslator(
        source_lang=args.source_locale,
        target_lang=args.locale,
        engine=args.engine,
        mozhi_engine=args.mozhi_engine,
        cache_path=cache_path,
        name_re=name_re,
        email=args.email,
    )

    json_files = sorted(src_dir.rglob("*.json"))
    pending: list[tuple[str, Path, object]] = []
    all_strings: list[str] = []

    for src_path in json_files:
        rel = src_path.relative_to(src_dir).as_posix()
        if prefixes and not any(rel.startswith(p) for p in prefixes):
            continue
        dst_path = dst_dir / rel
        if dst_path.exists() and not args.overwrite:
            continue

        if rel in VERBATIM_REL_PATHS or (args.keep_english_names and rel in NAME_FILES):
            dst_path.parent.mkdir(parents=True, exist_ok=True)
            dst_path.write_text(src_path.read_text(encoding="utf-8"), encoding="utf-8")
            print(f"Copied verbatim: {rel}")
            continue

        data = json.loads(src_path.read_text(encoding="utf-8-sig"))
        all_strings.extend(collect_translatable_strings(rel, data, args.keep_english_names))
        pending.append((rel, dst_path, data))

    translator.warm_cache(all_strings)

    for rel, dst_path, data in pending:
        translated_data = apply_translations(rel, data, translator.cache, args.keep_english_names)
        dst_path.parent.mkdir(parents=True, exist_ok=True)
        dst_path.write_text(json.dumps(translated_data, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
        print(f"Wrote: {dst_path.relative_to(REPO_ROOT).as_posix()}")

    return 0


if __name__ == "__main__":
    raise SystemExit(main())
