"""
Rounded shapes for the game's people, shared by make_people.py and make_pitwall.py: tubes along a path for limbs,
lofted torsos, ellipsoid heads, hair, caps and full-face helmets. Metres, Z up, facing -Y.

A sink takes the faces: sink(points, part), where the part is whatever the script tells apart (a UV slot, a material).
"""
import math
from mathutils import Vector


def loft(sink, rings, part, caps=True):
    """Quads between rings of points; the ends closed."""
    n = len(rings[0])
    for a, b in zip(rings, rings[1:]):
        for i in range(n):
            j = (i + 1) % n
            sink([a[i], a[j], b[j], b[i]], part)
    if caps:
        sink(list(reversed(rings[0])), part); sink(rings[-1], part)


def column(sink, sections, part, seg=10, x=0.0, square=2.0):
    """An upright loft: sections (y, z, rx, ry); square > 2 flattens its sides."""
    def ring(y, z, rx, ry):
        out = []
        for k in range(seg):
            a = 2 * math.pi * (k + 0.5) / seg
            c, s = math.cos(a), math.sin(a)
            out.append(Vector((x + rx * math.copysign(abs(c) ** (2 / square), c), y + ry * math.copysign(abs(s) ** (2 / square), s), z)))
        return out
    loft(sink, [ring(*s) for s in sections], part)


def tube(sink, path, part, seg=8):
    """A limb: path of (point, radius), smooth through its joints."""
    pts = [Vector(p) for p, _ in path]
    rows, side = [], None
    for i, (_, r) in enumerate(path):
        d = (pts[min(i + 1, len(pts) - 1)] - pts[max(i - 1, 0)]).normalized()
        ref = Vector((1, 0, 0)) if side is None else side
        side = ref - d * ref.dot(d)
        if side.length < 0.1: side = Vector((0, 1, 0)) - d * d.y
        side.normalize()
        up = d.cross(side)
        rows.append([pts[i] + side * (r * math.cos(2 * math.pi * k / seg)) + up * (r * math.sin(2 * math.pi * k / seg)) for k in range(seg)])
    loft(sink, rows, part)


def ball(sink, c, r, part, seg=10, rings=7, keep=None, tilt=0.0):
    """An ellipsoid, radii r; keep(direction) chooses its faces (and may return another part)."""
    c, r = Vector(c), Vector(r)
    def p(i, j):
        a, t = math.pi * i / rings, 2 * math.pi * j / seg
        return Vector((math.sin(a) * math.sin(t), -math.sin(a) * math.cos(t), math.cos(a)))
    for i in range(rings):
        for j in range(seg):
            q = [p(i, j), p(i + 1, j), p(i + 1, j + 1), p(i, j + 1)]
            if i == 0: q = q[:3]
            elif i == rings - 1: q = [q[0], q[1], q[3]]
            m = sum(q, Vector()) / len(q)
            use = part if keep is None else keep(m.normalized())
            if use is None or use is False: continue
            sink([c + Vector((v.x * r.x, v.y * r.y, v.z * r.z)) for v in q], part if use is True else use)


# A 1.78 m adult, about seven heads tall: heights above the hip line (0.86 m standing) or from the ground.
SHOULDER = 0.555            # shoulder joint above the hip line
SHOULDER_X = 0.192
HEAD_Z = 0.795              # centre of the head above the hip line
HEAD = (0.084, 0.104, 0.122)


def shoe(sink, x, part, seg=8, y=0.0, z=0.0, out=0.0, boot=False):
    """Sole on the ground, toe at -Y, turned outwards by out radians; boot covers the ankle."""
    prof = [(0.088, 0.030, 0.030), (0.070, 0.041, 0.048), (0.015, 0.045, 0.054), (-0.060, 0.049, 0.043), (-0.125, 0.050, 0.031), (-0.170, 0.040, 0.024), (-0.190, 0.022, 0.016)]
    side = 1 if x > 0 else -1
    c, s = math.cos(out * side), math.sin(out * side)
    rows = []
    for yy, w, h in prof:
        rows.append([])
        for k in range(seg):
            a = 2 * math.pi * k / seg
            px, pz = w * math.cos(a), max(0.0, h + h * 1.05 * math.sin(a))
            rows[-1].append(Vector((x + px * c - yy * s, y + px * s + yy * c, z + pz)))
    loft(sink, rows, part)
    if boot: tube(sink, [((x, y + 0.022, z + 0.05), 0.050), ((x, y + 0.024, z + 0.15), 0.054), ((x, y + 0.026, z + 0.165), 0.050)], part, seg)


def head(sink, z, skin, hair=None, seg=12, rings=8, y=-0.012, x=0.0, long=False, face=True):
    """A head centred at height z on its neck, and its hair: over the top and down the nape."""
    tube(sink, [((x, y + 0.030, z - 0.185), 0.056), ((x, y + 0.022, z - 0.12), 0.050), ((x, y + 0.016, z - 0.05), 0.050)], skin, max(6, seg - 4))
    ball(sink, (x, y, z), HEAD, skin, seg, rings)
    if face:
        # jaw, nose and ears
        ball(sink, (x, y - 0.030, z - 0.062), (0.056, 0.064, 0.058), skin, max(8, seg - 2), 6)
        ball(sink, (x, y - 0.104, z - 0.018), (0.013, 0.020, 0.024), skin, 6, 4)
        for s in (-1, 1): ball(sink, (x + s * 0.083, y + 0.012, z - 0.012), (0.012, 0.022, 0.031), skin, 6, 4)
    if hair is not None:
        low = -0.75 if long else -0.42
        ball(sink, (x, y + 0.008, z + 0.010), [k * 1.09 for k in HEAD], hair, seg, rings,
             lambda d: d.z > 0.50 or (d.y > 0.10 and d.z > low) or (d.y > -0.25 and d.z > 0.1))


def cap(sink, z, part, seg=12, y=-0.01, x=0.0):
    ball(sink, (x, y + 0.004, z + 0.02), [k * 1.13 for k in HEAD], part, seg, 8, lambda d: d.z > 0.18)
    # its peak: a thin tongue ahead of the brow
    n = 6
    top = [Vector((x + 0.080 * math.cos(math.pi * k / n), y - 0.070 - 0.100 * math.sin(math.pi * k / n), z + 0.052 - 0.018 * math.sin(math.pi * k / n))) for k in range(n + 1)]
    low = [v - Vector((0, 0, 0.012)) for v in top]
    sink(top, part); sink(list(reversed(low)), part)
    for k in range(n): sink([low[k], low[k + 1], top[k + 1], top[k]], part)


def helmet(sink, z, shell, visor, stripe=None, trim=None, seg=16, rings=11, y=-0.005, x=0.0, k=1.0):
    """A full-face helmet: the visor's band in front, a stripe over the crown, the chin bar and its rubber edge."""
    r = Vector((0.132, 0.155, 0.158)) * k
    def part(d):
        front = -d.y
        if front > 0.42 and -0.12 < d.z < 0.42: return visor
        if stripe is not None and abs(d.x) < 0.2 and d.z > 0.42: return stripe
        return shell if d.z > -0.86 else None
    ball(sink, (x, y, z), r, shell, seg, rings, part)
    # chin bar, jutting out a little
    n = 8
    def bar(dy, dz, w): return [Vector((x + w * math.sin(-1.15 + 2.3 * i / n), y - dy * math.cos(-1.15 + 2.3 * i / n), z + dz)) for i in range(n + 1)]
    rows = [bar(0.150 * k, -0.018 * k, 0.130 * k), bar(0.176 * k, -0.040 * k, 0.136 * k), bar(0.172 * k, -0.095 * k, 0.122 * k), bar(0.130 * k, -0.128 * k, 0.095 * k)]
    for a, b in zip(rows, rows[1:]):
        for i in range(n): sink([a[i], a[i + 1], b[i + 1], b[i]], shell)
    column(sink, [(y, z - 0.150 * k, 0.082 * k, 0.095 * k), (y, z - 0.118 * k, 0.092 * k, 0.106 * k)], trim if trim is not None else visor, 10, x)


def headset(sink, z, part, y=-0.012, x=0.0, seg=8):
    """Ear cups, the band over the head and a microphone."""
    n = 7
    arc = [((x + 0.100 * math.cos(math.pi * i / n), y + 0.012, z + 0.004 + 0.138 * math.sin(math.pi * i / n)), 0.012) for i in range(n + 1)]
    tube(sink, arc, part, 5)
    for s in (-1, 1): ball(sink, (x + s * 0.094, y + 0.010, z - 0.008), (0.024, 0.040, 0.047), part, seg, 5)
    tube(sink, [((x - 0.098, y - 0.02, z - 0.035), 0.006), ((x - 0.080, y - 0.090, z - 0.070), 0.006), ((x - 0.026, y - 0.118, z - 0.076), 0.009)], part, 4)


def arm(sink, shoulder, elbow, hand, sleeve, forearm, glove, seg=8, w=1.0, short=False):
    """Deltoid, upper arm, forearm and hand in one run, bent at the elbow. short: the sleeve ends above the elbow."""
    s, e, h = Vector(shoulder), Vector(elbow), Vector(hand)
    u, d = (e - s).normalized(), (h - e).normalized()
    bend = (u + d).normalized()
    upper = [(s - u * 0.042, 0.030 * w), (s - u * 0.024, 0.049 * w), (s + u * 0.020, 0.059 * w), (s.lerp(e, 0.35), 0.055 * w), (s.lerp(e, 0.72), 0.049 * w)]
    lower = [(e - bend * 0.018, 0.045 * w), (e + bend * 0.018, 0.045 * w), (e.lerp(h, 0.30), 0.046 * w), (e.lerp(h, 0.70), 0.038 * w), (h, 0.030 * w)]
    if short:
        tube(sink, upper, sleeve, seg)
        tube(sink, [(s.lerp(e, 0.66), 0.041 * w)] + [(p, r * 0.9) for p, r in lower], forearm, seg)
    elif sleeve == forearm: tube(sink, upper + lower, sleeve, seg)
    else: tube(sink, upper + lower[:1], sleeve, seg); tube(sink, lower, forearm, seg)
    # the hand: palm and closed fingers, the thumb towards the body
    ref = Vector((1, 0, 0)) - d * d.x
    ref = ref.normalized() if ref.length > 0.2 else Vector((0, 0, 1))
    k = max(5, seg - 2)
    if glove != forearm: tube(sink, [(h - d * 0.045, 0.036 * w), (h - d * 0.035, 0.041 * w), (h, 0.036 * w)], glove, k)
    tube(sink, [(h - d * 0.01, 0.028), (h + d * 0.035, 0.040), (h + d * 0.075, 0.039), (h + d * 0.105, 0.024)], glove, k)


def leg(sink, x, part, seg=8, w=1.0):
    """Hip to ankle: thigh, knee and calf, a touch of bend."""
    s = 1 if x > 0 else -1
    a = abs(x)
    tube(sink, [((s * (a + 0.010), 0.022, 0.055), 0.047 * w), ((s * (a + 0.009), 0.028, 0.17), 0.052 * w), ((s * (a + 0.008), 0.030, 0.32), 0.063 * w), ((s * (a + 0.004), 0.010, 0.47), 0.061 * w),
                ((s * (a + 0.003), 0.000, 0.56), 0.067 * w), ((s * a, -0.002, 0.70), 0.080 * w), ((s * (a - 0.004), 0.003, 0.81), 0.087 * w), ((s * (a - 0.010), 0.005, 0.88), 0.086 * w), ((s * (a - 0.022), 0.006, 0.93), 0.066 * w)], part, seg)


# y, z above the hip line, half width, half depth: waist, ribs, chest forward, the shoulders' slope up to the neck
TORSO = [(0.004, 0.058, 0.150, 0.103), (0.002, 0.10, 0.152, 0.106), (0.000, 0.18, 0.147, 0.102), (-0.006, 0.28, 0.158, 0.111), (-0.010, 0.39, 0.176, 0.121), (-0.006, 0.48, 0.187, 0.116),
         (0.002, 0.545, 0.192, 0.099), (0.006, 0.585, 0.172, 0.082), (0.010, 0.615, 0.120, 0.071), (0.013, 0.640, 0.078, 0.064), (0.015, 0.665, 0.057, 0.056)]


def torso(sink, hip, part, seg=12, w=1.0, x=0.0, y=0.0):
    column(sink, [(y + yy, hip + z, rx * w, ry * (0.4 + 0.6 * w)) for yy, z, rx, ry in TORSO], part, seg, x, 2.3)


def hips(sink, hip, part, seg=12, w=1.0, x=0.0, y=0.0):
    """The seat of the trousers, joining both legs."""
    column(sink, [(y + 0.004, hip - 0.085, 0.030 * w, 0.040), (y + 0.005, hip - 0.055, 0.075 * w, 0.074), (y + 0.006, hip - 0.010, 0.140 * w, 0.094), (y + 0.006, hip + 0.035, 0.164 * w, 0.114), (y + 0.005, hip + 0.070, 0.161 * w, 0.114)], part, seg, x, 2.3)


def belt(sink, hip, z, h, part, seg=12, w=1.0, x=0.0, y=0.0, grow=1.03):
    """A band round the torso (a belt, a reflective strip)."""
    def at(v):
        for a, b in zip(TORSO, TORSO[1:]):
            if a[1] <= v <= b[1]:
                t = (v - a[1]) / (b[1] - a[1])
                return [p + (q - p) * t for p, q in zip(a, b)]
        return TORSO[0]
    column(sink, [(y + s[0], hip + v, s[2] * w * grow, s[3] * (0.4 + 0.6 * w) * grow) for v in (z, z + h) for s in [at(v)]], part, seg, x, 2.3)
