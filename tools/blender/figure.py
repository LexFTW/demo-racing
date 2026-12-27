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


def shoe(sink, x, part, seg=8, y=0.0, z=0.0):
    """Sole on the ground, toe at -Y."""
    prof = [(0.10, 0.045, 0.045), (0.05, 0.055, 0.055), (-0.06, 0.056, 0.047), (-0.15, 0.052, 0.036), (-0.195, 0.032, 0.022)]
    rows = []
    for yy, w, h in prof:
        rows.append([Vector((x + w * math.cos(2 * math.pi * k / seg), y + yy, z + max(0.0, h + h * 1.05 * math.sin(2 * math.pi * k / seg)))) for k in range(seg)])
    loft(sink, rows, part)


HEAD = (0.103, 0.120, 0.135)


def head(sink, z, skin, hair=None, seg=12, rings=8, y=-0.01, x=0.0, long=False):
    """A head centred at height z, and its hair: over the top and down the nape."""
    tube(sink, [((x, y + 0.022, z - 0.20), 0.055), ((x, y + 0.01, z - 0.07), 0.052)], skin, max(6, seg - 4))
    ball(sink, (x, y, z), HEAD, skin, seg, rings)
    if hair is not None:
        low = -0.75 if long else -0.35
        ball(sink, (x, y + 0.008, z + 0.010), [k * 1.09 for k in HEAD], hair, seg, rings,
             lambda d: d.z > 0.52 or (d.y > 0.05 and d.z > low))


def cap(sink, z, part, seg=12, y=-0.01, x=0.0):
    ball(sink, (x, y + 0.004, z + 0.02), [k * 1.12 for k in HEAD], part, seg, 8, lambda d: d.z > 0.22)
    # its peak: a thin tongue ahead of the brow
    n = 6
    top = [Vector((x + 0.095 * math.cos(math.pi * k / n), y - 0.085 - 0.105 * math.sin(math.pi * k / n), z + 0.052 - 0.018 * math.sin(math.pi * k / n))) for k in range(n + 1)]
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


def headset(sink, z, part, y=-0.01, x=0.0, seg=8):
    """Ear cups, the band over the head and a microphone."""
    n = 7
    arc = [((x + 0.122 * math.cos(math.pi * i / n), y + 0.01, z + 0.012 + 0.146 * math.sin(math.pi * i / n)), 0.013) for i in range(n + 1)]
    tube(sink, arc, part, 5)
    for s in (-1, 1): ball(sink, (x + s * 0.112, y + 0.008, z - 0.002), (0.030, 0.046, 0.054), part, seg, 5)
    tube(sink, [((x - 0.118, y - 0.02, z - 0.03), 0.008), ((x - 0.095, y - 0.115, z - 0.065), 0.008), ((x - 0.03, y - 0.142, z - 0.072), 0.010)], part, 4)


def arm(sink, shoulder, elbow, hand, sleeve, forearm, glove, seg=8, w=1.0):
    """Shoulder, sleeve, forearm and hand, one bend at the elbow."""
    s, e, h = Vector(shoulder), Vector(elbow), Vector(hand)
    ball(sink, s + Vector((0, 0, 0.012)), (0.062 * w, 0.066 * w, 0.064 * w), sleeve, seg, 5 if seg > 6 else 4)
    tube(sink, [(s, 0.056 * w), (s.lerp(e, 0.55), 0.052 * w), (e, 0.046 * w), (e + (h - e) * 0.12, 0.045 * w)], sleeve, seg)
    tube(sink, [(e - (h - e).normalized() * 0.01, 0.042 * w), (e.lerp(h, 0.35), 0.043 * w), (h, 0.034 * w)], forearm, seg)
    d = (h - e).normalized()
    ball(sink, h + d * 0.045, (0.040, 0.043, 0.050), glove, max(5, seg - 2), 5 if seg > 6 else 4)


def leg(sink, x, part, seg=8, w=1.0, top=0.885):
    tube(sink, [((x, 0.012, 0.05), 0.050 * w), ((x, 0.018, 0.26), 0.064 * w), ((x, 0.006, 0.47), 0.063 * w), ((x, 0.0, 0.68), 0.080 * w), ((x * 0.92, 0.0, top), 0.084 * w)], part, seg)


# y, z above the hip, half width, half depth
TORSO = [(0, 0.05, 0.168, 0.114), (0, 0.13, 0.160, 0.108), (0, 0.25, 0.172, 0.114), (-0.004, 0.40, 0.200, 0.126), (0, 0.475, 0.232, 0.116), (0.002, 0.53, 0.218, 0.100), (0.004, 0.575, 0.125, 0.080), (0.006, 0.61, 0.060, 0.060)]


def torso(sink, hip, part, seg=12, w=1.0, x=0.0, y=0.0):
    column(sink, [(y + yy, hip + z, rx * w, ry * (0.5 + 0.5 * w)) for yy, z, rx, ry in TORSO], part, seg, x, 2.5)


def hips(sink, hip, part, seg=12, w=1.0, x=0.0, y=0.0):
    """The seat of the trousers, above where the legs swing."""
    column(sink, [(y, hip + 0.012, 0.172 * w, 0.116), (y, hip + 0.075, 0.170 * w, 0.115)], part, seg, x, 2.5)


def belt(sink, hip, z, h, part, seg=12, w=1.0, x=0.0, grow=1.03):
    """A band round the torso (a belt, a reflective strip)."""
    def at(v):
        for a, b in zip(TORSO, TORSO[1:]):
            if a[1] <= v <= b[1]:
                t = (v - a[1]) / (b[1] - a[1])
                return [p + (q - p) * t for p, q in zip(a, b)]
        return TORSO[0]
    column(sink, [(s[0], hip + v, s[2] * w * grow, s[3] * (0.5 + 0.5 * w) * grow) for v in (z, z + h) for s in [at(v)]], part, seg, x, 2.5)
