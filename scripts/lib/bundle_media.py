"""Font, texture, and audio patching helpers for Unity bundle builds."""

from __future__ import annotations

import sys
from pathlib import Path
from typing import Any

import UnityPy
from PIL import Image
from UnityPy.enums import TextureFormat

from lib.common import (
    find_shared_dir,
    read_json,
    read_json_optional,
    resolve_data_file,
    resolve_english_base_dir,
    resolve_locale_font,
)


def patch_fonts(
    env: UnityPy.Environment,
    data_dir: Path,
) -> dict[str, Any]:
    stats: dict[str, Any] = {"fonts_replaced": []}
    ttf_path = resolve_locale_font(data_dir)
    if not ttf_path.is_file():
        print(f"Warning: font file {ttf_path} not found. Skipping font payload injection.")
        return stats

    ttf_data = ttf_path.read_bytes()
    for obj in env.objects:
        if obj.type.name == "Font":
            data = obj.read()
            name = data.m_Name
            if name in ("fzcq", "fzjz", "汉仪夏日体W", "黑体", "LiberationSans"):
                data.m_FontData = ttf_data
                obj.save_typetree(data)
                stats["fonts_replaced"].append(
                    {"name": name, "path_id": obj.path_id, "size": len(ttf_data)}
                )

    return stats


def _load_scoped_texture_targets(manifest_path: Path) -> dict[str, dict[str, Any]]:
    """Load optional texture_targets.json with size/path_id scoping."""
    target_manifest = read_json_optional(manifest_path, default={}) or {}
    if not target_manifest:
        return {}
    if not isinstance(target_manifest, dict):
        raise ValueError(f"Texture target manifest must be an object: {manifest_path}")

    scoped_targets: dict[str, dict[str, Any]] = {}
    for texture_name, spec in target_manifest.items():
        if not isinstance(texture_name, str) or not isinstance(spec, dict):
            raise ValueError(f"Invalid texture target in {manifest_path}: {texture_name!r}")

        source = spec.get("source")
        expected_size = spec.get("expected_size")
        expected_source_size = spec.get("expected_source_size")
        path_ids = spec.get("path_ids")

        if not isinstance(source, str):
            raise ValueError(f"Missing 'source' for {texture_name!r} in {manifest_path}")
        if (
            not isinstance(expected_size, list)
            or len(expected_size) != 2
            or not all(isinstance(value, int) and value > 0 for value in expected_size)
        ):
            raise ValueError(f"Invalid 'expected_size' for {texture_name!r} in {manifest_path}")

        parsed_source_size: tuple[int, int] | None = None
        if expected_source_size is not None:
            if (
                not isinstance(expected_source_size, list)
                or len(expected_source_size) != 2
                or not all(isinstance(value, int) and value > 0 for value in expected_source_size)
            ):
                raise ValueError(f"Invalid 'expected_source_size' for {texture_name!r} in {manifest_path}")
            parsed_source_size = (expected_source_size[0], expected_source_size[1])

        parsed_path_ids: frozenset[int] | None = None
        if path_ids is not None:
            if not isinstance(path_ids, list) or not path_ids or not all(isinstance(pid, int) for pid in path_ids):
                raise ValueError(f"Invalid 'path_ids' for {texture_name!r} in {manifest_path}")
            parsed_path_ids = frozenset(path_ids)

        source_path = manifest_path.parent / source
        if not source_path.is_file():
            raise FileNotFoundError(f"Missing scoped texture source for {texture_name!r}: {source_path}")

        scoped_targets[texture_name] = {
            "path_ids": parsed_path_ids,
            "source": source_path,
            "expected_size": (expected_size[0], expected_size[1]),
            "expected_source_size": parsed_source_size,
        }
    return scoped_targets


def patch_textures(
    env: UnityPy.Environment,
    data_dir: Path,
    platform: str = "pc",
    variant: str = "lite",
    *,
    include_base_textures: bool = True,
    include_enhanced_textures: bool | None = None,
) -> dict[str, Any]:
    use_enhanced = (variant == "enhanced") if include_enhanced_textures is None else include_enhanced_textures
    stats: dict[str, Any] = {
        "variant": variant,
        "include_base_textures": include_base_textures,
        "include_enhanced_textures": use_enhanced,
        "textures_replaced": [],
    }
    texture_files: dict[str, Path] = {}
    if include_base_textures:
        en_base = resolve_english_base_dir(data_dir)
        if en_base is not None:
            en_textures_dir = en_base / "Textures"
            if en_textures_dir.is_dir():
                for ext in ("*.png", "*.jpg"):
                    for p in en_textures_dir.rglob(ext):
                        texture_files[p.stem] = p
        textures_dir = data_dir / "Textures"
        if textures_dir.is_dir():
            for ext in ("*.png", "*.jpg"):
                for p in textures_dir.rglob(ext):
                    texture_files[p.stem] = p

    scoped_targets: dict[str, dict[str, Any]] = {}
    if use_enhanced:
        enhanced_tex_dir = find_shared_dir(data_dir, "Enhanced", "Textures")
        if enhanced_tex_dir.is_dir():
            for ext in ("*.png", "*.jpg"):
                for p in enhanced_tex_dir.rglob(ext):
                    texture_files[p.stem] = p
            for manifest_path in sorted(enhanced_tex_dir.rglob("texture_targets.json")):
                scoped_targets.update(_load_scoped_texture_targets(manifest_path))

    if not texture_files and not scoped_targets:
        return stats

    patched_scoped_targets: set[str] = set()
    for obj in env.objects:
        if obj.type.name != "Texture2D":
            continue
        name = obj.peek_name()
        scoped_target = scoped_targets.get(name)
        if scoped_target is not None:
            if scoped_target["path_ids"] is not None and obj.path_id not in scoped_target["path_ids"]:
                continue
            file_path = scoped_target["source"]
        elif name in texture_files:
            file_path = texture_files[name]
        else:
            continue

        try:
            with Image.open(file_path) as opened_img:
                img = opened_img.convert("RGBA")
            if scoped_target is not None and img.size != scoped_target["expected_size"]:
                raise ValueError(
                    f"expected {scoped_target['expected_size']}, got {img.size}"
                )
            data = obj.read()
            if (
                scoped_target is not None
                and scoped_target["expected_source_size"] is not None
                and (data.m_Width, data.m_Height) != scoped_target["expected_source_size"]
            ):
                continue
            if platform == "pc" and name in (
                "SelectorScreen_WoodSign1",
                "SelectorScreen_WoodSign2",
                "SelectorScreen_WoodSign2_press",
                "thanks",
            ):
                data.m_TextureFormat = TextureFormat.RGBA32
            data.image = img
            data.save()
            stats["textures_replaced"].append(
                {
                    "name": name,
                    "path_id": obj.path_id,
                    "size": list(img.size),
                    "source": str(file_path.relative_to(data_dir)) if file_path.is_relative_to(data_dir) else str(file_path),
                }
            )
            if scoped_target is not None:
                patched_scoped_targets.add(name)
        except Exception as exc:
            print(f"Warning: failed to patch texture {name}: {exc}", file=sys.stderr)

    missing_scoped_targets = sorted(set(scoped_targets) - patched_scoped_targets)
    if missing_scoped_targets:
        raise RuntimeError(
            "Scoped texture target(s) were not patched: " + ", ".join(missing_scoped_targets)
        )
    if scoped_targets:
        stats["scoped_texture_targets"] = sorted(scoped_targets)

    # Patch Sprite 'thanks' by name if thanks texture was replaced with 2800x1200
    if "thanks" in texture_files:
        try:
            with Image.open(texture_files["thanks"]) as thanks_img:
                tw, th = thanks_img.size
            if (tw, th) == (2800, 1200):
                for obj in env.objects:
                    if obj.type.name == "Sprite" and obj.peek_name() == "thanks":
                        sp = obj.read()
                        sp.m_Rect.width = float(tw)
                        sp.m_Rect.height = float(th)
                        sp.m_PixelsToUnits = 200.0
                        if hasattr(sp, "m_RD") and sp.m_RD:
                            sp.m_RD.textureRect.width = float(tw)
                            sp.m_RD.textureRect.height = float(th)
                            if hasattr(sp.m_RD, "uvTransform"):
                                sp.m_RD.uvTransform.x = 200.0
                                sp.m_RD.uvTransform.y = 1400.0
                                sp.m_RD.uvTransform.z = 200.0
                                sp.m_RD.uvTransform.w = 600.0
                        sp.save()
                        print(
                            f"Patched Sprite thanks ({obj.path_id}) to {tw}x{th} (pixelsToUnits=200.0)"
                        )
                        stats["sprite_thanks_patched"] = True
                        break
        except Exception as exc:
            print(f"Warning: failed to patch Sprite thanks: {exc}", file=sys.stderr)

    return stats


def patch_audio(
    env: UnityPy.Environment,
    data_dir: Path,
    platform: str = "pc",
    variant: str = "lite",
    base_resources: Path | None = None,
    output_resources: Path | None = None,
    *,
    enabled: bool | None = None,
) -> dict[str, Any]:
    """Replace matching AudioClips from Enhanced/Audio AssetBundle when enabled."""
    use_audio = (variant == "enhanced") if enabled is None else enabled
    stats: dict[str, Any] = {"variant": variant, "enabled": use_audio, "audio_replaced": []}
    if not use_audio:
        return stats

    ab_name = "musicAB_android" if platform == "android" else "musicAB_windows"
    ab_path = find_shared_dir(data_dir, "Enhanced", "Audio", ab_name)
    if not ab_path.is_file():
        print(f"Note: enhanced audio AssetBundle not found at {ab_path}; skipping audio patch.")
        return stats
    if base_resources is None or output_resources is None or not base_resources.is_file():
        raise FileNotFoundError(
            f"Enhanced audio requires valid --base-resources and --output-resources (got {base_resources})"
        )

    ab_env = UnityPy.load(str(ab_path))
    ab_res_bytes: bytes | None = None
    for fobj in ab_env.files.values():
        if hasattr(fobj, "files"):
            for cab_name, cab_file in fobj.files.items():
                if cab_name.endswith(".resource") and hasattr(cab_file, "bytes"):
                    ab_res_bytes = bytes(cab_file.bytes)
                    break
        if ab_res_bytes is not None:
            break
    if ab_res_bytes is None:
        raise RuntimeError(f"Could not find .resource stream inside {ab_path}")

    ab_clips: dict[str, Any] = {}
    for obj in ab_env.objects:
        if obj.type.name == "AudioClip":
            clip = obj.read()
            ab_clips[clip.m_Name.lower()] = clip

    out_res = bytearray(base_resources.read_bytes())
    copy_fields = (
        "m_LoadType",
        "m_Channels",
        "m_Frequency",
        "m_BitsPerSample",
        "m_Length",
        "m_IsTrackerFormat",
        "m_Ambisonic",
        "m_SubsoundIndex",
        "m_PreloadAudioData",
        "m_LoadInBackground",
        "m_Legacy3D",
        "m_CompressionFormat",
    )

    for obj in env.objects:
        if obj.type.name != "AudioClip":
            continue
        clip_name = obj.peek_name()
        ab_clip = ab_clips.get(clip_name.lower())
        if ab_clip is None:
            continue

        ab_res = getattr(ab_clip, "m_Resource", None)
        if ab_res is None or not ab_res.m_Size:
            continue

        pad = (-len(out_res)) % 32
        if pad:
            out_res.extend(b"\x00" * pad)
        new_offset = len(out_res)
        fsb_slice = ab_res_bytes[ab_res.m_Offset : ab_res.m_Offset + ab_res.m_Size]
        if len(fsb_slice) != ab_res.m_Size:
            raise ValueError(f"Truncated FSB5 slice for AudioClip {clip_name}")
        out_res.extend(fsb_slice)

        game_clip = obj.read()
        for field in copy_fields:
            if hasattr(ab_clip, field) and hasattr(game_clip, field):
                setattr(game_clip, field, getattr(ab_clip, field))
        # On Android, Streaming (2) from the APK causes FMOD I/O underruns/glitches
        # during heavy waves (especially with paired base + drum tracks).
        # CompressedInMemory (1) keeps compact Vorbis bytes in RAM with zero disk I/O.
        if platform == "android" and game_clip.m_LoadType == 2:
            game_clip.m_LoadType = 1
        game_clip.m_Resource.m_Source = "resources.resource"
        game_clip.m_Resource.m_Offset = new_offset
        game_clip.m_Resource.m_Size = len(fsb_slice)
        game_clip.save()

        stats["audio_replaced"].append(
            {
                "name": clip_name,
                "path_id": obj.path_id,
                "offset": new_offset,
                "size": len(fsb_slice),
                "load_type": game_clip.m_LoadType,
                "frequency": game_clip.m_Frequency,
                "channels": game_clip.m_Channels,
                "length": round(float(game_clip.m_Length), 3),
            }
        )

    output_resources.parent.mkdir(parents=True, exist_ok=True)
    temp_res = output_resources.with_suffix(".resource.tmp")
    temp_res.write_bytes(out_res)
    temp_res.replace(output_resources)
    stats["resources_output_size"] = len(out_res)
    print(
        f"Patched {len(stats['audio_replaced'])} AudioClip(s) from {ab_path.name} "
        f"-> {output_resources} ({len(out_res) / (1024 * 1024):.2f} MB)"
    )
    return stats


