"""
Car decals: invented sponsor wordmarks and race numbers, white on transparent (the game tints them to
contrast with each livery). Fictional brands only.

Run:  python tools/make_decals.py            (writes assets/decals/)
Needs Pillow.
"""
import os
from PIL import Image, ImageDraw, ImageFont

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
OUT = os.path.join(ROOT, "assets", "decals")
FONTS = os.path.join(ROOT, "assets", "fonts")
os.makedirs(OUT, exist_ok=True)

BLACK = os.path.join(FONTS, "TitilliumWeb-Black.ttf")
BOLD = os.path.join(FONTS, "TitilliumWeb-Bold.ttf")

# (file id, text, font, style): style adds a simple mark so they don't all look alike.
SPONSORS = [
    ("voltara", "VOLTARA", BLACK, "bolt"),
    ("northwind", "NORTHWIND", BOLD, "underline"),
    ("kaizen", "KAIZEN TECH", BLACK, "box"),
    ("solaris", "SOLARIS", BLACK, "dot"),
    ("axion", "AXION", BLACK, "slash"),
    ("meridian", "MERIDIAN", BOLD, "underline"),
    ("torque", "TORQUE OIL", BLACK, "box"),
    ("helix", "HELIX", BLACK, "dot"),
    ("orbita", "ORBITA", BLACK, "slash"),
    ("quanta", "QUANTA", BOLD, "bolt"),
    ("velo", "VELO CAPITAL", BOLD, "underline"),
    ("apex", "APEX WATCHES", BOLD, "box"),
    ("lumen", "LUMEN", BLACK, "dot"),
    ("prisma", "PRISMA", BOLD, "slash"),
    ("novabank", "NOVA BANK", BLACK, "underline"),
    ("raptor", "RAPTOR", BLACK, "bolt"),
    ("glacier", "GLACIER", BOLD, "box"),
    ("vertex", "VERTEX", BLACK, "slash"),
    ("pulse", "PULSE ENERGY", BLACK, "bolt"),
    ("zenith", "ZENITH AIR", BOLD, "underline"),
    ("ferro", "FERRO STEEL", BLACK, "box"),
    ("cobalt", "COBALT", BLACK, "dot"),
    ("aurora", "AURORA", BOLD, "slash"),
    ("tempo", "TEMPO", BLACK, "underline"),
]


def text_size(draw, text, font):
    l, t, r, b = draw.textbbox((0, 0), text, font=font)
    return r - l, b - t, l, t


def sponsor(fid, text, font_path, style):
    w, h = 1024, 256
    img = Image.new("RGBA", (w, h), (0, 0, 0, 0))
    d = ImageDraw.Draw(img)
    size = 190
    font = ImageFont.truetype(font_path, size)
    tw, th, ox, oy = text_size(d, text, font)
    while tw > w * 0.86 and size > 40:
        size -= 6
        font = ImageFont.truetype(font_path, size)
        tw, th, ox, oy = text_size(d, text, font)
    x = (w - tw) // 2 - ox
    y = (h - th) // 2 - oy
    white = (255, 255, 255, 255)
    if style == "box":
        pad = 18
        d.rectangle([x + ox - pad, y + oy - pad, x + ox + tw + pad, y + oy + th + pad], outline=white, width=10)
    elif style == "underline":
        d.rectangle([x + ox, y + oy + th + 14, x + ox + tw, y + oy + th + 26], fill=white)
    elif style == "dot":
        r = th // 4
        cx = x + ox - r * 2 - 10
        d.ellipse([cx - r, h // 2 - r, cx + r, h // 2 + r], fill=white)
    elif style == "slash":
        d.polygon([(x + ox - 60, y + oy + th), (x + ox - 30, y + oy + th), (x + ox - 6, y + oy), (x + ox - 36, y + oy)], fill=white)
    elif style == "bolt":
        bx = x + ox - 70
        d.polygon([(bx + 40, y + oy), (bx + 8, y + oy + th * 0.55), (bx + 30, y + oy + th * 0.55),
                   (bx + 14, y + oy + th), (bx + 56, y + oy + th * 0.38), (bx + 34, y + oy + th * 0.38)], fill=white)
    d.text((x, y), text, font=font, fill=white)
    img.save(os.path.join(OUT, f"sponsor_{fid}.png"))


def number(n):
    w, h = 256, 256
    img = Image.new("RGBA", (w, h), (0, 0, 0, 0))
    d = ImageDraw.Draw(img)
    font = ImageFont.truetype(BLACK, 230)
    tw, th, ox, oy = text_size(d, str(n), font)
    d.text(((w - tw) // 2 - ox, (h - th) // 2 - oy), str(n), font=font, fill=(255, 255, 255, 255))
    img.save(os.path.join(OUT, f"number_{n}.png"))


for s in SPONSORS:
    sponsor(*s)
for n in range(0, 100):
    number(n)
print("decals written to", OUT)
