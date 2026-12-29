"""
Android launcher icons from icon.png (the game's logo on transparent): a legacy 192 px icon on a dark
rounded square, and adaptive-icon layers (432 px foreground with the logo inside the safe zone, dark
background, white monochrome silhouette). Writes assets/icons/; export_presets.cfg points at them.

Run:  python tools/make_icons.py      (needs Pillow)
"""
import os
from PIL import Image, ImageDraw

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
OUT = os.path.join(ROOT, "assets", "icons")
os.makedirs(OUT, exist_ok=True)
BG = (21, 21, 26, 255)

src = Image.open(os.path.join(ROOT, "icon.png")).convert("RGBA")
alpha = src.split()[3].point(lambda v: 255 if v > 40 else 0)
logo = src.crop(alpha.getbbox())


def fit(img, box):
    s = min(box / img.width, box / img.height)
    return img.resize((max(1, int(img.width * s)), max(1, int(img.height * s))), Image.LANCZOS)


def centred(size, img, fill=(0, 0, 0, 0)):
    canvas = Image.new("RGBA", (size, size), fill)
    canvas.alpha_composite(img, ((size - img.width) // 2, (size - img.height) // 2))
    return canvas


fg = fit(logo, 262)  # adaptive icons show the central 288 of 432 px, often as a circle: 264 is always safe
centred(432, fg).save(os.path.join(OUT, "adaptive_foreground_432.png"))
Image.new("RGBA", (432, 432), BG).save(os.path.join(OUT, "adaptive_background_432.png"))
white = Image.new("RGBA", fg.size, (255, 255, 255, 255))
white.putalpha(fg.split()[3])
centred(432, white).save(os.path.join(OUT, "adaptive_monochrome_432.png"))

icon = Image.new("RGBA", (192, 192), (0, 0, 0, 0))
mask = Image.new("L", (192, 192), 0)
ImageDraw.Draw(mask).rounded_rectangle([0, 0, 191, 191], radius=40, fill=255)
square = Image.new("RGBA", (192, 192), BG)
square.putalpha(mask)
icon.alpha_composite(square)
small = fit(logo, 156)
icon.alpha_composite(small, ((192 - small.width) // 2, (192 - small.height) // 2))
icon.save(os.path.join(OUT, "icon_192.png"))
print("icons written to", OUT)
