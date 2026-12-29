"""
The cars' liveries: one mask per design (assets/liveries/<design>.png, 1024 x 384), painted by CarLivery's shader.

Each channel is a colour of the livery, laid over the main one in this order: red = second, green = third, blue = accent.
The edges are soft on purpose (a couple of texels): the shader cuts them at the middle, so they are sharp at any size.

  rows 0-223    the car from the side: z from -5.2 (rear) to 7.2 (nose) across, y from 2.9 (top) down to 0.2
  rows 224-383  from above, one half: the same z across, |x| from 0 (the centre line) down to 1.94; only on what faces up

Where things are, in the car's own units: airbox top (0, 2.5); engine cover, back to -4; sidepod -3.5..2.2, y 0.3..1.6; nose
2.5..7. Keep clear: sidepod sponsor z -0.3..1.5, y 1.0..1.5; number on the engine cover z -1.1..-0.4, y 1.45..2.1; from
above, the team's badge z 3.5..4.5 and the nose number z 5.5..6.

Run:  python3 tools/liveries/make_liveries.py [design...]
"""
import math
import os
import sys

from PIL import Image, ImageDraw, ImageFilter

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
OUT = os.path.join(ROOT, "assets", "liveries")
W, H, SIDE = 1024, 384, 224
Z0, UNIT, TOP = -5.2, W / 12.4, 2.9
SS = 4                                   # drawn this many times larger
R, G, B = 0, 1, 2


def curve(points, n=14):
    """A smooth line through the points (Catmull-Rom)."""
    out = []
    for i in range(len(points) - 1):
        a, b, c, d = points[max(i - 1, 0)], points[i], points[i + 1], points[min(i + 2, len(points) - 1)]
        for k in range(n):
            t = k / n
            out.append(tuple(.5 * (2 * q + (r - p) * t + (2 * p - 5 * q + 4 * r - s) * t * t + (3 * q - p - 3 * r + s) * t ** 3) for p, q, r, s in zip(a, b, c, d)))
    return out + [tuple(points[-1])]


class Design:
    def __init__(self): self.ch = [Image.new("L", (W * SS, H * SS), 0) for _ in range(3)]; self.dr = [ImageDraw.Draw(c) for c in self.ch]

    def px(self, p, top):
        z, v = p
        return (z - Z0) * UNIT * SS, ((SIDE + v * UNIT) if top else (TOP - v) * UNIT) * SS

    def poly(self, ch, pts, top=False, on=1):
        """A filled shape. Nothing drawn on the side runs over into the view from above, or the other way."""
        lo, hi = (SIDE * SS, H * SS - 1) if top else (0, SIDE * SS - 1)
        self.dr[ch].polygon([(x, min(hi, max(lo, y))) for x, y in (self.px(p, top) for p in pts)], fill=255 * on)

    def under(self, ch, pts, smooth=True, on=1):
        c = curve(pts) if smooth else list(pts); self.poly(ch, c + [(c[-1][0], 0), (c[0][0], 0)], on=on)

    def over(self, ch, pts, smooth=True, on=1):
        c = curve(pts) if smooth else list(pts); self.poly(ch, c + [(c[-1][0], 2.95), (c[0][0], 2.95)], on=on)

    def line(self, ch, pts, w0, w1=None, top=False, smooth=True, on=1):
        """A stroke along a line, w0 wide where it starts and w1 where it ends."""
        w1 = w0 if w1 is None else w1; c = curve(pts) if smooth else list(pts); n = len(c); L, Q = [], []
        for i, (x, y) in enumerate(c):
            (ax, ay), (bx, by) = c[max(i - 1, 0)], c[min(i + 1, n - 1)]; l = math.hypot(bx - ax, by - ay) or 1
            w = (w0 + (w1 - w0) * i / max(1, n - 1)) / 2; nx, ny = -(by - ay) / l * w, (bx - ax) / l * w
            L.append((x + nx, y + ny)); Q.append((x - nx, y - ny))
        self.poly(ch, L + Q[::-1], top, on)

    def slashes(self, ch, z, n, step, w, y0, y1, lean, shrink=0.0, on=1):
        """A row of leaning bars, the first at z; each one thinner by shrink."""
        for k in range(n):
            ww = w * (1 - shrink * k)
            if ww < 0.03: break
            a = z + step * k; self.poly(ch, [(a, y0), (a + ww, y0), (a + ww + lean * (y1 - y0), y1), (a + lean * (y1 - y0), y1)], on=on)

    def dots(self, ch, z0, z1, y0, y1, pitch, size, shape="dot", on=1):
        """A screen of dots (or squares, or triangles), each as big as size(z, y) says (0..1)."""
        r, y = 0, y0
        while y <= y1:
            z = z0 + (pitch / 2 if r % 2 and shape != "square" else 0)
            while z <= z1:
                s = max(0, min(1, size(z, y))) * pitch * 0.62
                if s > 0.018:
                    if shape == "dot": p = [(z + s * math.cos(a), y + s * math.sin(a)) for a in (math.pi * k / 7 for k in range(14))]
                    elif shape == "square": p = [(z - s * .82, y - s * .82), (z + s * .82, y - s * .82), (z + s * .82, y + s * .82), (z - s * .82, y + s * .82)]
                    else: p = [(z - s * 1.1, y - s * .7), (z + s * 1.1, y), (z - s * 1.1, y + s * .7)]
                    self.poly(ch, p, on=on)
                z += pitch
            y += pitch * (0.87 if shape != "square" else 1); r += 1

    def save(self, name):
        im = Image.merge("RGB", [c.resize((W, H), Image.BOX).filter(ImageFilter.GaussianBlur(1.0)) for c in self.ch])
        os.makedirs(OUT, exist_ok=True); im.save(os.path.join(OUT, name + ".png"), optimize=True)


# ---------------------------------------------------------------- the teams (our own designs, in each one's colours)

def ferrari(d):          # red; second black, third deep red, accent white
    keel = [(7.2, 0.48), (5.6, 0.70), (4.0, 0.74), (2.6, 0.62), (1.6, 0.60), (0.3, 0.72), (-1.2, 0.98), (-2.6, 1.32), (-4.2, 1.62)]
    d.under(R, keel)
    d.line(B, [(z, y + 0.075) for z, y in keel[1:]], 0.02, 0.10)
    d.line(G, [(z, y + 0.20) for z, y in keel[3:]], 0.02, 0.16)
    d.poly(R, [(-0.10, 2.95), (0.60, 2.95), (0.60, 2.28), (0.12, 2.28)])
    d.poly(R, [(2.9, -0.05), (1.9, 0.16), (1.9, -0.05)], True)
    d.line(B, [(2.95, 0.10), (3.4, 0.075)], 0.05, top=True)


def redbull(d):          # navy; second red, third blue, accent yellow
    d.poly(R, curve([(-4.4, 1.70), (-3.0, 1.98), (-1.6, 2.32), (-0.2, 2.42), (0.6, 2.30)]) + curve([(0.6, 2.24), (-0.9, 2.18), (-2.3, 1.74), (-4.4, 1.22)]))
    d.poly(R, curve([(2.3, 0.86), (1.0, 0.92), (-0.8, 0.88), (-2.4, 0.86), (-3.8, 0.98)]) + curve([(-3.8, 0.52), (-2.2, 0.52), (-0.4, 0.56), (1.2, 0.70), (2.3, 0.83)]))
    d.line(B, [(0.4, 2.20), (-0.95, 2.13), (-2.35, 1.67), (-4.3, 1.14)], 0.045, 0.06)
    d.line(B, [(1.6, 0.68), (-0.4, 0.485), (-2.2, 0.45), (-3.8, 0.45)], 0.03, 0.055)
    d.under(G, [(7.2, 0.50), (6.0, 0.66), (4.6, 0.72), (3.2, 0.62), (2.2, 0.50)])
    d.poly(B, [(6.42, 0), (6.30, 3), (7.2, 3), (7.2, 0)]); d.poly(R, [(6.20, 0), (6.08, 3), (6.36, 3), (6.42, 0)])


def mercedes(d):         # silver; second black, third dark silver, accent teal
    cut = [(1.95, 0.0), (1.45, 0.62), (0.2, 0.86), (-0.9, 1.10), (-1.9, 1.55), (-2.6, 2.10), (-3.0, 2.95)]
    d.poly(R, curve(cut) + [(-5.2, 2.95), (-5.2, 0)])
    d.line(B, [(2.05, 0.30), (1.45, 0.72), (0.2, 0.96), (-0.9, 1.20), (-1.82, 1.62), (-2.42, 2.12)], 0.03, 0.09)
    d.dots(B, -4.3, -1.5, 0.35, 2.2, 0.17, lambda z, y: 0.62 * min(1, max(0, (-1.75 - z - (y - 1.2) * .75) / 2.4)), "tri")
    d.under(R, [(7.2, 0.47), (5.8, 0.62), (4.4, 0.70), (3.0, 0.56), (2.2, 0.46)])
    d.line(B, [(6.9, 0.55), (5.8, 0.70), (4.4, 0.775), (3.0, 0.64), (2.0, 0.56)], 0.02, 0.06)
    d.line(B, [(6.2, 0.05), (4.7, 0.13), (3.3, 0.19), (2.3, 0.24)], 0.03, 0.05, top=True)


def mclaren(d):          # papaya; second anthracite, third deep orange, accent light blue
    wave = [(7.2, 0.66), (6.2, 0.88), (5.0, 0.92), (3.7, 0.74), (2.4, 0.62), (1.0, 0.74), (-0.4, 0.92), (-1.6, 0.98), (-2.7, 1.12), (-3.4, 1.42), (-4.3, 2.1)]
    d.under(R, wave)
    d.line(B, [(z, y + 0.07) for z, y in wave[2:]], 0.02, 0.075)
    d.line(R, [(z, y + 0.20) for z, y in wave[4:]], 0.02, 0.10)
    d.slashes(R, -1.45, 6, -0.25, 0.13, 1.72, 2.6, -0.55, 0.12)
    d.poly(R, [(0.16, 2.95), (0.60, 2.95), (0.60, 2.20), (0.30, 2.20)])
    d.line(R, [(3.3, 0.10), (2.0, 0.20)], 0.05, 0.12, top=True)


def astonmartin(d):      # green; second dark green, third black, accent lime
    low = [(7.2, 0.44), (5.4, 0.66), (3.9, 0.72), (2.4, 0.66), (0.8, 0.78), (-0.8, 0.94), (-2.2, 0.98), (-4.2, 1.18)]
    d.under(R, low)
    d.line(B, [(6.9, 0.60), (5.6, 0.86), (4.1, 0.95), (2.4, 0.80), (0.8, 0.88), (-0.8, 1.05), (-2.2, 1.10), (-4.2, 1.32)], 0.025, 0.065)
    d.poly(R, curve([(0.5, 2.6), (-0.4, 2.24), (-1.9, 1.90), (-4.3, 1.42)]) + [(-4.3, 2.95), (0.5, 2.95)])
    d.line(B, [(0.45, 2.46), (-0.5, 2.17), (-1.95, 1.83), (-4.3, 1.36)], 0.03, 0.06)
    d.under(G, [(2.2, 0.50), (0.9, 0.52), (-1.0, 0.50), (-3.6, 0.56)])
    d.poly(B, [(6.62, 0), (6.55, 3), (7.2, 3), (7.2, 0)])


def alpine(d):           # blue; second pink, third black, accent white
    d.under(G, [(7.2, 0.50), (5.6, 0.72), (4.0, 0.76), (2.4, 0.60), (0.6, 0.62), (-1.4, 0.72), (-4.2, 0.80)])
    d.poly(R, [(-1.55, 0), (-2.95, 2.95), (-5.2, 2.95), (-5.2, 0)])
    d.slashes(R, -1.40, 4, 0.24, 0.15, 0, 2.95, -0.475, 0.20)
    d.dots(B, -4.2, -1.9, 0.9, 2.2, 0.2, lambda z, y: 0.5 * max(0, (-2.7 - z) / 1.5), "tri")
    d.line(B, [(5.4, 0.80), (4.0, 0.84), (2.4, 0.68), (0.6, 0.70), (-1.2, 0.79)], 0.02, 0.055)
    d.poly(R, [(6.0, 0), (5.72, 3), (6.30, 3), (6.58, 0)]); d.poly(R, [(6.74, 0), (6.46, 3), (7.2, 3), (7.2, 0)])


def williams(d):         # navy; second blue, third light blue, accent white
    F = lambda ch, *p: d.poly(ch, p)
    F(R, (2.3, 0.2), (2.3, 0.80), (0.9, 0.62), (0.2, 0.2)); F(R, (0.2, 0.2), (0.9, 0.62), (-0.5, 0.92), (-1.3, 0.2)); F(G, (0.9, 0.66), (-0.45, 0.95), (-0.10, 0.68))
    F(R, (-0.62, 0.95), (-1.42, 0.2), (-2.3, 0.2), (-1.95, 1.18)); F(G, (-2.05, 1.18), (-2.4, 0.2), (-3.2, 0.2), (-3.0, 0.95)); F(R, (-3.1, 0.95), (-3.3, 0.2), (-4.3, 0.2), (-4.3, 1.30))
    F(R, (-2.0, 1.30), (-3.0, 1.06), (-3.35, 1.72)); F(G, (-3.1, 1.08), (-4.3, 1.42), (-3.5, 1.72)); F(R, (-1.1, 2.45), (-1.75, 1.42), (-3.2, 1.85), (-2.4, 2.35)); F(R, (-3.5, 1.80), (-4.3, 1.50), (-4.3, 2.1))
    F(R, (7.2, 0.2), (7.2, 0.62), (5.9, 0.70), (4.9, 0.2)); F(R, (4.8, 0.2), (5.75, 0.72), (4.0, 0.84), (3.3, 0.2)); F(G, (5.8, 0.75), (4.1, 0.87), (4.9, 0.95))
    d.line(B, [(6.6, 0.80), (5.0, 1.02), (3.6, 0.92), (2.3, 0.90), (1.0, 0.74)], 0.045, 0.02, smooth=False)
    d.line(B, [(0.45, 2.24), (-0.86, 2.27), (-1.62, 1.36)], 0.05, 0.04, smooth=False)


def racingbulls(d):      # white; second blue, third navy, accent red
    tail = [(-0.9, 0.0), (-1.05, 0.62), (-1.55, 1.12), (-2.3, 1.62), (-2.75, 2.2), (-2.9, 2.95)]
    d.poly(R, curve(tail) + [(-5.2, 2.95), (-5.2, 0)])
    d.dots(R, -3.4, 0.2, 0.3, 2.6, 0.19, lambda z, y: 1.15 * min(1, max(0, (0.45 - z - (y - .6) * .95) / 2.0)) if (z < -1.0 or y < 0.95) and (y < 1.42 or z < -1.2) else 0, "square")
    d.under(R, [(7.2, 0.52), (5.8, 0.74), (4.2, 0.80), (2.8, 0.60), (2.0, 0.44)])
    d.line(B, [(6.9, 0.62), (5.8, 0.83), (4.2, 0.89), (2.8, 0.69), (1.6, 0.53), (0.2, 0.44)], 0.03, 0.08)
    d.poly(B, [(-0.12, 2.95), (0.60, 2.95), (0.60, 2.30), (0.10, 2.30)]); d.poly(B, [(6.55, 0), (6.45, 3), (7.2, 3), (7.2, 0)])
    d.poly(G, curve([(-3.0, 0.0), (-3.25, 0.7), (-3.7, 1.3), (-4.3, 1.9)]) + [(-5.2, 1.9), (-5.2, 0)])


def haas(d):             # white; second black, third grey, accent red
    d.under(R, [(7.2, 0.72), (6.1, 0.94), (5.2, 0.90), (3.6, 0.62), (2.2, 0.56), (0.6, 0.66), (-0.8, 0.90)])
    d.poly(R, [(-0.75, 0), (-0.80, 0.90), (-1.50, 1.25), (-2.75, 2.95), (-5.2, 2.95), (-5.2, 0)])
    d.poly(B, [(-0.45, 0.76), (-0.62, 0.92), (-1.36, 1.30), (-2.55, 2.95), (-2.24, 2.95), (-1.17, 1.42), (-0.42, 0.99), (0.9, 0.78), (2.2, 0.66), (2.2, 0.60), (0.7, 0.70)])
    d.slashes(G, -3.0, 4, 0.36, 0.14, 0, 2.95, -0.72, 0.2)
    d.line(B, [(6.9, 0.84), (6.1, 1.02), (5.2, 0.98), (3.6, 0.70), (2.2, 0.62)], 0.05, 0.03)


def audi(d):             # titanium; second black, third dark titanium, accent red
    d.poly(R, [(-0.30, 0), (-0.30, 0.95), (-1.25, 0.95), (-1.25, 1.42), (-1.70, 1.42), (-1.70, 2.95), (-5.2, 2.95), (-5.2, 0)])
    d.poly(B, [(-0.12, 0), (-0.12, 0.95), (-0.30, 0.95), (-0.30, 0)]); d.poly(B, [(-1.52, 1.42), (-1.52, 2.95), (-1.70, 2.95), (-1.70, 1.42)])
    d.poly(B, [(-1.25, 0.95), (-1.25, 1.42), (-1.52, 1.42), (-1.52, 1.07), (-1.52, 0.95)])
    for k in range(5): d.poly(G, [(-2.2 - .32 * k, 0), (-2.2 - .32 * k, 2.95), (-2.28 - .30 * k, 2.95), (-2.28 - .30 * k, 0)])
    d.poly(R, [(7.2, 0), (7.2, 0.62), (5.2, 0.62), (4.9, 0.78), (2.4, 0.78), (2.1, 0.55), (-0.2, 0.55), (-0.2, 0)])
    d.poly(B, [(5.2, 0.66), (4.92, 0.82), (2.36, 0.82), (2.08, 0.59), (1.2, 0.59), (1.2, 0.545), (2.12, 0.545), (2.42, 0.77), (4.88, 0.77), (5.17, 0.61)])
    d.poly(B, [(6.35, 0), (6.35, 3), (6.55, 3), (6.55, 0)]); d.poly(R, [(6.55, 0), (6.55, 3), (7.2, 3), (7.2, 0)])


def cadillac(d):         # black; second white, third grey, accent silver
    front = [(2.55, 2.95), (2.2, 1.75), (1.75, 0.95), (0.9, 0.62), (-0.6, 0.50), (-2.2, 0.58), (-3.8, 0.86)]
    d.poly(R, curve(front) + [(-3.8, 0), (7.2, 0), (7.2, 2.95)])
    d.line(B, [(2.36, 2.2), (2.02, 1.72), (1.58, 1.02), (0.8, 0.72), (-0.6, 0.61), (-2.2, 0.69), (-3.8, 0.98)], 0.045, 0.06)
    for k in range(4): z = -1.7 - .5 * k; w = 0.20 - .035 * k; d.poly(B if k == 0 else G, [(z, 0.9), (z - w, 0.9), (z - w - .42, 1.5), (z - w - .1, 2.95), (z - .1, 2.95), (z - .42, 1.5)])
    d.dots(G, 2.4, 4.0, 0.4, 1.8, 0.15, lambda z, y: 0.55 * max(0, (3.5 - z) / 1.1), "dot")
    d.poly(R, [(6.6, 0), (6.6, 3), (7.2, 3), (7.2, 0)], on=0)


# ---------------------------------------------------------------- the paint shop's designs (LiveryTemplate), in any colours

def t_classic(d):
    low = [(7.2, 0.50), (5.6, 0.72), (4.0, 0.78), (2.4, 0.64), (0.8, 0.72), (-0.8, 0.92), (-2.4, 1.10), (-4.2, 1.42)]
    d.under(R, low); d.line(B, [(z, y + 0.09) for z, y in low[1:]], 0.025, 0.08); d.poly(B, [(6.55, 0), (6.45, 3), (7.2, 3), (7.2, 0)]); d.poly(R, [(-0.10, 2.95), (0.60, 2.95), (0.60, 2.28), (0.12, 2.28)])


def t_band(d):
    q = lambda a, w: [(a, 0), (a + w, 0), (a + w - 1.55, 2.95), (a - 1.55, 2.95)]
    d.poly(R, q(-1.55, 0.95)); d.poly(B, q(-0.50, 0.09)); d.poly(B, q(-1.74, 0.09)); d.poly(R, q(-2.35, 0.34)); d.poly(R, q(-2.80, 0.16))
    d.under(R, [(7.2, 0.50), (5.6, 0.70), (4.0, 0.74), (2.4, 0.56), (1.0, 0.46), (-0.5, 0.42)]); d.poly(R, [(6.0, 0), (5.75, 3), (6.45, 3), (6.70, 0)]); d.poly(B, [(6.80, 0), (6.55, 3), (6.64, 3), (6.89, 0)])


def t_arrow(d):
    d.poly(R, [(-5.2, 2.95), (-2.9, 2.95), (-1.35, 1.32), (-0.35, 0.90), (1.9, 0.72), (-0.5, 0.60), (-1.3, 0.20), (-5.2, 0)])
    d.line(B, [(-2.62, 2.95), (-1.20, 1.44), (-0.25, 1.00), (2.15, 0.76)], 0.09, 0.03, smooth=False)
    d.poly(R, [(7.2, 0), (7.2, 0.55), (4.2, 0.92), (6.1, 0.0)]); d.line(B, [(6.9, 0.68), (4.0, 1.02)], 0.03, 0.06, smooth=False)
    d.slashes(G, -2.6, 4, -0.34, 0.14, 0.3, 2.95, -0.55, 0.18)


def t_nose(d):
    d.poly(R, curve([(3.05, 2.95), (2.95, 1.62), (2.55, 1.05), (1.7, 0.72), (0.2, 0.62), (-1.8, 0.66), (-4.2, 0.86)]) + [(-4.2, 0), (7.2, 0), (7.2, 2.95)])
    d.line(B, [(2.86, 2.2), (2.74, 1.60), (2.35, 1.10), (1.6, 0.82), (0.2, 0.73), (-1.8, 0.77), (-4.2, 0.98)], 0.05, 0.08); d.line(B, [(3.24, 2.2), (3.18, 1.55), (2.86, 0.96), (2.3, 0.62)], 0.05, 0.03)


def t_fade(d):
    f = lambda z, y: 1.25 * min(1, max(0, (0.25 - z - (y - .7) * .7) / 2.7)); d.dots(R, -4.3, 0.3, 0.3, 2.6, 0.17, lambda z, y: 0 if (-1.12 < z and y > 1.36) else f(z, y))
    d.poly(R, [(-3.0, 0), (-3.6, 2.95), (-5.2, 2.95), (-5.2, 0)]); d.under(R, [(7.2, 0.48), (5.6, 0.68), (4.0, 0.72), (2.4, 0.56), (1.2, 0.44)])
    d.line(B, [(6.8, 0.60), (5.6, 0.77), (4.0, 0.81), (2.4, 0.66), (0.9, 0.58)], 0.03, 0.07); d.poly(B, [(6.65, 0), (6.58, 3), (7.2, 3), (7.2, 0)])


def t_chevron(d):
    for k in range(5): z = -1.25 - .52 * k; w = .34 - .05 * k; d.poly(B if k == 0 else R, [(z - .75, 0.0), (z, 1.12), (z - .95, 2.95), (z - .95 - w, 2.95), (z - w, 1.12), (z - .75 - w, 0.0)])
    d.poly(R, [(-4.1, 0), (-3.7, 1.12), (-4.3, 2.95), (-5.2, 2.95), (-5.2, 0)]); d.under(R, [(7.2, 0.50), (5.6, 0.70), (4.0, 0.76), (2.4, 0.58), (0.4, 0.52), (-1.5, 0.40)])
    for k in range(3): z = 6.62 - .34 * k; w = .20 - .045 * k; d.poly(B if k == 0 else R, [(z, 0), (z, 3), (z + w, 3), (z + w, 0)])


def t_wave(d):
    w = [(7.2, 0.56), (6.0, 0.84), (4.8, 0.90), (3.4, 0.68), (2.0, 0.58), (0.6, 0.76), (-0.8, 0.94), (-2.0, 1.00), (-3.0, 1.30), (-4.3, 2.0)]
    d.under(R, w); d.line(B, [(z, y + .10) for z, y in w[1:]], 0.03, 0.10); d.line(G, [(z, y + .27) for z, y in w[4:]], 0.02, 0.15); d.line(B, [(z, y - .15) for z, y in w[4:]], 0.02, 0.05)


def t_blade(d):
    d.slashes(R, -1.25, 6, -0.46, 0.34, 0, 2.95, -0.62, 0.10); d.slashes(B, -0.98, 2, 0.17, 0.07, 0, 2.95, -0.62, 0.3)
    d.poly(R, [(2.2, 0.0), (2.2, 0.60), (0.4, 0.74), (-0.6, 0.0)]); d.poly(R, [(6.9, 0), (6.9, 0.60), (3.2, 0.86), (4.6, 0.0)]); d.line(B, [(6.9, 0.70), (3.0, 0.96)], 0.03, 0.07, smooth=False)


def t_pixel(d):
    f = lambda z, y: 1.3 if (math.sin(z * 12.9 + y * 78.2) * 437.5) % 1 < min(1, max(0, (0.35 - z - (y - .7) * .8) / 2.5)) else 0
    d.dots(R, -4.2, 0.4, 0.3, 2.6, 0.22, lambda z, y: 0 if (-1.12 < z and y > 1.32) else f(z, y), "square"); d.dots(B, -3.4, 0.2, 0.3, 2.4, 0.22, lambda z, y: 1.3 if (math.sin(z * 41.3 + y * 17.7) * 911.3) % 1 < 0.07 and not (-1.12 < z and y > 1.32) else 0, "square")
    d.dots(R, 4.9, 7.2, 0.3, 1.4, 0.22, lambda z, y: 1.3 if (math.sin(z * 12.9 + y * 78.2) * 437.5) % 1 < (z - 4.7) / 1.8 and not 5.4 < z < 6.05 else 0, "square"); d.poly(B, [(6.72, 0), (6.72, 3), (7.2, 3), (7.2, 0)])


def t_facets(d): williams(d)


def t_split(d):
    c = [(-0.15, 0.0), (-0.25, 0.60), (-0.75, 0.95), (-1.35, 1.35), (-1.75, 1.95), (-2.0, 2.95)]; at = lambda k: [(z + k, y) for z, y in c]
    d.poly(R, curve(at(0)) + [(-5.2, 2.95), (-5.2, 0)]); d.line(B, at(0.17), 0.10); d.line(R, at(0.36), 0.06); d.line(B, at(-0.42), 0.05)
    d.under(R, [(7.2, 0.48), (5.6, 0.68), (4.0, 0.72), (2.4, 0.56), (0.6, 0.50), (-0.4, 0.46)]); d.poly(B, [(6.6, 0), (6.5, 3), (7.2, 3), (7.2, 0)])


def t_lines(d):
    b = [(6.9, 0.58), (5.6, 0.80), (4.0, 0.88), (2.4, 0.74), (0.8, 0.80), (-0.8, 0.98), (-2.2, 1.10), (-4.3, 1.42)]
    for k in range(3): d.line(B if k == 1 else R, [(z, y - .115 * k) for z, y in b], 0.035, 0.075)
    for k in range(2): d.line(R if k else B, [(0.42, 2.40 - .10 * k), (-0.6, 2.32 - .10 * k), (-1.9, 1.98 - .10 * k), (-4.2, 1.54 - .06 * k)], 0.05, 0.05)
    d.poly(R, [(6.62, 0), (6.55, 3), (7.2, 3), (7.2, 0)]); d.under(R, [(2.2, 0.44), (0.9, 0.46), (-1.0, 0.44), (-3.6, 0.48)])


SHOP = {"t_" + k: v for k, v in dict(classic=t_classic, band=t_band, arrow=t_arrow, nose=t_nose, fade=t_fade, chevron=t_chevron, wave=t_wave, blade=t_blade, pixel=t_pixel, facets=t_facets, split=t_split, lines=t_lines).items()}
TEAMS = dict(ferrari=ferrari, redbull=redbull, mercedes=mercedes, mclaren=mclaren, astonmartin=astonmartin, alpine=alpine, williams=williams, racingbulls=racingbulls, haas=haas, audi=audi, cadillac=cadillac)

if __name__ == "__main__":
    for name, fn in {**TEAMS, **SHOP}.items():
        if len(sys.argv) > 1 and name not in sys.argv[1:]: continue
        d = Design(); fn(d); d.save(name)
        print(name, os.path.getsize(os.path.join(OUT, name + ".png")))
