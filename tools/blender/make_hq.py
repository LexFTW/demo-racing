"""
The team's base (Sede), built in Blender (bpy): one glb per building with five objects, L1..L5 (the building at each
level: more wings, floors, glass and plant), and the campus's own props.

  hq_windtunnel   Túnel de viento: ribbed hall, the tunnel tube with its fan, control room, return loop
  hq_engine       Centro de motores: test cells with their exhausts, cooling towers, pipe rack
  hq_chassis      Taller de chasis: barrel-vaulted hangars with glazed gables, autoclaves
  hq_factory      Fábrica: sawtooth roofs, loading docks, silos, offices
  hq_offices      Comercial: curved glass building, atrium, terraces and a tower
  hq_simulator    Centro de pilotos: geodesic dome with the simulator, gym, pool
  hq_academy      Academia: kart track, clubhouse, stand
  hq_datacentre   Centro de datos: server halls, chillers, solar field, weather radar
  hq_testtrack    Pista de pruebas: circuit with kerbs, garages, gantry, floodlights
  hq_crane, hq_works, hq_gate, hq_stone, hq_lamp, hq_plinth, hq_bench, hq_kart   the campus's props

Every building stands on a 34 x 28 m plot centred on the origin (X across, Y deep; the front at -Y). "Team" is white
and takes the team's colour in the game; the rest are plain materials, merged when loading (MeshFlattener).
The centre lines of the two tracks are written in HqScenery.cs too, for what runs on them.

Run:  python3 tools/blender/make_hq.py [name...]      (writes to assets/props/hq). Metres, Z up.
"""
import math
import os
import random
import sys

import bpy  # noqa: I001
import bmesh
from mathutils import Matrix, Vector

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
OUT = os.path.join(ROOT, "assets", "props", "hq")

COLOURS = dict(   # linear rgb, roughness, metal, emission
    White=(0.84, 0.84, 0.83, 0.45, 0), Clad=(0.44, 0.45, 0.46, 0.5, 0), Slate=(0.105, 0.115, 0.135, 0.5, 0.1), Dark=(0.022, 0.024, 0.028, 0.55, 0),
    Roof=(0.20, 0.21, 0.225, 0.85, 0), RoofPale=(0.58, 0.585, 0.58, 0.85, 0), Concrete=(0.36, 0.355, 0.34, 0.9, 0), Paving=(0.42, 0.395, 0.355, 0.9, 0),
    PavingDark=(0.23, 0.225, 0.215, 0.9, 0), Asphalt=(0.052, 0.054, 0.060, 0.92, 0), Lawn=(0.115, 0.205, 0.045, 0.95, 0), Gravel=(0.50, 0.42, 0.29, 0.95, 0),
    RailGlass=(0.30, 0.42, 0.48, 0.1, 0.1), GlassA=(0.030, 0.085, 0.135, 0.07, 0.35), GlassB=(0.055, 0.135, 0.20, 0.07, 0.35), GlassC=(0.018, 0.050, 0.085, 0.07, 0.35),
    Steel=(0.42, 0.44, 0.47, 0.35, 0.6), Pipe=(0.60, 0.62, 0.64, 0.3, 0.5), Copper=(0.45, 0.20, 0.10, 0.4, 0.5), Wood=(0.32, 0.17, 0.075, 0.75, 0),
    Solar=(0.012, 0.022, 0.075, 0.15, 0.4), Water=(0.020, 0.20, 0.27, 0.04, 0.1), RedPaint=(0.55, 0.02, 0.02, 0.6, 0), WhitePaint=(0.80, 0.80, 0.80, 0.6, 0),
    Yellow=(0.80, 0.42, 0.015, 0.5, 0), Blue=(0.02, 0.10, 0.36, 0.5, 0), Rubber=(0.02, 0.02, 0.021, 0.9, 0), Track=(0.38, 0.075, 0.035, 0.9, 0),
    Team=(1, 1, 1, 0.42, 0),
)
GLOW = dict(Lit=((0.80, 0.50, 0.20), 0.25), Screen=((0.20, 0.62, 1.0), 1.3), Lamp=((1.0, 0.90, 0.72), 1.2), Beacon=((1.0, 0.05, 0.03), 1.5))
GLASS = ("GlassA", "GlassA", "GlassB", "GlassC")


def material(name):
    m = bpy.data.materials.get(name)
    if m: return m
    m = bpy.data.materials.new(name); m.use_nodes = True
    b = m.node_tree.nodes["Principled BSDF"]
    if name in GLOW:
        rgb, k = GLOW[name]
        b.inputs["Base Color"].default_value = (*rgb, 1); b.inputs["Emission Color"].default_value = (*rgb, 1); b.inputs["Emission Strength"].default_value = k
        b.inputs["Roughness"].default_value = 0.5
    else:
        r, g, bl, rough, metal = COLOURS[name]
        b.inputs["Base Color"].default_value = (r, g, bl, 1); b.inputs["Roughness"].default_value = rough; b.inputs["Metallic"].default_value = metal
    return m


# ---------------------------------------------------------------- shapes on the ground (counter-clockwise)

def rect(x, y, w, d): return [(x - w / 2, y - d / 2), (x + w / 2, y - d / 2), (x + w / 2, y + d / 2), (x - w / 2, y + d / 2)]


def rounded(x, y, w, d, r, seg=6):
    """A rectangle with round corners; r: one radius, or four (front left, front right, back right, back left)."""
    rs = [r] * 4 if not isinstance(r, (tuple, list)) else r
    out = []
    for (cx, cy, a0), q in zip(((-1, -1, 180), (1, -1, 270), (1, 1, 0), (-1, 1, 90)), rs):
        px, py = x + cx * (w / 2 - q), y + cy * (d / 2 - q)
        if q <= 0.01: out.append((px, py)); continue
        out += [(px + q * math.cos(math.radians(a0 + 90 * k / seg)), py + q * math.sin(math.radians(a0 + 90 * k / seg))) for k in range(seg + 1)]
    return out


def circle(x, y, r, n=32, a0=0.0): return [(x + r * math.cos(a0 + 2 * math.pi * k / n), y + r * math.sin(a0 + 2 * math.pi * k / n)) for k in range(n)]


def grow(poly, d):
    """The outline d metres further out (in, if negative)."""
    n = len(poly); out = []
    for i in range(n):
        a, b, c = Vector(poly[i - 1]), Vector(poly[i]), Vector(poly[(i + 1) % n])
        u, v = (b - a).normalized(), (c - b).normalized()
        n1, n2 = Vector((u.y, -u.x)), Vector((v.y, -v.x))
        k = n1 + n2; k = k / max(0.35, k.dot(n1))
        out.append(tuple(b + k * d))
    return out


def spline(points, step=1.2):
    """A closed smooth line through the points (Catmull-Rom), evenly sampled. The game repeats this one."""
    n = len(points); dense = []
    for i in range(n):
        p0, p1, p2, p3 = (Vector(points[(i + k - 1) % n]) for k in range(4))
        for k in range(16):
            t = k / 16
            dense.append(0.5 * ((2 * p1) + (p2 - p0) * t + (2 * p0 - 5 * p1 + 4 * p2 - p3) * t * t + (3 * p1 - p0 - 3 * p2 + p3) * t ** 3))
    lengths = [0.0]
    for a, b in zip(dense, dense[1:] + dense[:1]): lengths.append(lengths[-1] + (b - a).length)
    m = max(12, round(lengths[-1] / step)); out = []; j = 0
    for k in range(m):
        s = lengths[-1] * k / m
        while lengths[j + 1] < s: j += 1
        a, b = dense[j], dense[(j + 1) % len(dense)]
        out.append(tuple(a.lerp(b, (s - lengths[j]) / max(1e-6, lengths[j + 1] - lengths[j]))))
    return out


# ---------------------------------------------------------------- one object

class Build:
    def __init__(self, name, seed=1):
        self.name, self.bm, self.mats, self.rng = name, bmesh.new(), [], random.Random(seed)

    def mi(self, m):
        if m not in self.mats: self.mats.append(m)
        return self.mats.index(m)

    def face(self, pts, m):
        f = self.bm.faces.new([self.bm.verts.new(p) for p in pts]); f.material_index = self.mi(m); return f

    def box(self, c, s, m, rz=0.0, top=None):
        x, y, z = c; w, d, h = s[0] / 2, s[1] / 2, s[2] / 2
        co, si = math.cos(rz), math.sin(rz)
        def p(a, b, e): return (x + a * w * co - b * d * si, y + a * w * si + b * d * co, z + e * h)
        for q in (((-1, -1, -1), (1, -1, -1), (1, -1, 1), (-1, -1, 1)), ((1, 1, -1), (-1, 1, -1), (-1, 1, 1), (1, 1, 1)),
                  ((1, -1, -1), (1, 1, -1), (1, 1, 1), (1, -1, 1)), ((-1, 1, -1), (-1, -1, -1), (-1, -1, 1), (-1, 1, 1))):
            self.face([p(*k) for k in q], m)
        self.face([p(-1, -1, 1), p(1, -1, 1), p(1, 1, 1), p(-1, 1, 1)], top or m)
        if z - h > 0.3: self.face([p(-1, 1, -1), p(1, 1, -1), p(1, -1, -1), p(-1, -1, -1)], m)

    def prism(self, poly, z0, z1, side, top=None, under=False):
        n = len(poly)
        for i in range(n):
            a, b = poly[i], poly[(i + 1) % n]
            self.face([(*a, z0), (*b, z0), (*b, z1), (*a, z1)], side)
        if top is not None: self.face([(*p, z1) for p in poly], top)
        if under: self.face([(*p, z0) for p in reversed(poly)], side)

    def flat(self, poly, z, m): self.face([(*p, z) for p in poly], m)

    def rim(self, outer, inner, z0, z1, m, top=None):
        """A wall between two outlines (parapets, kerbs, ledges)."""
        n = len(outer)
        for i in range(n):
            j = (i + 1) % n
            a, b, c, d = outer[i], outer[j], inner[j], inner[i]
            self.face([(*a, z0), (*b, z0), (*b, z1), (*a, z1)], m)
            self.face([(*c, z0), (*d, z0), (*d, z1), (*c, z1)], m)
            self.face([(*a, z1), (*b, z1), (*c, z1), (*d, z1)], top or m)

    def cyl(self, c, r, h, m, n=16, axis="Z", r2=None, top=None):
        """c: the middle of its base (of its near end, for the other axes)."""
        r2 = r if r2 is None else r2
        def at(a, q, t):
            u, v = q * math.cos(a), q * math.sin(a)
            return (c[0] + u, c[1] + v, c[2] + t) if axis == "Z" else (c[0] + t, c[1] + u, c[2] + v) if axis == "X" else (c[0] + v, c[1] + t, c[2] + u)
        A = [2 * math.pi * k / n for k in range(n)]
        for k in range(n):
            a, b = A[k], A[(k + 1) % n]
            self.face([at(a, r, 0), at(b, r, 0), at(b, r2, h), at(a, r2, h)], m).smooth = True
        if r2 > 0.01: self.face([at(a, r2, h) for a in A], top or m)
        if axis != "Z" or c[2] > 0.3: self.face([at(a, r, 0) for a in reversed(A)], top or m)

    def rod(self, p, q, r, m, n=5):
        p, q = Vector(p), Vector(q); d = (q - p).normalized()
        u = d.cross(Vector((0, 0, 1)) if abs(d.z) < 0.9 else Vector((1, 0, 0))).normalized(); v = d.cross(u)
        ring = [u * math.cos(2 * math.pi * k / n) * r + v * math.sin(2 * math.pi * k / n) * r for k in range(n)]
        for k in range(n): self.face([p + ring[k], p + ring[(k + 1) % n], q + ring[(k + 1) % n], q + ring[k]], m).smooth = n > 10

    def tube(self, corners, r, bend, m, n=20):
        """One smooth pipe through the corners, with round elbows."""
        C = [Vector(c) for c in corners]; line = [C[0]]
        for a, b, c in zip(C, C[1:], C[2:]):
            p, q = b + (a - b).normalized() * bend, b + (c - b).normalized() * bend; o = p + q - b
            line += [o + ((p - o) * math.cos(t) + (q - o) * math.sin(t)) for t in (math.pi / 2 * k / 6 for k in range(7))]
        line.append(C[-1]); up = None; rings = []
        for i, p in enumerate(line):
            d = (line[min(i + 1, len(line) - 1)] - line[max(i - 1, 0)]).normalized()
            up = d.orthogonal().normalized() if up is None else (up - d * up.dot(d)).normalized(); v = d.cross(up)
            rings.append([p + up * r * math.cos(2 * math.pi * k / n) + v * r * math.sin(2 * math.pi * k / n) for k in range(n)])
        for a, b in zip(rings, rings[1:]):
            for k in range(n): self.face([a[k], a[(k + 1) % n], b[(k + 1) % n], b[k]], m).smooth = True

    def pipe(self, pts, r, m, n=8):
        for a, b in zip(pts, pts[1:]): self.rod(a, b, r, m, n)

    # ---------- façades

    def ledge(self, poly, z, m, out=0.22, h=0.28): self.rim(grow(poly, out), grow(poly, -0.02), z, z + h, m); self.face([(*p, z) for p in reversed(grow(poly, out))], m)

    def windows(self, poly, z0, floors, fh, step=1.9, sill=0.28, head=0.1, frame="Slate", lit=0.03, fins=0.0, sides=None, gap=0.0):
        """Glass on every side, pane by pane (each its own tone), with mullions. sill, head: the share of the storey left as
        wall below and above. fins: how far the mullions stand out. sides: only the edges it accepts (by their normal)."""
        n = len(poly)
        for i in range(n):
            a, b = Vector(poly[i]), Vector(poly[(i + 1) % n]); e = b - a; length = e.length
            if length < 0.3: continue
            u = e / length; nor = Vector((u.y, -u.x))
            if sides and not sides(nor): continue
            k = max(1, round(length / step)); w = length / k
            for f in range(floors):
                lo, hi = z0 + f * fh + fh * sill, z0 + (f + 1) * fh - fh * head
                for j in range(k):
                    p, q = a + u * (w * j + gap + 0.04) + nor * 0.04, a + u * (w * (j + 1) - gap - 0.04) + nor * 0.04
                    self.face([(*p, lo), (*q, lo), (*q, hi), (*p, hi)], "Lit" if self.rng.random() < lit else self.rng.choice(GLASS))
            if fins or not gap:
                d = max(fins, 0.10); z1 = z0 + floors * fh - fh * head
                for j in range(k + 1):
                    if length < 1.6 and j == k: continue
                    p = a + u * w * j; s = u * (0.05 if fins < 0.2 else 0.07)
                    l0, r0, l1, r1 = p - s, p + s, p - s + nor * d, p + s + nor * d; z = z0 + fh * sill
                    self.face([(*l1, z), (*r1, z), (*r1, z1), (*l1, z1)], frame); self.face([(*r1, z), (*r0, z), (*r0, z1), (*r1, z1)], frame); self.face([(*l0, z), (*l1, z), (*l1, z1), (*l0, z1)], frame)

    def ribs(self, poly, z0, z1, m, step=1.1, out=0.12, sides=None):
        """Trapezoidal cladding: a rib every so often."""
        n = len(poly)
        for i in range(n):
            a, b = Vector(poly[i]), Vector(poly[(i + 1) % n]); e = b - a
            if e.length < step: continue
            u = e.normalized(); nor = Vector((u.y, -u.x))
            if sides and not sides(nor): continue
            k = round(e.length / step)
            for j in range(k):
                p = a + e * ((j + 0.5) / k)
                l0, r0, l1, r1 = p - u * step * 0.3, p + u * step * 0.3, p - u * step * 0.18 + nor * out, p + u * step * 0.18 + nor * out
                self.face([(*l1, z0), (*r1, z0), (*r1, z1), (*l1, z1)], m); self.face([(*l0, z0), (*l1, z0), (*l1, z1), (*l0, z1)], m); self.face([(*r1, z0), (*r0, z0), (*r0, z1), (*r1, z1)], m)

    def roof(self, poly, z, m="Roof", rim="White", up=0.55, thick=0.35, over=0.0):
        """A flat roof behind its parapet."""
        o = grow(poly, over) if over else poly
        self.rim(o, grow(poly, -thick), z - (0.3 if over else 0), z + up, rim)
        if over: self.face([(*p, z - 0.3) for p in reversed(o)], rim)
        self.flat(grow(poly, -thick + 0.02), z + 0.08, m)

    def block(self, poly, floors, fh, wall="White", z0=0.0, glass="band", roof="Roof", rim=None, frame="Slate", fins=0.0, step=1.9, lit=0.03, sides=None):
        """A whole building: walls, windows by storey ("curtain", "band", "holes" or None), roof. Its top."""
        z1 = z0 + floors * fh
        self.prism(poly, z0, z1, frame if glass == "curtain" else wall)
        if glass == "curtain":
            self.windows(poly, z0, floors, fh, step, 0.06, 0.05, frame, lit, fins, sides)
            for f in range(1, floors): self.ledge(poly, z0 + f * fh - 0.14, wall, 0.18, 0.26)
        elif glass == "band": self.windows(poly, z0, floors, fh, step, 0.30, 0.20, frame, lit, fins, sides)
        elif glass == "holes": self.windows(poly, z0, floors, fh, step, 0.26, 0.20, frame, lit, 0, sides, gap=step * 0.16)
        self.roof(poly, z1, roof, rim or wall)
        return z1

    # ---------- what stands on the roofs and round the buildings

    def fan(self, x, y, z, r, axis="Z"):
        self.cyl((x, y, z), r, 0.22, "Steel", 14, axis, top="Dark")
        t = 0.24
        for k in range(3):
            a = math.pi * k / 3; dx, dy = math.cos(a) * r * 0.92, math.sin(a) * r * 0.92; ux, uy = -math.sin(a) * r * 0.10, math.cos(a) * r * 0.10
            P = [(-dx - ux, -dy - uy), (dx - ux, dy - uy), (dx + ux, dy + uy), (-dx + ux, -dy + uy)]
            self.face([(x + p, y + q, z + t) if axis == "Z" else (x + t, y + p, z + q) for p, q in P], "Clad")

    def ahu(self, x, y, z, w=2.6, d=1.7, h=1.3, fans=2, rz=False):
        """An air handling unit: louvred sides and fans on top."""
        if rz: w, d = d, w
        self.box((x, y, z + 0.1), (w + 0.3, d + 0.3, 0.2), "Dark"); self.box((x, y, z + 0.2 + h / 2), (w, d, h), "Pipe")
        for s in (-1, 1): self.box((x, y + s * d / 2, z + 0.25 + h * 0.45), (w * 0.86, 0.06, h * 0.6), "Slate")
        for k in range(fans):
            off = (k - (fans - 1) / 2) * (d if rz else w) / fans
            self.fan(x + (0 if rz else off), y + (off if rz else 0), z + 0.2 + h, min(w, d) * 0.36)

    def skylight(self, x, y, z, w=1.8, d=1.8): self.box((x, y, z + 0.2), (w, d, 0.4), "White"); self.flat(rect(x, y, w - 0.3, d - 0.3), z + 0.42, "GlassB")

    def solar(self, x, y, z, nx, ny, w=2.0, d=1.25, tilt=0.42, legs=False):
        for i in range(nx):
            for j in range(ny):
                px, py = x + (i - (nx - 1) / 2) * (w + 0.12), y + (j - (ny - 1) / 2) * (d + 0.75)
                a, b = z + 0.18 + (0.5 if legs else 0), z + 0.18 + (0.5 if legs else 0) + tilt + (0.3 if legs else 0)
                P = [(px - w / 2, py - d / 2, a), (px + w / 2, py - d / 2, a), (px + w / 2, py + d / 2, b), (px - w / 2, py + d / 2, b)]
                self.face([(p[0], p[1], p[2] - 0.05) for p in reversed(P)], "Clad"); self.face(P, "Pipe")
                self.face([(px + (p[0] - px) * 0.95, py + (p[1] - py) * 0.92, p[2] + 0.06) for k, p in enumerate(P)], "Solar")
                if legs:
                    for s in (-1, 1): self.rod((px + s * w * 0.35, py, z), (px + s * w * 0.35, py, (a + b) / 2), 0.05, "Steel", 4)

    def door(self, x, y, w, h, m="Slate", frame="White", facing=-1):
        self.box((x, y + facing * 0.05, h / 2 + 0.05), (w + 0.3, 0.12, h + 0.3), frame); self.box((x, y + facing * 0.09, h / 2), (w, 0.12, h), m)
        for k in range(1, 4): self.box((x, y + facing * 0.16, h * k / 4), (w, 0.03, 0.05), "Dark")

    def entrance(self, x, y, w, h=2.7, canopy="Team", out=2.2):
        """Glass doors under a canopy on thin posts."""
        self.box((x, y - 0.06, h / 2), (w, 0.14, h), "Slate")
        k = max(2, round(w / 1.2))
        for j in range(k): self.face([(x - w / 2 + w * j / k + 0.06, y - 0.15, 0.1), (x - w / 2 + w * (j + 1) / k - 0.06, y - 0.15, 0.1), (x - w / 2 + w * (j + 1) / k - 0.06, y - 0.15, h - 0.12), (x - w / 2 + w * j / k + 0.06, y - 0.15, h - 0.12)], "Lit" if j % 2 else "GlassB")
        self.box((x, y - out / 2, h + 0.25), (w + 1.2, out, 0.28), canopy)
        for s in (-1, 1): self.rod((x + s * (w / 2 + 0.3), y - out + 0.25, 0), (x + s * (w / 2 + 0.3), y - out + 0.25, h + 0.15), 0.07, "Steel", 6)

    def rail(self, pts, z, closed=False):
        """A glass balustrade."""
        for a, b in zip(pts, pts[1:] + (pts[:1] if closed else [])):
            if (Vector(b) - Vector(a)).length < 0.05: continue
            n = (Vector(b) - Vector(a)).normalized() * 0.03; a, b = Vector(a), Vector(b); k = Vector((n.y, -n.x))
            for u, v, o in ((a, b, k), (b, a, -k)): self.face([(*(u + o), z), (*(v + o), z), (*(v + o), z + 1.0), (*(u + o), z + 1.0)], "RailGlass")
            self.rod((*a, z + 1.03), (*b, z + 1.03), 0.045, "Steel", 4)

    def path(self, x, y, w, d, m="Paving"): self.prism(rect(x, y, w, d), 0, 0.10, "Concrete", m)

    def yard(self, x, y, w, d, m="Asphalt"): self.prism(rect(x, y, w, d), 0, 0.06, "Concrete", m)

    def bays(self, x, y, n, w=2.7, d=5.0):
        for k in range(n + 1): self.flat(rect(x + (k - n / 2) * w, y, 0.13, d), 0.075, "WhitePaint")

    def planter(self, x, y, w, d, h=0.5):
        self.rim(rect(x, y, w, d), rect(x, y, w - 0.3, d - 0.3), 0, h, "Concrete"); self.flat(rect(x, y, w - 0.28, d - 0.28), h - 0.08, "Lawn")
        k = max(1, round(max(w, d) / 1.0))
        for j in range(k):
            t = (j + 0.5) / k - 0.5; px, py = x + (t * (w - 0.4) if w > d else 0), y + (0 if w > d else t * (d - 0.4))
            self.blob(px, py, h + 0.1, 0.42 + 0.12 * self.rng.random())

    def blob(self, x, y, z, r, m="Lawn"):
        res = bmesh.ops.create_icosphere(self.bm, subdivisions=1, radius=r, matrix=Matrix.Translation((x, y, z)) @ Matrix.Diagonal((1, 1, 0.8, 1)))
        for f in {f for v in res["verts"] for f in v.link_faces}: f.material_index = self.mi(m); f.smooth = True

    def ball(self, c, r, m, sub=3):
        res = bmesh.ops.create_icosphere(self.bm, subdivisions=sub, radius=r, matrix=Matrix.Translation(c))
        for f in {f for v in res["verts"] for f in v.link_faces}: f.material_index = self.mi(m); f.smooth = True

    def parasol(self, x, y, z, m):
        self.rod((x, y, z), (x, y, z + 2.5), 0.04, "Steel", 5); self.cyl((x, y, z + 2.2), 1.35, 0.55, m, 8, r2=0.02)
        self.cyl((x, y, z + 0.72), 0.5, 0.06, "White", 10)
        for a in (0.6, 2.7, 4.8): self.box((x + 0.85 * math.cos(a), y + 0.85 * math.sin(a), z + 0.25), (0.42, 0.42, 0.5), "Wood", a)

    # ---------- tracks

    def strip(self, line, a, b, z, m, closed=True, every=None, alt=None):
        """The ground between two distances (a < b, + is right) from a line; alt: another material by turns."""
        n = len(line); rows = []
        for i in range(n):
            p, q = Vector(line[i - 1] if closed or i else line[0]), Vector(line[(i + 1) % n] if closed or i < n - 1 else line[-1])
            t = (q - p).normalized(); nor = Vector((t.y, -t.x)); c = Vector(line[i])
            rows.append((c + nor * a, c + nor * b))
        for i in range(n if closed else n - 1):
            if every and not every(i): continue
            (a0, b0), (a1, b1) = rows[i], rows[(i + 1) % n]
            self.face([(*b0, z), (*b1, z), (*a1, z), (*a0, z)], alt if alt and i % 2 else m)

    def track(self, line, w, kerb=0.5):
        """Tarmac with edge lines, kerbs in the corners (both sides) and what the cars leave on the racing line."""
        n = len(line); self.strip(line, -w / 2 - 0.5, w / 2 + 0.5, 0.05, "Asphalt")
        for s in (-1, 1): self.strip(line, s * w / 2 - 0.07, s * w / 2 + 0.07, 0.065, "WhitePaint")
        def turn(i):
            a, b, c = Vector(line[i - 3]), Vector(line[i]), Vector(line[(i + 3) % n]); u, v = b - a, c - b
            return math.atan2(u.x * v.y - u.y * v.x, u.dot(v))
        for s in (-1, 1): self.strip(line, *sorted((s * (w / 2 + 0.08), s * (w / 2 + 0.08 + kerb))), 0.08, "RedPaint", every=lambda i: abs(turn(i)) > 0.30, alt="WhitePaint")
        self.strip(line, -0.55, 0.55, 0.062, "Dark", every=lambda i: abs(turn(i)) > 0.16)

    def tyres(self, x, y, n, dx, dy, h=2):
        for k in range(n):
            for j in range(h): self.cyl((x + dx * k, y + dy * k, 0.32 * j), 0.36, 0.30, "RedPaint" if j == h - 1 and k % 2 else "WhitePaint" if j == h - 1 else "Rubber", 8, top="Rubber")

    def stand(self, x, y, w, rows, facing=-1, roof=True, z=0.0):
        """A grandstand along X looking to facing*Y, with seats and a canopy."""
        for r in range(rows):
            yy = y - facing * r * 0.85; h = 0.45 + 0.42 * r
            self.box((x, yy, h / 2), (w, 0.85, h), "Concrete")
            self.box((x, yy - facing * 0.12, h + 0.16), (w - 0.5, 0.4, 0.32), "Team" if r % 3 else "White")
        if roof:
            back = y - facing * (rows * 0.85); top = 0.45 + 0.42 * rows + 2.4
            k = max(2, round(w / 4))
            for j in range(k + 1):
                px = x - w / 2 + 0.3 + (w - 0.6) * j / k
                self.rod((px, back, 0), (px, back, top + 0.5), 0.10, "Steel", 6); self.rod((px, back, top + 0.4), (px, y + facing * 0.6, top + 0.1), 0.07, "Steel", 5)
            a, b = y + facing * 0.9, back - facing * 0.3
            lo, hi = min(a, b), max(a, b); za, zb = (top + 0.15, top + 0.55) if facing < 0 else (top + 0.55, top + 0.15)
            P = [(x - w / 2, lo, za), (x + w / 2, lo, za), (x + w / 2, hi, zb), (x - w / 2, hi, zb)]
            self.face([(p[0], p[1], p[2] + 0.12) for p in P], "White"); self.face(list(reversed(P)), "Clad")
            self.box((x, a, top + 0.2), (w, 0.10, 0.34), "Team")

    def floodlight(self, x, y, h, yaw=0.0):
        self.cyl((x, y, 0), 0.22, h, "Steel", 8, r2=0.12); self.box((x, y, h + 0.2), (2.2, 0.25, 1.1), "Slate", yaw)
        co, si = math.cos(yaw), math.sin(yaw)
        for i in range(3):
            for j in range(2):
                u = -0.7 + 0.7 * i; c = (x + u * co + 0.16 * si, y + u * si - 0.16 * co, h - 0.05 + 0.5 * j)
                self.box(c, (0.5, 0.08, 0.36), "Lamp", yaw)

    def done(self):
        mesh = bpy.data.meshes.new(self.name)
        for m in self.mats: mesh.materials.append(material(m))
        self.bm.to_mesh(mesh); self.bm.free()
        bpy.context.scene.collection.objects.link(bpy.data.objects.new(self.name, mesh))
        return sum(len(p.vertices) - 2 for p in mesh.polygons)


def front(nor): return nor.y < -0.5


# ---------------------------------------------------------------- the buildings

def windtunnel(L):
    b = Build(f"L{L}", 10 + L)
    ln = (15, 19, 23, 26, 28)[L - 1]; x0 = -15 if L > 3 else -ln / 2 - 1
    cx = x0 + ln / 2
    b.yard(0, -7.2, 32, 11); b.path(cx, -1.5, ln, 1.4)
    hall = rect(cx, 4.2, ln, 9.5); h = 8.2
    b.prism(hall, 0, h, "White"); b.ribs(hall, 1.1, h - 1.0, "White", 1.0); b.prism(grow(hall, 0.10), 0, 1.0, "Slate"); b.rim(grow(hall, 0.16), grow(hall, -0.1), h - 1.0, h - 0.25, "Team")
    b.windows(rect(cx, 4.2, ln - 1.5, 9.62), 4.3, 1, 2.4, 1.5, 0.1, 0.1, sides=front); b.roof(hall, h, "RoofPale", "White", 0.4)
    for k in range(int(ln // 4)): b.skylight(cx - ln / 2 + 2.6 + k * 4, 6.8, h, 2.4, 1.2)
    for k in range(min(L, 4)): b.ahu(cx - ln / 2 + 3 + k * 5.2, 2.4, h, 3.0, 1.8, 1.2)
    # The tunnel: a settling chamber, the contraction, the working section with its windows and the diffuser to the fan.
    y, z, big, small = -7.2, 3.3, 2.5 + 0.12 * L, 1.55
    tl = ln + (1.0 if L < 4 else 2.5); a = x0 - 0.5
    secs = [(0, big), (tl * 0.16, big), (tl * 0.30, small), (tl * 0.56, small), (tl * 0.90, big * 0.96), (tl, big * 0.96)]
    for (s0, r0), (s1, r1) in zip(secs, secs[1:]): b.cyl((a + s0, y, z), r0, s1 - s0, "Pipe", 28, "X", r2=r1)
    for s, r in [(0, big), (tl * 0.08, big), (tl * 0.16, big), (tl * 0.30, small), (tl * 0.56, small), (tl * 0.73, (small + big) / 2), (tl * 0.90, big * 0.96)]: b.cyl((a + s - 0.12, y, z), r + 0.16, 0.24, "Steel", 28, "X")
    b.cyl((a + tl * 0.38, y, z), small + 0.05, tl * 0.09, "GlassC", 28, "X"); b.box((a + tl * 0.425, y, z + small + 0.5), (tl * 0.12, 1.6, 1.0), "Team")
    for s in (0.05, 0.32, 0.54, 0.80): b.box((a + tl * s, y, z / 2 - 0.5), (0.5, 3.0, z - 1.0), "Slate"); b.box((a + tl * s, y, 0.15), (1.1, 3.8, 0.3), "Concrete")
    f = a + tl
    if L >= 2:
        b.cyl((f, y, z), big + 0.55, 2.4, "Slate", 32, "X"); b.cyl((f + 2.4, y, z), big + 0.75, 0.4, "Team", 32, "X"); b.cyl((f + 2.8, y, z), big + 0.35, 0.05, "Dark", 32, "X")
    else: b.cyl((f, y, z), big + 0.25, 0.5, "Team", 28, "X"); b.cyl((f + 0.5, y, z), big - 0.1, 0.05, "Dark", 28, "X"); f -= 2.3
    for k in range(9):
        t = 2 * math.pi * k / 9; r = big + (0.2 if L >= 2 else -0.2)
        P = [(0.35 * math.cos(t - 0.5), 0.35 * math.sin(t - 0.5)), (r * math.cos(t - 0.10), r * math.sin(t - 0.10)), (r * math.cos(t + 0.20), r * math.sin(t + 0.20)), (0.35 * math.cos(t + 0.5), 0.35 * math.sin(t + 0.5))]
        b.face([(f + 2.90, y + p, z + q) for p, q in P], "Clad")
    b.cyl((f + 2.86, y, z), 0.6, 0.45, "Team", 14, "X", r2=0.2)
    if L >= 3:                                   # control room
        room = rounded(-10.5, 11, 9, 4.6, 1.6); b.block(room, 2, 3.4, "White", glass="curtain", rim="Team")
        b.path(-4.5, 11, 3, 3)
    if L >= 4: b.box((cx, y + 3.6, h - 0.6), (tl * 0.7, 2.2, 0.25), "Clad"); b.block(rect(5.5, 11.3, 14, 4.2), 1, 4.2, "Clad", glass="band")
    if L >= 5:                                   # the return leg, over the roof
        r = 1.75; zz = h + 2.4; yy = 6.0
        x0, x1 = a + 1.6, a + tl - 1.8
        b.tube([(x0, y, z), (x0, y, zz), (x0, yy, zz), (x1, yy, zz), (x1, y, zz), (x1, y, z)], r, 2.7, "Pipe", 22)
        for k in range(4): x = x0 + 4 + (x1 - x0 - 8) * k / 3; b.cyl((x - 0.13, yy, zz), r + 0.14, 0.26, "Steel", 22, "X"); b.box((x, yy, h + 0.4), (0.4, 2.6, 0.8), "Slate")
        for x in (x0, x1): b.cyl((x, y, z + 2.6), r + 0.14, 0.26, "Steel", 22); b.cyl((x, y + 4.2, zz), r + 0.14, 0.26, "Steel", 22, "Y"); b.cyl((x, y + 8.6, zz), r + 0.14, 0.26, "Steel", 22, "Y")
    return b.done()


def engine(L):
    b = Build(f"L{L}", 20 + L)
    b.yard(0, -8.8, 32, 9); b.path(-2, -3.6, 22, 1.6)
    w = (15, 17, 20, 22, 22)[L - 1]; fl = 1 if L < 4 else 2
    main = rect(-3.5, 4.5, w, 12); h = 6.6 + (3.4 if fl == 2 else 0)
    b.prism(main, 0, h, "Slate"); b.ribs(main, 0.5, 5.6, "Slate", 0.9, 0.10, sides=lambda n: not front(n)); b.rim(grow(main, 0.12), grow(main, -0.1), 5.7, 6.2, "Team")
    b.windows(rect(-3.5, 4.5, w - 1, 12.1), 3.0, 1, 2.6, 1.6, 0.06, 0.06, sides=front)
    if fl == 2: b.windows(rect(-3.5, 4.5, w, 12), 6.5, 1, 3.4, 1.6, 0.12, 0.16, "White", fins=0.35)
    b.roof(main, h, "Roof", "White", 0.5); b.entrance(-3.5, -1.55, 4.8)
    for k in range(2 + L): b.ahu(-3.5 - w / 2 + 2.5 + (k % 4) * 4.4, 2.2 + (k // 4) * 4.4, h, 2.8, 1.8, 1.1)
    for k in range(int(w // 5)): b.box((-3.5 - w / 2 + 3 + k * 5, 9.2, h + 0.55), (3.4, 0.7, 0.6), "Pipe")
    # Test cells: thick concrete boxes, each with its door, silencer and exhaust.
    n = (2, 3, 4, 5, 6)[L - 1]; pitch = 4.6 if n < 6 else 4.4; x0 = -13.2
    for k in range(n):
        x = x0 + k * pitch
        b.box((x, -9.2, 2.1), (3.9, 5.2, 4.2), "Concrete", top="RoofPale"); b.box((x, -9.2, 4.3), (4.05, 5.35, 0.22), "White"); b.door(x, -11.8, 2.5, 2.9, "Team" if k % 2 == 0 else "White")
        b.cyl((x - 0.8, -7.8, 4.4), 0.62, 1.7, "Pipe", 12); b.cyl((x - 0.8, -7.8, 6.1), 0.34, 2.3, "Steel", 10); b.cyl((x - 0.8, -7.8, 8.4), 0.5, 0.28, "Dark", 10)
        b.box((x + 0.9, -9.6, 4.85), (1.3, 2.2, 0.9), "Pipe"); b.fan(x + 0.9, -9.6, 5.3, 0.5)
    # Pipe rack between the hall and the cells.
    x1 = x0 + (n - 1) * pitch
    for k in range(n): b.rod((x0 + k * pitch, -5.3, 0), (x0 + k * pitch, -5.3, 4.9), 0.10, "Steel", 6)
    for j, m in enumerate(("Copper", "Pipe", "Pipe", "Yellow")): b.rod((x0 - 1, -5.8 + j * 0.34, 5.0), (x1 + 1, -5.8 + j * 0.34, 5.0), 0.12, m, 7)
    if L >= 2:                                   # fuel tanks in their bund
        b.rim(rect(13, 8.6, 6.4, 6.4), rect(13, 8.6, 5.9, 5.9), 0, 0.9, "Concrete")
        for k in range(2): b.cyl((11.6 + k * 2.9, 8.6, 0.2), 1.25, 3.6, "White", 18, top="RoofPale"); b.cyl((11.6 + k * 2.9, 8.6, 2.6), 1.28, 0.45, "Team", 18)
    for i in range(max(0, L - 2)):               # cooling towers
        y = 2.6 - i * 4.0; b.cyl((13.6, y, 0), 1.7, 4.8, "White", 20, r2=1.35); b.cyl((13.6, y, 4.8), 1.55, 0.5, "Slate", 20); b.fan(13.6, y, 5.3, 1.2)
        for k in range(8): t = math.pi * k / 4; b.box((13.6 + 1.62 * math.cos(t), y + 1.62 * math.sin(t), 0.55), (0.5, 0.14, 0.9), "Dark", t + math.pi / 2)
    if L >= 5:                                   # design office on top of a glass link
        b.block(rounded(-3.5, 6, 12, 6, 2.2), 1, 3.4, "White", z0=h + 0.1, glass="curtain", rim="Team", step=1.6)
    return b.done()


def vault(b, cy, ln, w, rise, wall, cx=0.0, glass=True, ribs="Pipe"):
    """A barrel-vaulted hangar along X: walls, curved roof with its ribs, glazed gables."""
    seg = 14
    prof = [(cy - w / 2 * math.cos(math.pi * k / seg), wall + rise * math.sin(math.pi * k / seg)) for k in range(seg + 1)]
    x0, x1 = cx - ln / 2, cx + ln / 2
    b.prism(rect(cx, cy, ln, w), 0, wall, "White")
    for (ya, za), (yb, zb) in zip(prof, prof[1:]): b.face([(x0, ya, za), (x1, ya, za), (x1, yb, zb), (x0, yb, zb)], "RoofPale").smooth = True
    k = max(3, round(ln / 3.2))
    for i in range(k + 1):
        x = x0 + ln * i / k; e = 0.16
        for (ya, za), (yb, zb) in zip(prof, prof[1:]):
            def up(y, z): t = Vector(((y - cy) / (w / 2) ** 2, (z - wall) / rise ** 2)).normalized() if z > wall + 0.01 else Vector((math.copysign(1, y - cy), 0)); return y + t.x * 0.22, z + t.y * 0.22
            (yc, zc), (yd, zd) = up(ya, za), up(yb, zb)
            b.face([(x - e, yc, zc), (x + e, yc, zc), (x + e, yd, zd), (x - e, yd, zd)], "Team" if i in (0, k) else ribs)
            for s in (-1, 1): q = [(x + s * e, ya, za), (x + s * e, yb, zb), (x + s * e, yd, zd), (x + s * e, yc, zc)]; b.face(q if s > 0 else q[::-1], "Team" if i in (0, k) else ribs)
        for s in (-1, 1): b.box((x, cy + s * (w / 2 + 0.10), wall / 2), (0.34, 0.24, wall), "Clad")
    for s, x in ((-1, x0), (1, x1)):
        o = [(x, y, z) for y, z in prof]; b.face(o if s < 0 else o[::-1], "White")
        n = 8
        for i in range(n):                       # the gable's glass, in upright panes
            ya, yb = cy - w / 2 * 0.86 + w * 0.86 * i / n, cy - w / 2 * 0.86 + w * 0.86 * (i + 1) / n
            za, zb = (wall + rise * math.sqrt(max(0, 1 - ((y - cy) / (w / 2)) ** 2)) - 0.5 for y in (ya, yb)); X = x + s * 0.06; lo = wall + 0.25
            if min(za, zb) < lo + 0.2: continue
            q = [(X, yb - 0.08, lo), (X, ya + 0.08, lo), (X, ya + 0.08, za), (X, yb - 0.08, zb)]; b.face(q if s < 0 else q[::-1], b.rng.choice(GLASS) if glass else "Clad")
    return prof


def chassis(L):
    b = Build(f"L{L}", 30 + L)
    ln = (17, 20, 23, 26, 28)[L - 1]; cx = -1.5
    b.yard(0, -9.4, 32, 7.6); b.yard(15, 1, 3.4, 13)
    vault(b, 1.0, ln, 13.5, 4.6, 3.6, cx)
    b.windows(rect(cx, 1.0, ln - 2, 13.52), 0.6, 1, 2.8, 1.8, 0.1, 0.1, sides=lambda n: front(n))
    x1 = cx + ln / 2                             # big doors on the right gable, facing the yard
    b.box((x1 + 0.10, 1.0, 1.75), (0.16, 7.6, 3.5), "Team"); b.box((x1 + 0.14, 1.0, 1.6), (0.16, 6.9, 3.2), "Slate")
    for k in range(1, 5): b.box((x1 + 0.23, 1.0, 3.2 * k / 5), (0.04, 6.9, 0.07), "Dark")
    for k in range(3 + L): b.box((cx - ln / 2 + 2.2 + k * (ln - 4) / (2 + L), 1.0, 8.45), (1.5, 2.6, 0.35), "Clad"); b.flat(rect(cx - ln / 2 + 2.2 + k * (ln - 4) / (2 + L), 1.0, 1.2, 2.3), 8.64, "GlassA")
    b.entrance(cx + ln / 2 - 3.6, -5.8, 3.4)
    for k in range(1 + L):                       # autoclaves on their cradles, with the steam pipes
        x = -14 + k * 3.9; b.cyl((x, -11.2, 1.45), 1.05, 3.6, "Pipe", 18, "Y"); b.cyl((x, -11.45, 1.45), 1.20, 0.3, "Team" if k % 2 == 0 else "Slate", 18, "Y")
        for dy in (-10.4, -8.4): b.box((x, dy, 0.35), (1.7, 0.4, 0.6), "Slate")
        b.pipe([(x, -8.4, 2.4), (x, -8.4, 3.1), (x, -6.0, 3.1)], 0.12, "Copper", 7)
    if L >= 3: b.block(rect(-8, 11, 13, 5), 2, 3.4, "Clad", glass="band"); b.ahu(-11, 11, 6.8); b.ahu(-6.5, 11, 6.8)
    if L == 4: b.block(rounded(6.5, 11, 13, 5, (0, 2.2, 2.2, 0)), 1, 4.0, "White", glass="curtain", rim="Team")
    if L >= 5:
        vault(b, 10.6, 17, 6.4, 2.4, 3.2, 7.0)
        b.solar(-8, 11.2, 7.0, 3, 1)
    return b.done()


def sawtooth(b, x, y, w, d, z, n, h=2.1):
    """North lights: n teeth across X, the upright side glazed."""
    p = w / n
    for k in range(n):
        a = x - w / 2 + p * k; c = a + p
        P = [(a, z), (c, z), (a + 0.25, z + h)]
        for yy, rev in ((y - d / 2, False), (y + d / 2, True)): q = [(px, yy, pz) for px, pz in P]; b.face(q[::-1] if rev else q, "White")
        b.face([(a + 0.25, y - d / 2, z + h), (c, y - d / 2, z), (c, y + d / 2, z), (a + 0.25, y + d / 2, z + h)], "RoofPale")
        b.face([(a, y + d / 2, z), (a, y - d / 2, z), (a + 0.25, y - d / 2, z + h), (a + 0.25, y + d / 2, z + h)], "White")
        g = max(3, round(d / 1.8))
        for j in range(g):
            ya, yb = y - d / 2 + 0.3 + (d - 0.6) * j / g + 0.07, y - d / 2 + 0.3 + (d - 0.6) * (j + 1) / g - 0.07
            b.face([(a + 0.0, yb, z + 0.35), (a + 0.0, ya, z + 0.35), (a + 0.19, ya, z + h - 0.2), (a + 0.19, yb, z + h - 0.2)], b.rng.choice(GLASS))
        for j in range(1, 4):                    # seams of the sheets
            yy = y - d / 2 + d * j / 4; b.face([(a + 0.25, yy - 0.07, z + h + 0.03), (c, yy - 0.07, z + 0.03), (c, yy + 0.07, z + 0.03), (a + 0.25, yy + 0.07, z + h + 0.03)], "Clad")
        b.box((a + 0.22, y, z + h), (0.22, d + 0.1, 0.2), "Team")


def factory(L):
    b = Build(f"L{L}", 40 + L)
    w = (18, 21, 24, 25, 25)[L - 1]; cx = -16.2 + w / 2; h = 6.4
    b.yard(0, -10.4, 32.5, 6.8)
    hall = rect(cx, 0.6, w, 13.6)
    b.prism(hall, 0, h, "Clad"); b.ribs(hall, 0.9, h - 0.9, "Clad", 0.95); b.prism(grow(hall, 0.08), 0, 0.8, "Slate"); b.rim(grow(hall, 0.14), grow(hall, -0.1), h - 0.8, h, "White")
    sawtooth(b, cx, 0.6, w, 13.6, h, round(w / 4.2))
    docks = 2 + (L >= 3) + (L >= 4)
    for k in range(docks):                       # loading docks
        x = cx - w / 2 + 2.6 + k * 4.0; b.door(x, -6.2, 2.9, 3.3, "White", "Team"); b.box((x, -6.9, 0.55), (3.3, 1.2, 1.1), "Concrete")
        for s in (-1, 1): b.box((x + s * 1.35, -7.55, 0.7), (0.25, 0.18, 0.7), "Rubber")
        b.flat(rect(x - 2.0, -10.6, 0.13, 5.6), 0.075, "Yellow")
    ox = cx + w / 2 - 4.6                         # offices at the right end of the front
    b.block(rounded(ox, -7.0, 8.4, 3.4, (0.8, 1.6, 0, 0)), 1 if L < 3 else 2, 3.3, "White", glass="curtain", rim="Team", step=1.5); b.box((ox - 1, -9.0, 1.3), (2.2, 0.2, 2.6), "Lit"); b.box((ox - 1, -9.5, 2.9), (3.0, 1.4, 0.2), "Team")
    for k in range(L):                            # stacks
        x = cx - w / 2 + 2 + k * 1.5; b.cyl((x, 8.3, 0), 0.42, 11.2, "Steel", 12); b.cyl((x, 8.3, 10.0), 0.46, 0.7, "Team", 12); b.cyl((x, 8.3, 11.2), 0.52, 0.25, "Dark", 12)
    if L >= 2:                                    # silos
        for k in range(2 + (L >= 4)): x = cx + w / 2 + 2.2; y = 5.4 - k * 3.3; b.cyl((x, y, 1.4), 1.35, 5.2, "White", 18); b.cyl((x, y, 6.6), 1.35, 0.9, "RoofPale", 18, r2=0.3); b.cyl((x, y, 0.4), 0.4, 1.0, "Steel", 12, r2=1.3); b.cyl((x, y, 4.9), 1.38, 0.5, "Team", 18)
    if L >= 3:
        for k in range(3): b.ahu(cx - 6 + k * 5.4, 9.2, 0, 3.4, 2.0, 1.8, 2)
    if L >= 5:                                    # second hall behind, with solar
        hall2 = rect(cx + 1.5, 11.0, 21, 5.4); b.prism(hall2, 0, 7.6, "Slate"); b.ribs(hall2, 0.6, 6.8, "Slate", 0.95); b.roof(hall2, 7.6, "RoofPale", "Team", 0.4); b.solar(cx + 1.5, 11.0, 7.7, 9, 2)
    return b.done()


def offices(L):
    b = Build(f"L{L}", 50 + L)
    b.path(0, -9.6, 30, 8.4); fl = (1, 2, 2, 3, 3)[L - 1]
    b.flat(circle(0, -9.8, 3.3, 28), 0.115, "PavingDark"); b.rim(circle(0, -9.8, 2.5, 28), circle(0, -9.8, 2.2, 28), 0.1, 0.55, "Concrete"); b.flat(circle(0, -9.8, 2.25, 28), 0.42, "Water"); b.cyl((0, -9.8, 0.4), 0.22, 0.8, "Steel", 10)
    w = (16, 18, 20, 21, 21)[L - 1]; cx = -2.5 if L >= 3 else 0
    main = rounded(cx, 1.5, w, 10.5, (4.6, 4.6, 2.5, 2.5), 7)
    h = b.block(main, fl, 3.7, "White", glass="curtain", rim="White", step=1.55, fins=0.22 if L >= 4 else 0, lit=0.07)
    b.rim(grow(main, 0.55), grow(main, -0.1), h - 0.1, h + 0.35, "White"); b.face([(*p, h - 0.1) for p in reversed(grow(main, 0.55))], "Clad"); b.rim(grow(main, 0.62), grow(main, 0.5), h + 0.0, h + 0.25, "Team")
    b.entrance(cx, -3.8, 5.2, 2.9, "Team", 3.0)
    for k in range(4 - (L > 4) - (L < 3)): b.ahu(cx + w / 2 - 4 - k * 3.9, 4.2, h, 2.4, 1.6, 1.0, 2)
    b.solar(cx + 1, 0.4, h + 0.1, 4 + L // 2, 1)
    if L >= 2:                                    # terrace with parasols
        tx = cx + w / 2 + 3.0; b.prism(rect(12.6, -3.2, 7.2, 7.4), 0, 0.35, "Concrete", "Wood")
        for i in range(2):
            for j in range(2): b.parasol(10.9 + i * 3.4, -5.0 + j * 3.4, 0.35, "Team" if (i + j) % 2 == 0 else "White")
    if L >= 3:                                    # east wing, glass below and white above
        wing = rounded(12.2, 6.2, 8.6, 11, (0, 2.2, 2.2, 0)); t = b.block(wing, fl if L < 4 else fl - 1, 3.7, "White", glass="band", rim="Team", step=1.5)
        b.ahu(12.4, 8.5, t); b.rail([(8.6, 1.4), (15.8, 1.4)], t + 0.55)
        if L >= 4:                                # the wing's roof as a garden
            b.flat(rect(12.2, 4.4, 6.6, 5.0), t + 0.12, "Lawn")
            for i in range(3): b.blob(10 + i * 2.2, 3.2 + (i % 2) * 2.4, t + 0.5, 0.6)
    if L >= 4:                                    # atrium: a tall glass drum over the door
        drum = circle(cx, -3.2, 3.6, 22); t = fl * 3.7 + 1.6; b.prism(drum, 3.3, t, "Slate"); b.windows(drum, 3.3, 3, (t - 3.3) / 3, 1.0, 0.04, 0.04, "White", 0.12); b.roof(drum, t, "GlassB", "White", 0.35, 0.3, 0.25)
    if L >= 5:                                    # the tower
        tower = rounded(-11.8, 7.6, 8.6, 8.6, 2.6, 6); b.block(tower, 8, 3.5, "White", glass="curtain", rim="Team", step=1.45, lit=0.10, fins=0.25)
        t = 28.0; b.rim(grow(tower, 0.35), grow(tower, -0.05), t - 0.5, t + 0.9, "Team"); b.ahu(-11.8, 7.6, t, 3.6, 2.4, 1.3); b.rod((-11.8, 9.5, t), (-11.8, 9.5, t + 5.5), 0.10, "Steel", 6); b.box((-11.8, 9.5, t + 5.6), (0.3, 0.3, 0.3), "Beacon")
    for s in (-1, 1): b.planter(s * 6.6, -11.8, 5.0, 1.3); b.planter(s * 6.6, -7.6, 5.0, 1.3) if L >= 2 else None
    return b.done()


def geodome(b, x, y, z, r, sub=2, cut=0.0, strut="White", skin=None):
    """A geodesic dome: glass triangles between struts."""
    t = bmesh.new(); bmesh.ops.create_icosphere(t, subdivisions=sub, radius=1.0); c = Vector((x, y, z))
    keep = [f for f in t.faces if f.calc_center_median().z > cut]; edges = {e for f in keep for e in f.edges}
    for f in keep:
        ps = [v.co.copy() for v in f.verts]
        for p in ps: p.z = max(p.z, 0) if not skin else p.z
        b.face([c + p * r for p in ps], skin or b.rng.choice(GLASS))
    for e in edges:
        p, q = (v.co.copy() for v in e.verts)
        if not skin: p.z = max(p.z, 0); q.z = max(q.z, 0)
        if (p - q).length > 0.02: b.rod(c + p * (r + 0.05), c + q * (r + 0.05), 0.085, strut, 4)
    t.free()


def simulator(L):
    b = Build(f"L{L}", 60 + L)
    r = (5.6, 6.4, 7.2, 7.8, 8.4)[L - 1]; cx = -4.5 if L >= 2 else 0; cy = 2.0
    b.path(cx, -8.6, 7, 9.6); b.flat(circle(cx, cy, r + 3.0, 40), 0.11, "Paving")
    base = circle(cx, cy, r + 1.0, 40); b.prism(base, 0, 2.6, "White"); b.windows(base, 0, 1, 2.6, 1.3, 0.22, 0.16, "White", 0.12); b.rim(circle(cx, cy, r + 1.25, 40), circle(cx, cy, r - 0.3, 40), 2.6, 3.0, "Team"); b.flat(circle(cx, cy, r + 0.2, 40), 2.95, "RoofPale")
    geodome(b, cx, cy, 3.0, r - 0.3, 3 if L >= 3 else 2)
    b.entrance(cx, cy - r - 0.95, 4.0, 2.4, "Team", 2.2)
    if L >= 2:                                    # gym: glass, with a running deck on its roof
        gym = rounded(11.2, 5.4, 10.5, 12.5, (0.6, 2.2, 2.2, 0.6)); t = b.block(gym, 1 if L < 4 else 2, 3.8, "White", glass="curtain", rim="White", step=1.5)
        b.flat(rounded(11.2, 5.4, 9.2, 11.2, 2.0), t + 0.12, "Track"); b.flat(rounded(11.2, 5.4, 6.2, 8.2, 1.2), t + 0.15, "Lawn"); b.rail(grow(gym, -0.15), t + 0.5, True)
        for q in (0.75,): b.rim(rounded(11.2, 5.4, 9.2 - 2 * q, 11.2 - 2 * q, 1.6), rounded(11.2, 5.4, 9.0 - 2 * q, 11.0 - 2 * q, 1.5), t + 0.12, t + 0.14, "WhitePaint")
        b.path(3.6, 3, 5.4, 2.4)
    if L >= 3:                                    # pool
        b.path(11.2, -7.2, 10.5, 8.4, "Paving"); b.rim(rect(11.2, -7.2, 8.0, 5.0), rect(11.2, -7.2, 7.4, 4.4), 0.1, 0.24, "White"); b.flat(rect(11.2, -7.2, 7.5, 4.5), 0.16, "Water")
        for k in range(1, 4): b.flat(rect(11.2, -7.2 - 2.2 + k * 1.1, 7.2, 0.09), 0.18, "Blue" if k == 2 else "WhitePaint")
        for k in range(4): b.box((7.8 + k * 2.2, -10.6, 0.32), (0.7, 1.7, 0.16), "White"); b.box((7.8 + k * 2.2, -11.2, 0.55), (0.7, 0.14, 0.5), "Team")
    if L >= 4: b.solar(11.2, 5.6, 7.75, 3, 3)
    if L >= 5:                                    # a second dome: the medical and recovery unit
        x, y = -13.2, -8.4; b.flat(circle(x, y, 4.2, 28), 0.105, "Paving"); b.prism(circle(x, y, 3.5, 28), 0, 0.9, "White"); b.rim(circle(x, y, 3.6, 28), circle(x, y, 3.0, 28), 0.9, 1.15, "Team"); geodome(b, x, y, 1.1, 3.1, 2)
    return b.done()


KART = {1: [(-9, -3), (-2, -4.2), (6, -4), (10, 0.5), (7, 5), (0, 4.4), (-7, 6), (-11, 2)]}
KART[3] = [(-12, -2.6), (-4, -3.6), (5, -3.6), (11.6, -2.4), (13.4, 2.6), (10.0, 6.8), (5.6, 6.2), (1.6, 3.4), (-2.6, 4.6), (-6.6, 8.4), (-11.4, 7.8), (-13.6, 2.6)]


def academy(L):
    b = Build(f"L{L}", 70 + L)
    line = spline(KART[1] if L < 3 else KART[3], 1.0)
    b.track(line, 3.0 if L < 3 else 2.9, 0.42)
    i0 = min(range(len(line)), key=lambda k: abs(line[k][0]) + (100 if line[k][1] > 0 else 0)); sx, sy = line[i0]
    for k in range(6):
        for j in range(2): b.flat(rect(sx + (j - 0.5) * 0.45, sy - 1.25 + k * 0.5, 0.45, 0.5), 0.085, "WhitePaint" if (k + j) % 2 else "Dark")
    if L >= 2:                                    # gantry over the line
        for s in (-1, 1): b.rod((sx, sy + s * 2.4, 0), (sx, sy + s * 2.4, 3.2), 0.10, "Steel", 6)
        b.box((sx, sy, 3.3), (0.35, 5.0, 0.7), "Team")
    fl = 1 if L < 4 else 2; w = (10, 12, 13, 15, 15)[L - 1]
    b.path(0, -8.4, 27, 5.4); club = rounded(-4.5, -10.4, w, 4.8, (1.4, 1.4, 0, 0)); h = b.block(club, fl, 3.3, "White", glass="curtain", rim="Team", step=1.5)
    b.ahu(-6.5, -10.2, h, 2.4, 1.5, 0.9); b.solar(-1.6, -10.4, h + 0.05, 2 + L // 2, 1)
    for k in range(2 + min(L, 3)): b.door(4.6 + k * 2.5, -8.7, 1.9, 2.2, "Team" if k % 2 else "White", "Slate", 1)
    gw = (2 + min(L, 3)) * 2.5; b.box((4.6 + gw / 2 - 1.25, -10.3, 1.45), (gw, 3.2, 2.9), "Clad", top="RoofPale"); b.box((4.6 + gw / 2 - 1.25, -8.55, 2.95), (gw + 0.3, 0.5, 0.25), "Team")
    back = rect(4.6 + gw / 2 - 1.25, -10.3, gw, 3.2); b.ribs(back, 0.2, 1.7, "Clad", 0.8, 0.08, sides=front); b.windows(back, 0, 1, 2.9, 1.5, 0.62, 0.12, sides=front); b.rim(grow(back, 0.12), grow(back, -0.15), 2.65, 3.05, "White")
    for k in range(1 + L):                        # karts in a line
        x, y = 4.6 + k * 2.0, -6.9
        b.box((x, y, 0.2), (0.75, 1.5, 0.16), "Team" if k % 2 == 0 else "White"); b.box((x, y - 0.35, 0.42), (0.42, 0.35, 0.4), "Dark")
        for dx in (-1, 1):
            for dy in (-0.5, 0.5): b.cyl((x + dx * 0.48 - 0.1, y + dy, 0.17), 0.17, 0.2, "Rubber", 8, "X")
    b.tyres(-13.5 if L >= 3 else -13, 10.5 if L >= 3 else 7.6, 7, 0.75, 0.12); b.tyres(9.5, 10.6 if L >= 3 else 7.4, 6, 0.75, -0.25)
    if L >= 3: b.stand(1.8, 9.2, 7.5, 4, -1, L >= 4)
    if L >= 5:
        for x, y in ((-15.5, 11.5), (15.5, 11.5), (-15.5, -5), (15.5, -4.5)): b.floodlight(x, y, 8, math.atan2(-x, y))
    return b.done()


def datacentre(L):
    b = Build(f"L{L}", 80 + L)
    n = (1, 2, 2, 3, 3)[L - 1]; pitch = 10.4; x0 = -(n - 1) * pitch / 2 if L < 3 else -(n - 1) * pitch / 2 - (0 if n == 3 else 3)
    b.path(x0 + (n - 1) * pitch / 2, -6.6, n * pitch, 3.2)
    for k in range(n):
        x = x0 + k * pitch; hall = rect(x, 3.4, 9.2, 15.0); h = 6.2 if k != 1 or L < 5 else 9.4
        b.prism(hall, 0, h, "Slate"); b.ribs(hall, 0.5, h - 0.9, "Slate", 0.8, 0.09); b.rim(grow(hall, 0.12), grow(hall, -0.1), h - 0.8, h - 0.35, "Team")
        for j in range(3): b.box((x, -4.13, 1.6 + j * 1.3), (7.0 - j * 1.4, 0.10, 0.22), "Screen")       # light lines on the front
        b.box((x + 3.0, -4.15, 1.2), (1.5, 0.14, 2.4), "GlassB"); b.roof(hall, h, "Roof", "White", 0.7)
        for i in range(2):                        # chillers in two rows
            for j in range(2 + min(L, 3)): b.ahu(x - 2.1 + i * 4.2, -2.4 + j * 2.65, h, 3.4, 1.9, 1.2, 2)
        b.box((x, 3.4, h + 0.35), (0.7, 13.0, 0.5), "Pipe")
    if L >= 2:                                    # generators
        for k in range(1 + L // 2):
            x = -13.5 + k * 4.6; b.box((x, 12.4, 1.25), (3.8, 1.9, 2.3), "White"); b.box((x - 0.4, 11.43, 1.25), (2.2, 0.06, 1.4), "Dark"); b.cyl((x + 1.2, 12.4, 2.4), 0.18, 1.4, "Steel", 8)
    if L >= 3:                                    # solar field in front
        b.yard(-3.5, -11.0, 24, 5.6, "Gravel"); b.solar(-3.5, -11.0, 0, 10 if L < 5 else 11, 2, 2.0, 1.5, 0.5, True)
    if L >= 3:                                    # the weather radar: a white ball on its tower
        x, y = 13.4, -10.4; t = 5.0 + L
        for a in range(4): q = math.pi / 4 + a * math.pi / 2; b.rod((x + 1.5 * math.cos(q), y + 1.5 * math.sin(q), 0), (x + 0.9 * math.cos(q), y + 0.9 * math.sin(q), t), 0.10, "Steel", 5)
        for k in range(3):
            for a in range(4):
                q0, q1 = math.pi / 4 + a * math.pi / 2, math.pi / 4 + (a + 1) * math.pi / 2; r0, r1 = 1.5 - 0.2 * k, 1.3 - 0.2 * k
                b.rod((x + r0 * math.cos(q0), y + r0 * math.sin(q0), t * k / 3), (x + r1 * math.cos(q1), y + r1 * math.sin(q1), t * (k + 1) / 3), 0.05, "Steel", 4)
        b.cyl((x, y, t), 1.9, 0.3, "White", 18); geodome(b, x, y, t + 1.5, 2.1, 2, -0.75, "Clad", "White")
    if L >= 4:                                    # dishes
        for k, (x, y) in enumerate(((13.6, -4.2),)):
            b.cyl((x, y, 0), 0.5, 1.6, "Concrete", 10); b.cyl((x, y, 1.6), 0.18, 1.0, "Steel", 8); dish(b, x, y, 3.2, 1.9)
    return b.done()


def dish(b, x, y, z, r):
    """A satellite dish looking up and to the front."""
    look = Matrix.Translation((x, y, z)) @ Matrix.Rotation(math.radians(38), 4, "X"); rings = []
    for k in range(5): q = r * k / 4; rings.append([look @ Vector((q * math.cos(2 * math.pi * i / 18), q * math.sin(2 * math.pi * i / 18), 0.28 * q * q / r)) for i in range(18)])
    for c, d in zip(rings, rings[1:]):
        for i in range(18):
            j = (i + 1) % 18; q = [c[i], c[j], d[j], d[i]]
            if c is rings[0]: q = [c[0], d[j], d[i]]
            b.face(q[::-1], "White"); b.face(q, "White")
    tip = look @ Vector((0, 0, r * 0.75)); b.box(tip, (0.25, 0.25, 0.25), "Dark")
    for i in (0, 6, 12): b.rod(rings[4][i], tip, 0.035, "Steel", 4)


TEST = {1: [(-10, -5), (0, -5.6), (9, -5), (12.5, 0), (9, 5.4), (0, 5.8), (-9, 5.4), (-12.5, 0)]}
TEST[3] = [(-11, -6.6), (0, -7.0), (10.2, -6.6), (14.2, -2.4), (13.6, 4.2), (9.2, 8.6), (4.4, 7.6), (1.2, 3.8), (-2.8, 2.2), (-6.0, 4.8), (-8.6, 9.0), (-12.8, 8.4), (-14.4, 2)]


def testtrack(L):
    b = Build(f"L{L}", 90 + L)
    line = spline(TEST[1] if L < 3 else TEST[3], 1.2)
    if L >= 3:                                    # gravel outside the fast corners
        for p in (rounded(12.6, 9.4, 7, 6.4, 2.4), rounded(-13, 11.0, 7.4, 5.2, 2.2)): b.flat([(min(16.6, max(-16.6, x)), min(13.6, max(-13.6, y))) for x, y in p], 0.03, "Gravel")
    b.track(line, 3.5, 0.55)
    i0 = min(range(len(line)), key=lambda k: abs(line[k][0]) + (100 if line[k][1] > 0 else 0)); sx, sy = line[i0]
    for k in range(7):
        for j in range(2): b.flat(rect(sx + (j - 0.5) * 0.5, sy - 1.5 + k * 0.5, 0.5, 0.5), 0.085, "WhitePaint" if (k + j) % 2 else "Dark")
    for k in range(6): b.box((sx - 2.2 - k * 1.7, sy + (0.9 if k % 2 else -0.9), 0.075), (0.12, 1.2, 0.01), "WhitePaint")
    y0 = sy - 5.3                                 # pit lane and garages
    b.yard(0, sy - 3.2, 22, 2.0); n = (3, 4, 5, 6, 6)[L - 1]; w = n * 3.0 + 0.6
    b.box((0, y0 + 0.2, 1.7), (w, 3.2, 3.4), "White", top="Roof"); b.roof(rect(0, y0 + 0.2, w, 3.2), 3.4, "RoofPale", "Team", 0.35, 0.25)
    b.windows(rect(0, y0 + 0.2, w - 0.8, 3.22), 0, 1, 3.4, 1.5, 0.52, 0.14, sides=front); b.box((0, y0 - 1.42, 0.7), (w - 0.4, 0.06, 0.5), "Team")
    for k in range(n): x = (k - (n - 1) / 2) * 3.0; b.door(x, y0 + 1.8, 2.4, 2.5, "Dark" if k % 3 == 1 else "Slate", "Team", 1)
    b.ahu(-w / 4, y0, 3.4, 2.2, 1.3, 0.8); b.ahu(w / 4, y0, 3.4, 2.2, 1.3, 0.8)
    if L >= 2:                                    # timing gantry
        for s in (-1, 1): b.rod((sx + 2.0, sy + s * 2.8, 0), (sx + 2.0, sy + s * 2.8, 4.0), 0.13, "Steel", 6)
        b.box((sx + 2.0, sy, 4.1), (0.5, 6.0, 0.9), "Slate"); b.box((sx + 1.72, sy, 4.1), (0.06, 5.4, 0.6), "Team"); b.box((sx + 2.28, sy, 4.1), (0.06, 5.4, 0.6), "Team")
    if L >= 3: b.block(rounded(w / 2 + 3.0, y0 + 0.3, 5.0, 3.4, (0.8, 1.6, 1.6, 0.8)), 2 if L < 5 else 3, 3.1, "White", glass="curtain", rim="Team", step=1.3)   # race control
    if L >= 4:
        b.stand(6.4, -3.4, 7.5, 4, -1, True)
        for x, y in ((-15.8, -9.5), (15.8, -9.5), (15.9, 12.6), (-15.9, 12.9)): b.floodlight(x, y, 10, math.atan2(-x, y))
    b.tyres(13.6 if L >= 3 else 12, 12.4 if L >= 3 else 8.8, 5, -0.78, 0.1); b.tyres(-15.6 if L >= 3 else -15, 12.6 if L >= 3 else 5.4, 5, 0.78 if L >= 3 else 0.2, 0.02 if L >= 3 else 0.75)
    return b.done()


# ---------------------------------------------------------------- the campus's props

def crane(_):
    b = Build("hq_crane"); s = 0.62
    def mast(p, q, half, step, m="Yellow"):
        p, q = Vector(p), Vector(q); d = q - p; n = round(d.length / step); u = d.normalized(); a = Vector((0, 1, 0)); c = u.cross(a).normalized()
        C = [a * i * half + c * j * half for i, j in ((-1, -1), (1, -1), (1, 1), (-1, 1))]
        for k in C: b.rod(p + k, q + k, 0.08, m, 4)
        for i in range(n):
            x, y = p + d * (i / n), p + d * ((i + 1) / n)
            for j in range(4): b.rod(x + C[j], y + C[(j + 1) % 4], 0.045, m, 3); b.rod(x + C[j], x + C[(j + 1) % 4], 0.04, m, 3)
    b.box((0, 0, 0.4), (3.4, 3.4, 0.8), "Concrete"); mast((0, 0, 0.8), (0, 0, 23), s, 1.5); b.box((0, 0, 23.4), (1.7, 1.7, 0.8), "Slate")
    b.box((1.3, -1.0, 24.2), (1.4, 1.2, 1.7), "White"); b.box((2.02, -1.0, 24.4), (0.06, 1.0, 1.0), "GlassA")
    mast((0.8, 0, 24.6), (19, 0, 24.6), 0.45, 1.4); mast((-0.8, 0, 24.6), (-7, 0, 24.6), 0.45, 1.4); b.box((-6.2, 0, 23.4), (1.9, 1.5, 2.2), "Concrete")
    mast((0, 0, 24), (0, 0, 28.6), 0.35, 1.4); b.rod((0, 0, 28.6), (13, 0, 25.0), 0.05, "Steel", 3); b.rod((0, 0, 28.6), (-6.5, 0, 25.0), 0.05, "Steel", 3)
    b.rod((11, 0, 24.2), (11, 0, 13.6), 0.04, "Dark", 3); b.box((11, 0, 24.0), (1.1, 0.9, 0.35), "Slate"); b.box((11, 0, 13.2), (3.6, 0.35, 0.35), "Steel"); b.box((11, 0, 12.8), (3.6, 0.5, 0.18), "Copper"); b.box((0, 0, 28.8), (0.3, 0.3, 0.3), "Beacon")
    return b.done()


def works(_):
    """A building site to stand in a corner of the plot: hoarding, a digger, a heap, pipes and a scaffold."""
    b = Build("hq_works", 3)
    for k in range(8): b.box((-7 + k * 2, -5.4, 0.95), (1.94, 0.08, 1.9), "Team" if k % 3 == 0 else "White"); b.box((-7 + k * 2 - 0.97, -5.4, 1.0), (0.10, 0.14, 2.0), "Steel")
    for k in range(5): b.box((8, -4.4 + k * 2, 0.95), (0.08, 1.94, 1.9), "White")
    b.yard(0, 0, 15.6, 10.4, "Gravel")
    for x, y, r in ((-4.6, 1.8, 1.7), (-3.2, 2.8, 1.3), (-5.6, 3.0, 1.1)): b.cyl((x, y, 0), r, r * 0.85, "Wood", 9, r2=0.15)
    for k in range(5): b.rod((-1.6, -3.4 + k * 0.42, 0.25), (3.0, -3.4 + k * 0.42, 0.25), 0.19, "Pipe", 8)
    for k in range(3): b.box((5.4, -2.6, 0.25 + k * 0.42), (2.6, 1.6, 0.34), "Concrete")
    # Digger
    for s in (-1, 1): b.box((2.4, 1.6 + s * 1.0, 0.45), (3.4, 0.5, 0.9), "Rubber")
    b.box((2.4, 1.6, 1.0), (2.2, 1.4, 0.3), "Slate"); b.box((3.0, 1.6, 1.75), (2.4, 2.1, 1.2), "Yellow"); b.box((1.7, 1.1, 2.5), (1.2, 1.0, 1.6), "GlassC"); b.box((1.7, 1.1, 3.35), (1.35, 1.15, 0.12), "Yellow")
    b.pipe([(1.2, 2.1, 1.9), (-0.9, 2.1, 4.0), (-2.4, 2.1, 2.2)], 0.24, "Yellow", 6); b.box((-2.5, 2.1, 1.7), (0.9, 1.1, 0.9), "Slate")
    for i in range(4):                            # scaffold
        for j in range(2): b.rod((-1 + i * 2.2, 4.0 + j * 1.0, 0), (-1 + i * 2.2, 4.0 + j * 1.0, 6.4), 0.05, "Steel", 4)
    for z in (2.0, 4.0, 6.0): b.box((2.3, 4.5, z), (6.8, 1.0, 0.09), "Wood"); b.rod((-1, 4.0, z + 1), (5.6, 4.0, z + 1), 0.04, "Steel", 4)
    return b.done()


def gate(_):
    """The way in: gatehouse under a wing roof, barriers, and the stone with the team's colour."""
    b = Build("hq_gate")
    house = rounded(0, 0, 3.2, 5.4, 1.2); b.block(house, 1, 3.0, "White", glass="curtain", step=1.1, lit=0.3)
    b.prism(rounded(0, 0, 19, 7.4, 2.6), 4.5, 4.95, "White", "RoofPale", True); b.rim(rounded(0, 0, 19.2, 7.6, 2.7), rounded(0, 0, 18.8, 7.2, 2.5), 4.55, 4.9, "Team")
    for x in (-8, 8):
        for y in (-2, 2): b.rod((x, y, 0), (x, y, 4.5), 0.14, "Steel", 8)
    b.rod((0, 0, 3.4), (0, 0, 4.5), 0.5, "White", 10)
    for s in (-1, 1):
        b.box((s * 2.4, -1.2, 0.6), (0.5, 0.5, 1.2), "Slate")
        for k in range(8): b.box((s * (2.8 + 0.35 + k * 0.62), -1.2, 1.05), (0.62, 0.10, 0.16), "RedPaint" if k % 2 else "WhitePaint")
    return b.done()


def stone(_):
    b = Build("hq_stone"); b.prism(rounded(0, 0, 11, 2.2, 0.8), 0, 0.5, "Concrete", "Lawn"); b.box((0, 0, 1.6), (9, 0.5, 2.3), "White"); b.box((0, 0, 0.62), (9.1, 0.62, 0.35), "Team"); b.box((-3.3, 0, 1.75), (1.9, 0.62, 1.9), "Team")
    return b.done()


def lamp(_):
    b = Build("hq_lamp"); b.cyl((0, 0, 0), 0.16, 0.5, "Slate", 8); b.cyl((0, 0, 0.5), 0.09, 5.4, "Slate", 7, r2=0.06); b.rod((0, 0, 5.85), (0, -1.5, 6.05), 0.05, "Slate", 5); b.box((0, -1.35, 6.02), (0.34, 1.0, 0.10), "Slate"); b.box((0, -1.4, 5.955), (0.26, 0.8, 0.03), "Lamp")
    return b.done()


def plinth(_):
    """Where the car is on show in front of the commercial building."""
    b = Build("hq_plinth"); b.prism(circle(0, 0, 4.4, 40), 0, 0.22, "PavingDark", "PavingDark"); b.prism(circle(0, 0, 3.7, 40), 0.2, 0.62, "White", "Slate"); b.rim(circle(0, 0, 3.72, 40), circle(0, 0, 3.55, 40), 0.60, 0.68, "Team")
    for k in range(8): a = math.pi * k / 4; b.box((4.0 * math.cos(a), 4.0 * math.sin(a), 0.28), (0.3, 0.3, 0.12), "Lamp", a)
    return b.done()


def bench(_):
    b = Build("hq_bench"); b.box((0, 0, 0.45), (1.9, 0.5, 0.08), "Wood"); b.box((0, 0.24, 0.75), (1.9, 0.07, 0.4), "Wood")
    for s in (-1, 1): b.box((s * 0.75, 0, 0.21), (0.10, 0.45, 0.42), "Slate")
    return b.done()


def kart(_):
    """A kart with its driver, facing +Y (what runs on the academy's track)."""
    b = Build("hq_kart"); b.box((0, 0, 0.12), (0.62, 1.5, 0.08), "Dark"); b.box((0, 0.62, 0.24), (0.95, 0.34, 0.22), "Team"); b.box((0, -0.72, 0.2), (1.0, 0.12, 0.2), "Team")
    for s in (-1, 1):
        b.box((s * 0.50, 0.0, 0.2), (0.2, 0.75, 0.2), "Team")
        for y, r in ((0.52, 0.13), (-0.5, 0.15)): b.cyl((s * 0.56 - 0.09, y, r), r, 0.18, "Rubber", 10, "X")
    b.box((0.28, -0.3, 0.3), (0.26, 0.34, 0.28), "Steel"); b.box((0, -0.28, 0.4), (0.4, 0.12, 0.5), "Slate", 0)
    b.box((0, -0.12, 0.55), (0.42, 0.26, 0.5), "Team"); b.rod((-0.12, 0.0, 0.34), (-0.16, 0.5, 0.26), 0.08, "Slate", 6); b.rod((0.12, 0.0, 0.34), (0.16, 0.5, 0.26), 0.08, "Slate", 6)
    for s in (-1, 1): b.rod((s * 0.22, -0.1, 0.74), (s * 0.13, 0.3, 0.55), 0.055, "Team", 6)
    b.cyl((0, 0.32, 0.5), 0.16, 0.04, "Dark", 10); b.ball((0, -0.08, 0.97), 0.17, "White", 2); b.box((0, 0.05, 0.98), (0.24, 0.10, 0.09), "GlassC")
    return b.done()


BUILDINGS = {"hq_windtunnel": windtunnel, "hq_engine": engine, "hq_chassis": chassis, "hq_factory": factory, "hq_offices": offices,
             "hq_simulator": simulator, "hq_academy": academy, "hq_datacentre": datacentre, "hq_testtrack": testtrack}
PROPS = {"hq_crane": crane, "hq_works": works, "hq_gate": gate, "hq_stone": stone, "hq_lamp": lamp, "hq_plinth": plinth, "hq_kart": kart, "hq_bench": bench}


if __name__ == "__main__":
    only = sys.argv[1:]
    for name, fn in {**BUILDINGS, **PROPS}.items():
        if only and name not in only: continue
        bpy.ops.wm.read_factory_settings(use_empty=True)
        tris = [fn(L) for L in (range(1, 6) if name in BUILDINGS else (0,))]
        bpy.ops.export_scene.gltf(filepath=os.path.join(OUT, name + ".glb"), export_format="GLB", export_yup=True, export_apply=True)
        print(f"{name}: {tris} triangles")
