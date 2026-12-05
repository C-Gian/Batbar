"""Builds src/Batbar.App/Assets/batbar.ico from assets/icon-source.png.

The source is a large PNG with a transparent background. The script trims the empty border,
centers the symbol on a square canvas, renders every Windows icon size with a high-quality filter
and writes docs/icon-preview.png (sizes on dark and light backgrounds, zoomed 4x).

Hand-tuned sizes: if assets/icon-<size>.png exists (e.g. icon-32.png), it is used as-is for that size.

Run:  python tools/build_icon.py
"""
import os
from PIL import Image, ImageDraw

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SOURCE = os.path.join(ROOT, "assets", "icon-source.png")
ICO = os.path.join(ROOT, "src", "Batbar.App", "Assets", "batbar.ico")
PREVIEW = os.path.join(ROOT, "docs", "icon-preview.png")
SIZES = [16, 20, 24, 32, 40, 48, 64, 128, 256]
MARGIN = 0.0  # no empty border: the symbol fills the icon frame like the other tray icons


def square(src):
    alpha = src.split()[3].point(lambda v: 255 if v > 20 else 0)
    left, top, right, bottom = alpha.getbbox()
    side = int(max(right - left, bottom - top) * (1 + 2 * MARGIN))
    canvas = Image.new("RGBA", (side, side), (0, 0, 0, 0))
    symbol = src.crop((left, top, right, bottom))
    canvas.paste(symbol, ((side - symbol.width) // 2, (side - symbol.height) // 2), symbol)
    return canvas


def main():
    base = square(Image.open(SOURCE).convert("RGBA"))
    images = []
    for s in SIZES:
        tuned = os.path.join(ROOT, "assets", f"icon-{s}.png")
        if os.path.exists(tuned):
            images.append(Image.open(tuned).convert("RGBA").resize((s, s), Image.LANCZOS))
        else:
            images.append(base.resize((s, s), Image.LANCZOS))
    os.makedirs(os.path.dirname(ICO), exist_ok=True)
    images[-1].save(ICO, format="ICO", sizes=[(i.width, i.height) for i in images], append_images=images[:-1])

    shown = [i for i in images if i.width <= 48]
    zoom = 4
    width = sum(i.width * zoom for i in shown) + 20 * (len(shown) + 1)
    row_h = 48 * zoom + 40
    preview = Image.new("RGB", (width, 2 * row_h))
    for row, bg in enumerate([(32, 32, 32), (243, 243, 243)]):
        y0 = row * row_h
        ImageDraw.Draw(preview).rectangle([0, y0, width, y0 + row_h], fill=bg)
        x = 20
        for icon in shown:
            tile = Image.new("RGBA", icon.size, bg + (255,))
            tile.alpha_composite(icon)
            tile = tile.resize((icon.width * zoom, icon.height * zoom), Image.NEAREST)
            preview.paste(tile.convert("RGB"), (x, y0 + 20))
            x += tile.width + 20
    preview.save(PREVIEW)


if __name__ == "__main__":
    main()
