"""
The vehicles round the F1 cars, in their style: rounded bodies, panels laid on them, turned wheels (bpy).

  assets/props/safety_car.glb         the GT coupé with the light bar (SafetyCarView). Game units; the materials the
                                      game looks for: SCLights (flashed), Headlights, Taillights
  assets/props/paddock/<name>.glb     truck, ob_truck, ambulance, buggy, helicopter (Paddock.cs). Metres, front at -Y
                                      (glTF +Z), base at z = 0. "Team" takes each instance's colour. The truck's
                                      sides (x 1.29) and roof (z 4.06) stay flat there: the game lays the signs on them

Run:  python3 tools/blender/make_vehicles.py [name...]      (bpy module; Blender frame: X across, Y along, Z up)
"""
import math
import os
import sys

import bpy  # noqa: I001
import bmesh
from mathutils import Matrix, Vector
from mathutils.bvhtree import BVHTree

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
PROPS = os.path.join(ROOT, "assets", "props")
FONT = os.path.join(ROOT, "assets", "fonts", "TitilliumWeb-Black.ttf")


def material(name, rgb, rough=0.5, metal=0.0, emit=0.0, image=None):
    m = bpy.data.materials.get(name)
    if m: return m
    m = bpy.data.materials.new(name); m.use_nodes = True
    b = m.node_tree.nodes["Principled BSDF"]
    b.inputs["Base Color"].default_value = (*rgb, 1); b.inputs["Roughness"].default_value = rough; b.inputs["Metallic"].default_value = metal
    if emit: b.inputs["Emission Color"].default_value = (*rgb, 1); b.inputs["Emission Strength"].default_value = emit
    if image:
        t = m.node_tree.nodes.new("ShaderNodeTexImage"); t.image = image
        m.node_tree.links.new(t.outputs["Color"], b.inputs["Base Color"])
    return m


def TEAM(): return material("Team", (1, 1, 1), 0.4)
def WHITE(): return material("WhiteCladding", (0.80, 0.81, 0.82), 0.4)
def DARK(): return material("Dark", (0.025, 0.027, 0.032), 0.55)
def GLASS(): return material("Glass", (0.035, 0.055, 0.075), 0.12, 0.2)
def STEEL(): return material("Steel", (0.42, 0.44, 0.47), 0.35, 0.4)
def RUBBER(): return material("Rubber", (0.022, 0.022, 0.024), 0.85)
def LAMP(): return material("Lamp", (0.95, 0.93, 0.85), 0.3, 0, 0.6)
def REDLAMP(): return material("RearLamp", (0.75, 0.02, 0.02), 0.4, 0, 0.5)


def pchip(keys, y):
    """Smooth through rows of (y, values...), without overshooting."""
    if y <= keys[0][0]: return keys[0][1:]
    if y >= keys[-1][0]: return keys[-1][1:]
    i = max(k for k in range(len(keys) - 1) if keys[k][0] <= y)
    p1, p2 = keys[i], keys[i + 1]
    h = p2[0] - p1[0]; t = (y - p1[0]) / h
    def slope(k, c):
        if k == 0 or k == len(keys) - 1: return None
        a, m, b = keys[k - 1], keys[k], keys[k + 1]
        l, r = (m[c] - a[c]) / (m[0] - a[0]), (b[c] - m[c]) / (b[0] - m[0])
        return 0 if l * r <= 0 else 2 * l * r / (l + r)
    out = []
    for c in range(1, len(p1)):
        d = (p2[c] - p1[c]) / h; m1, m2 = slope(i, c), slope(i + 1, c)
        m1 = d if m1 is None else m1; m2 = d if m2 is None else m2
        out.append((2 * t**3 - 3 * t**2 + 1) * p1[c] + (t**3 - 2 * t**2 + t) * h * m1 + (3 * t**2 - 2 * t**3) * p2[c] + (t**3 - t**2) * h * m2)
    return out


class Model:
    def __init__(self, name):
        bpy.ops.wm.read_factory_settings(use_empty=True)
        self.name, self.bm, self.mats, self.body = name, bmesh.new(), [], None
        self.uv = self.bm.loops.layers.uv.new("UVMap")

    def mat(self, m):
        if m not in self.mats: self.mats.append(m)
        return self.mats.index(m)

    def face(self, vs, m):
        vs = [v for k, v in enumerate(vs) if v not in vs[:k]]
        if len(vs) < 3: return None
        f = self.bm.faces.new(vs); f.material_index = self.mat(m); return f

    def verts(self, pts): return [self.bm.verts.new(Vector(p)) for p in pts]

    def loft(self, rings, m, close=True, caps=(None, None)):
        """m: a material, or a function (row, place in the ring) -> material."""
        rows = [self.verts(r) for r in rings]; n = len(rows[0])
        for k, (a, b) in enumerate(zip(rows, rows[1:])):
            for i in range(n if close else n - 1):
                j = (i + 1) % n
                self.face((a[i], a[j], b[j], b[i]), m(k, i) if callable(m) else m)
        for row, c, turn in ((rows[0], caps[0], True), (rows[-1], caps[1], False)):
            if c: self.face(list(reversed(row)) if turn else row, c)
        return rows

    def hull(self, keys, m, ys=None, seg=3, caps=None, target=True, turn=None):
        """A body along Y. keys: (y, half width low, half width at mid, half width up, z low, z mid, z top, top radius,
        crown). Rounded top edges, a small chamfer below; becomes what the panels are laid on."""
        rings = []
        for y in ys or [k[0] for k in keys]:
            hb, hm, ht, z0, zm, z1, r, crown = pchip(keys, y)
            r = min(r, ht * 0.95, (z1 - zm) * 0.95)
            side = [(max(hb - 0.05, 0.01), z0), (hb, z0 + 0.05), (hm, zm)]
            for k in range(seg + 1):
                a = math.pi / 2 * k / seg
                side.append((ht - r + r * math.cos(a), z1 - r + r * math.sin(a)))
            side.append((max(ht - r, 0) * 0.5, z1 + crown * 0.8))
            rings.append([(x, y, z) for x, z in side] + [(0, y, z1 + crown)] + [(-x, y, z) for x, z in reversed(side)])
        before = set(self.bm.faces)
        self.loft(rings, m, caps=caps or (None, None))
        new = [f for f in self.bm.faces if f not in before]
        if turn:
            for v in {v for f in new for v in f.verts}: v.co = turn @ v.co
        if target:
            vs = list({v for f in new for v in f.verts}); at = {v: i for i, v in enumerate(vs)}
            self.body = BVHTree.FromPolygons([v.co.copy() for v in vs], [[at[v] for v in f.verts] for f in new])
        return rings

    def lay(self, p, d, lift):
        d = Vector(d).normalized(); p = Vector(p)
        hit, nor, _, _ = self.body.ray_cast(p - d * 12, d)
        if hit is None: raise ValueError(f"{self.name}: a panel misses the body at {tuple(round(c, 2) for c in p)}")
        return hit + (nor if nor.dot(d) < 0 else -nor) * lift

    def panel(self, corners, d, m, nu=2, nv=1, lift=0.012, rnd=0.0, uv=None):
        """Four corners laid on the body along d, with a grid between them; rnd takes the points of the corners off."""
        d = Vector(d); a, b, c, e = (Vector(p) for p in corners)
        us = [k / nu for k in range(nu + 1)]; vs = [k / nv for k in range(nv + 1)]
        if rnd: us = [0, rnd] + [k / nu for k in range(1, nu)] + [1 - rnd, 1]; vs = [0, rnd] + [k / nv for k in range(1, nv)] + [1 - rnd, 1]
        grid = []
        for v in vs:
            row = []
            for u in us:
                q, w = u, v
                if rnd and u in (0, 1) and v in (0, 1): q = abs(u - rnd * 0.3); w = abs(v - rnd * 0.3)
                p = (a * (1 - q) + b * q) * (1 - w) + (e * (1 - q) + c * q) * w
                row.append((self.bm.verts.new(self.lay(p, d, lift)), q, w))
            grid.append(row)
        for r0, r1 in zip(grid, grid[1:]):
            for k in range(len(us) - 1):
                vs4 = [r0[k], r0[k + 1], r1[k + 1], r1[k]]
                f = self.bm.faces.new([v for v, _, _ in vs4]); f.material_index = self.mat(m); f.normal_update()
                if uv:
                    for loop, (_, q, w) in zip(f.loops, vs4): loop[self.uv].uv = (q, w)
                if f.normal.dot(d) > 0: f.normal_flip()

    def sides(self, corners, m, **k):
        """The same panel on both flanks: corners as (y, z), from the front."""
        for s in (-1, 1): self.panel([(s, y, z) for y, z in corners], (-s, 0, 0), m, **k)

    def disc(self, y, z, r, m, s, seg=14, lift=0.010, squash=1.0):
        """A round patch on a flank: the dark of a wheel arch."""
        def on(yy, zz):
            for _ in range(60):                                                  # below the body: up to its edge
                try: return self.bm.verts.new(self.lay((s, yy, zz), (-s, 0, 0), lift))
                except ValueError: zz += 0.02
            raise ValueError(f"{self.name}: no flank for an arch at {yy:.2f}")
        hub = on(y, z + r * 0.4)
        rings = [[on(y + q * r * math.cos(t), z + max(-z * 0.35, squash * q * r * math.sin(t))) for t in (2 * math.pi * k / seg for k in range(seg))] for q in (0.80, 0.92, 1.0)]
        for k in range(seg):
            j = (k + 1) % seg
            for f in [self.face((hub, rings[0][k], rings[0][j]), m)] + [self.face((a[k], b[k], b[j], a[j]), m) for a, b in zip(rings, rings[1:])]:
                if f: f.normal_update(); f.normal.x * s < 0 and f.normal_flip()

    def box(self, c, size, m, bevel=0.0, rot=None, seg=2):
        c = Vector(c); s = Vector(size) / 2
        co = [Vector((x * s.x, y * s.y, z * s.z)) for z in (-1, 1) for y in (-1, 1) for x in (-1, 1)]
        v = self.verts([c + (rot @ p if rot else p) for p in co])
        fs = [self.face([v[i] for i in f], m) for f in ((0, 2, 3, 1), (4, 5, 7, 6), (0, 1, 5, 4), (2, 6, 7, 3), (0, 4, 6, 2), (1, 3, 7, 5))]
        if bevel: bmesh.ops.bevel(self.bm, geom=list({e for f in fs for e in f.edges}), offset=bevel, segments=seg, affect="EDGES", profile=0.7, material=self.mat(m))

    def tube(self, path, r, m, seg=6, caps=True):
        rings = []
        for i, p in enumerate(path):
            p = Vector(p); d = (Vector(path[min(i + 1, len(path) - 1)]) - Vector(path[max(i - 1, 0)])).normalized()
            a = d.cross(Vector((0.31, 0.2, 0.93))).normalized(); b = d.cross(a)
            rr = r[i] if isinstance(r, (list, tuple)) else r
            rings.append([p + (a * math.cos(2 * math.pi * k / seg) + b * math.sin(2 * math.pi * k / seg)) * rr for k in range(seg)])
        self.loft(rings, m, caps=(m, m) if caps else None or (None, None))

    def wheel(self, x, y, r, w, rim=None, seg=14, spokes=0, dish=0.10):
        """Outer face at |x|; the tyre's shoulders are round and the rim sits back inside it."""
        s = 1 if x > 0 else -1; rim = rim or STEEL()
        def ring(rr, out): return [(s * (abs(x) - w + out), y + rr * math.cos(2 * math.pi * k / seg), r + rr * math.sin(2 * math.pi * k / seg)) for k in range(seg)]
        rows = [ring(r * 0.86, 0), ring(r, w * 0.16), ring(r, w * 0.82), ring(r * 0.93, w * 0.97), ring(r * 0.70, w)]
        self.loft(rows, RUBBER())
        self.loft([ring(r * 0.70, w), ring(r * 0.64, w * (1 - dish))], rim)
        if not spokes:
            self.loft([ring(r * 0.64, w * (1 - dish)), ring(r * 0.26, w * (1 - dish * 2.2)), ring(r * 0.22, w * (1 - dish * 0.4))], rim, caps=(None, rim))
        else:
            self.loft([ring(r * 0.64, w * (1 - dish * 3)), ring(0.02, w * (1 - dish * 3))], DARK())
            for k in range(spokes):
                t = 2 * math.pi * k / spokes; c, q = math.cos(t), math.sin(t)
                def at(rad, off, out): return (s * (abs(x) - w + out), y + rad * c - off * q, r + rad * q + off * c)
                o = w * (1 - dish * 0.8)
                v = self.verts([at(0.04, -r * 0.09, o), at(0.04, r * 0.09, o), at(r * 0.66, r * 0.055, w * (1 - dish)), at(r * 0.66, -r * 0.055, w * (1 - dish))])
                f = self.face(v, rim); f.normal_update(); f.normal.x * s < 0 and f.normal_flip()
            v = self.verts(ring(r * 0.15, w * (1 - dish * 0.6))); f = self.face(v, rim); f.normal_update(); f.normal.x * s < 0 and f.normal_flip()

    def export(self, path, scale=1.0, angle=36):
        # Closed parts turn their faces outwards; panels already look out.
        self.bm.verts.ensure_lookup_table()
        me = bpy.data.meshes.new(self.name); o = bpy.data.objects.new(self.name, me); bpy.context.scene.collection.objects.link(o)
        for v in self.bm.verts: v.co *= scale
        self.bm.to_mesh(me)
        for m in self.mats: me.materials.append(m)
        bpy.context.view_layer.objects.active = o; o.select_set(True)
        bpy.ops.object.shade_smooth_by_angle(angle=math.radians(angle))
        bpy.ops.export_scene.gltf(filepath=path, export_format="GLB", use_selection=True, export_yup=True, export_apply=True)
        print("VEHICLE", self.name, sum(len(p.vertices) - 2 for p in me.polygons), "tris", [round(c, 2) for c in o.dimensions], len(self.mats), "materials")


def frange(a, b, n): return [a + (b - a) * k / n for k in range(n + 1)]


# ------------------------------------------------------------------------------------------------ the safety car

def text_image():
    from PIL import Image, ImageDraw, ImageFont
    w, h = 512, 96
    img = Image.new("RGB", (w, h), (196, 18, 32)); d = ImageDraw.Draw(img); f = ImageFont.truetype(FONT, 70)
    d.text((w / 2, h / 2 - 4), "SAFETY CAR", font=f, fill=(255, 255, 255), anchor="mm")
    path = "/tmp/safety_car_text.png"; img.save(path)
    im = bpy.data.images.load(path); im.pack(); im.name = "SafetyCarText"
    return im


def safety_car():
    """A front-engined GT: long bonnet, cabin set back, fastback, wide haunches, wing. 4.73 m."""
    b = Model("SafetyCar")
    paint = material("Paint", (0.50, 0.53, 0.57), 0.28, 0.35); glass = GLASS(); trim = material("Trim", (0.02, 0.021, 0.024), 0.5)
    red = material("Stripe", (0.68, 0.02, 0.035), 0.35); rim = material("Rim", (0.13, 0.135, 0.15), 0.35, 0.5)
    lights = material("SCLights", (1.0, 0.50, 0.0), 0.4, 0, 1.0); head = material("Headlights", (0.9, 0.95, 1.0), 0.2, 0, 1.0); tail = material("Taillights", (0.85, 0.02, 0.02), 0.3, 0, 0.8)
    F, R, WR = -1.46, 1.36, 0.355                                              # axles and wheel radius
    #        y     low   mid   up    z0    zmid  top   radius crown
    keys = [(-2.37, 0.56, 0.62, 0.52, 0.27, 0.44, 0.60, 0.10, 0.00), (-2.30, 0.74, 0.80, 0.70, 0.20, 0.45, 0.66, 0.13, 0.015), (-2.10, 0.86, 0.91, 0.80, 0.17, 0.48, 0.73, 0.17, 0.03),
            (-1.46, 0.90, 0.985, 0.90, 0.16, 0.52, 0.83, 0.17, 0.05), (-0.85, 0.90, 0.93, 0.86, 0.16, 0.52, 0.89, 0.16, 0.05), (-0.30, 0.90, 0.92, 0.84, 0.16, 0.52, 0.92, 0.15, 0.03),
            (0.60, 0.90, 0.935, 0.86, 0.16, 0.54, 0.96, 0.17, 0.02), (1.36, 0.92, 1.01, 0.93, 0.17, 0.58, 1.00, 0.24, 0.02), (1.90, 0.88, 0.95, 0.85, 0.22, 0.58, 1.00, 0.20, 0.02),
            (2.24, 0.78, 0.85, 0.75, 0.30, 0.60, 0.97, 0.14, 0.015), (2.36, 0.68, 0.74, 0.66, 0.38, 0.62, 0.92, 0.10, 0.01)]
    ys = [-2.37, -2.33, -2.25] + frange(-2.10, 2.05, 16) + [2.20, 2.31, 2.36]
    b.hull(keys, paint, ys, seg=4, caps=(paint, paint)); body = b.body
    # The glasshouse: all dark glass, with the roof's skin and the pillars laid on it.
    cab = [(-0.88, 0.60, 0.61, 0.56, 0.70, 0.80, 0.885, 0.05, 0.03), (-0.45, 0.76, 0.755, 0.62, 0.70, 0.90, 1.11, 0.11, 0.035), (-0.10, 0.79, 0.78, 0.63, 0.70, 0.92, 1.265, 0.14, 0.03),
           (0.30, 0.80, 0.79, 0.64, 0.70, 0.93, 1.315, 0.15, 0.03), (0.80, 0.80, 0.78, 0.61, 0.70, 0.94, 1.27, 0.15, 0.03), (1.30, 0.75, 0.73, 0.55, 0.70, 0.95, 1.14, 0.12, 0.03),
           (1.75, 0.62, 0.60, 0.46, 0.70, 0.94, 1.01, 0.05, 0.03)]
    b.hull(cab, glass, frange(-0.88, 1.75, 14), seg=4)
    b.panel([(-0.60, -0.06, 2), (0.60, -0.06, 2), (0.55, 0.92, 2), (-0.55, 0.92, 2)], (0, 0, -1), paint, 6, 5, 0.018)
    for s in (-1, 1):
        for p in ([(0.49, -0.86), (0.55, -0.86), (0.62, -0.04), (0.54, -0.04)], [(0.50, 0.90), (0.62, 0.90), (0.60, 1.72), (0.40, 1.74)]):      # pillars, seen from above
            b.panel([(s * x, y, 2) for x, y in p], (0, 0, -1), paint, 5, 10, 0.020)
        b.panel([(s, 0.93, 0.98), (s, 1.02, 0.98), (s, 0.90, 1.19), (s, 0.82, 1.19)], (-s, 0, 0), paint, 2, 6, 0.020)
    roof = b.body
    b.body = roof                                                               # the bar, on the roof
    z = roof.ray_cast(Vector((0, 0.32, 5)), Vector((0, 0, -1)))[0].z
    b.box((0, 0.32, z + 0.045), (1.06, 0.24, 0.05), trim, 0.02)
    for x in (-0.40, -0.135, 0.135, 0.40): b.box((x, 0.32, z + 0.105), (0.24, 0.20, 0.085), lights, 0.025)
    b.body = body
    for y in (F, R):
        for s in (-1, 1):
            b.disc(y, WR, WR + 0.055, trim, s, 24, 0.020)
            b.wheel(s * (1.0 if y == F else 1.025), y, WR, 0.29, rim, 18, spokes=10)
    # Nose: a wide dark mouth with slats, side intakes, lamps swept over the wings; a splitter below.
    b.panel([(-0.50, 0, 0.32), (0.50, 0, 0.32), (0.44, 0, 0.54), (-0.44, 0, 0.54)], (0, 1, 0), trim, 6, 2, 0.012, 0.12)
    for k in range(5): b.panel([(-0.32 + 0.16 * k - 0.012, 0, 0.35), (-0.32 + 0.16 * k + 0.012, 0, 0.35), (-0.32 + 0.16 * k + 0.012, 0, 0.51), (-0.32 + 0.16 * k - 0.012, 0, 0.51)], (0, 1, 0), rim, 1, 1, 0.022)
    for s in (-1, 1):
        b.panel([(s * 0.60, 0, 0.30), (s * 0.80, 0, 0.30), (s * 0.80, 0, 0.44), (s * 0.62, 0, 0.47)], (0, 1, 0), trim, 3, 1, 0.012)
        b.panel([(s * 0.50, -2.24, 2), (s * 0.70, -2.18, 2), (s * 0.80, -1.86, 2), (s * 0.62, -2.05, 2)], (0, 0, -1), head, 3, 2, 0.012)
        # Bonnet vents, door and bonnet seams, sill, mirror.
        b.panel([(s * 0.26, -1.42, 2), (s * 0.42, -1.42, 2), (s * 0.46, -1.10, 2), (s * 0.34, -1.10, 2)], (0, 0, -1), trim, 2, 2, 0.010)
        b.panel([(s * 0.50, -2.05, 2), (s * 0.512, -2.05, 2), (s * 0.672, -0.95, 2), (s * 0.66, -0.95, 2)], (0, 0, -1), trim, 1, 6, 0.008)
        for y in (-0.72, 0.66): b.panel([(s, y, 0.30), (s, y + 0.014, 0.30), (s, y + 0.014, 0.86), (s, y, 0.86)], (-s, 0, 0), trim, 1, 4, 0.008)
        b.panel([(s, -1.00, 0.18), (s, 0.90, 0.18), (s, 0.90, 0.28), (s, -1.00, 0.26)], (-s, 0, 0), trim, 6, 1, 0.012)
        b.panel([(s, 0.45, 0.72), (s, 0.60, 0.72), (s, 0.60, 0.75), (s, 0.45, 0.75)], (-s, 0, 0), trim, 1, 1, 0.012)
        b.tube([(s * 0.80, -0.52, 0.93), (s * 0.97, -0.55, 0.99)], 0.018, trim, 5)
        b.box((s * 1.02, -0.55, 1.01), (0.17, 0.10, 0.11), paint, 0.035)
        b.panel([(s * 0.42, 0, 0.83), (s * 0.80, 0, 0.80), (s * 0.80, 0, 0.86), (s * 0.42, 0, 0.88)], (0, -1, 0), tail, 5, 1, 0.012)
        for x in (0.42, 0.55): b.tube([(s * x, 2.20, 0.34), (s * x, 2.40, 0.34)], 0.05, rim, 10)
        # The red flash along the flank, between the wheels.
        b.panel([(s, -0.98, 0.74), (s, 0.88, 0.80), (s, 0.88, 0.83), (s, -0.98, 0.79)], (-s, 0, 0), red, 8, 1, 0.010)
        sign = material("SafetyCarText", (1, 1, 1), 0.45, image=text_image()) if s < 0 else bpy.data.materials["SafetyCarText"]
        ends = [(s, -0.66, 0.42), (s, 0.60, 0.42), (s, 0.60, 0.655), (s, -0.66, 0.655)]
        b.panel(ends if s > 0 else [ends[1], ends[0], ends[3], ends[2]], (-s, 0, 0), sign, 6, 2, 0.012, uv=True)
    b.panel([(-0.10, -2.2, 2), (0.10, -2.2, 2), (0.16, -0.96, 2), (-0.16, -0.96, 2)], (0, 0, -1), red, 2, 8, 0.010)
    b.panel([(0.36, 0, 0.62), (-0.36, 0, 0.62), (-0.36, 0, 0.755), (0.36, 0, 0.755)], (0, -1, 0), sign, 4, 1, 0.012, uv=True)
    b.panel([(-0.66, 0, 0.42), (0.66, 0, 0.42), (0.60, 0, 0.56), (-0.60, 0, 0.56)], (0, -1, 0), trim, 6, 1, 0.012)
    b.box((0, -2.24, 0.155), (1.66, 0.34, 0.035), trim, 0.012); b.box((0, 2.18, 0.26), (1.36, 0.30, 0.16), trim, 0.03)
    # The wing.
    foil = [(-0.15, 0.0), (-0.08, 0.030), (0.05, 0.032), (0.15, 0.045), (0.05, 0.010), (-0.08, -0.006)]
    b.loft([[(x, 2.06 + y, 1.235 + z) for y, z in foil] for x in (-0.78, 0.78)], trim, caps=(trim, trim))
    for s in (-1, 1):
        b.box((s * 0.79, 2.07, 1.225), (0.022, 0.34, 0.13), paint, 0.008)
        b.tube([(s * 0.44, 1.98, 0.98), (s * 0.44, 2.05, 1.24)], 0.022, trim, 6)
    b.export(os.path.join(PROPS, "safety_car.glb"), 0.41)


# ------------------------------------------------------------------------------------------------ the paddock's

def truck():
    b = Model("truck"); team, white, dark, glass, steel = TEAM(), WHITE(), DARK(), GLASS(), STEEL()
    # Trailer: a tall box with round edges; the flanks and the roof are flat where the signs go.
    def box_at(y, hw=1.285, z0=1.12, z1=4.055, r=0.10): return (y, hw, hw, hw, z0, 2.4, z1, r, 0.0)
    b.hull([box_at(-2.92, 1.12, 1.2, 3.92), box_at(-2.86, 1.23, 1.14, 4.02), box_at(-2.74), box_at(6.62), box_at(6.70, 1.255, 1.14, 4.03)], team, caps=(team, white), seg=3)
    b.sides([(-2.7, 1.17), (6.6, 1.17), (6.6, 1.50), (-2.7, 1.42)], white, nu=1)
    b.sides([(-2.7, 1.53), (6.6, 1.61), (6.6, 1.66), (-2.7, 1.58)], dark, nu=1)
    for x in (-0.62, 0.62): b.panel([(x - 0.56, 0, 1.3), (x + 0.56, 0, 1.3), (x + 0.56, 0, 3.88), (x - 0.56, 0, 3.88)], (0, -1, 0), white, 1, 1, 0.03)
    for x in (-0.30, 0.30): b.tube([(x, 6.76, 1.25), (x, 6.76, 3.9)], 0.022, steel, 5)
    for x in (-1.0, 1.0): b.box((x, 6.74, 1.16), (0.42, 0.06, 0.12), REDLAMP(), 0.02)
    # Skirts between the axles, lockers, the chassis.
    for s in (-1, 1):
        b.box((s * 1.20, 1.15, 0.80), (0.07, 5.0, 0.66), team, 0.03)
        for y in (-0.5, 1.15, 2.8): b.box((s * 1.238, y, 0.80), (0.012, 0.02, 0.56), dark)
        b.box((s * 1.20, 6.2, 0.86), (0.07, 0.62, 0.50), team, 0.03)
    b.box((0, 1.9, 0.92), (0.95, 9.2, 0.34), dark)
    for y in (4.25, 5.35):
        for x in (-1.24, 1.24): b.wheel(x, y, 0.50, 0.40, seg=11)
    # Tractor: a cab-over with its roof fairing swept up to the trailer.
    cab = [(-5.72, 1.02, 1.02, 0.96, 0.62, 1.8, 2.92, 0.14, 0.03), (-5.66, 1.14, 1.14, 1.06, 0.50, 1.8, 3.02, 0.18, 0.04), (-5.50, 1.21, 1.21, 1.10, 0.48, 1.8, 3.14, 0.20, 0.05), (-5.15, 1.235, 1.235, 1.12, 0.48, 1.8, 3.34, 0.22, 0.05),
           (-4.55, 1.24, 1.24, 1.14, 0.48, 1.8, 3.68, 0.22, 0.05), (-3.95, 1.24, 1.24, 1.16, 0.48, 1.8, 3.88, 0.20, 0.04), (-3.40, 1.24, 1.24, 1.17, 0.70, 1.8, 3.95, 0.18, 0.03)]
    b.hull(cab, team, [-5.72, -5.68, -5.60, -5.45, -5.15, -4.8, -4.4, -3.95, -3.40], seg=4, caps=(team, dark))
    front = (0, 1, 0)
    b.panel([(-1.0, 0, 1.93), (1.0, 0, 1.93), (0.93, 0, 2.80), (-0.93, 0, 2.80)], front, glass, 6, 2, 0.02, 0.08)
    b.panel([(-0.70, 0, 0.98), (0.70, 0, 0.98), (0.78, 0, 1.72), (-0.78, 0, 1.72)], front, dark, 4, 1, 0.015, 0.08)
    for k in range(4): b.panel([(-0.64, 0, 1.08 + 0.15 * k), (0.64, 0, 1.08 + 0.15 * k), (0.65, 0, 1.12 + 0.15 * k), (-0.65, 0, 1.12 + 0.15 * k)], front, steel, 2, 1, 0.035)
    b.panel([(-1.0, 0, 0.60), (1.0, 0, 0.60), (1.0, 0, 0.88), (-1.0, 0, 0.88)], front, white, 6, 1, 0.03)
    b.panel([(-0.35, 0, 0.64), (0.35, 0, 0.64), (0.35, 0, 0.76), (-0.35, 0, 0.76)], front, dark, 1, 1, 0.045)
    b.box((0, -5.74, 2.95), (1.86, 0.26, 0.07), dark, 0.025, Matrix.Rotation(math.radians(12), 3, "X"))
    for x in (-0.6, -0.2, 0.2, 0.6): b.box((x, -5.40, 3.24), (0.14, 0.08, 0.06), LAMP(), 0.02)
    for s in (-1, 1):
        b.panel([(s * 0.72, 0, 0.98), (s * 1.02, 0, 1.00), (s * 1.02, 0, 1.24), (s * 0.80, 0, 1.18)], front, LAMP(), 3, 1, 0.025)
        b.tube([(s * 0.62, -5.75, 1.92), (s * 0.20, -5.77, 2.12)], 0.014, dark, 4)                       # wipers
        for y in (-5.62, -5.62): b.tube([(s * 1.10, y, 2.80), (s * 1.38, y - 0.10, 2.78), (s * 1.38, y - 0.10, 1.95), (s * 1.10, y, 1.92)], 0.02, dark, 4); break
        b.box((s * 1.38, -5.70, 2.42), (0.18, 0.13, 0.62), team, 0.05)
    b.sides([(-5.42, 1.92), (-4.52, 1.92), (-4.52, 2.74), (-5.28, 2.74)], glass, nu=2, nv=1, lift=0.014, rnd=0.08)
    b.sides([(-5.52, 1.86), (-4.44, 1.86), (-4.44, 1.835), (-5.52, 1.835)], dark, nu=2, lift=0.012)
    for y in (-5.50, -4.42): b.sides([(y, 0.98), (y + 0.018, 0.98), (y + 0.018, 2.85), (y, 2.85)], dark, nu=1, nv=2, lift=0.010)
    b.sides([(-4.72, 1.66), (-4.50, 1.66), (-4.50, 1.72), (-4.72, 1.72)], dark, nu=1, lift=0.03)
    for s in (-1, 1): b.disc(-4.72, 0.50, 0.62, dark, s, 14, 0.012)
    for s in (-1, 1):
        b.wheel(s * 1.26, -4.72, 0.50, 0.34, seg=14); b.wheel(s * 1.24, -2.35, 0.50, 0.42, seg=11)
        b.tube([(s * 0.92, -3.95, 0.72), (s * 0.92, -2.98, 0.72)], 0.27, steel, 10)
        b.box((s * 1.0, -3.42, 1.02), (0.44, 0.95, 0.05), steel, 0.015)
        b.box((s * 1.02, -2.35, 1.06), (0.44, 1.15, 0.05), dark, 0.02)
    b.box((0, -3.1, 0.86), (0.9, 2.6, 0.30), dark)
    b.export(os.path.join(PROPS, "paddock", "truck.glb"))


def ob_truck():
    """The broadcaster's: a long trailer with a pull-out side, air conditioning and its steps."""
    b = Model("ob_truck"); white, dark, steel, glass = WHITE(), DARK(), STEEL(), GLASS()
    blue, light = material("PaintBlue", (0.03, 0.12, 0.40), 0.4), material("PaintSky", (0.08, 0.42, 0.75), 0.4)
    def at(y, hw=1.30, z0=0.86, z1=3.86): return (y, hw, hw, hw, z0, 2.3, z1, 0.14, 0.02)
    b.hull([at(-5.50, 1.10, 1.0, 3.70), at(-5.44, 1.23, 0.9, 3.81), at(-5.30), at(5.36), at(5.46, 1.26, 0.9, 3.83)], white, caps=(white, white), seg=3)
    b.sides([(-5.28, 1.0), (5.34, 1.0), (5.34, 1.45), (-5.28, 1.95)], blue, nu=1)
    b.sides([(-5.28, 2.02), (5.34, 1.52), (5.34, 1.62), (-5.28, 2.22)], light, nu=1)
    b.panel([(-1.05, 0, 1.05), (1.05, 0, 1.05), (1.05, 0, 1.95), (-1.05, 0, 1.95)], (0, 1, 0), blue, 1, 1)
    b.box((1.74, 0.9, 2.22), (0.96, 5.5, 2.5), white, 0.10)
    b.box((2.225, 0.9, 1.30), (0.02, 5.2, 0.42), blue); b.box((2.225, 0.9, 2.45), (0.02, 3.4, 0.62), glass, 0.008)
    for y in (-1.4, 3.2): b.tube([(2.1, y, 0.02), (2.1, y, 1.0)], 0.05, steel, 6)
    for y in (-3.7, -2.1, 0.6):
        b.box((0, y, 4.08), (1.6, 1.15, 0.46), steel, 0.07); b.tube([(0, y, 4.29), (0, y, 4.33)], 0.36, dark, 12)
    # Door, steps with a rail, vents.
    b.panel([(-2, 2.12, 1.12), (-2, 3.05, 1.12), (-2, 3.05, 3.20), (-2, 2.12, 3.20)], (1, 0, 0), dark, 1, 1, 0.02, 0.06)
    b.panel([(-2, 2.35, 2.25), (-2, 2.82, 2.25), (-2, 2.82, 2.95), (-2, 2.35, 2.95)], (1, 0, 0), glass, 1, 1, 0.03, 0.08)
    for k in range(4): b.box((-1.48 - 0.24 * k, 2.6, 0.92 - 0.24 * k), (0.28, 1.1, 0.05), steel, 0.012)
    for y in (2.08, 3.12): b.tube([(-1.36, y, 1.95), (-2.24, y, 1.08), (-2.24, y, 0.05)], 0.025, steel, 5)
    for y in (-4.4, -3.4): b.panel([(-2, y, 2.9), (-2, y + 0.7, 2.9), (-2, y + 0.7, 3.4), (-2, y, 3.4)], (1, 0, 0), dark, 1, 1, 0.02)
    b.box((0, 0, 0.72), (1.9, 9.6, 0.30), dark, 0.04)
    for s in (-1, 1): b.box((s * 1.16, -1.2, 0.62), (0.10, 4.6, 0.5), white, 0.03); b.tube([(s * 0.9, -4.3, 0.02), (s * 0.9, -4.3, 0.75)], 0.07, steel, 6)
    for y in (3.05, 4.15):
        for x in (-1.24, 1.24): b.wheel(x, y, 0.50, 0.38, seg=14)
    b.export(os.path.join(PROPS, "paddock", "ob_truck.glb"))


def ambulance():
    b = Model("ambulance"); white, dark, glass, steel = WHITE(), DARK(), GLASS(), STEEL()
    orange, beacon = material("PaintOrange", (0.90, 0.20, 0.015), 0.4), material("PaintBeacon", (0.02, 0.14, 0.95), 0.3, 0, 0.8)
    keys = [(-2.74, 0.72, 0.76, 0.66, 0.42, 0.75, 1.02, 0.10, 0.01), (-2.62, 0.90, 0.93, 0.82, 0.36, 0.75, 1.18, 0.14, 0.02), (-2.30, 0.97, 0.99, 0.86, 0.34, 0.80, 1.34, 0.16, 0.03), (-1.92, 0.98, 1.0, 0.86, 0.34, 0.90, 1.52, 0.16, 0.03),
            (-1.45, 0.98, 1.0, 0.85, 0.34, 1.00, 2.08, 0.20, 0.03), (-1.02, 0.98, 1.0, 0.86, 0.34, 1.10, 2.48, 0.22, 0.03), (-0.55, 0.98, 1.0, 0.88, 0.34, 1.15, 2.60, 0.20, 0.03), (2.45, 0.98, 1.0, 0.89, 0.34, 1.15, 2.62, 0.20, 0.03),
            (2.64, 0.95, 0.97, 0.86, 0.38, 1.15, 2.58, 0.20, 0.02), (2.70, 0.90, 0.92, 0.81, 0.42, 1.15, 2.52, 0.18, 0.02)]
    b.hull(keys, white, [-2.74, -2.70, -2.62, -2.46, -2.3, -2.1, -1.92, -1.68, -1.45, -1.22, -1.02, -0.8, -0.55, 0.5, 2.45, 2.62, 2.70], seg=4, caps=(white, white))
    b.panel([(-0.80, -1.88, 3), (0.80, -1.88, 3), (0.72, -1.06, 3), (-0.72, -1.06, 3)], (0, 0, -1), glass, 6, 4, 0.014, 0.08)
    b.sides([(-1.66, 1.42), (-0.62, 1.42), (-0.62, 2.12), (-1.24, 2.12)], glass, nu=3, nv=2, lift=0.014, rnd=0.07)
    b.sides([(0.30, 1.50), (1.30, 1.50), (1.30, 2.12), (0.30, 2.12)], glass, nu=1, nv=2, lift=0.014, rnd=0.08)
    b.sides([(-2.40, 0.98), (2.55, 0.98), (2.55, 1.27), (-2.05, 1.27)], orange, nu=8, lift=0.010)
    for k in range(8): b.sides([(-1.5 + 0.46 * k, 0.98), (-1.35 + 0.46 * k, 0.98), (-1.20 + 0.46 * k, 1.27), (-1.35 + 0.46 * k, 1.27)], white, nu=1, lift=0.016)
    for y in (-0.58, 0.16, 1.46): b.sides([(y, 0.52), (y + 0.014, 0.52), (y + 0.014, 2.20), (y, 2.20)], dark, nu=1, nv=3, lift=0.018)
    front = (0, 1, 0)
    b.panel([(-0.52, 0, 0.72), (0.52, 0, 0.72), (0.56, 0, 0.94), (-0.56, 0, 0.94)], front, dark, 4, 1, 0.012, 0.1)
    b.panel([(-0.80, 0, 0.46), (0.80, 0, 0.46), (0.80, 0, 0.62), (-0.80, 0, 0.62)], front, dark, 6, 1, 0.02)
    for s in (-1, 1):
        b.panel([(s * 0.62, 0, 0.80), (s * 0.84, 0, 0.84), (s * 0.80, 0, 1.02), (s * 0.64, 0, 0.98)], front, LAMP(), 2, 1, 0.014)
        b.box((s * 1.10, -1.60, 1.52), (0.16, 0.12, 0.24), dark, 0.04)
        b.panel([(s * 0.03, 0, 1.45), (s * 0.70, 0, 1.45), (s * 0.68, 0, 2.15), (s * 0.03, 0, 2.15)], (0, -1, 0), glass, 2, 1, 0.012, 0.08)
        b.panel([(s * 0.76, 0, 0.90), (s * 0.86, 0, 0.90), (s * 0.84, 0, 1.40), (s * 0.76, 0, 1.40)], (0, -1, 0), REDLAMP(), 1, 1, 0.012)
        # A cross on the flank, and the beacons on the roof.
        for w, h in ((0.44, 0.14), (0.14, 0.44)): b.panel([(s, 1.95 - w / 2, 1.82 - h / 2), (s, 1.95 + w / 2, 1.82 - h / 2), (s, 1.95 + w / 2, 1.82 + h / 2), (s, 1.95 - w / 2, 1.82 + h / 2)], (-s, 0, 0), orange, 1, 1, 0.014 if w > h else 0.018)
        b.box((s * 0.40, -0.70, 2.74), (0.56, 0.24, 0.15), beacon, 0.045); b.box((s * 0.62, 2.40, 2.72), (0.26, 0.18, 0.12), beacon, 0.04)
        for y in (-1.84, 1.62): b.disc(y, 0.37, 0.45, dark, s, 14, 0.012); b.wheel(s * 1.02, y, 0.37, 0.26, seg=14)
    b.box((0, -0.70, 2.70), (0.30, 0.22, 0.12), dark, 0.03)
    b.export(os.path.join(PROPS, "paddock", "ambulance.glb"))


def buggy():
    b = Model("buggy"); white, dark, steel = WHITE(), DARK(), STEEL()
    seat = material("Seat", (0.16, 0.13, 0.10), 0.7)
    nose = [(-1.30, 0.40, 0.44, 0.36, 0.30, 0.45, 0.62, 0.08, 0.01), (-1.20, 0.54, 0.57, 0.48, 0.26, 0.48, 0.76, 0.12, 0.02), (-0.95, 0.59, 0.60, 0.52, 0.25, 0.52, 0.92, 0.14, 0.03), (-0.70, 0.59, 0.60, 0.53, 0.25, 0.52, 0.99, 0.10, 0.02)]
    b.hull(nose, white, seg=3, caps=(white, dark))
    for s in (-1, 1): b.panel([(s * 0.20, 0, 0.56), (s * 0.40, 0, 0.56), (s * 0.40, 0, 0.66), (s * 0.22, 0, 0.68)], (0, 1, 0), LAMP(), 2, 1, 0.012)
    b.box((0, 0.05, 0.32), (1.12, 1.6, 0.10), dark, 0.03)
    b.hull([(0.10, 0.56, 0.58, 0.55, 0.26, 0.45, 0.64, 0.07, 0), (1.05, 0.58, 0.60, 0.56, 0.26, 0.48, 0.66, 0.08, 0), (1.24, 0.54, 0.56, 0.50, 0.30, 0.48, 0.62, 0.08, 0), (1.30, 0.46, 0.48, 0.42, 0.34, 0.48, 0.58, 0.06, 0)], white, seg=3, caps=(white, white))
    lean = Matrix.Rotation(math.radians(-12), 3, "X")
    for y in (0.22, 0.92):
        b.box((0, y, 0.71), (1.04, 0.46, 0.14), seat, 0.05); b.box((0, y + 0.28, 1.02), (1.04, 0.10, 0.50), seat, 0.045, lean)
    b.tube([(-0.26, -0.72, 0.92), (-0.26, -0.46, 1.08)], 0.02, dark, 5)
    ring = [Vector((-0.26 + 0.17 * math.cos(t), -0.44 - 0.09 * math.sin(t), 1.09 + 0.145 * math.sin(t))) for t in (2 * math.pi * k / 10 for k in range(11))]
    b.tube(ring, 0.016, dark, 4, caps=False)
    for s in (-1, 1):
        b.tube([(s * 0.52, -0.78, 0.90), (s * 0.54, -0.60, 1.94)], 0.022, dark, 5); b.tube([(s * 0.53, 1.22, 0.60), (s * 0.54, 1.12, 1.94)], 0.022, dark, 5)
        for y in (-0.86, 0.86): b.disc(y, 0.27, 0.33, dark, s, 12, 0.012) if y > 0 else None; b.wheel(s * 0.64, y, 0.265, 0.20, seg=12)
    roof = [(-0.86, 0.46, 0.48, 0.44, 1.90, 1.93, 1.97, 0.02, 0.01), (-0.76, 0.58, 0.60, 0.56, 1.89, 1.93, 2.00, 0.04, 0.02), (1.22, 0.58, 0.60, 0.56, 1.89, 1.93, 2.00, 0.04, 0.02), (1.32, 0.46, 0.48, 0.44, 1.90, 1.93, 1.97, 0.02, 0.01)]
    b.hull(roof, white, seg=2, caps=(white, white), target=False)
    b.box((0, 0.25, 1.90), (1.0, 1.9, 0.02), dark)
    b.export(os.path.join(PROPS, "paddock", "buggy.glb"))


def helicopter():
    b = Model("helicopter"); white, dark, glass, steel = WHITE(), DARK(), GLASS(), STEEL()
    red = material("PaintRed", (0.60, 0.01, 0.01), 0.35)
    def ring(y, w, h, z, n=16): return [(w * math.copysign(abs(math.cos(t)) ** 0.85, math.cos(t)), y, z + h * math.copysign(abs(math.sin(t)) ** 0.85, math.sin(t))) for t in (2 * math.pi * (k + 0.5) / n for k in range(n))]
    keys = [(-3.00, 0.06, 0.06, 1.28), (-2.90, 0.34, 0.30, 1.30), (-2.55, 0.66, 0.60, 1.42), (-1.95, 0.92, 0.84, 1.58), (-1.10, 1.04, 0.98, 1.68), (0.10, 1.05, 1.0, 1.72), (1.00, 0.88, 0.84, 1.84), (1.75, 0.50, 0.52, 2.06), (2.50, 0.28, 0.30, 2.18), (5.50, 0.15, 0.16, 2.32), (5.85, 0.06, 0.06, 2.34)]
    ys = [-3.0, -2.9, -2.72, -2.45, -2.1, -1.7, -1.2, -0.7, -0.1, 0.5, 1.0, 1.4, 1.75, 2.2, 3.4, 4.6, 5.5, 5.85]
    rings = [ring(y, *pchip(keys, y)) for y in ys]
    before = set(b.bm.faces)
    def skin(k, i):
        up = i < 8                                                               # the upper half of the ring
        if k < 6 and (up or k < 3) and not (k == 5 and i in (3, 4)): return glass
        return red if k >= 9 or not up and k > 3 else white
    b.loft(rings, skin, caps=(glass, red))
    new = [f for f in b.bm.faces if f not in before]; vs = list({v for f in new for v in f.verts}); at = {v: i for i, v in enumerate(vs)}
    b.body = BVHTree.FromPolygons([v.co.copy() for v in vs], [[at[v] for v in f.verts] for f in new])
    # Screen pillars, the doors' windows and seams.
    b.panel([(-0.035, 0, 1.36), (0.035, 0, 1.36), (0.035, 0, 2.30), (-0.035, 0, 2.30)], (0, 1, 0), white, 1, 6, 0.014)
    for s in (-1, 1):
        b.panel([(s, -1.72, 1.10), (s, -1.64, 1.10), (s, -1.50, 2.35), (s, -1.60, 2.35)], (-s, 0, 0), white, 1, 5, 0.014)
        b.panel([(s, -0.55, 1.78), (s, 0.55, 1.78), (s, 0.48, 2.28), (s, -0.55, 2.32)], (-s, 0, 0), glass, 3, 2, 0.014, 0.08)
        for y in (-0.66, 0.66): b.panel([(s, y, 1.00), (s, y + 0.016, 1.00), (s, y + 0.016, 2.35), (s, y, 2.35)], (-s, 0, 0), dark, 1, 4, 0.012)
        b.tube([(s * 1.02, -2.35, 0.20), (s * 1.02, -2.10, 0.07), (s * 1.02, 1.35, 0.07)], 0.05, dark, 6)
        for y in (-1.15, 0.55): b.tube([(s * 0.55, y, 0.98), (s * 0.90, y, 0.62), (s * 1.02, y, 0.08)], 0.035, dark, 5)
        b.box((s * 0.62, 5.0, 2.36), (0.98, 0.36, 0.05), red, 0.02); b.box((s * 1.10, 5.05, 2.40), (0.04, 0.46, 0.40), white, 0.015)
    # The engines' housing, mast, blades, fin and tail rotor.
    house = [(-1.15, 0.24, 0.26, 0.20, 2.4, 2.60, 2.72, 0.08, 0), (-0.85, 0.42, 0.44, 0.34, 2.4, 2.66, 2.92, 0.14, 0.02), (0.40, 0.44, 0.46, 0.36, 2.3, 2.66, 2.96, 0.14, 0.02), (1.20, 0.24, 0.26, 0.20, 2.2, 2.50, 2.66, 0.08, 0)]
    b.hull(house, white, [-1.15, -0.85, -0.3, 0.4, 0.8, 1.2], seg=3, caps=(dark, dark), target=False)
    b.tube([(0, -0.2, 2.9), (0, -0.2, 3.42)], 0.07, steel, 8); b.tube([(0, -0.2, 3.34), (0, -0.2, 3.44)], 0.20, dark, 10)
    for k in range(4):
        spin = Matrix.Rotation(0.5 + k * math.pi / 2, 4, "Z")
        blade = [[spin @ Vector((x, q, 0.012 * h - 0.0045 * x * x)) + Vector((0, -0.2, 3.40)) for q, h in ((-w, 0), (0, 1.6), (w, 0), (0, -0.6))] for x, w in ((0.15, 0.05), (0.7, 0.13), (4.1, 0.12), (4.28, 0.06))]
        b.loft(blade, dark, caps=(dark, dark))
    b.hull([(5.05, 0.05, 0.06, 0.04, 2.35, 2.5, 2.75, 0.03, 0), (5.45, 0.06, 0.07, 0.05, 2.30, 2.7, 3.35, 0.04, 0), (5.90, 0.04, 0.05, 0.03, 2.75, 3.1, 3.60, 0.02, 0)], red, seg=2, caps=(red, red), target=False)
    for k in range(3):
        t = 2 * math.pi * k / 3 + 0.3
        b.box((0.14, 5.42 + 0.30 * math.cos(t), 2.45 + 0.30 * math.sin(t)), (0.02, 0.60, 0.09), dark, 0, Matrix.Rotation(t, 3, "X"))
    b.export(os.path.join(PROPS, "paddock", "helicopter.glb"))


if __name__ == "__main__":
    args = [a for a in sys.argv[1:] if not a.startswith("-")]
    for make in (safety_car, truck, ob_truck, ambulance, buggy, helicopter):
        if not args or make.__name__ in args: make()
