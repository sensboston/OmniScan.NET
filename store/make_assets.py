"""Draws the Store package images (store/Assets) from the icon design in art/omniscan-icon.svg.

The design is redrawn here with Pillow (no SVG renderer needed); keep the two in step.
Run: python store/make_assets.py
"""
import math
import os
from PIL import Image, ImageDraw

BLUE = (0x26, 0x6F, 0xEB, 255)
WHITE = (255, 255, 255, 255)
SS = 8  # supersampling
OUT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "Assets")


def icon(size, tile=True):
    """The icon at size x size pixels; tile=False leaves out the blue tile (white glyph only)."""
    n = 256 * SS
    img = Image.new("RGBA", (n, n), (0, 0, 0, 0))
    d = ImageDraw.Draw(img)
    k = SS

    def rr(x, y, w, h, r, fill):
        d.rounded_rectangle([x * k, y * k, (x + w) * k - 1, (y + h) * k - 1], radius=r * k, fill=fill)

    glyph = WHITE if tile else BLUE
    if tile:
        rr(8, 8, 240, 240, 44, BLUE)
    # The lid: a 128 x 12 bar turned by 50 degrees about (204, 158).
    a = math.radians(50)
    cx, cy = 204, 158

    def turn(x, y):
        dx, dy = x - cx, y - cy
        return ((cx + dx * math.cos(a) - dy * math.sin(a)) * k, (cy + dx * math.sin(a) + dy * math.cos(a)) * k)

    x0, x1, y0, y1, r = 76, 204, 146, 158, 6
    d.polygon([turn(x0 + r, y0), turn(x1 - r, y0), turn(x1 - r, y1), turn(x0 + r, y1)], fill=glyph)
    for ex in (x0 + r, x1 - r):
        px, py = turn(ex, (y0 + y1) / 2)
        d.ellipse([px - r * k, py - r * k, px + r * k, py + r * k], fill=glyph)
    rr(50, 160, 160, 26, 6, glyph)
    rr(66, 149, 112, 5, 2.5, glyph)
    hole = BLUE if tile else (0, 0, 0, 0)
    d.ellipse([(66 - 5) * k, (173 - 5) * k, (66 + 5) * k, (173 + 5) * k], fill=hole)
    return img.resize((size, size), Image.LANCZOS)


def canvas(w, h, icon_side):
    img = Image.new("RGBA", (w, h), (0, 0, 0, 0))
    i = icon(icon_side)
    img.alpha_composite(i, ((w - icon_side) // 2, (h - icon_side) // 2))
    return img


def save(img, name):
    img.save(os.path.join(OUT, name))


def main():
    os.makedirs(OUT, exist_ok=True)
    scales = (100, 125, 150, 200, 400)
    for s in scales:
        f = s / 100
        # App list and taskbar icon: the tile fills it.
        save(icon(round(44 * f)), f"Square44x44Logo.scale-{s}.png")
        save(icon(round(50 * f)), f"StoreLogo.scale-{s}.png")
        # Start tiles: the icon in the middle, on a transparent background.
        save(canvas(round(71 * f), round(71 * f), round(50 * f)), f"Square71x71Logo.scale-{s}.png")
        save(canvas(round(150 * f), round(150 * f), round(96 * f)), f"Square150x150Logo.scale-{s}.png")
        save(canvas(round(310 * f), round(150 * f), round(96 * f)), f"Wide310x150Logo.scale-{s}.png")
        save(canvas(round(310 * f), round(310 * f), round(200 * f)), f"Square310x310Logo.scale-{s}.png")
    for t in (16, 20, 24, 30, 32, 36, 40, 48, 60, 64, 72, 80, 96, 256):
        save(icon(t), f"Square44x44Logo.targetsize-{t}.png")
        save(icon(t), f"Square44x44Logo.targetsize-{t}_altform-unplated.png")
        save(icon(t), f"Square44x44Logo.targetsize-{t}_altform-lightunplated.png")


if __name__ == "__main__":
    main()
