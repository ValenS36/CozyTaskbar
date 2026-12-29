#!/usr/bin/env python3
"""Anti-slop sprite normalizer for CozyTaskbarHouse custom characters and props.

Downscales high-resolution PNG/JPG/WebP art with nearest-neighbor or box sampling,
snaps alpha to 0/255, quantizes opaque pixels to the 36-color MasterPalette, and
optionally draws a 1 px #1E1310 outline inside frame bounds.
"""

from __future__ import annotations

import argparse
import os
import re
import sys
from typing import Sequence

from PIL import Image

OUTLINE_COLOR: tuple[int, int, int] = (0x1E, 0x13, 0x10)

# Exact 36 RGB values copied verbatim from src/CozyHouse.App/Rendering/MasterPalette.cs
MASTER_PALETTE: tuple[tuple[int, int, int], ...] = (
    # Outlines & deep shadows (2)
    (0x1E, 0x13, 0x10),  # Outline
    (0x2A, 0x1A, 0x15),  # ShadowDeep
    # Dark walnut & warm woods (6)
    (0x3B, 0x24, 0x1B),  # WoodEspresso
    (0x4E, 0x30, 0x22),  # WoodDark
    (0x6F, 0x46, 0x2E),  # WoodMid
    (0x8D, 0x5A, 0x39),  # WoodWarm
    (0xB0, 0x78, 0x4C),  # WoodLight
    (0xCC, 0x9A, 0x68),  # WoodHighlight
    # Terracotta roofs (3)
    (0x4B, 0x2E, 0x26),  # RoofSlateDark
    (0x7D, 0x42, 0x30),  # RoofTerracotta
    (0xA1, 0x5C, 0x40),  # RoofHighlight
    # Warm plaster walls (4)
    (0xB6, 0x94, 0x73),  # WallShadow
    (0xD8, 0xBC, 0x98),  # WallWarm
    (0xEC, 0xD8, 0xB8),  # WallCream
    (0xF6, 0xEA, 0xD2),  # WallHighlight
    # Lamp glow & candle light (3)
    (0xE8, 0xA4, 0x44),  # LampAmber
    (0xF8, 0xD2, 0x7A),  # LampGlow
    (0xFF, 0xF3, 0xC4),  # LampCore
    # Window & courtyard sky (3)
    (0x4C, 0x6B, 0x82),  # WindowSkyDeep
    (0x78, 0x9E, 0xB2),  # WindowSky
    (0xB4, 0xCE, 0xD8),  # WindowSkyLight
    # Brick & cozy textiles (5)
    (0x8E, 0x4A, 0x3A),  # BrickMute
    (0xB8, 0x5F, 0x47),  # FabricTerracotta
    (0xD2, 0x7F, 0x63),  # FabricCoral
    (0xF0, 0xDF, 0xC2),  # FabricCream
    (0x70, 0x8B, 0x6B),  # FabricSage
    # Cast iron, stone & brass (3)
    (0x3F, 0x37, 0x35),  # IronDark
    (0x6A, 0x5F, 0x5A),  # IronMid
    (0xCF, 0xA0, 0x52),  # BrassGold
    # Garden foliage & soil (4)
    (0x33, 0x50, 0x2F),  # GardenDark
    (0x4F, 0x7B, 0x43),  # GardenGreen
    (0x7B, 0xA4, 0x5A),  # GardenLeaf
    (0x5B, 0x3B, 0x28),  # GardenSoil
    # Original chibi resident tones (3)
    (0xF2, 0xCC, 0xB0),  # SkinBase
    (0x47, 0x2A, 0x1E),  # CharacterHair
    (0xA4, 0x53, 0x44),  # CharacterDress
)

_FRAME_SIZE_RE = re.compile(r"^\s*(\d+)\s*[xX]\s*(\d+)\s*$")


def _get_resample_filter(name: str):
    resampling = getattr(Image, "Resampling", Image)
    if name == "nearest":
        return resampling.NEAREST
    if name == "box":
        return resampling.BOX
    raise ValueError(f"Unsupported resample mode: {name}")


def _parse_frame_size(raw: str) -> tuple[int, int]:
    match = _FRAME_SIZE_RE.match(raw)
    if not match:
        raise argparse.ArgumentTypeError(
            f"Invalid --frame-size '{raw}'. Expected format WxH, e.g. 64x64."
        )
    w = int(match.group(1))
    h = int(match.group(2))
    if w < 1 or h < 1:
        raise argparse.ArgumentTypeError("--frame-size width and height must be >= 1.")
    return w, h


def _positive_int(raw: str) -> int:
    try:
        value = int(raw)
    except ValueError as exc:
        raise argparse.ArgumentTypeError(f"Expected integer, got '{raw}'.") from exc
    if value < 1:
        raise argparse.ArgumentTypeError("Value must be >= 1.")
    return value


def _alpha_threshold_int(raw: str) -> int:
    try:
        value = int(raw)
    except ValueError as exc:
        raise argparse.ArgumentTypeError(f"Expected integer, got '{raw}'.") from exc
    if value < 0 or value > 255:
        raise argparse.ArgumentTypeError("--alpha-threshold must be between 0 and 255.")
    return value


def _nearest_master_color(
    rgb: tuple[int, int, int],
    cache: dict[tuple[int, int, int], tuple[int, int, int]],
) -> tuple[int, int, int]:
    cached = cache.get(rgb)
    if cached is not None:
        return cached

    r, g, b = rgb
    best_color = MASTER_PALETTE[0]
    best_dist = (r - best_color[0]) ** 2 + (g - best_color[1]) ** 2 + (b - best_color[2]) ** 2

    for candidate in MASTER_PALETTE[1:]:
        dr = r - candidate[0]
        dg = g - candidate[1]
        db = b - candidate[2]
        dist = dr * dr + dg * dg + db * db
        if dist < best_dist:
            best_dist = dist
            best_color = candidate
            if dist == 0:
                break

    cache[rgb] = best_color
    return best_color


def _resize_to_target(
    img: Image.Image,
    frames: int,
    frame_w: int,
    frame_h: int,
    resample_filter,
) -> Image.Image:
    in_w, in_h = img.size
    if frames == 1:
        if (in_w, in_h) == (frame_w, frame_h):
            return img.copy()
        return img.resize((frame_w, frame_h), resample=resample_filter)

    sheet = Image.new("RGBA", (frame_w * frames, frame_h), (0, 0, 0, 0))
    for i in range(frames):
        src_x0 = round(i * in_w / frames)
        src_x1 = round((i + 1) * in_w / frames)
        if src_x1 <= src_x0:
            src_x1 = min(in_w, src_x0 + 1)
        frame_crop = img.crop((src_x0, 0, src_x1, in_h))
        if frame_crop.size != (frame_w, frame_h):
            frame_crop = frame_crop.resize((frame_w, frame_h), resample=resample_filter)
        sheet.paste(frame_crop, (i * frame_w, 0))
    return sheet


def _get_rgba_pixels(img: Image.Image) -> list[tuple[int, int, int, int]]:
    getter = getattr(img, "get_flattened_data", None)
    if callable(getter):
        return list(getter())
    return list(img.getdata())


def normalize_image(
    img: Image.Image,
    *,
    frames: int,
    frame_w: int,
    frame_h: int,
    alpha_threshold: int,
    quantize: bool,
    outline: bool,
    resample_name: str,
) -> Image.Image:
    rgba_input = img.convert("RGBA")
    resample_filter = _get_resample_filter(resample_name)
    working = _resize_to_target(rgba_input, frames, frame_w, frame_h, resample_filter)

    total_w, total_h = working.size
    raw_pixels = _get_rgba_pixels(working)
    color_cache: dict[tuple[int, int, int], tuple[int, int, int]] = {}

    normalized: list[tuple[int, int, int, int]] = []
    for r, g, b, a in raw_pixels:
        if a < alpha_threshold:
            normalized.append((0, 0, 0, 0))
        else:
            if quantize:
                qr, qg, qb = _nearest_master_color((r, g, b), color_cache)
            else:
                qr, qg, qb = r, g, b
            normalized.append((qr, qg, qb, 255))

    if outline:
        outline_rgba = (OUTLINE_COLOR[0], OUTLINE_COLOR[1], OUTLINE_COLOR[2], 255)
        outline_targets: list[int] = []

        for frame_idx in range(frames):
            fx_start = frame_idx * frame_w
            fx_end = fx_start + frame_w
            for y in range(total_h):
                row_offset = y * total_w
                for x in range(fx_start, fx_end):
                    idx = row_offset + x
                    if normalized[idx][3] == 0:
                        continue
                    if x > fx_start and normalized[idx - 1][3] == 0:
                        outline_targets.append(idx - 1)
                    if x + 1 < fx_end and normalized[idx + 1][3] == 0:
                        outline_targets.append(idx + 1)
                    if y > 0 and normalized[idx - total_w][3] == 0:
                        outline_targets.append(idx - total_w)
                    if y + 1 < total_h and normalized[idx + total_w][3] == 0:
                        outline_targets.append(idx + total_w)

        for target_idx in outline_targets:
            normalized[target_idx] = outline_rgba

    result = Image.new("RGBA", (total_w, total_h))
    result.putdata(normalized)
    return result


def build_parser() -> argparse.ArgumentParser:
    parser = argparse.ArgumentParser(
        description="Normalize pixel art or AI-generated sprites for CozyTaskbarHouse."
    )
    parser.add_argument(
        "--input",
        required=True,
        help="Input image path (PNG, JPG, or WebP).",
    )
    parser.add_argument(
        "--output",
        required=True,
        help="Output PNG path.",
    )
    parser.add_argument(
        "--width",
        type=_positive_int,
        default=None,
        help="Target output width in pixels (single frame mode).",
    )
    parser.add_argument(
        "--height",
        type=_positive_int,
        default=None,
        help="Target output height in pixels (single frame mode).",
    )
    parser.add_argument(
        "--frames",
        type=_positive_int,
        default=None,
        help="Number of horizontal frames in sprite sheet mode (pair with --frame-size).",
    )
    parser.add_argument(
        "--frame-size",
        type=_parse_frame_size,
        default=None,
        help="Per-frame WxH dimensions in sprite sheet mode, e.g. 64x64.",
    )
    parser.add_argument(
        "--alpha-threshold",
        type=_alpha_threshold_int,
        default=128,
        help="Alpha cutoff in 0..255 (default: 128). Pixels below become transparent.",
    )
    parser.add_argument(
        "--outline",
        action="store_true",
        help="Draw a 1 px #1E1310 outline on transparent neighbors inside each frame.",
    )
    parser.add_argument(
        "--no-quantize",
        action="store_true",
        help="Skip quantization to the 36-color MasterPalette.",
    )
    parser.add_argument(
        "--resample",
        choices=("nearest", "box"),
        default="box",
        help="Downscaling filter: 'box' (default, clean for AI art) or 'nearest'.",
    )
    return parser


def main(argv: Sequence[str] | None = None) -> int:
    parser = build_parser()
    args = parser.parse_args(argv)

    has_frames = args.frames is not None
    has_frame_size = args.frame_size is not None
    has_width = args.width is not None
    has_height = args.height is not None

    if has_frames != has_frame_size:
        parser.error("--frames and --frame-size must be provided together.")
    if (has_frames or has_frame_size) and (has_width or has_height):
        parser.error("Use either --width/--height or --frames/--frame-size, not both.")

    if not os.path.isfile(args.input):
        print(f"Error: input file not found: {args.input}", file=sys.stderr)
        return 1

    with Image.open(args.input) as source_img:
        in_w, in_h = source_img.size

        if has_frames:
            frames = args.frames
            frame_w, frame_h = args.frame_size
        elif has_width and has_height:
            frames = 1
            frame_w = args.width
            frame_h = args.height
        elif has_width:
            frames = 1
            frame_w = args.width
            frame_h = max(1, round(in_h * (frame_w / in_w)))
        elif has_height:
            frames = 1
            frame_h = args.height
            frame_w = max(1, round(in_w * (frame_h / in_h)))
        else:
            frames = 1
            frame_w, frame_h = in_w, in_h

        output_img = normalize_image(
            source_img,
            frames=frames,
            frame_w=frame_w,
            frame_h=frame_h,
            alpha_threshold=args.alpha_threshold,
            quantize=not args.no_quantize,
            outline=args.outline,
            resample_name=args.resample,
        )

    out_dir = os.path.dirname(os.path.abspath(args.output))
    if out_dir:
        os.makedirs(out_dir, exist_ok=True)
    output_img.save(args.output, format="PNG")

    out_w, out_h = output_img.size
    out_pixels = _get_rgba_pixels(output_img)
    opaque_colors = {(r, g, b) for r, g, b, a in out_pixels if a == 255}
    opaque_count = sum(1 for _, _, _, a in out_pixels if a == 255)
    transparent_count = len(out_pixels) - opaque_count

    palette_label = "unquantized" if args.no_quantize else f"master-{len(MASTER_PALETTE)}"
    outline_label = "on" if args.outline else "off"
    print(
        f"pixel-normalize: {in_w}x{in_h} -> {out_w}x{out_h} "
        f"| transparent={transparent_count} opaque={opaque_count} "
        f"| unique_colors={len(opaque_colors)} | palette={palette_label} | outline={outline_label}"
    )
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
