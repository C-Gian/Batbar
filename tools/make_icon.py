"""Generates src/Batbar.App/Assets/batbar.ico (and a preview PNG).

Design: dark rounded square, white battery outline, fill with a red-to-green gradient
(the same color scale the widget uses). Each size is drawn on its own (supersampled),
so small sizes stay crisp. Run:  python tools/make_icon.py
"""
import colorsys
import os
from PIL import Image, ImageDraw

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
OUT = os.path.join(ROOT, "src", "Batbar.App", "Assets")
SIZES = [16, 20, 24, 32, 40, 48, 64, 128, 256]
SS = 8  # supersampling factor


def hue_color(t):
    """t in [0,1]: 0 = red, 1 = green (same HSV scale as the widget)."""
    r, g, b = colorsys.hsv_to_rgb(120 * t / 360, 0.70, 0.95)
    return int(r * 255), int(g * 255), int(b * 255)


def draw(size):
    s = size * SS
    img = Image.new("RGBA", (s, s), (0, 0, 0, 0))
    d = ImageDraw.Draw(img)

    # Background: rounded square (slightly smaller margins on tiny sizes).
    margin = 0 if size <= 24 else s * 0.04
    radius = s * (0.18 if size > 24 else 0.16)
    d.rounded_rectangle([margin, margin, s - margin, s - margin], radius=radius, fill=(32, 34, 40, 255))

    # Battery body, horizontal, centered.
    small = size <= 24
    bw, bh = (s * 0.74, s * 0.48) if small else (s * 0.62, s * 0.36)
    x0 = (s - bw) / 2 - s * 0.03
    y0 = (s - bh) / 2
    stroke = max(SS * 1.2, s * (0.08 if small else 0.055))
    d.rounded_rectangle([x0, y0, x0 + bw, y0 + bh], radius=bh * 0.22, outline=(255, 255, 255, 255), width=int(stroke))
    # Terminal (nub).
    nw, nh = s * 0.055, bh * 0.42
    d.rounded_rectangle([x0 + bw + stroke * 0.3, (s - nh) / 2, x0 + bw + stroke * 0.3 + nw, (s + nh) / 2],
                        radius=nw * 0.4, fill=(255, 255, 255, 255))

    # Fill: horizontal gradient red → green, 75% charged.
    inset = stroke * (1.4 if small else 1.6)
    fx0, fy0 = x0 + inset, y0 + inset
    fx1, fy1 = x0 + bw - inset, y0 + bh - inset
    fill_to = fx0 + (fx1 - fx0) * 0.75
    grad = Image.new("RGBA", (s, s), (0, 0, 0, 0))
    gd = ImageDraw.Draw(grad)
    for x in range(int(fx0), int(fill_to) + 1):
        t = 0.15 + 0.85 * (x - fx0) / max(1, (fx1 - fx0))
        gd.line([(x, fy0), (x, fy1)], fill=hue_color(min(1, t)) + (255,))
    mask = Image.new("L", (s, s), 0)
    ImageDraw.Draw(mask).rounded_rectangle([fx0, fy0, fill_to, fy1], radius=max(1, (fy1 - fy0) * 0.18), fill=255)
    img.paste(grad, (0, 0), mask)

    return img.resize((size, size), Image.LANCZOS)


def main():
    os.makedirs(OUT, exist_ok=True)
    images = [draw(sz) for sz in SIZES]
    images[-1].save(os.path.join(OUT, "batbar.ico"), format="ICO",
                    sizes=[(i.width, i.height) for i in images], append_images=images[:-1])
    # Preview: all sizes side by side on a gray background.
    w = sum(i.width for i in images) + 10 * (len(images) + 1)
    prev = Image.new("RGBA", (w, 276), (200, 200, 200, 255))
    x = 10
    for i in images:
        prev.paste(i, (x, 10), i)
        x += i.width + 10
    prev.save(os.path.join(ROOT, "docs", "icon-preview.png"))


if __name__ == "__main__":
    main()
