"""
The game's logo and app icon, "MM - Motorsport Manager", drawn as vectors: a chequered flag tearing off a
white M and a red M behind it. Writes logo.svg and icon.svg here, and from them assets/ui/logo.png (the
start screen, the header and the boot splash) and icon.png (transparent); then run
tools/make_icons.py for the Android launcher icons.

Run:  python tools/logo/make_logo.py      (needs fonttools and Google Chrome; CHROME= to say where it is)
Lettering: Oxanium (SIL Open Font License, Oxanium-OFL.txt), as outlines in the SVG.
"""
import os
import subprocess
import tempfile
from fontTools.pens.svgPathPen import SVGPathPen
from fontTools.pens.transformPen import TransformPen
from fontTools.ttLib import TTFont

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(os.path.dirname(HERE))
WHITE, RED = "#f4f4f6", "#e30613"
SLANT = 0.504          # how far everything leans, x per y
TOP, BASE = 105, 524   # the letters' height


def poly(points, x=0.0, wide=1.0):
    """Upright points (from the letter's bottom left corner), leaned and placed."""
    return "M" + " L".join(f"{x + u * wide + SLANT * (BASE - y):.1f} {y}" for u, y in points) + "Z"


# The first M breaks into the flag at its top left; the second one is whole, with a rounded shoulder and foot.
INNER = [(505, TOP), (657, TOP), (657, BASE), (518, BASE), (518, 262), (368, 474), (345, 474), (172, 276), (163, BASE)]
FIRST = [(0, BASE), (0, 147), (-88, 138), (-88, 121), (194, 121), (350, 312)] + INNER
W = 0.845


def second(x):
    p = lambda u, y: f"{x + u * W + SLANT * (BASE - y):.1f} {y}"
    r = 40
    d = f"M{p(r, BASE)} Q{p(0, BASE)} {p(0, BASE - r)} L{p(0, TOP + r)} Q{p(0, TOP)} {p(r + 8, TOP)} L{p(200, TOP)} L{p(350, 312)} "
    return d + " ".join("L" + p(u, y) for u, y in INNER) + "Z"


FLAG = [  # squares of the flag and the streaks it leaves
    "M390 26 L483 26 L449 75 L355 75Z", "M208 79 L300 79 L261 136 L168 136Z",
    "M449 77 L684 80 L547 87 L514 135 L405 135Z", "M261 138 L401 138 L335 229 L194 229Z",
    "M84 234 L187 234 L161 273 L57 273Z", "M331 231 L453 231 L405 299 L283 299Z",
    "M474 196 L585 196 L568 222 L452 224Z", "M424 279 L537 276 L522 297 L410 297Z",
    "M114 376 L461 338 L434 378Z",
]


def lettering(text, weight, height, x, base, slant=0.0, wide=1.0, gap=0.0):
    """The text's outlines with capitals this high; returns the path and where it ends."""
    font = TTFont(os.path.join(HERE, f"Oxanium-{weight}.ttf"))
    glyphs, cmap = font.getGlyphSet(), font.getBestCmap()
    s = height / font["OS/2"].sCapHeight
    out = []
    for ch in text:
        name = cmap[ord(ch)]
        pen = SVGPathPen(glyphs, ntos=lambda v: f"{v:.1f}")
        glyphs[name].draw(TransformPen(pen, (s * wide, 0, s * slant, -s, x, base)))
        out.append(pen.getCommands())
        x += glyphs[name].width * s * wide + gap
    return "".join(out), x - gap


def centred(text, middle, **k):
    _, end = lettering(text, x=0, **k)
    return lettering(text, x=middle - end / 2, **k)[0]


def logo():
    first_x, second_x = 428, 428 + 657 * W + 46
    # The name takes the whole width.
    def name(wide):
        a, x = lettering("MOTORSPORT", 800, 94, 24, 690, 0.27, wide, 3)
        b, x = lettering("MANAGER", 800, 94, x + 30, 690, 0.27, wide, 3)
        return a, b, x + 0.27 * 94
    wide = 1.0
    for _ in range(4):
        wide *= 1815 / name(wide)[2]
    a, b, end = name(wide)
    mid = 1845 / 2
    tag = centred("BUILD YOUR LEGACY", mid, weight=700, height=36, base=782, wide=1.25, gap=13)
    return f'''<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 1845 807" width="1845" height="807">
<path fill="{RED}" d="{' '.join(FLAG)}"/>
<path fill="{WHITE}" d="{poly(FIRST, first_x, W)}"/>
<path fill="{RED}" d="{second(second_x)}"/>
<path fill="{WHITE}" d="{a}"/><path fill="{RED}" d="{b}"/>
<path fill="{WHITE}" d="{tag}"/>
<path fill="{RED}" d="M76 767 L340 758 L340 774Z M1769 767 L1505 758 L1505 774Z"/>
</svg>'''


def icon():
    # Only the mark, with a little light on it: the flag tears off closer to the M than in the logo.
    flag = " ".join([
        "M328 250 L399 250 L372 286 L302 286Z", "M181 286 L252 286 L217 332 L146 332Z",
        "M373 286 L709 287 L447 304 L425 333 L339 332Z", "M217 332 L338 332 L286 405 L163 403Z",
        "M91 393 L166 393 L134 437 L61 437Z", "M287 405 L368 405 L327 457 L246 456Z",
        "M378 368 L548 360 L389 387 L361 388Z", "M70 511 L297 476 L272 502Z"])
    white = "M204 642 L388 407 L457 407 L472 482 L596 361 L695 361 L551 642 L473 642 L552 480 L421 608 L400 510 L297 642Z"
    lean = lambda u, y: f"{u + 0.512 * (642 - y):.1f} {y}"
    x, r = 588, 26
    red = (f"M{lean(x + r, 642)} Q{lean(x, 642)} {lean(x, 642 - r)} L{lean(x, 361 + r)} Q{lean(x, 361)} {lean(x + r + 6, 361)} L" +
           " L".join(lean(x + u, y) for u, y in ((98, 361), (186, 482), (248, 361), (347, 361), (347, 642), (269, 642), (265, 480), (200, 608), (180, 608), (96, 502), (92, 642))) + "Z")
    edge = (f"M{lean(x + r, 642)} Q{lean(x, 642)} {lean(x, 642 - r)} L{lean(x, 361 + r)} Q{lean(x, 361)} {lean(x + r + 6, 361)} " +
            f"Q{lean(x + 9, 363)} {lean(x + 9, 361 + r + 4)} L{lean(x + 9, 642 - r - 2)} Q{lean(x + 9, 640)} {lean(x + r, 642)}Z")
    left, right = 61, x + 347 + 0.512 * 281
    s = 930 / (right - left)
    return f'''<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 1024 1024" width="1024" height="1024">
<defs>
<linearGradient id="f" gradientUnits="userSpaceOnUse" x1="150" y1="250" x2="330" y2="511"><stop offset="0" stop-color="#ff3a40"/><stop offset="0.45" stop-color="#fb0710"/><stop offset="1" stop-color="#b80008"/></linearGradient>
<linearGradient id="r" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#ec0208"/><stop offset="1" stop-color="#9c0004"/></linearGradient>
<linearGradient id="w" x1="0" y1="0" x2="0" y2="1"><stop offset="0.35" stop-color="#ffffff"/><stop offset="1" stop-color="#dfe0e4"/></linearGradient>
</defs>
<g transform="translate({512 - (left + right) / 2 * s:.1f} {512 - 446 * s * 1.1:.1f}) scale({s:.4f} {s * 1.1:.4f})">
<path fill="url(#f)" d="{flag}"/>
<path fill="url(#w)" d="{white}"/><path fill="#c9cad0" d="M552 480 L421 608 L418 594 L546 478Z"/>
<path fill="url(#r)" d="{red}"/><path fill="#ff5a5e" d="{edge}"/>
</g></svg>'''


def render(svg, out, w, h):
    chrome = os.environ.get("CHROME", "google-chrome")
    with tempfile.TemporaryDirectory() as tmp:
        page = os.path.join(tmp, "p.html")
        with open(page, "w") as f:
            f.write(f"<body style='margin:0;background:transparent'><img src='file://{svg}' style='display:block;width:{w}px;height:{h}px'>")
        subprocess.run([chrome, "--headless=new", "--no-sandbox", "--disable-gpu", "--allow-file-access-from-files", "--hide-scrollbars",
                        "--default-background-color=00000000", f"--window-size={w},{h}", f"--screenshot={out}", f"file://{page}"],
                       check=True, stderr=subprocess.DEVNULL)


for name, svg, png, w, h in (("logo.svg", logo(), "assets/ui/logo.png", 1230, 538), ("icon.svg", icon(), "icon.png", 1024, 1024)):
    path = os.path.join(HERE, name)
    with open(path, "w") as f:
        f.write(svg)
    render(path, os.path.join(ROOT, png), w, h)
