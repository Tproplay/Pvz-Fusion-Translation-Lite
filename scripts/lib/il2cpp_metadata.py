"""IL2CPP global-metadata.dat binary parser, enum renamer, and deterministic builder."""

from __future__ import annotations

import struct
from dataclasses import dataclass
from pathlib import Path
from typing import Any

MAGIC = b"\xaf\x1b\xb1\xfa"
MAGIC_INT = 0xFAB11BAF


@dataclass(frozen=True)
class MetadataLayout:
    lookup_offset: int
    lookup_size: int
    data_offset: int
    data_size: int


@dataclass(frozen=True)
class Literal:
    length: int
    offset: int
    raw: bytes
    text: str


@dataclass(frozen=True)
class DefinitionLayout:
    string_offset: int
    string_size: int
    field_offset: int
    field_size: int


def parse_metadata(data: bytes) -> tuple[MetadataLayout, list[Literal]]:
    """Parse IL2CPP global-metadata.dat string literal lookup table and UTF-8 entries."""
    if data[:4] != MAGIC:
        raise ValueError("not a supported IL2CPP global-metadata.dat")
    lookup_offset, lookup_size, data_offset, data_size = struct.unpack_from("<4I", data, 8)
    if lookup_size % 8:
        raise ValueError(f"literal lookup size is not divisible by 8: {lookup_size}")
    if lookup_offset + lookup_size > len(data) or data_offset > len(data):
        raise ValueError("literal table points outside the metadata file")

    literals: list[Literal] = []
    for index in range(lookup_size // 8):
        length, relative_offset = struct.unpack_from("<2I", data, lookup_offset + index * 8)
        start = data_offset + relative_offset
        end = start + length
        # Some existing fan patches append a larger translated database but
        # forget to update the header's data-size field. Accept those files as
        # references as long as every entry remains inside the physical file.
        if end > len(data):
            raise ValueError(f"literal {index} points outside the metadata file")
        raw = data[start:end]
        try:
            text = raw.decode("utf-8")
        except UnicodeDecodeError as exc:
            raise ValueError(f"literal {index} is not valid UTF-8") from exc
        literals.append(Literal(length, relative_offset, raw, text))
    return MetadataLayout(lookup_offset, lookup_size, data_offset, data_size), literals


def read_metadata_literals(metadata_path: Path) -> list[str]:
    """Read decoded UTF-8 string literals from a global-metadata.dat file (lenient)."""
    if not metadata_path.is_file():
        return []
    data = metadata_path.read_bytes()
    if len(data) < 24 or data[:4] != MAGIC:
        return []
    lookup_offset, lookup_size, data_offset, _data_size = struct.unpack_from("<4I", data, 8)
    count = lookup_size // 8
    literals: list[str] = []
    for index in range(count):
        if lookup_offset + (index + 1) * 8 > len(data):
            break
        length, rel_offset = struct.unpack_from("<2I", data, lookup_offset + index * 8)
        abs_offset = data_offset + rel_offset
        if abs_offset + length <= len(data):
            try:
                literals.append(data[abs_offset : abs_offset + length].decode("utf-8"))
            except UnicodeDecodeError:
                continue
    return literals


def parse_definition_layout(data: bytes) -> DefinitionLayout:
    """Parse IL2CPP v31 definition string heap and field definition table offsets."""
    magic, version = struct.unpack_from("<2I", data, 0)
    if magic != MAGIC_INT or version != 31:
        raise ValueError(
            f"unsupported IL2CPP metadata header for definition patch: "
            f"magic=0x{magic:08x}, version={version}"
        )
    # Metadata v31 header pairs used here:
    #   [6,7]   definition string heap offset/size
    #   [24,25] field definition table offset/size
    string_offset, string_size = struct.unpack_from("<2I", data, 24)
    field_offset, field_size = struct.unpack_from("<2I", data, 96)
    if string_offset + string_size > len(data):
        raise ValueError("definition string heap points outside the metadata file")
    if field_offset + field_size > len(data) or field_size % 12:
        raise ValueError("field definition table is invalid")
    return DefinitionLayout(string_offset, string_size, field_offset, field_size)


def read_definition_string(data: bytes, layout: DefinitionLayout, relative_offset: int) -> str:
    """Read a null-terminated UTF-8 string from the IL2CPP definition string heap."""
    if not 0 <= relative_offset < layout.string_size:
        raise ValueError(f"definition string offset is out of range: {relative_offset}")
    start = layout.string_offset + relative_offset
    end = data.find(b"\0", start, layout.string_offset + layout.string_size)
    if end < 0:
        raise ValueError(f"unterminated definition string at offset {relative_offset}")
    return data[start:end].decode("utf-8")


def translate_validated_enum_fields(
    base: bytes,
    fields: dict[int, tuple[str, str]],
    label: str,
) -> tuple[bytes, list[dict[str, object]]]:
    """Rename validated display-facing enum fields without changing their numeric values."""
    layout = parse_definition_layout(base)
    field_count = layout.field_size // 12
    output = bytearray(base)
    new_heap = bytearray(base[layout.string_offset : layout.string_offset + layout.string_size])
    changes: list[dict[str, object]] = []

    for field_index, (expected_source, translated) in fields.items():
        if field_index >= field_count:
            raise RuntimeError(
                f"{label} enum field {field_index} is outside the {field_count}-field table"
            )
        record_offset = layout.field_offset + field_index * 12
        original_name_offset = struct.unpack_from("<I", base, record_offset)[0]
        original_name = read_definition_string(base, layout, original_name_offset)
        if original_name != expected_source:
            raise RuntimeError(
                f"{label} enum validation failed at field {field_index}: "
                f"expected {expected_source!r}, found {original_name!r}"
            )
        translated_offset = len(new_heap)
        new_heap.extend(translated.encode("utf-8") + b"\0")
        struct.pack_into("<I", output, record_offset, translated_offset)
        changes.append(
            {
                "field_index": field_index,
                "source": original_name,
                "translation": translated,
                "numeric_value_unchanged": True,
            }
        )

    new_heap_offset = len(output)
    output.extend(new_heap)
    struct.pack_into("<2I", output, 24, new_heap_offset, len(new_heap))

    translated_layout = parse_definition_layout(output)
    for change in changes:
        record_offset = translated_layout.field_offset + int(change["field_index"]) * 12
        translated_offset = struct.unpack_from("<I", output, record_offset)[0]
        actual = read_definition_string(output, translated_layout, translated_offset)
        if actual != change["translation"]:
            raise RuntimeError(
                f"{label} enum round-trip validation failed at field {change['field_index']}"
            )
    return bytes(output), changes


def resolve_contiguous_enum_fields(
    data: bytes,
    expected_fields: Any,
    label: str,
) -> dict[int, tuple[str, str]]:
    """Resolve a display enum by its complete ordered member-name sequence."""
    layout = parse_definition_layout(data)
    field_count = layout.field_size // 12
    if isinstance(expected_fields, dict):
        if expected_fields and isinstance(next(iter(expected_fields.values())), tuple):
            ordered = list(expected_fields.values())
        else:
            ordered = list(expected_fields.items())
    else:
        ordered = list(expected_fields)
    expected_names = [source for source, _translated in ordered]
    field_names = []
    for field_index in range(field_count):
        record_offset = layout.field_offset + field_index * 12
        name_offset = struct.unpack_from("<I", data, record_offset)[0]
        field_names.append(read_definition_string(data, layout, name_offset))

    starts = [
        start
        for start in range(field_count - len(expected_names) + 1)
        if field_names[start : start + len(expected_names)] == expected_names
    ]
    if len(starts) != 1:
        raise RuntimeError(
            f"{label} enum sequence resolution found {len(starts)} matches; "
            f"expected exactly one"
        )
    start = starts[0]
    return {start + offset: entry for offset, entry in enumerate(ordered)}


def _read_compressed_uint32(buf: bytes, pos: int) -> tuple[int, int]:
    """Read an IL2CPP compressed uint32 and return (value, new_pos)."""
    b0 = buf[pos]
    if (b0 & 0x80) == 0:
        return b0, pos + 1
    if (b0 & 0xC0) == 0x80:
        return ((b0 & 0x3F) << 8) | buf[pos + 1], pos + 2
    if (b0 & 0xE0) == 0xC0:
        return (
            ((b0 & 0x1F) << 24)
            | (buf[pos + 1] << 16)
            | (buf[pos + 2] << 8)
            | buf[pos + 3],
            pos + 4,
        )
    if b0 == 0xF0:
        return struct.unpack_from("<I", buf, pos + 1)[0], pos + 5
    if b0 == 0xFE:
        return 0xFFFFFFFE, pos + 1
    if b0 == 0xFF:
        return 0xFFFFFFFF, pos + 1
    raise ValueError(f"invalid IL2CPP compressed uint32 prefix: 0x{b0:02x}")


def _encode_compressed_uint32(value: int) -> bytes:
    """Encode an unsigned integer using IL2CPP's compressed uint32 wire format."""
    if value < 0:
        raise ValueError(f"value must be non-negative: {value}")
    if value < 0x80:
        return bytes((value,))
    if value < 0x4000:
        return bytes((0x80 | (value >> 8), value & 0xFF))
    if value < 0x20000000:
        return bytes(
            (
                0xC0 | (value >> 24),
                (value >> 16) & 0xFF,
                (value >> 8) & 0xFF,
                value & 0xFF,
            )
        )
    return b"\xF0" + struct.pack("<I", value)


def _decode_single_string_field_attr(blob: bytes) -> tuple[bytes, str] | None:
    """Decode a single-string FieldDef custom attribute blob (e.g. InspectorName)."""
    if len(blob) < 10 or blob[0] != 1 or blob[5:9] != b"\x01\x00\x00\x0e":
        return None
    try:
        zigzag_len, text_pos = _read_compressed_uint32(blob, 9)
    except (IndexError, ValueError):
        return None
    if zigzag_len & 1:
        return None
    str_len = zigzag_len >> 1
    if text_pos + str_len != len(blob):
        return None
    try:
        text = blob[text_pos : text_pos + str_len].decode("utf-8")
    except UnicodeDecodeError:
        return None
    return blob[:9], text


def translate_inspector_name_attributes(
    base: bytes,
    translations: dict[str, str],
) -> tuple[bytes, list[dict[str, object]]]:
    """Rewrite validated single-string FieldDef attributes (e.g. [InspectorName]) in IL2CPP v31."""
    if not translations:
        return base, []
    magic, version = struct.unpack_from("<2I", base, 0)
    if magic != MAGIC_INT or version != 31:
        raise ValueError(
            f"unsupported IL2CPP metadata header for attribute patch: "
            f"magic=0x{magic:08x}, version={version}"
        )
    attr_data_offset, attr_data_size = struct.unpack_from("<2I", base, 200)
    attr_range_offset, attr_range_size = struct.unpack_from("<2I", base, 208)
    if attr_data_offset + attr_data_size > len(base):
        raise ValueError("attributeData table points outside the metadata file")
    if attr_range_offset + attr_range_size > len(base) or attr_range_size % 8:
        raise ValueError("attributeDataRange table is invalid")

    count = attr_range_size // 8
    ranges = [
        struct.unpack_from("<2I", base, attr_range_offset + idx * 8)
        for idx in range(count)
    ]

    output = bytearray(base)
    new_attr_data = bytearray()
    changes: list[dict[str, object]] = []

    for idx in range(count):
        token, start = ranges[idx]
        end = ranges[idx + 1][1] if idx + 1 < count else attr_data_size
        if not (0 <= start <= end <= attr_data_size):
            raise ValueError(f"attributeDataRange entry {idx} is out of bounds")
        blob = base[attr_data_offset + start : attr_data_offset + end]
        new_start = len(new_attr_data)

        if (token >> 24) == 0x04:
            decoded = _decode_single_string_field_attr(blob)
            if decoded is not None and decoded[1] in translations:
                header_bytes, source_text = decoded
                translated_text = translations[source_text]
                encoded = translated_text.encode("utf-8")
                blob = header_bytes + _encode_compressed_uint32(len(encoded) << 1) + encoded
                changes.append(
                    {
                        "range_index": idx,
                        "token": f"0x{token:08x}",
                        "source": source_text,
                        "translation": translated_text,
                    }
                )

        struct.pack_into("<I", output, attr_range_offset + idx * 8 + 4, new_start)
        new_attr_data.extend(blob)

    if not changes:
        return base, []

    new_attr_data_offset = len(output)
    output.extend(new_attr_data)
    struct.pack_into("<2I", output, 200, new_attr_data_offset, len(new_attr_data))

    # Round-trip verify every patched entry.
    for change in changes:
        idx = int(change["range_index"])
        _tok, start = struct.unpack_from("<2I", output, attr_range_offset + idx * 8)
        end = (
            struct.unpack_from("<2I", output, attr_range_offset + (idx + 1) * 8 + 4)[0]
            if idx + 1 < count
            else len(new_attr_data)
        )
        patched_blob = bytes(
            output[new_attr_data_offset + start : new_attr_data_offset + end]
        )
        decoded = _decode_single_string_field_attr(patched_blob)
        if decoded is None or decoded[1] != change["translation"]:
            raise RuntimeError(
                f"attribute round-trip validation failed at range {idx}: {change['source']!r}"
            )
    return bytes(output), changes


def build_metadata(base: bytes, layout: MetadataLayout, translated: list[bytes]) -> bytes:
    """Append a rebuilt string-literal table at EOF and rewrite the lookup index."""
    output = bytearray(base)
    new_data_offset = len(output)
    cursor = 0
    for index, raw in enumerate(translated):
        struct.pack_into("<2I", output, layout.lookup_offset + index * 8, len(raw), cursor)
        cursor += len(raw)
    output.extend(b"".join(translated))
    struct.pack_into("<I", output, 16, new_data_offset)
    struct.pack_into("<I", output, 20, cursor)
    return bytes(output)
