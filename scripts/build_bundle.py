#!/usr/bin/env python3
"""Build and patch the Unity data.unity3d bundle for PvZ Fusion 4.2 (PC & Android).

Consumes clean translation data from translation-data/ directory:
1. Almanac TextAssets (LawnStrings, ZombieStrings, DetailStrings)
2. Serialized TextMesh Pro UI strings with proper 1-based regex group substitution
3. TrueType Font payloads (English.ttf into fzcq, fzjz, 汉仪夏日体W, and 黑体)
4. Localized game, menu, and particle textures
"""

from __future__ import annotations

import argparse
import sys
import time
from pathlib import Path

if str(Path(__file__).resolve().parent) not in sys.path:
    sys.path.insert(0, str(Path(__file__).resolve().parent))

from lib.bundle_media import (  # noqa: E402
    _load_scoped_texture_targets,
    patch_audio,
    patch_fonts,
    patch_textures,
)
from lib.bundle_text_assets import (  # noqa: E402
    RegexPair,
    _load_compiled_regex_pairs,
    _load_extra_string_maps,
    _patch_resource_manager,
    _translate_with_regex,
    patch_text_assets,
)
from lib.bundle_ui import (  # noqa: E402
    _patch_almanac_layout,
    _patch_hover_garden_config,
    _patch_parallel_universe_monos,
    discover_ui_script_ids,
    patch_ui_strings,
)
from lib.common import (  # noqa: E402
    DEFAULT_LOCALE,
    configure_utf8_stdio,
    get_locale_dir,
    resolve_locale_font,
    write_json_atomic,
)

configure_utf8_stdio()

import UnityPy  # noqa: E402

__all__ = [
    "RegexPair",
    "discover_ui_script_ids",
    "main",
    "patch_audio",
    "patch_fonts",
    "patch_text_assets",
    "patch_textures",
    "patch_ui_strings",
]


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--base-bundle", required=True, type=Path)
    parser.add_argument("--locale", default=DEFAULT_LOCALE, help=f"Locale folder under localization/ (default: {DEFAULT_LOCALE})")
    parser.add_argument("--data-dir", default=None, type=Path)
    parser.add_argument("--output", required=True, type=Path)
    parser.add_argument("--report", required=True, type=Path)
    parser.add_argument("--platform", choices=("pc", "android"), default="pc")
    parser.add_argument(
        "--variant",
        choices=("lite", "enhanced"),
        default=None,
        help="Deprecated: use --enhanced-textures and --enhanced-audio instead",
    )
    parser.add_argument("--base-resources", default=None, type=Path)
    parser.add_argument("--output-resources", default=None, type=Path)
    parser.add_argument("--skip-strings", action="store_true", help="Skip TextAssets, UI strings, and Fonts")
    parser.add_argument("--skip-textures", action="store_true", help="Skip base localized textures")
    parser.add_argument("--enhanced-textures", action="store_true", help="Include enhanced Almanac textures")
    parser.add_argument("--enhanced-audio", action="store_true", help="Include enhanced audio tracks")
    parser.add_argument("--packer", choices=("original", "lz4", "none"), default="lz4")
    args = parser.parse_args()
    if args.data_dir is None:
        args.data_dir = get_locale_dir(args.locale)

    include_strings = not args.skip_strings
    include_base_textures = not args.skip_textures
    include_enhanced_textures = args.enhanced_textures or (args.variant == "enhanced")
    include_enhanced_audio = args.enhanced_audio or (args.variant == "enhanced")

    start_time = time.time()
    print(f"Loading bundle {args.base_bundle}...")
    env = UnityPy.load(str(args.base_bundle))

    if include_strings:
        print(f"Patching TextAssets for {args.platform}...")
        text_stats = patch_text_assets(env, args.data_dir, args.platform)

        print("Patching serialized TextMesh Pro UI strings (with 1-based regex formatting)...")
        ui_stats = patch_ui_strings(env, args.data_dir, args.platform)

        print(f"Patching Fonts ({resolve_locale_font(args.data_dir).name})...")
        font_stats = patch_fonts(env, args.data_dir)
    else:
        print("Skipping TextAssets, UI strings, and Fonts (--skip-strings)...")
        text_stats = {"skipped": True}
        ui_stats = {"skipped": True}
        font_stats = {"skipped": True}

    print(
        f"Patching textures (base={include_base_textures}, enhanced={include_enhanced_textures})..."
    )
    tex_stats = patch_textures(
        env,
        args.data_dir,
        args.platform,
        args.variant,
        include_base_textures=include_base_textures,
        include_enhanced_textures=include_enhanced_textures,
    )

    print(f"Patching audio (enhanced_audio={include_enhanced_audio})...")
    audio_stats = patch_audio(
        env,
        args.data_dir,
        args.platform,
        args.variant,
        args.base_resources,
        args.output_resources,
        enabled=include_enhanced_audio,
    )

    print(f"Saving output bundle to {args.output} (packer={args.packer})...")
    args.output.parent.mkdir(parents=True, exist_ok=True)
    temp_output = args.output.with_suffix(".tmp")
    with temp_output.open("wb") as out_f:
        out_f.write(env.file.save(packer=args.packer))
    if temp_output.exists():
        temp_output.replace(args.output)

    duration = time.time() - start_time
    report = {
        "base_bundle": str(args.base_bundle),
        "output_bundle": str(args.output),
        "platform": args.platform,
        "variant": args.variant,
        "duration_seconds": round(duration, 2),
        "text_asset_stats": text_stats,
        "ui_stats": ui_stats,
        "font_stats": font_stats,
        "texture_stats": tex_stats,
        "audio_stats": audio_stats,
    }
    write_json_atomic(args.report, report)
    print(f"Build complete in {duration:.2f}s! Report written to {args.report}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
