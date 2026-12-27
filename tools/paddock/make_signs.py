"""
The teams' signs for the paddock (trucks and motorhomes) in one texture: assets/props/paddock/team_signs.png.
One row per team (then the paddock's own signs, EXTRA), in the order of Teams.All: the badge of the art pack (the one on the cars and in the HUD)
on its own panel at the left, and the team's name on its colour at the right. src/Game/Paddock.cs reads it by
row, so every sign of the paddock is a single draw call.

Run again if a badge, a name or a colour changes:  python tools/paddock/make_signs.py    (Pillow, cairosvg)
"""
import glob, io, os, re
import cairosvg
from PIL import Image, ImageDraw, ImageFont

REPO = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
ART = os.path.join(REPO, "assets/others/yvuiwcbjkczvamggskvt/teams")
FONT = os.path.join(REPO, "assets/fonts/TitilliumWeb-Black.ttf")
W, H, BADGE = 1024, 176, 288            # a row, and the width of its badge panel
EXTRA = [("PADDOCK", "#15181b", "#ffffff"), ("MEDIA CENTRE", "#ffffff", "#15181b"), ("MEDICAL CENTRE", "#ffffff", "#0b8f4d"),
         ("INTERVIEWS", "#e10600", "#ffffff"), ("IFEMA MADRID", "#ffffff", "#1a4794"),
         ("MELBOURNE WALK", "#0b4f8a", "#ffffff")]
PANEL = {"mercedes": "#15181b", "racingbulls": "#ffffff"}   # white unless the badge needs a dark panel


def badge(asset):
    path = [p for p in glob.glob(f"{ART}/{asset}.*") if not p.endswith(".import")][0]
    if path.endswith(".svg"):
        im = Image.open(io.BytesIO(cairosvg.svg2png(url=path, output_height=600)))
    else:
        im = Image.open(path)
    im = im.convert("RGBA")
    im = im.crop(im.getchannel("A").getbbox())
    im.thumbnail((BADGE - 40, H - 28), Image.LANCZOS)
    return im


def main():
    src = open(os.path.join(REPO, "src/Domain/Teams.cs"), encoding="utf-8").read()
    teams = re.findall(r'new Team\("(\w+)", "([^"]+)", "\w+", "(#\w+)", [\d.]+, "([\w-]+)"', src)
    sheet = Image.new("RGB", (W, H * (len(teams) + len(EXTRA))))
    draw = ImageDraw.Draw(sheet)
    for row, (team, name, color, asset) in enumerate(teams):
        y = row * H
        draw.rectangle((0, y, W, y + H - 1), fill=color)
        draw.rectangle((0, y, BADGE - 1, y + H - 1), fill=PANEL.get(team, "#ffffff"))
        im = badge(asset)
        sheet.paste(im, ((BADGE - im.width) // 2, y + (H - im.height) // 2), im)
        r, g, b = (int(color[k:k + 2], 16) for k in (1, 3, 5))
        ink = "#101215" if 0.299 * r + 0.587 * g + 0.114 * b > 150 else "#ffffff"
        text, size = name.upper(), 128
        while (font := ImageFont.truetype(FONT, size)).getlength(text) > W - BADGE - 60: size -= 4
        draw.text(((BADGE + W) / 2, y + H / 2), text, font=font, fill=ink, anchor="mm")
    for k, (text, back, ink) in enumerate(EXTRA):
        y = (len(teams) + k) * H
        draw.rectangle((0, y, W, y + H - 1), fill=back)
        size = 128
        while (font := ImageFont.truetype(FONT, size)).getlength(text) > W - 100: size -= 4
        draw.text((W / 2, y + H / 2), text, font=font, fill=ink, anchor="mm")
    out = os.path.join(REPO, "assets/props/paddock/team_signs.png")
    sheet.save(out)
    print(out, sheet.size, len(teams))


main()
