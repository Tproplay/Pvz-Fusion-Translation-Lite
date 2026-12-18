"""Pure-Python Arabic/Persian contextual letter shaping and visual BiDi reordering for Unity.

Unity's standard UI Text and TextMeshPro components in PvZ Fusion do not perform
HarfBuzz/Arabic contextual shaping or RTL BiDi reordering at runtime. Calling
``shape_rtl_for_unity(text)`` at build time converts logical Arabic/Persian strings
into joined Presentation Form glyphs ordered visually left-to-right while keeping
Unity rich-text tags (``<color>``, ``<b>``, ``<size>``, etc.) and ``{0}`` format
placeholders intact and balanced.
"""

from __future__ import annotations

import re

RTL_CHAR_RE = re.compile(
    r"[\u0590-\u05FF\u0600-\u06FF\u0750-\u077F\u08A0-\u08FF\uFB50-\uFDFF\uFE70-\uFEFF]"
)
_TAG_OR_PLACEHOLDER_RE = re.compile(
    r"(</?(?:color|b|i|u|s|size|align|alpha|sprite|nobr|mark|sup|sub|line-height|voffset|pos|indent|space|cspace|mspace|uppercase|lowercase|smallcaps|allcaps|noparse|br|page|link|style|font|material|gradient|width|margin|rotate|boss|level|name)(?:=[^>]*)?>|\{\d+(?:,[^}:]+)?(?::[^}]+)?\})",
    re.IGNORECASE,
)
_LTR_RUN_RE = re.compile(r"[A-Za-z0-9]+(?:(?:[./,:+\-%'_~]|[:,;/\-]? +(?=[A-Za-z0-9]))[A-Za-z0-9]+)*\.?")
_ALIGN_TAG_RE = re.compile(r"</?align(?:=[^>]*)?>", re.IGNORECASE)
_OPEN_TAG_RE = re.compile(r"^<([a-z][a-z0-9_-]*)(?:=[^>]*)?>$", re.IGNORECASE)
_CLOSE_TAG_RE = re.compile(r"^</([a-z][a-z0-9_-]*)>$", re.IGNORECASE)

# (isolated, initial, medial, final)
_ARABIC_FORMS: dict[str, tuple[str, str | None, str | None, str | None]] = {
    "\u0621": ("\uFE80", None, None, None),          # HAMZA
    "\u0622": ("\uFE81", None, None, "\uFE82"),      # ALEF WITH MADDA ABOVE
    "\u0623": ("\uFE83", None, None, "\uFE84"),      # ALEF WITH HAMZA ABOVE
    "\u0624": ("\uFE85", None, None, "\uFE86"),      # WAW WITH HAMZA ABOVE
    "\u0625": ("\uFE87", None, None, "\uFE88"),      # ALEF WITH HAMZA BELOW
    "\u0626": ("\uFE89", "\uFE8B", "\uFE8C", "\uFE8A"),  # YEH WITH HAMZA ABOVE
    "\u0627": ("\uFE8D", None, None, "\uFE8E"),      # ALEF
    "\u0628": ("\uFE8F", "\uFE91", "\uFE92", "\uFE90"),  # BEH
    "\u0629": ("\uFE93", None, None, "\uFE94"),      # TEH MARBUTA
    "\u062A": ("\uFE95", "\uFE97", "\uFE98", "\uFE96"),  # TEH
    "\u062B": ("\uFE99", "\uFE9B", "\uFE9C", "\uFE9A"),  # THEH
    "\u062C": ("\uFE9D", "\uFE9F", "\uFEA0", "\uFE9E"),  # JEEM
    "\u062D": ("\uFEA1", "\uFEA3", "\uFEA4", "\uFEA2"),  # HAH
    "\u062E": ("\uFEA5", "\uFEA7", "\uFEA8", "\uFEA6"),  # KHAH
    "\u062F": ("\uFEA9", None, None, "\uFEAA"),      # DAL
    "\u0630": ("\uFEAB", None, None, "\uFEAC"),      # THAL
    "\u0631": ("\uFEAD", None, None, "\uFEAE"),      # REH
    "\u0632": ("\uFEAF", None, None, "\uFEB0"),      # ZAIN
    "\u0633": ("\uFEB1", "\uFEB3", "\uFEB4", "\uFEB2"),  # SEEN
    "\u0634": ("\uFEB5", "\uFEB7", "\uFEB8", "\uFEB6"),  # SHEEN
    "\u0635": ("\uFEB9", "\uFEBB", "\uFEBC", "\uFEBA"),  # SAD
    "\u0636": ("\uFEBD", "\uFEBF", "\uFEC0", "\uFEBE"),  # DAD
    "\u0637": ("\uFEC1", "\uFEC3", "\uFEC4", "\uFEC2"),  # TAH
    "\u0638": ("\uFEC5", "\uFEC7", "\uFEC8", "\uFEC6"),  # ZAH
    "\u0639": ("\uFEC9", "\uFECB", "\uFECC", "\uFECA"),  # AIN
    "\u063A": ("\uFECD", "\uFECF", "\uFED0", "\uFECE"),  # GHAIN
    "\u0641": ("\uFED1", "\uFED3", "\uFED4", "\uFED2"),  # FEH
    "\u0642": ("\uFED5", "\uFED7", "\uFED8", "\uFED6"),  # QAF
    "\u0643": ("\uFED9", "\uFEDB", "\uFEDC", "\uFEDA"),  # KAF
    "\u0644": ("\uFEDD", "\uFEDF", "\uFEE0", "\uFEDE"),  # LAM
    "\u0645": ("\uFEE1", "\uFEE3", "\uFEE4", "\uFEE2"),  # MEEM
    "\u0646": ("\uFEE5", "\uFEE7", "\uFEE8", "\uFEE6"),  # NOON
    "\u0647": ("\uFEE9", "\uFEEB", "\uFEEC", "\uFEEA"),  # HEH
    "\u0648": ("\uFEED", None, None, "\uFEEE"),      # WAW
    "\u0649": ("\uFEEF", None, None, "\uFEF0"),      # ALEF MAKSURA
    "\u064A": ("\uFEF1", "\uFEF3", "\uFEF4", "\uFEF2"),  # YEH
    # Persian & extended Arabic letters
    "\u067E": ("\uFB56", "\uFB58", "\uFB59", "\uFB57"),  # PEH (پ)
    "\u0686": ("\uFB7A", "\uFB7C", "\uFB7D", "\uFB7B"),  # TCHEH (چ)
    "\u0698": ("\uFB8A", None, None, "\uFB8B"),      # JEH (ژ)
    "\u06A9": ("\uFB8E", "\uFB90", "\uFB91", "\uFB8F"),  # KEHEH (ک)
    "\u06AF": ("\uFB92", "\uFB94", "\uFB95", "\uFB93"),  # GAF (گ)
    "\u06CC": ("\uFBFC", "\uFBFE", "\uFBFF", "\uFBFD"),  # FARSI YEH (ی)
    "\u06BE": ("\uFBAA", "\uFBAC", "\uFBAD", "\uFBAB"),  # HEH DOACHASHMEE
    "\u06C0": ("\uFBA4", None, None, "\uFBA5"),      # HEH WITH YEH ABOVE
    "\u06C1": ("\uFBA6", "\uFBA8", "\uFBA9", "\uFBA7"),  # HEH GOAL
    "\u06D2": ("\uFBAE", None, None, "\uFBAF"),      # YEH BARREE
    "\u06D5": ("\u06D5", None, None, None),          # AE
    "\u0679": ("\uFB66", "\uFB68", "\uFB69", "\uFB67"),  # TTEH
    "\u0688": ("\uFB88", None, None, "\uFB89"),      # DDAL
    "\u0691": ("\uFB8C", None, None, "\uFB8D"),      # RREH
    "\u06BA": ("\uFB9E", None, None, "\uFB9F"),      # NOON GHUNNA
    "\u0640": ("\u0640", "\u0640", "\u0640", "\u0640"),  # TATWEEL
}

_LAM_ALEF_LIGATURES: dict[str, tuple[str, str]] = {
    "\u0622": ("\uFEF5", "\uFEF6"),  # LAM + ALEF MADDA
    "\u0623": ("\uFEF7", "\uFEF8"),  # LAM + ALEF HAMZA ABOVE
    "\u0625": ("\uFEF9", "\uFEFA"),  # LAM + ALEF HAMZA BELOW
    "\u0627": ("\uFEFB", "\uFEFC"),  # LAM + ALEF
}

_TRANSPARENT_RE = re.compile(r"[\u064B-\u065F\u0670\u06D6-\u06ED]")
_MIRROR_PAIRS: dict[str, str] = {
    "(": ")",
    ")": "(",
    "[": "]",
    "]": "[",
    "{": "}",
    "}": "{",
    "«": "»",
    "»": "«",
}


def _is_transparent(ch: str) -> bool:
    return bool(_TRANSPARENT_RE.match(ch))


def _can_join_left(ch: str) -> bool:
    """Return True if *ch* connects to the following (visually left) character."""
    if ch == "\u200D":
        return True
    forms = _ARABIC_FORMS.get(ch)
    return forms is not None and forms[1] is not None


def _can_join_right(ch: str) -> bool:
    """Return True if *ch* connects to the preceding (visually right) character."""
    if ch == "\u200D":
        return True
    forms = _ARABIC_FORMS.get(ch)
    return forms is not None and forms[3] is not None


def reshape_arabic_text(text: str) -> str:
    """Convert logical Arabic/Persian characters into contextual Presentation Forms."""
    if not text or not RTL_CHAR_RE.search(text):
        return text

    chars = list(text)
    out: list[str] = []
    n = len(chars)
    i = 0

    while i < n:
        ch = chars[i]
        if ch == "\u200C":  # ZWNJ breaks joining and does not render visibly
            i += 1
            continue
        if ch not in _ARABIC_FORMS:
            out.append(ch)
            i += 1
            continue

        # Find previous non-transparent char in logical order
        prev_ch = ""
        j = i - 1
        while j >= 0 and _is_transparent(chars[j]):
            j -= 1
        if j >= 0:
            prev_ch = chars[j]

        # Check Lam-Alef ligature
        if ch == "\u0644":
            k = i + 1
            while k < n and _is_transparent(chars[k]):
                k += 1
            if k < n and chars[k] in _LAM_ALEF_LIGATURES:
                iso_lig, fin_lig = _LAM_ALEF_LIGATURES[chars[k]]
                joins_prev = _can_join_left(prev_ch)
                out.append(fin_lig if joins_prev else iso_lig)
                # Preserve any combining marks between Lam and Alef
                for m in range(i + 1, k):
                    out.append(chars[m])
                i = k + 1
                continue

        # Find next non-transparent char in logical order
        next_ch = ""
        k = i + 1
        while k < n and _is_transparent(chars[k]):
            k += 1
        if k < n:
            next_ch = chars[k]

        iso, ini, med, fin = _ARABIC_FORMS[ch]
        joins_prev = _can_join_left(prev_ch) and fin is not None
        joins_next = _can_join_right(next_ch) and ini is not None

        if joins_prev and joins_next and med is not None:
            out.append(med)
        elif joins_prev and fin is not None:
            out.append(fin)
        elif joins_next and ini is not None:
            out.append(ini)
        else:
            # Keep base Unicode codepoint for isolated letters: many Persian/Arabic
            # fonts omit isolated Presentation Forms-B (e.g. U+FE81, U+FEA9, U+FEED).
            out.append(ch)

        i += 1

    return "".join(out)


def _reorder_rtl_line(line: str) -> str:
    """Reshape and visually reorder a single RTL line for LTR Unity rendering."""
    if not line or not RTL_CHAR_RE.search(line):
        return line

    # Split into protected tags/placeholders vs text segments
    segments = _TAG_OR_PLACEHOLDER_RE.split(line)
    tokens: list[tuple[str, str]] = []  # ("tag"|"ltr"|"rtl_char", value)
    leading_align_tags: list[str] = []

    for seg in segments:
        if not seg:
            continue
        if _TAG_OR_PLACEHOLDER_RE.fullmatch(seg):
            open_m = _OPEN_TAG_RE.match(seg)
            if open_m and open_m.group(1).lower() == "align":
                leading_align_tags.append(seg)
            else:
                tokens.append(("tag", seg))
            continue

        # Shape Arabic/Persian letters inside text segment
        shaped = reshape_arabic_text(seg)
        pos = 0
        for m in _LTR_RUN_RE.finditer(shaped):
            if m.start() > pos:
                for ch in shaped[pos : m.start()]:
                    tokens.append(("rtl_char", _MIRROR_PAIRS.get(ch, ch)))
            tokens.append(("ltr", m.group(0)))
            pos = m.end()
        if pos < len(shaped):
            for ch in shaped[pos:]:
                tokens.append(("rtl_char", _MIRROR_PAIRS.get(ch, ch)))

    # Match <open> and </close> tags on this line so unmatched multi-line tags
    # (e.g. <size=36> on line 1, </size> on line 2) stay at the start/end of their line.
    open_stacks: dict[str, list[int]] = {}
    matched_open: set[int] = set()
    matched_close: set[int] = set()
    unmatched_open: list[str] = []
    unmatched_close: list[str] = []

    for idx, (kind, val) in enumerate(tokens):
        if kind != "tag":
            continue
        open_m = _OPEN_TAG_RE.match(val)
        if open_m:
            open_stacks.setdefault(open_m.group(1).lower(), []).append(idx)
            continue
        close_m = _CLOSE_TAG_RE.match(val)
        if close_m:
            st = open_stacks.get(close_m.group(1).lower())
            if st:
                o_idx = st.pop()
                matched_open.add(o_idx)
                matched_close.add(idx)
            else:
                unmatched_close.append(val)

    unmatched_open_indices = {idx for st in open_stacks.values() for idx in st}
    unmatched_close_indices = {
        idx
        for idx, (kind, val) in enumerate(tokens)
        if kind == "tag" and _CLOSE_TAG_RE.match(val) and idx not in matched_close
    }
    unmatched_open = [tokens[idx][1] for idx in sorted(unmatched_open_indices)]

    inner_tokens = [
        tok
        for idx, tok in enumerate(tokens)
        if idx not in unmatched_open_indices and idx not in unmatched_close_indices
    ]

    # Reverse inner token stream to convert logical RTL -> visual LTR
    reversed_tokens = list(reversed(inner_tokens))

    # Pair-swap matching <tag> and </tag> so rich-text tags stay <open>...</close>
    tag_stack: dict[str, list[int]] = {}
    for idx, (kind, val) in enumerate(reversed_tokens):
        if kind != "tag":
            continue
        close_m = _CLOSE_TAG_RE.match(val)
        if close_m:
            tag_name = close_m.group(1).lower()
            tag_stack.setdefault(tag_name, []).append(idx)
            continue
        open_m = _OPEN_TAG_RE.match(val)
        if open_m:
            tag_name = open_m.group(1).lower()
            stack = tag_stack.get(tag_name)
            if stack:
                close_idx = stack.pop()
                reversed_tokens[close_idx], reversed_tokens[idx] = (
                    reversed_tokens[idx],
                    reversed_tokens[close_idx],
                )

    prefix = "".join(unmatched_open) + "".join(leading_align_tags)
    body = "".join(val for _kind, val in reversed_tokens)
    suffix = "".join(unmatched_close)
    return prefix + body + suffix


def _visible_len(text: str) -> int:
    """Return character length excluding Unity/TMP rich-text tags."""
    return len(_TAG_OR_PLACEHOLDER_RE.sub("", text))


def _wrap_rtl_line(line: str, max_chars: int) -> list[str]:
    """Soft-wrap a logical RTL line into <= max_chars chunks at word boundaries.

    Wrapping in logical order before per-line RTL reversal prevents Unity's
    TextMeshPro from wrapping reversed paragraphs upside-down (last words on
    the top line, first words on the bottom line).
    """
    if max_chars <= 0 or _visible_len(line) <= max_chars:
        return [line]

    # Tokenize into tag/non-tag runs so we never split inside a <tag=...> or multi-word LTR phrase
    segments = _TAG_OR_PLACEHOLDER_RE.split(line)
    atoms: list[tuple[bool, str]] = []  # (is_space, text)
    for seg in segments:
        if not seg:
            continue
        if _TAG_OR_PLACEHOLDER_RE.fullmatch(seg):
            atoms.append((False, seg))
            continue
        pos = 0
        for m in _LTR_RUN_RE.finditer(seg):
            if m.start() > pos:
                for part in re.split(r"( +)", seg[pos : m.start()]):
                    if part:
                        atoms.append((part.startswith(" "), part))
            atoms.append((False, m.group(0)))
            pos = m.end()
        if pos < len(seg):
            for part in re.split(r"( +)", seg[pos:]):
                if part:
                    atoms.append((part.startswith(" "), part))

    lines: list[str] = []
    cur_parts: list[str] = []
    cur_len = 0

    # Group non-space atoms into words so tags stay attached to adjacent words
    words: list[str] = []
    buf: list[str] = []
    for is_space, text in atoms:
        if is_space:
            if buf:
                words.append("".join(buf))
                buf = []
            words.append(text)
        else:
            buf.append(text)
    if buf:
        words.append("".join(buf))

    for word in words:
        if word.startswith(" "):
            if cur_parts:
                cur_parts.append(word)
                cur_len += len(word)
            continue
        wlen = _visible_len(word)
        if cur_parts and cur_len + wlen > max_chars:
            lines.append("".join(cur_parts).rstrip(" "))
            cur_parts = [word]
            cur_len = wlen
        else:
            cur_parts.append(word)
            cur_len += wlen

    if cur_parts:
        lines.append("".join(cur_parts).rstrip(" "))
    if not lines:
        return [line]

    # Balance any <open>...</close> tags that span across wrapped line breaks
    balanced: list[str] = []
    active_tags: list[tuple[str, str]] = []  # (tag_name, full_open_tag)
    for raw_line in lines:
        prefix = "".join(full for _name, full in active_tags)
        for seg in _TAG_OR_PLACEHOLDER_RE.split(raw_line):
            if not seg:
                continue
            om = _OPEN_TAG_RE.match(seg)
            if om:
                active_tags.append((om.group(1).lower(), seg))
                continue
            cm = _CLOSE_TAG_RE.match(seg)
            if cm:
                cname = cm.group(1).lower()
                for idx in range(len(active_tags) - 1, -1, -1):
                    if active_tags[idx][0] == cname:
                        active_tags.pop(idx)
                        break
        suffix = "".join(f"</{name}>" for name, _full in reversed(active_tags))
        balanced.append(prefix + raw_line + suffix)
    return balanced


def shape_rtl_for_unity(
    text: str,
    wrap_width: int | None = None,
    align_right: bool = False,
) -> str:
    """Shape and visually reorder Arabic/Persian text for Unity LTR rendering."""
    if not text or not RTL_CHAR_RE.search(text):
        return text

    # Preserve literal escaped \n if present alongside real newlines
    has_escaped_nl = "\\n" in text and "\n" not in text
    working = text.replace("\\n", "\n") if has_escaped_nl else text
    if align_right:
        working = _ALIGN_TAG_RE.sub("", working)
    lines = working.split("\n")
    if wrap_width is not None:
        wrapped: list[str] = []
        for line in lines:
            wrapped.extend(_wrap_rtl_line(line, wrap_width))
        lines = wrapped
    shaped_lines = [_reorder_rtl_line(line) for line in lines]
    result = "\n".join(shaped_lines)
    if align_right:
        result = f'<align="right">{result}</align>'
    return result.replace("\n", "\\n") if has_escaped_nl else result
