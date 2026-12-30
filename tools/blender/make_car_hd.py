"""
The F1 car and its upgrade kits, modelled from scratch (bpy): lofted bodywork, aerofoil wings, turned wheels.

  f1_hd.glb          the car as it comes (parts Mk1-2)
  kits_hd/<Part>_2/3 what replaces or bolts onto it as the team develops the part (Mk3-4, Mk5+)

It keeps what the game relies on (src/Game/CarView.cs, CarKits.cs, CarDecals.cs, CarLivery.cs):
  - the frame and the size: 12.15 units from the front wing to the rear one, wheels where they were;
  - node names: "Front Wing Base", "Rear Wing" (its "DRS Flap" apart), "Onboard Camera", "<FL|FR|RL|RR>_Tire" (its origin is the hub);
  - material names: BaseColor (painted in the livery), Dark_Black (carbon), Bloody_Red (the tyre's stripe).

Run:  python3 tools/blender/make_car_hd.py [out_dir]     (bpy module)
Blender frame here: X across (car's left +X), Y along (nose at -Y), Z up. 1 m = 2.17 units.
"""
import math
import os
import sys

import bpy  # noqa: I001
import bmesh
from mathutils import Matrix, Vector
from mathutils.bvhtree import BVHTree

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
OUT = sys.argv[1] if len(sys.argv) > 1 and not sys.argv[1].startswith("-") else os.path.join(ROOT, "assets", "others", "car")

bpy.ops.wm.read_factory_settings(use_empty=True)


def material(name, rgb, rough, metal=0.0, emit=0.0):
    m = bpy.data.materials.new(name)
    m.use_nodes = True
    b = m.node_tree.nodes["Principled BSDF"]
    b.inputs["Base Color"].default_value = (*rgb, 1)
    b.inputs["Roughness"].default_value = rough
    b.inputs["Metallic"].default_value = metal
    if emit:
        b.inputs["Emission Color"].default_value = (*rgb, 1)
        b.inputs["Emission Strength"].default_value = emit
    return m


PAINT = material("BaseColor", (0.62, 0.04, 0.03), 0.35, 0.1)
CARBON = material("Dark_Black", (0.018, 0.019, 0.022), 0.42, 0.15)
RUBBER = material("Tyre", (0.022, 0.022, 0.024), 0.85)
RIM = material("Rim", (0.07, 0.072, 0.08), 0.35, 0.6)
STRIPE = material("Bloody_Red", (0.8, 0.04, 0.03), 0.45)
GLASS = material("Mirror", (0.45, 0.52, 0.58), 0.08, 0.8)
LIGHT = material("RainLight", (0.75, 0.02, 0.02), 0.4, 0, 1.2)


def smooth(a, b, x):
    t = max(0.0, min(1.0, (x - a) / (b - a)))
    return t * t * (3 - 2 * t)


def spline(keys, y):
    """Monotone-ish cubic through rows of (y, values...)."""
    if y <= keys[0][0]: return keys[0][1:]
    if y >= keys[-1][0]: return keys[-1][1:]
    i = max(k for k in range(len(keys) - 1) if keys[k][0] <= y)
    p1, p2 = keys[i], keys[i + 1]
    p0, p3 = keys[max(i - 1, 0)], keys[min(i + 2, len(keys) - 1)]
    h = p2[0] - p1[0]
    t = (y - p1[0]) / h
    out = []
    for c in range(1, len(p1)):
        d = (p2[c] - p1[c]) / h
        def slope(a, m, b):
            l, r = (m[c] - a[c]) / max(m[0] - a[0], 1e-6), (b[c] - m[c]) / max(b[0] - m[0], 1e-6)
            return 0 if l * r <= 0 else 2 * l * r / (l + r)
        m1 = slope(p0, p1, p2) if p0 is not p1 else d
        m2 = slope(p1, p2, p3) if p3 is not p2 else d
        out.append((2 * t**3 - 3 * t**2 + 1) * p1[c] + (t**3 - 2 * t**2 + t) * h * m1 + (-2 * t**3 + 3 * t**2) * p2[c] + (t**3 - t**2) * h * m2)
    return out


def mirror(fn):
    for s in (-1, 1): fn(s)


class Part:
    """One object; faces by material."""
    def __init__(self, name):
        self.name, self.bm, self.mats = name, bmesh.new(), []

    def _mat(self, m):
        if m not in self.mats: self.mats.append(m)
        return self.mats.index(m)

    def verts(self, pts): return [self.bm.verts.new(Vector(p)) for p in pts]

    def poly(self, vs, m):
        if len(set(vs)) < 3: return
        f = self.bm.faces.new(vs); f.material_index = self._mat(m); return f

    def face(self, pts, m): return self.poly(self.verts(pts), m)

    def bridge(self, rows, m, close=True):
        """Quads between rows of points (or of vertices)."""
        rows = [r if not isinstance(r[0], (tuple, Vector)) else self.verts(r) for r in rows]
        n = len(rows[0])
        for a, b in zip(rows, rows[1:]):
            for i in range(n if close else n - 1):
                j = (i + 1) % n
                self.poly((a[i], a[j], b[j], b[i]), m)
        return rows

    def box(self, c, size, m, rot=None, bevel=0.0):
        c = Vector(c); s = Vector(size) / 2
        co = [Vector((x * s.x, y * s.y, z * s.z)) for z in (-1, 1) for y in (-1, 1) for x in (-1, 1)]
        if rot: co = [rot @ p for p in co]
        v = self.verts([c + p for p in co])
        fs = [self.poly([v[i] for i in f], m) for f in ((0, 2, 3, 1), (4, 5, 7, 6), (0, 1, 5, 4), (2, 6, 7, 3), (0, 4, 6, 2), (1, 3, 7, 5))]
        if bevel: bmesh.ops.bevel(self.bm, geom=list({e for f in fs for e in f.edges}), offset=bevel, segments=2, affect="EDGES", profile=0.7)

    def plate(self, profile, thick, m, x, bow=0.0):
        """An endplate: (y, z) outline, thick along X, x(y, z) its position; the rim is chamfered."""
        px = x if callable(x) else (lambda y, z: x)
        if len(profile) > 9:                                                    # the big ones, with round corners
            cut = []
            for (y0, z0), (y1, z1) in zip(profile, profile[1:] + profile[:1]):
                cut += [(y0 + 0.25 * (y1 - y0), z0 + 0.25 * (z1 - z0)), (y0 + 0.75 * (y1 - y0), z0 + 0.75 * (z1 - z0))]
            profile = cut
        cy, cz = sum(p[0] for p in profile) / len(profile), sum(p[1] for p in profile) / len(profile)
        def ring(off, inset):
            out = []
            for y, z in profile:
                d = Vector((cy - y, cz - z)); d = d.normalized() * inset
                out.append((px(y, z) + off, y + d.x, z + d.y))
            return out
        t = thick / 2
        rows = self.bridge([ring(-t, thick * 0.5), ring(-t * 0.4, 0), ring(t * 0.4, 0), ring(t, thick * 0.5)], m)
        self.poly(list(reversed(rows[0])), m); self.poly(rows[-1], m)

    def element(self, x0, x1, y, z, chord, angle, m, thick=0.09, steps=16, n=7):
        """A wing element along X: leading edge at y(x), z(x), flow towards +Y, angle(x) up at the trailing edge."""
        up, lo = [], []
        for i in range(n + 1):
            u = 0.5 - 0.5 * math.cos(math.pi * i / n)
            t = 5 * thick * (0.2969 * math.sqrt(u) - 0.126 * u - 0.3516 * u * u + 0.2843 * u**3 - 0.1015 * u**4) + 0.004
            camber = -0.07 * math.sin(math.pi * u)
            up.append((u, camber + t)); lo.append((u, camber - t))
        ring = up + list(reversed(lo))[:-1]
        rows = []
        for k in range(steps + 1):
            x = x0 + (x1 - x0) * k / steps
            c, a = chord(x), angle(x)
            rows.append([(x, y(x) + c * (u * math.cos(a) - v * math.sin(a)), z(x) + c * (u * math.sin(a) + v * math.cos(a))) for u, v in ring])
        rows = self.bridge(rows, m)
        self.poly(list(reversed(rows[0])), m); self.poly(rows[-1], m)

    def arm(self, p, q, m, chord=0.2, thick=0.075, seg=8):
        """A faired suspension arm: an ellipse, its chord along the car."""
        p, q = Vector(p), Vector(q)
        d = (q - p).normalized(); a = (Vector((0, 1, 0)) - d * d.y).normalized(); b = d.cross(a)
        ring = lambda c: [c + a * (chord / 2 * math.cos(2 * math.pi * k / seg)) + b * (thick / 2 * math.sin(2 * math.pi * k / seg)) for k in range(seg)]
        self.bridge([ring(p), ring(q)], m)

    def tube(self, path, rx, rz, m, seg=10):
        """A tube along a path, its section an ellipse (rx sideways, rz up)."""
        rows = []
        for i, p in enumerate(path):
            d = (Vector(path[min(i + 1, len(path) - 1)]) - Vector(path[max(i - 1, 0)])).normalized()
            side = d.cross(Vector((0, 0, 1)))
            side = side.normalized() if side.length > 0.2 else Vector((1, 0, 0))
            up = side.cross(d).normalized()
            rows.append([Vector(p) + side * (rx * math.cos(2 * math.pi * k / seg)) + up * (rz * math.sin(2 * math.pi * k / seg)) for k in range(seg)])
        rows = self.bridge(rows, m)
        self.poly(list(reversed(rows[0])), m); self.poly(rows[-1], m)

    def lathe(self, profile, m, seg=32, x=0.0, side=1):
        """Turned about the X axis: (x, r) points."""
        self.bridge([[(x + side * a, r * math.cos(2 * math.pi * k / seg), r * math.sin(2 * math.pi * k / seg)) for k in range(seg)] for a, r in profile], m)

    def finish(self, parent=None, location=None, angle=34, weld=True):
        if weld: bmesh.ops.remove_doubles(self.bm, verts=self.bm.verts[:], dist=0.0008)
        bmesh.ops.recalc_face_normals(self.bm, faces=self.bm.faces[:])
        me = bpy.data.meshes.new(self.name)
        self.bm.to_mesh(me); self.bm.free()
        for m in self.mats: me.materials.append(m)
        o = bpy.data.objects.new(self.name, me)
        bpy.context.scene.collection.objects.link(o)
        if parent: o.parent = parent
        if location: o.location = location
        crisp(o, angle)
        return o


def crisp(o, angle=34):
    bpy.ops.object.select_all(action="DESELECT")
    o.select_set(True); bpy.context.view_layer.objects.active = o
    bpy.ops.object.shade_smooth_by_angle(angle=math.radians(angle))
    for md in list(o.modifiers): bpy.ops.object.modifier_apply(modifier=md.name)


def empty(name, location=(0, 0, 0), parent=None):
    e = bpy.data.objects.new(name, None); e.location = location
    bpy.context.scene.collection.objects.link(e)
    if parent: e.parent = parent
    return e


def oval(y, cx, w, zb, zt, e, seg, taper=0.0, tuck=0.0):
    """A cross-section: a superellipse, narrower towards the top (taper) and tucked in below (tuck, towards the car)."""
    out = []
    for k in range(seg):
        a = 2 * math.pi * (k + 0.5) / seg
        c, s = math.cos(a), math.sin(a)
        x = math.copysign(abs(c) ** (2 / e), c); z = math.copysign(abs(s) ** (2 / e), s)
        t = (z + 1) / 2
        x *= 1 - taper * t
        out.append((x * w + cx, y, zb + (zt - zb) * t, t, tuck))
    return [(x - (tk * (1 - t) ** 1.6), yy, z) for x, yy, z, t, tk in out]


# ------------------------------------------------------------------------------------------------ bodywork

# y, half width, bottom, top, squareness
TUB = [(-7.0, 0.17, 0.45, 0.56, 2.2), (-6.93, 0.25, 0.44, 0.62, 2.3), (-6.5, 0.31, 0.47, 0.80, 2.5), (-5.6, 0.36, 0.58, 1.08, 2.8), (-4.7, 0.40, 0.66, 1.32, 3.2),
       (-3.7, 0.45, 0.62, 1.52, 3.4), (-2.7, 0.54, 0.46, 1.66, 3.4), (-2.0, 0.62, 0.40, 1.72, 3.3), (-1.2, 0.66, 0.38, 1.80, 3.2), (-0.5, 0.62, 0.38, 1.86, 3.0), (0.3, 0.5, 0.4, 1.7, 2.8)]
# y, half width, bottom, top, squareness, taper
COVER = [(-0.42, 0.31, 1.72, 2.46, 2.5, 0.12), (-0.1, 0.36, 1.45, 2.49, 2.4, 0.30), (0.5, 0.45, 1.05, 2.43, 2.3, 0.52), (1.2, 0.46, 0.80, 2.24, 2.3, 0.62), (2.0, 0.40, 0.70, 1.98, 2.3, 0.62),
         (2.8, 0.31, 0.72, 1.72, 2.3, 0.52), (3.5, 0.22, 0.85, 1.54, 2.2, 0.35), (4.05, 0.17, 1.02, 1.46, 2.1, 0.15)]
# y, inner x, outer x, bottom, top, squareness, tuck below
POD = [(-2.2, 0.60, 1.30, 1.10, 1.52, 3.4, 0.0), (-2.05, 0.56, 1.36, 1.02, 1.57, 3.4, 0.04), (-1.4, 0.40, 1.42, 0.72, 1.62, 3.3, 0.30), (-0.5, 0.30, 1.43, 0.42, 1.60, 3.2, 0.42), (0.4, 0.22, 1.36, 0.30, 1.48, 3.0, 0.38),
       (1.3, 0.15, 1.18, 0.28, 1.26, 2.8, 0.26), (2.1, 0.08, 0.90, 0.28, 1.04, 2.6, 0.14), (2.9, 0.02, 0.60, 0.30, 0.88, 2.4, 0.05), (3.5, 0.0, 0.38, 0.36, 0.80, 2.3, 0.0)]


def stations(keys, step):
    ys = [keys[0][0]]
    while ys[-1] < keys[-1][0] - 1e-6: ys.append(min(keys[-1][0], ys[-1] + step))
    return sorted(set(ys) | {k[0] for k in keys[:2]})


def cap_round(b, row, centre, m):
    """A flat fan closing a loft."""
    c = b.bm.verts.new(Vector(centre))
    for i in range(len(row)): b.poly((row[i], row[(i + 1) % len(row)], c), m)


def mouth(b, row, inset, depth, lip=0.035):
    """An air intake: a rounded lip and a dark duct behind it."""
    pts = [v.co.copy() for v in row]
    c = sum(pts, Vector()) / len(pts)
    def ring(k, back): return [c + (p - c) * k + Vector((0, back, 0)) for p in pts]
    r = max((p - c).length for p in pts)
    a = b.verts(ring(1 - lip * 0.6 / r, -lip * 0.7)); d = b.verts(ring(1 - inset / r, 0))
    b.bridge([row, a, d], PAINT)
    e = b.verts(ring(1 - inset / r, 0)); f = b.verts(ring(0.86 * (1 - inset / r), depth))
    b.bridge([e, f], CARBON); cap_round(b, f, c + Vector((0, depth, 0)), CARBON)


def tub(root):
    b = Part("Bodywork Tub")
    rows = [oval(y, 0, *spline(TUB, y)[:4], 28) for y in stations(TUB, 0.36)]
    rows = b.bridge(rows, PAINT)
    # the tip of the nose, rounded
    tip = [Vector((v.co.x * 0.6, v.co.y - 0.045, 0.505 + (v.co.z - 0.505) * 0.55)) for v in rows[0]]
    tip = b.verts(tip); b.bridge([tip, rows[0]], PAINT); cap_round(b, tip, (0, -7.05, 0.505), PAINT); b.poly(rows[-1], PAINT)
    o = b.finish(root)
    # the cockpit, cut out of it: an opening with round corners, its lining dark
    c = Part("cutter")
    def opening(z, grow):
        out = []
        for k in range(28):
            a = 2 * math.pi * (k + 0.5) / 28
            x = math.copysign(abs(math.cos(a)) ** (2 / 3.2), math.cos(a)); y = math.copysign(abs(math.sin(a)) ** (2 / 3.2), math.sin(a))
            narrow = 1 - 0.28 * smooth(0.1, -1.0, y)                              # narrower towards the feet
            out.append((x * 0.43 * grow * narrow, -1.22 + y * 0.72 * grow, z))
        return out
    r = c.bridge([opening(1.0, 0.9), opening(1.6, 0.97), opening(2.4, 1.08)], CARBON)
    c.poly(r[0], CARBON); c.poly(r[-1], CARBON)
    cut = c.finish()
    md = o.modifiers.new("cut", "BOOLEAN"); md.operation = "DIFFERENCE"; md.solver = "EXACT"; md.object = cut; md.material_mode = "TRANSFER"
    bpy.context.view_layer.objects.active = o; bpy.ops.object.modifier_apply(modifier="cut")
    bpy.data.objects.remove(cut)
    crisp(o, 34)
    return o


def bodywork(root):
    b = Part("Bodywork")
    # engine cover, from the airbox to the exhaust
    rows = b.bridge([oval(y, 0, w, zb, zt, e, 26, tp) for y in stations(COVER, 0.42) for w, zb, zt, e, tp in [spline(COVER, y)]], PAINT)
    mouth(b, rows[0], 0.05, 0.3)
    b.poly(rows[-1], CARBON)
    # sidepods: a wide, shallow inlet, undercut below, ramping down to the floor behind
    def pod(s):
        rs = []
        for y in stations(POD, 0.42):
            xi, xo, zb, zt, e, tk = spline(POD, y)
            rs.append([(s * x, yy, z) for x, yy, z in oval(y, (xi + xo) / 2, (xo - xi) / 2, zb, zt, e, 24, 0.0, tk)])
        r = b.bridge(rs, PAINT)
        mouth(b, r[0], 0.045, 0.35)
        b.poly(r[-1], PAINT)
        # mirror: a shell on two stays, its glass looking back
        c = Vector((s * 1.0, -2.02, 1.93))
        shell = [[c + Vector((0.2 * k * math.copysign(abs(math.cos(a)) ** 0.55, math.cos(a)), dy, 0.085 * k * math.copysign(abs(math.sin(a)) ** 0.55, math.sin(a)))) for a in [2 * math.pi * q / 16 for q in range(16)]]
                 for k, dy in ((0.6, -0.1), (0.88, -0.07), (1.0, 0.0), (1.0, 0.1))]
        q = b.bridge(shell, PAINT); b.poly(q[0], PAINT)
        g = b.verts([v.co for v in q[-1]]); b.poly(g, GLASS)
        for dx, dy in ((-0.12, 0.0), (0.1, 0.05)): b.arm(c + Vector((s * dx, dy, -0.07)), (s * (0.62 if dx < 0 else 0.98), -1.92 + dy, 1.62 if dx < 0 else 1.56), CARBON, 0.07, 0.022, 6)
    mirror(pod)
    # headrest behind the driver
    b.box((0, -0.47, 1.86), (0.62, 0.16, 0.3), CARBON, bevel=0.05)
    return b.finish(root)


def halo(b):
    pts = [(0.45, -0.42, 1.93), (0.485, -0.75, 2.05), (0.49, -1.1, 2.13), (0.46, -1.45, 2.17), (0.37, -1.76, 2.18), (0.2, -1.95, 2.17), (0.0, -2.01, 2.165)]
    path = pts + [(-x, y, z) for x, y, z in reversed(pts[:-1])]
    b.tube(path, 0.05, 0.04, CARBON)
    b.arm((0, -1.98, 2.15), (0, -2.42, 1.66), CARBON, 0.13, 0.07, 10)


FLOOR = [(-2.75, 0.42), (-2.62, 0.95), (-2.3, 1.32), (-1.7, 1.46), (-0.6, 1.5), (0.8, 1.49), (1.5, 1.36), (1.95, 1.14), (2.4, 1.04), (3.05, 1.02)]


def underside(root):
    b = Part("Floor")
    zt, zb = 0.27, 0.19
    # the floor: a slab with a chamfered edge
    out = [(x, y) for y, x in FLOOR] + [(-x, y) for y, x in reversed(FLOOR)]
    ring = lambda k, z: [(x - math.copysign(k, x), y + (k if y < -2.5 else 0), z) for x, y in out]
    r = b.bridge([ring(0.05, zb), ring(0, zb + 0.03), ring(0, zt - 0.02), ring(0.04, zt)], CARBON)
    b.poly(list(reversed(r[0])), CARBON); b.poly(r[-1], CARBON)
    b.box((0, 0.3, 0.165), (0.62, 5.4, 0.06), CARBON)                                                   # the plank
    def side(s):
        # the raised edge along the floor, fences at its front
        edge = [(-1.75, 1.44), (-0.6, 1.475), (0.8, 1.465), (1.45, 1.36)]
        b.bridge([[(s * (x - 0.05), y, zt - 0.02) for y, x in edge], [(s * (x + 0.015), y, zt + 0.10) for y, x in edge], [(s * (x + 0.04), y, zt + 0.10) for y, x in edge], [(s * (x - 0.01), y, zt - 0.02) for y, x in edge]], CARBON, close=False)
        for k in range(4):
            x = 0.58 + 0.2 * k
            b.plate([(-2.72 + 0.09 * k, 0.2), (-1.85, 0.22), (-1.85, 0.42), (-2.3, 0.56), (-2.72 + 0.09 * k, 0.60)], 0.03, CARBON, lambda y, z, x=x: s * (x + 0.16 * smooth(-2.0, -2.75, y)))
        # diffuser side wall
        b.plate([(2.95, 0.19), (4.05, 0.42), (4.1, 0.78), (3.6, 0.66), (2.95, 0.36)], 0.035, CARBON, s * 1.02)
        for x in (0.36, 0.7): b.plate([(3.0, 0.2), (4.0, 0.44), (4.0, 0.70), (3.0, 0.30)], 0.025, CARBON, s * x)
    mirror(side)
    # the diffuser's ramp
    ramp = [(3.0, 0.27), (3.4, 0.34), (3.8, 0.52), (4.1, 0.76)]
    for up in (0.0, 0.035): b.bridge([[(-1.02, y, z + up) for y, z in ramp], [(1.02, y, z + up) for y, z in ramp]], CARBON, close=False)
    b.face([(-1.02, 4.1, 0.76), (1.02, 4.1, 0.76), (1.02, 4.1, 0.795), (-1.02, 4.1, 0.795)], CARBON)
    # gearbox, crash structure and rain light
    gb = [(3.2, 0.26, 0.45, 1.2), (3.8, 0.2, 0.7, 1.2), (4.25, 0.12, 0.88, 1.14), (4.62, 0.085, 0.94, 1.1)]
    q = b.bridge([oval(y, 0, w, z0, z1, 3.0, 14) for y, w, z0, z1 in gb], CARBON); b.poly(q[-1], CARBON)
    b.box((0, 4.64, 1.02), (0.09, 0.05, 0.2), LIGHT, bevel=0.012)
    # exhaust
    for r0, r1, y1 in ((0.125, 0.12, 4.3), (0.1, 0.095, 4.3)):
        b.bridge([[(r * math.cos(2 * math.pi * k / 18), y, 1.3 + r * math.sin(2 * math.pi * k / 18)) for k in range(18)] for y, r in ((3.7, r0), (y1, r1))], CARBON)
    b.bridge([[(r * math.cos(2 * math.pi * k / 18), 4.3, 1.3 + r * math.sin(2 * math.pi * k / 18)) for k in range(18)] for r in (0.12, 0.095)], RIM)
    # suspension: wishbones, track and push rods
    def arms(s):
        fy, ry = HUB_F, HUB_R
        for z0, z1 in ((1.26, 1.30), (0.80, 0.55)):
            b.arm((s * 0.36, fy - 0.36, z0), (s * 1.52, fy, z1), CARBON); b.arm((s * 0.40, fy + 0.62, z0 + 0.03), (s * 1.52, fy + 0.04, z1), CARBON)
        b.arm((s * 0.36, fy - 0.10, 1.10), (s * 1.52, fy - 0.24, 1.0), CARBON, 0.13, 0.06)
        b.arm((s * 0.40, fy + 0.18, 1.30), (s * 1.42, fy + 0.03, 0.62), CARBON, 0.12, 0.08)
        for z0, z1 in ((1.08, 1.28), (0.62, 0.55)):
            b.arm((s * 0.24, ry - 0.7, z0), (s * 1.47, ry, z1), CARBON); b.arm((s * 0.2, ry + 0.55, z0), (s * 1.47, ry + 0.03, z1), CARBON)
        b.arm((s * 0.25, ry - 0.15, 1.12), (s * 1.38, ry - 0.05, 0.62), CARBON, 0.12, 0.08)
        b.arm((s * 0.1, ry + 0.1, 0.86), (s * 1.6, ry, 0.86), CARBON, 0.13, 0.13)                       # drive shaft
        # brake drums, a scoop at their front
        for y, r in ((fy, 0.60), (ry, 0.60)):
            pr = [(1.44, 0.18), (1.44, r - 0.05), (1.48, r), (1.68, r)]
            b.bridge([[(s * x, y + rr * math.cos(2 * math.pi * k / 24), 0.86 + rr * math.sin(2 * math.pi * k / 24)) for k in range(24)] for x, rr in pr], CARBON)
        b.box((s * 1.38, fy - 0.36, 0.92), (0.16, 0.22, 0.42), CARBON, bevel=0.04)
    mirror(arms)
    halo(b)
    return b.finish(root)


# ------------------------------------------------------------------------------------------------ wheels

HUB_F, HUB_R, HUB_Z, RADIUS = -4.345, 2.97, 0.85, 0.92


def wheel(root, name, x, y, half, side):
    """Origin at the hub: the game spins it about X. The stripe is a mesh of its own (the compound's colour)."""
    hub = empty(name + "_Tire", (x, y, HUB_Z), root)
    b = Part(name + " Wheel")
    h = half
    tyre = [(-h + 0.10, 0.585), (-h + 0.03, 0.61), (-h, 0.70), (-h + 0.015, 0.80), (-h + 0.07, 0.885), (-h + 0.17, 0.917), (0, 0.92), (h - 0.17, 0.917), (h - 0.07, 0.885), (h - 0.015, 0.80), (h, 0.70), (h - 0.03, 0.61), (h - 0.10, 0.585)]
    b.lathe(tyre, RUBBER, 36, 0, side)
    # the rim's lip and its cover: a shallow dish with blades pressed into it, and the wheel nut
    b.lathe([(h - 0.10, 0.587), (h - 0.05, 0.575), (h - 0.055, 0.545), (h - 0.10, 0.53)], RIM, 36, 0, side)
    seg = 36
    dish = []
    for ri, (dx, r) in enumerate([(-0.10, 0.53), (-0.085, 0.44), (-0.10, 0.30), (-0.15, 0.17), (-0.15, 0.09)]):
        ring = []
        for k in range(seg):
            a = 2 * math.pi * (k + 0.35 * ri) / seg                                                   # the blades sweep round
            lift = 0.022 if ri in (1, 2) and k % 3 == 0 else 0
            ring.append((side * (h + dx + lift), r * math.cos(a), r * math.sin(a)))
        dish.append(ring)
    b.bridge(dish, RIM)
    b.lathe([(h - 0.15, 0.09), (h - 0.05, 0.075), (h - 0.05, 0.0005)], RIM, 12, 0, side)
    # behind: closed by the drum
    b.lathe([(-h + 0.10, 0.587), (-h + 0.24, 0.56), (-h + 0.24, 0.02)], CARBON, 24, 0, side)
    b.finish(hub, angle=30)
    # the stripe: two arcs on the sidewall, just off the rubber
    c = Part(name + " Stripe")
    prof = [(h - 0.0145, 0.735), (h - 0.0095, 0.77), (h - 0.018 + 0.006, 0.803)]
    for start in (0.12, 0.62):
        arc = [2 * math.pi * (start + 0.36 * k / 14) for k in range(15)]
        c.bridge([[(side * (dx + 0.012), r * math.cos(a), r * math.sin(a)) for a in arc] for dx, r in prof], STRIPE, close=False)
    c.lathe([(h - 0.045, 0.05), (h - 0.045, 0.0005)], STRIPE, 10, 0, side)
    c.finish(hub, weld=False)


# ------------------------------------------------------------------------------------------------ wings

def front_wing(tier):
    """Swept back outboard, the flaps nested close and curling up to the endplates. Every step of development adds an element."""
    b = Part("Front Wing Base" if tier == 1 else f"FrontWing_{tier}")
    half = 2.46
    out = lambda x: smooth(0.8, 2.4, abs(x))
    dip = lambda x: 0.05 * (1 - smooth(0.0, 0.9, abs(x)))                                            # raised under the nose
    sweep = lambda x: -7.0 + 0.66 * smooth(0.2, 2.45, abs(x))
    b.element(-half, half, sweep, lambda x: 0.40 + dip(x) + 0.03 * out(x), lambda x: 0.66 - 0.12 * out(x), lambda x: math.radians(3), CARBON, 0.07, 24)
    flaps = tier + 1
    for f in range(flaps):
        top = f == flaps - 1
        lead = 0.50 + (0.215 if tier < 3 else 0.18) * f
        for s in (-1, 1):
            a, c = s * 0.27, s * half
            b.element(min(a, c), max(a, c), lambda x, lead=lead: sweep(x) + lead - 0.1 * out(x), lambda x, f=f: 0.45 + dip(x) + 0.055 * f + (0.05 + (0.05 + 0.012 * tier) * f) * out(x),
                      lambda x, f=f: (0.32 - 0.02 * f) * (1 - 0.12 * out(x)), lambda x, f=f: math.radians(13 + 7 * f + 9 * out(x)), PAINT if tier == 3 and top else CARBON, 0.075, 14)
    tall = (0.98, 1.08, 1.17)[tier - 1]
    def ends(s):
        prof = [(-6.52, 0.38), (-6.1, 0.355), (-5.68, 0.37), (-5.62, 0.5), (-5.64, 0.75), (-5.72, tall - 0.06), (-5.86, tall), (-6.08, tall - 0.03), (-6.32, tall - 0.18), (-6.48, 0.62)]
        bow = lambda y, z: s * (half + 0.02 + 0.06 * smooth(0.4, tall, z) + 0.05 * smooth(-6.4, -5.7, y))
        b.plate(prof, 0.045, PAINT if tier == 3 else CARBON, bow)
        # footplate, rolled up at its outer edge
        ys = [-6.45, -6.2, -5.95, -5.7]
        b.bridge([[(s * (half - 0.26), y, 0.372) for y in ys], [(s * (half - 0.02), y, 0.365) for y in ys], [(s * (half + 0.075), y, 0.40 + 0.03 * i) for i, y in enumerate(ys)]], CARBON, close=False)
        if tier >= 2:
            for c in range(tier - 1): b.element(*sorted((s * (half + 0.03), s * 2.58)), lambda x, c=c: -6.28 + 0.16 * c, lambda x, c=c: 0.62 + 0.17 * c, lambda x: 0.26, lambda x: math.radians(20), CARBON, 0.08, 2, 5)
        if tier == 3:   # slot-gap separators under the flaps
            for x in (0.95, 1.6): b.plate([(-6.3 + 0.3 * out(x), 0.47), (-5.72, 0.62), (-5.72, 0.86 + 0.08 * out(x)), (-6.22 + 0.3 * out(x), 0.64)], 0.02, CARBON, s * x)
    mirror(ends)
    return b


FLAP = 38      # degrees: CarDecals.FlapAngle
HINGE = (4.40 + 0.6 * math.cos(math.radians(FLAP)), 2.22 + 0.6 * math.sin(math.radians(FLAP)))    # its trailing edge


def rear_flap(tier, wing):
    """The flap on its own, turning about its trailing edge: the DRS opens it (CarView)."""
    b = Part("DRS Flap")
    spoon = (0.0, 0.05, 0.13)[tier - 1]
    b.element(-0.99, 0.99, lambda x: 4.40 - HINGE[0], lambda x: 2.22 + 0.5 * spoon * (abs(x) / 0.99) ** 2 - HINGE[1], lambda x: 0.60, lambda x: math.radians(FLAP), PAINT if tier == 3 else CARBON, 0.09, 14)
    return b.finish(wing, (0, *HINGE))


def rear_wing(tier):
    b = Part("Rear Wing" if tier == 1 else f"RearWing_{tier}")
    half = 0.99
    e = lambda x: (abs(x) / half) ** 2
    spoon = (0.0, 0.05, 0.13)[tier - 1]
    b.element(-half, half, lambda x: 3.55 - 0.05 * e(x), lambda x: 2.06 + spoon * e(x), lambda x: 0.86 - 0.12 * spoon * 7 * e(x), lambda x: math.radians(9), CARBON, 0.10, 14)
    for k in range(tier - 1): b.element(-0.72, 0.72, lambda x, k=k: 4.3 + 0.24 * k, lambda x, k=k: 1.38 + 0.09 * k + 0.05 * e(x), lambda x: 0.32, lambda x, k=k: math.radians(12 + 12 * k), CARBON, 0.09, 8)
    if tier == 1: b.element(-0.72, 0.72, lambda x: 4.32, lambda x: 1.30, lambda x: 0.3, lambda x: math.radians(10), CARBON, 0.08, 6)
    def ends(s):
        if tier == 1: prof = [(3.55, 1.22), (4.3, 1.12), (4.86, 1.18), (4.92, 1.5), (5.04, 1.95), (5.07, 2.42), (4.98, 2.55), (4.4, 2.56), (3.62, 2.5), (3.46, 2.38), (3.44, 1.9)]
        elif tier == 2: prof = [(3.55, 1.2), (4.3, 1.08), (4.84, 1.14), (4.88, 1.5), (4.98, 1.9), (5.09, 2.05), (5.09, 2.48), (4.98, 2.62), (4.4, 2.64), (3.64, 2.56), (3.44, 2.4), (3.42, 1.9)]
        else: prof = [(3.62, 1.2), (4.3, 1.06), (4.78, 1.1), (4.82, 1.5), (4.9, 1.86), (5.09, 2.02), (5.09, 2.42), (4.9, 2.62), (4.4, 2.68), (3.72, 2.6), (3.46, 2.42), (3.40, 2.1), (3.44, 1.7)]
        b.plate(prof, 0.05, PAINT if tier >= 2 else CARBON, lambda y, z: s * (half + 0.02 - 0.09 * smooth(1.75, 1.15, z)))
        for l in range(tier + 1): b.box((s * (half + 0.05), 4.5 + 0.1 * l, 2.38), (0.02, 0.045, 0.2), CARBON if tier >= 2 else RIM)
        if tier == 3: b.element(*sorted((s * 0.98, s * 1.2)), lambda x: 3.62, lambda x: 1.62, lambda x: 0.46, lambda x: math.radians(14), CARBON, 0.08, 2, 5)
    mirror(ends)
    # the pylons, under the main plane so nothing stands in front of the flap: a pair, then raked ones, then a single blade
    if tier == 1:
        for s in (-1, 1): b.plate([(3.95, 1.05), (4.3, 1.05), (4.25, 1.6), (4.15, 2.12), (3.8, 2.10), (3.95, 1.6)], 0.04, CARBON, s * 0.17)
    else:
        for s in ((-1, 1) if tier == 2 else (0,)):
            b.plate([(4.1, 1.05), (4.5, 1.05), (4.46, 1.45), (4.32, 1.8), (4.2, 2.14), (3.72, 2.07), (3.84, 1.75), (4.02, 1.4)], 0.045 if tier == 2 else 0.075, CARBON, s * 0.2)
    b.box((0, 4.16, 2.215), (0.10, 0.22, 0.05), PAINT if tier == 3 else CARBON, rot=Matrix.Rotation(math.radians(9), 3, "X"), bevel=0.018)   # DRS actuator
    return b


# ------------------------------------------------------------------------------------------------ kits that bolt on

BVH = None


def above(x, y, start=6.0):
    hit = BVH.ray_cast(Vector((x, y, start)), Vector((0, 0, -1)), 20)
    return hit[0].z if hit[0] is not None else None


def louvre(b, x0, x1, y, m, length=0.13, rise=0.045):
    """A cooling slot raised off the bodywork: it follows the surface across and opens backwards."""
    xs = [x0 + (x1 - x0) * k / 5 for k in range(6)]
    if any(above(x, yy) is None for x in xs for yy in (y, y + length)): return
    f = lambda k: math.sin(math.pi * (k + 0.5) / 6) ** 0.5
    front = [(x, y, above(x, y) - 0.012) for x in xs]
    back = [(x, y + length, above(x, y + length) + rise * f(k)) for k, x in enumerate(xs)]
    foot = [(x, y + length, above(x, y + length) - 0.02) for x in xs]
    b.bridge([front, back, foot], m, close=False)


def engine(tier):
    b = Part(f"Engine_{tier}")
    for s in (-1, 1):
        for r in range(5 if tier == 2 else 8): louvre(b, s * 0.72, s * (1.12 - 0.03 * r), 0.15 + 0.19 * r, CARBON)
        if tier == 3:
            for r in range(4): louvre(b, s * 0.16, s * 0.27, 1.7 + 0.22 * r, CARBON, 0.14, 0.04)
            for v in range(2): b.element(*sorted((s * 0.62, s * 1.3)), lambda x: -2.28, lambda x, v=v: 1.24 + 0.14 * v, lambda x: 0.2, lambda x: 0.0, CARBON, 0.1, 3, 5)   # vanes across the inlet
    if tier == 3:   # shark fin
        base = [(y, above(0, y) - 0.05) for y in [1.0 + 0.3 * k for k in range(10)]]
        crest = [(y + 0.05, z + 0.08 + 0.42 * smooth(1.0, 2.6, y)) for y, z in base]
        b.plate(base + list(reversed(crest)), 0.04, PAINT, 0.0)
    return b


def gearbox(tier):
    b = Part(f"Gearbox_{tier}")
    n = 3 if tier == 2 else 5
    deep = 0.0 if tier == 2 else 0.07
    for s in (-1, 1):
        for i in range(n):          # diffuser strakes, longer than the car's own
            x = s * (0.18 + 0.78 * i / (n - 1))
            b.plate([(3.1, 0.17), (4.12, 0.30 - deep), (4.24, 0.34 - deep), (4.24, 0.78), (4.0, 0.68), (3.1, 0.3)], 0.028, CARBON, x)
        for f in range(3 if tier == 2 else 5):   # fins on the floor ahead of the rear tyre
            y = 0.55 + 0.2 * f
            b.plate([(y, 0.26), (y + 0.16, 0.26), (y + 0.2, 0.52), (y + 0.09, 0.50)], 0.025, CARBON, lambda yy, z, f=f: s * (1.38 - 0.035 * f + 0.1 * (z - 0.26)))
        if tier == 3:
            b.element(*sorted((s * 1.40, s * 1.52)), lambda x: -1.1, lambda x: 0.43, lambda x: 1.5, lambda x: 0.01, CARBON, 0.03, 2, 5)               # floor-edge wing
    if tier == 3: b.element(-1.0, 1.0, lambda x: 4.08, lambda x: 0.84, lambda x: 0.22, lambda x: math.radians(28), CARBON, 0.09, 8, 5)                  # gurney over the diffuser
    return b


def suspension(tier):
    b = Part(f"Suspension_{tier}")
    for s in (-1, 1):
        for z0, z1 in ((1.29, 1.32), (0.83, 0.57)): b.arm((s * 0.42, HUB_F + 0.12, z0), (s * 1.5, HUB_F + 0.02, z1), CARBON, 0.46, 0.085, 12)
        if tier == 3:
            for z0, z1 in ((1.10, 1.30), (0.64, 0.57)): b.arm((s * 0.3, HUB_R - 0.1, z0), (s * 1.45, HUB_R, z1), CARBON, 0.46, 0.085, 12)
            b.plate([(HUB_F - 0.3, 1.36), (HUB_F + 0.25, 1.36), (HUB_F + 0.32, 1.62), (HUB_F - 0.05, 1.60)], 0.03, PAINT, lambda y, z: s * (1.3 + 0.1 * (z - 1.36)))
    return b


def brakes(tier):
    b = Part(f"Brakes_{tier}")
    for s in (-1, 1):
        b.box((s * 1.40, HUB_F - 0.38, 0.92), (0.17, 0.34, 0.50 if tier == 3 else 0.42), CARBON, bevel=0.05)
        b.box((s * 1.40, HUB_F - 0.552, 0.92), (0.10, 0.02, 0.38 if tier == 3 else 0.30), RIM, bevel=0.008)
        if tier == 3:
            for w in range(3): b.element(*sorted((s * 1.26, s * 1.5)), lambda x, w=w: HUB_F - 0.12 + 0.05 * w, lambda x, w=w: 1.40 + 0.1 * w, lambda x, w=w: 0.42 - 0.06 * w, lambda x: math.radians(10), PAINT if w == 2 else CARBON, 0.08, 2, 5)
            b.box((s * 1.38, HUB_R - 0.40, 0.95), (0.16, 0.32, 0.42), CARBON, bevel=0.05)
    return b


# ------------------------------------------------------------------------------------------------ export

def tris(objs): return sum(len(p.vertices) - 2 for o in objs if o.type == "MESH" for p in o.data.polygons)


def export(objs, path):
    bpy.ops.object.select_all(action="DESELECT")
    for o in objs: o.select_set(True)
    os.makedirs(os.path.dirname(path), exist_ok=True)
    bpy.ops.export_scene.gltf(filepath=path, export_format="GLB", use_selection=True, export_yup=True, export_apply=True, export_texcoords=False)
    print("EXPORT", os.path.basename(path), tris(objs), "triangles")


car = empty("Car")
tub(car); bodywork(car); underside(car)
bpy.context.view_layer.update()
shell = [o for o in bpy.data.objects if o.type == "MESH"]
vs, ps = [], []
for o in shell:
    k = len(vs); vs += [o.matrix_world @ v.co for v in o.data.vertices]; ps += [[k + i for i in p.vertices] for p in o.data.polygons]
BVH = BVHTree.FromPolygons(vs, ps)
for n, x, y, h, s in (("FL", 2.0, HUB_F, 0.44, 1), ("FR", -2.0, HUB_F, 0.44, -1), ("RL", 1.98, HUB_R, 0.50, 1), ("RR", -1.98, HUB_R, 0.50, -1)): wheel(car, n, x, y, h, s)
front_wing(1).finish(car)
rear_flap(1, rear_wing(1).finish(car))
pod = Part("Onboard Camera")
pod.box((0, -0.03, 2.54), (0.09, 0.2, 0.16), CARBON, bevel=0.02); pod.element(-0.3, 0.3, lambda x: -0.14, lambda x: 2.62, lambda x: 0.24, lambda x: 0, CARBON, 0.2, 6, 5)
pod.finish(car)
export([car, *car.children_recursive], os.path.join(OUT, "f1_hd.glb"))
for t in (2, 3):
    for make in (front_wing, rear_wing, engine, gearbox, suspension, brakes):
        o = make(t).finish()
        if make is rear_wing: rear_flap(t, o)
        export([o, *o.children], os.path.join(OUT, "kits_hd", o.name + ".glb"))
