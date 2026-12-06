"""Render the Steam Workshop preview image.

The game's uploader looks for <dll base name>.png next to the DLL, and Steam requires it under 1 MB.
The picture shows the mechanism, not measurements: a cargo list where locked module rows are kept
and only the editable last module row and new rows are rebuilt.

    python workshop/make_preview.py
"""
import os
import random

from PIL import Image, ImageDraw, ImageFont

SIZE = 512
OUT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "SolarExpanseFasterCargoPlanner.png")
FONTS = r"C:\Windows\Fonts"

KEPT = (110, 170, 255)
BUILT = (255, 170, 60)
SLOW = (235, 95, 85)


def font(name, size):
    return ImageFont.truetype(os.path.join(FONTS, name), size)


def background(d):
    # vertical gradient, deep navy to near-black, with a sparse star field
    for y in range(SIZE):
        t = y / SIZE
        d.line([(0, y), (SIZE, y)], fill=(int(14 - 8 * t), int(20 - 12 * t), int(44 - 28 * t)))
    rnd = random.Random(11)
    for _ in range(140):
        x, y = rnd.randrange(SIZE), rnd.randrange(SIZE)
        b = rnd.randrange(90, 230)
        r = 1 if rnd.random() < 0.85 else 2
        d.ellipse([x, y, x + r - 1, y + r - 1], fill=(b, b, min(255, b + 20)))


def cargo_column(d, x, top, title, rows, small, label):
    """rows: list of (text, colour, tag)."""
    w, h, gap = 200, 26, 6
    d.text((x + w // 2, top), title, font=label, fill=(225, 230, 245), anchor="mm")
    y = top + 22
    for text, col, tag in rows:
        if text is None:  # ellipsis row
            for i in (-7, 0, 7):  # vertical ellipsis, drawn: Segoe UI lacks the glyph
                cx, cy = x + w // 2, y + h // 2 + i
                d.ellipse([cx - 2, cy - 2, cx + 2, cy + 2], fill=(120, 135, 165))
            y += h + gap
            continue
        dim = tuple(int(c * 0.22) for c in col)
        d.rounded_rectangle([x, y, x + w, y + h], radius=5, fill=dim, outline=col, width=2)
        d.text((x + 10, y + h // 2), text, font=small, fill=(225, 230, 245), anchor="lm")
        d.text((x + w - 10, y + h // 2), tag, font=small, fill=col, anchor="rm")
        y += h + gap
    return y


def main():
    img = Image.new("RGB", (SIZE, SIZE))
    d = ImageDraw.Draw(img)
    background(d)

    title = font("segoeuib.ttf", 38)
    sub = font("segoeui.ttf", 21)
    label = font("segoeuib.ttf", 19)
    small = font("segoeui.ttf", 16)

    d.text((SIZE // 2, 54), "FASTER CARGO PLANNER", font=title, fill=(240, 244, 255), anchor="mm")
    d.text((SIZE // 2, 100), "Adding modules stays quick, however", font=sub, fill=(170, 185, 215), anchor="mm")
    d.text((SIZE // 2, 126), "much cargo is already loaded", font=sub, fill=(170, 185, 215), anchor="mm")

    module = "Crew module"
    before = [(module, SLOW, "rebuilt")] * 3 + [(None, None, None)] + [(module, SLOW, "rebuilt")] * 2
    after = [(module, KEPT, "kept")] * 3 + [(None, None, None)] + [(module, KEPT, "kept"), (module, BUILT, "rebuilt")]

    top = 168
    bottom = cargo_column(d, 40, top, "Before", before, small, label)
    cargo_column(d, 272, top, "After", after, small, label)

    d.text((140, bottom + 14), "every row, every click", font=small, fill=SLOW, anchor="mm")
    d.text((372, bottom + 14), "only the rows that changed", font=small, fill=BUILT, anchor="mm")

    d.text((SIZE // 2, SIZE - 22), "BepInEx 5 plugin  \u00b7  no save changes",
           font=small, fill=(120, 135, 165), anchor="mm")

    img.save(OUT, optimize=True)
    print(f"{OUT}: {os.path.getsize(OUT)} bytes")


if __name__ == "__main__":
    main()
