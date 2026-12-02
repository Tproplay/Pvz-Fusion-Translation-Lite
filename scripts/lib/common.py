"""Common text, regex, JSON, and path helpers shared across toolkit scripts."""

from __future__ import annotations

import hashlib
import json
import os
import re
import sys
import tempfile
from pathlib import Path
from typing import Any, Iterable

CJK_RE = re.compile(r"[\u3400-\u9fff]")
NON_CJK_UI_SYMBOL_RE = re.compile(r"[\u2190-\u21ff\uff0b\uff0d]")
CSHARP_FORMAT_FIELD_RE = re.compile(r"\{(\d+)(?:,[^}:]+)?(?::[^}]+)?\}")
SIZE_TAG_RE = re.compile(r"</?size(?:=[^>]+)?>")
NORMALIZE_PERCENT_SIZE_RE = re.compile(r"<size\s*=\s*(\d+%)>")
RICH_TEXT_WRAP_RE = re.compile(r"^((?:<[^>]+>)+)(.+?)((?:</[^>]+>)+)$")
VERSION_TAG_RE = re.compile(r"(\d+(?:\.\d+)+)")

DEFAULT_GAME_VERSION = "4.2"
DEFAULT_LOCALE = "en"
LOCALIZATION_ROOT_NAME = "localization"


def get_localization_root(repo_root: Path | None = None) -> Path:
    """Return the root ``localization`` directory for the repository."""
    base = repo_root if repo_root is not None else Path(__file__).resolve().parent.parent.parent
    return base / LOCALIZATION_ROOT_NAME


def get_locale_dir(locale: str = DEFAULT_LOCALE, localization_root: Path | None = None) -> Path:
    """Return the directory for a specific *locale* under ``localization/``."""
    root = localization_root if localization_root is not None else get_localization_root()
    return root / locale


def find_shared_dir(data_dir: Path, *subpath: str) -> Path:
    """Resolve *subpath* inside *data_dir* first, falling back to ancestor directories."""
    local = data_dir.joinpath(*subpath)
    if local.exists():
        return local
    for parent in data_dir.parents:
        candidate = parent.joinpath(*subpath)
        if candidate.exists():
            return candidate
    return local


def resolve_locale_font(data_dir: Path) -> Path:
    """Resolve the TTF font path for *data_dir* from ``locale.json`` or ``Fonts/``."""
    manifest = read_json_optional(data_dir / "locale.json", default={}, warn=False)
    if isinstance(manifest, dict):
        font_rel = manifest.get("font")
        if isinstance(font_rel, str) and font_rel.strip():
            candidate = data_dir / font_rel
            if candidate.is_file():
                return candidate
    default_ttf = data_dir / "Fonts" / "English.ttf"
    if default_ttf.is_file():
        return default_ttf
    fonts_dir = data_dir / "Fonts"
    if fonts_dir.is_dir():
        ttfs = sorted(fonts_dir.glob("*.ttf"))
        if ttfs:
            return ttfs[0]
    return default_ttf


def resolve_data_file(base_dir: Path, filename: str) -> Path:
    """Resolve a translation data file across flat or categorized subdirs (core, modes, android, config, Editor)."""
    direct = base_dir / filename
    if direct.is_file():
        return direct

    for sub in ("core", "modes", "android", "config", "Editor", "Almanac",
                "Strings/core", "Strings/modes", "Strings/android", "Strings/config"):
        candidate = base_dir / sub / filename
        if candidate.is_file():
            return candidate

    if base_dir.name in ("Strings", "Almanac"):
        for sub in ("Editor", "Strings/core", "Strings/modes", "Strings/android", "Strings/config"):
            candidate = base_dir.parent / sub / filename
            if candidate.is_file():
                return candidate

    return direct


def configure_utf8_stdio() -> None:
    """Reconfigure stdout/stderr to UTF-8 when supported by the runtime."""
    if hasattr(sys.stdout, "reconfigure"):
        sys.stdout.reconfigure(encoding="utf-8")
    if hasattr(sys.stderr, "reconfigure"):
        sys.stderr.reconfigure(encoding="utf-8")


def sha256_bytes(data: bytes) -> str:
    """Return the hex SHA-256 digest of raw bytes."""
    return hashlib.sha256(data).hexdigest()


def sha256_file(path: Path, chunk_size: int = 8 * 1024 * 1024) -> str:
    """Return the hex SHA-256 digest of a file streamed in chunks."""
    digest = hashlib.sha256()
    with path.open("rb") as handle:
        while chunk := handle.read(chunk_size):
            digest.update(chunk)
    return digest.hexdigest()


def extract_version_tag(name: str, default: str | None = None) -> str | None:
    """Extract a dotted version tag like '4.2' or '4.0.5' from a filename or folder name."""
    match = VERSION_TAG_RE.search(name)
    return match.group(1) if match else default


def version_to_slug(version: str) -> str:
    """Convert a dotted version string (e.g. '4.2') into a compact slug ('42')."""
    return version.replace(".", "")


def read_json(path: Path) -> Any:
    """Read a UTF-8 (with optional BOM) JSON file."""
    return json.loads(path.read_text(encoding="utf-8-sig"))


def read_json_optional(path: Path, default: Any = None, *, warn: bool = True) -> Any:
    """Read an optional UTF-8 JSON file, returning *default* if missing or malformed."""
    if not path.is_file():
        return default
    try:
        return read_json(path)
    except (OSError, json.JSONDecodeError) as exc:
        if warn:
            print(f"Warning: failed to load JSON {path}: {exc}", file=sys.stderr)
        return default


def write_json_atomic(path: Path, payload: Any, *, indent: int = 2) -> None:
    """Write JSON to *path* atomically via a temporary sibling file."""
    path.parent.mkdir(parents=True, exist_ok=True)
    text = json.dumps(payload, ensure_ascii=False, indent=indent)
    fd, tmp_name = tempfile.mkstemp(prefix=path.name + ".", suffix=".tmp", dir=path.parent)
    tmp_path = Path(tmp_name)
    try:
        with os.fdopen(fd, "w", encoding="utf-8") as handle:
            handle.write(text)
        os.replace(tmp_path, path)
    finally:
        if tmp_path.exists():
            tmp_path.unlink()


def find_dumps_dir(strings_dir: Path) -> Path:
    """Locate the sibling or ancestor Dumps directory relative to *strings_dir*."""
    for parent in strings_dir.parents:
        candidate = parent / "Dumps"
        if candidate.is_dir():
            return candidate
    if len(strings_dir.parents) > 2:
        return strings_dir.parents[2] / "Dumps"
    return strings_dir.parent / "Dumps"


def load_almanac_name_map(
    dumps_dir: Path,
    almanac_dir: Path,
    *,
    cjk_only: bool = False,
) -> tuple[dict[str, str], dict[str, int]]:
    """Build a Chinese->English plant and zombie name map from Dumps and Almanac JSONs."""
    names: dict[str, str] = {}
    counts: dict[str, int] = {}

    specs = (
        ("LawnStrings.json", "LawnStringsTranslate.json", "plants", "seedType"),
        ("ZombieStrings.json", "ZombieStringsTranslate.json", "zombies", "theZombieType"),
    )
    for dump_name, trans_name, list_key, id_key in specs:
        dump_path = dumps_dir / dump_name
        trans_path = almanac_dir / trans_name
        if not (dump_path.is_file() and trans_path.is_file()):
            continue
        dump_data = read_json_optional(dump_path)
        trans_data = read_json_optional(trans_path)
        if not (isinstance(dump_data, dict) and isinstance(trans_data, dict)):
            continue
        trans_by_id = {
            item[id_key]: item
            for item in trans_data.get(list_key, [])
            if isinstance(item, dict) and id_key in item
        }
        added = 0
        for item in dump_data.get(list_key, []):
            if not isinstance(item, dict):
                continue
            translated_item = trans_by_id.get(item.get(id_key))
            if not translated_item:
                continue
            cn = item.get("name")
            en = translated_item.get("name")
            if not (isinstance(cn, str) and isinstance(en, str) and cn and en):
                continue
            if cjk_only and not CJK_RE.search(cn):
                continue
            if cn not in names:
                names[cn] = en
                added += 1
        counts[f"structured:{dump_name}"] = added

    return names, counts


def compile_regex_rules(
    regex_map: dict[str, str],
    *,
    flags: int = 0,
    source_label: str = "regex rules",
) -> list[tuple[str, str, re.Pattern[str], tuple[str, ...]]]:
    """Compile regex translation entries, logging invalid patterns instead of silently skipping."""
    compiled_entries: list[tuple[str, str, re.Pattern[str], tuple[str, ...]]] = []
    for pattern, template in regex_map.items():
        if not isinstance(pattern, str) or not isinstance(template, str):
            continue
        try:
            compiled = re.compile(pattern, flags)
        except re.error as exc:
            print(f"Warning: invalid regex in {source_label}: {pattern!r} ({exc})", file=sys.stderr)
            continue
        cjk_runs = tuple(re.findall(r"[\u3400-\u9fff]+", pattern))
        compiled_entries.append((pattern, template, compiled, cjk_runs))
    return compiled_entries


def translate_regex_group(
    group: str | None,
    exact_map: dict[str, str] | None = None,
    observed_map: dict[str, tuple[str, str]] | None = None,
) -> str:
    """Translate a captured regex group, preserving outer whitespace and rich-text tags."""
    if group is None:
        return ""
    if not exact_map and not observed_map:
        return group

    def _lookup(value: str) -> str | None:
        if exact_map and value in exact_map:
            return exact_map[value]
        if observed_map and value in observed_map:
            return observed_map[value][0]
        return None

    direct = _lookup(group)
    if direct is not None:
        return direct

    stripped = group.strip()
    if stripped and exact_map and stripped in exact_map:
        leading = group[: len(group) - len(group.lstrip())]
        trailing = group[len(group.rstrip()) :]
        return f"{leading}{exact_map[stripped]}{trailing}"

    tag_match = RICH_TEXT_WRAP_RE.match(group)
    if tag_match:
        open_tags, inner, close_tags = tag_match.groups()
        inner_direct = _lookup(inner)
        if inner_direct is not None:
            return f"{open_tags}{inner_direct}{close_tags}"
        inner_stripped = inner.strip()
        if inner_stripped and exact_map and inner_stripped in exact_map:
            leading = inner[: len(inner) - len(inner.lstrip())]
            trailing = inner[len(inner.rstrip()) :]
            return f"{open_tags}{leading}{exact_map[inner_stripped]}{trailing}{close_tags}"

    return group


def csharp_format(template: str, values: Iterable[str | None]) -> str:
    """Substitute capture groups into a template supporting $1/$2, {1}/{2}, and legacy {0}."""
    values_list = list(values)
    # 1. Support $1, $2, etc. (1-based group references from standard regex)
    template = re.sub(
        r"\$(\d+)",
        lambda m: (
            values_list[int(m.group(1)) - 1]
            if 1 <= int(m.group(1)) <= len(values_list)
            and values_list[int(m.group(1)) - 1] is not None
            else m.group(0)
        ),
        template,
    )
    open_token = "\0OPEN_BRACE\0"
    close_token = "\0CLOSE_BRACE\0"
    protected = template.replace("{{", open_token).replace("}}", close_token)
    has_zero = bool(re.search(r"\{0\}", protected))

    def _replace(match: re.Match[str]) -> str:
        index = int(match.group(1))
        actual_index = index if has_zero else (index - 1)
        if 0 <= actual_index < len(values_list):
            val = values_list[actual_index]
            return val if val is not None else ""
        return match.group(0)

    protected = CSHARP_FORMAT_FIELD_RE.sub(_replace, protected)
    return protected.replace(open_token, "{").replace(close_token, "}")


def render_regex_template(
    template: str,
    match: re.Match[str],
    exact_map: dict[str, str] | None = None,
) -> str:
    """Render a regex replacement template using translated capture groups."""
    groups = match.groups()
    if not groups:
        return template
    translated_groups = [translate_regex_group(g, exact_map) for g in groups]
    return csharp_format(template, translated_groups)


def clean_size_tags(text: str, keep_percent: bool = False) -> str:
    """Strip TMP <size> tags, optionally preserving percentage-based <size=NN%> tags."""
    if keep_percent:
        text = NORMALIZE_PERCENT_SIZE_RE.sub(r"<size=\1>", text)
        if re.search(r"<size=\d+%", text):
            return re.sub(r"<size=(?!\d+%)[^>]+>", "", text)
        return SIZE_TAG_RE.sub("", text)
    return SIZE_TAG_RE.sub("", text)


def normalize_almanac_text(text: Any) -> str:
    """Normalize line endings and horizontal whitespace for exact almanac source matching."""
    if not isinstance(text, str):
        return ""
    return re.sub(r"[ \t]+", " ", text.replace("\r\n", "\n").replace("\r", "\n")).strip()
