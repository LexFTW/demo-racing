"""
The circuits' vegetation (bpy): trees with crowns of soft clumps, conifers in drooping skirts, palms, bushes, hedges,
grass tufts, flowers and cacti, in the same rounded style as the car and the people.

Each model takes the place of one of the baked circuits' (Kenney's nature kit, or a circuit's own trees): it has that
one's name, height, width and origin, and the game swaps them on loading (src/Game/Greenery.cs). <name>_low is the same
plant with a fraction of the faces, for the distance.

No materials: the colour is in the vertices (linear), with alpha = how much that point moves in the wind (0 = wood).

Run:  python3 tools/blender/make_greenery.py [out_dir]     (bpy module)
Z up here, exported +Y up.
"""
import math
import os
import random
import sys

import bpy  # noqa: I001
import bmesh
from mathutils import Matrix, Vector, noise

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
OUT = sys.argv[1] if len(sys.argv) > 1 and not sys.argv[1].startswith("-") else os.path.join(ROOT, "assets", "props", "greenery")
os.makedirs(OUT, exist_ok=True)


def lin(h):
    c = [int(h[i:i + 2], 16) / 255 for i in (0, 2, 4)]
    return Vector([x / 12.92 if x <= 0.04045 else ((x + 0.055) / 1.055) ** 2.4 for x in c])


BARK, BARK_DARK, BARK_PALE, BARK_PINE = lin("6b5140"), lin("4d3b2f"), lin("cfc4b2"), lin("8a5a3c")


class Plant:
    def __init__(self, seed):
        self.v, self.n, self.c, self.f = [], [], [], []
        self.rng = random.Random(seed)

    def add(self, pts, normals, colours, faces):
        k = len(self.v)
        self.v += [Vector(p) for p in pts]; self.n += [Vector(n).normalized() for n in normals]; self.c += colours
        self.f += [tuple(k + i for i in f) for f in faces]

    def wood(self, path, colour, seg=6):
        """A trunk or branch: (point, radius) along it, darker at the foot."""
        pts, nor, col, faces = [], [], [], []
        for i, (p, r) in enumerate(path):
            p = Vector(p)
            d = (Vector(path[min(i + 1, len(path) - 1)][0]) - Vector(path[max(i - 1, 0)][0])).normalized()
            a = d.cross(Vector((0.3, 1, 0.1))).normalized(); b = d.cross(a)
            shade = 0.72 + 0.36 * i / max(1, len(path) - 1)
            for k in range(seg):
                t = 2 * math.pi * k / seg
                o = a * math.cos(t) + b * math.sin(t)
                pts.append(p + o * r); nor.append(o); col.append((*(colour * shade), 0.0))
        for i in range(len(path) - 1):
            for k in range(seg):
                q = (k + 1) % seg
                faces.append((i * seg + k, i * seg + q, (i + 1) * seg + q, (i + 1) * seg + k))
        self.add(pts, nor, col, faces)

    def crown(self, blobs, dark, light, detail=2, rough=0.16, centre=None, sway=1.0):
        """Clumps of leaves: (centre, radii). Faces inside another clump are left out; the shading is that of the whole
        crown, darker below and inside."""
        blobs = [(Vector(c), Vector(r) if not isinstance(r, (int, float)) else Vector((r, r, r * 0.86))) for c, r in blobs]
        lo, hi = min((c - r).z for c, r in blobs), max((c + r).z for c, r in blobs)
        mid = centre or sum((c for c, _ in blobs), Vector()) / len(blobs)
        for bi, (c, r) in enumerate(blobs):
            bm = bmesh.new(); bmesh.ops.create_icosphere(bm, subdivisions=detail, radius=1)
            spin = Matrix.Rotation(self.rng.random() * 6.28, 3, "Z") @ Matrix.Rotation(self.rng.random() * 0.8, 3, "X")
            off = Vector((bi * 7.3, self.rng.random() * 9, 0))
            pts = []
            for v in bm.verts:
                d = spin @ v.co
                k = 1 + rough * noise.noise(d * 1.7 + off) * 1.6
                if d.z < 0: k *= 1 + 0.18 * d.z                                    # flatter underneath
                pts.append(c + Vector((d.x * r.x, d.y * r.y, d.z * r.z)) * k)
            inside = [any(j != bi and sum(((p[a] - o[a]) / (q[a] * 0.93)) ** 2 for a in range(3)) < 1 for j, (o, q) in enumerate(blobs)) for p in pts]
            keep = [[v.index for v in f.verts] for f in bm.faces if not all(inside[v.index] for v in f.verts)]
            used = sorted({i for f in keep for i in f}); at = {i: k for k, i in enumerate(used)}
            nor, col = [], []
            for i in used:
                p = pts[i]
                own = Vector([(p[a] - c[a]) / r[a] for a in range(3)]).normalized()
                nor.append(own * 0.62 + (p - mid).normalized() * 0.38 + Vector((0, 0, 0.12)))
                t = (p.z - lo) / (hi - lo)
                t = max(0, min(1, 0.12 + 0.62 * t + 0.26 * own.z + 0.10 * noise.noise(p * (3 / (hi - lo)) + off)))
                if inside[i]: t *= 0.45                                              # the creases between clumps
                col.append((*dark.lerp(light, t), sway * (0.35 + 0.65 * t)))
            self.add([pts[i] for i in used], nor, col, [tuple(at[i] for i in f) for f in keep])
            bm.free()

    def skirt(self, z, top, r, drop, seg, dark, light, twist, sway):
        """One tier of a conifer: a cone whose points hang."""
        pts, nor, col = [Vector((0, 0, top))], [Vector((0, 0, 1))], [(*dark.lerp(light, 0.55), sway * 0.6)]
        for k in range(seg * 2):
            a = math.pi * k / seg + twist
            tip = k % 2 == 0
            rr = r * (1.0 if tip else 0.66) * (0.92 + 0.16 * self.rng.random())
            pts.append(Vector((math.cos(a) * rr, math.sin(a) * rr, z - (drop if tip else -drop * 0.25))))
            nor.append(Vector((math.cos(a), math.sin(a), 0.75 if tip else 0.45)))
            col.append((*dark.lerp(light, 1.0 if tip else 0.30), sway))
        n = seg * 2
        pts.append(Vector((0, 0, z + (top - z) * 0.30))); nor.append(Vector((0, 0, -1))); col.append((*(dark * 0.55), sway * 0.5))
        faces = [(0, 1 + k, 1 + (k + 1) % n) for k in range(n)] + [(n + 1, 1 + (k + 1) % n, 1 + k) for k in range(n)]
        self.add(pts, nor, col, faces)

    def blade(self, foot, lean, length, width, dark, light, steps=2, sway=1.0):
        """A blade of grass or a leaf, bending over."""
        foot, lean = Vector(foot), Vector(lean)
        side = lean.cross(Vector((0, 0, 1))).normalized() if lean.length > 1e-4 else Vector((1, 0, 0))
        pts, nor, col = [], [], []
        for i in range(steps + 1):
            t = i / steps
            p = foot + Vector((0, 0, length * (t - 0.28 * t * t))) + lean * (length * t * t)
            w = width * (1 - t) ** 0.7
            shade = (*dark.lerp(light, t), sway * t)
            up = Vector((lean.x * 0.4, lean.y * 0.4, 1))
            if i < steps: pts += [p - side * w, p + side * w]; nor += [up, up]; col += [shade, shade]
            else: pts.append(p); nor.append(up); col.append(shade)
        faces = [(2 * i, 2 * i + 1, 2 * i + 3, 2 * i + 2) for i in range(steps - 1)] + [(2 * steps - 2, 2 * steps - 1, 2 * steps)]
        self.add(pts, nor, col, faces)

    def frond(self, base, yaw, reach, rise, droop, width, dark, light, steps=5):
        """A palm leaf: two halves folded along its rib, arching out and down."""
        base = Vector(base); out = Vector((math.cos(yaw), math.sin(yaw), 0)); side = Vector((-out.y, out.x, 0))
        pts, nor, col = [], [], []
        for i in range(steps + 1):
            t = i / steps
            p = base + out * (reach * (t - 0.10 * t * t)) + Vector((0, 0, rise * math.sin(math.pi * min(1, t * 0.9)) - droop * t * t))
            w = width * math.sin(math.pi * (0.10 + 0.86 * t)) ** 0.7
            n = Vector((0, 0, 1)) + out * 0.4 * t
            tone = dark.lerp(light, 0.25 + 0.7 * t)
            pts += [p - side * w - Vector((0, 0, w * 0.55)), p, p + side * w - Vector((0, 0, w * 0.55))]
            nor += [n - side * 0.5, n, n + side * 0.5]
            col += [(*(tone * 0.82), 0.3 + 0.7 * t), (*tone, 0.2 + 0.6 * t), (*(tone * 0.92), 0.3 + 0.7 * t)]
        faces = []
        for i in range(steps):
            a, b = 3 * i, 3 * i + 3
            faces += [(a, b, b + 1, a + 1), (a + 1, b + 1, b + 2, a + 2)]
        self.add(pts, nor, col, faces)

    def export(self, name, size, low):
        """size: the original's (x, y, z) extents and its lowest corner, in the game's axes (Y up)."""
        lo = [min(p[k] for p in self.v) for k in range(3)]; hi = [max(p[k] for p in self.v) for k in range(3)]
        # (No original to fit: as it is.)
        (w, h, d), (x0, y0, z0) = size if size[0] else ((hi[0] - lo[0], hi[2] - lo[2], hi[1] - lo[1]), (0, lo[2], 0))
        # Up: from the original's foot to its top. Across: to its mean width, round, about its middle.
        sz = h / (hi[2] - lo[2]); sx = ((w + d) / 2) / max(1e-6, ((hi[0] - lo[0]) + (hi[1] - lo[1])) / 2)
        cx, cy = (x0 + w / 2, -(z0 + d / 2)) if name.startswith("hedge") else (0, 0)
        mx, my = ((lo[0] + hi[0]) / 2, (lo[1] + hi[1]) / 2) if name.startswith("hedge") else (0, 0)
        kx, ky = (w / (hi[0] - lo[0]), d / (hi[1] - lo[1])) if name.startswith("hedge") else (sx, sx)
        me = bpy.data.meshes.new(name)
        me.from_pydata([((p.x - mx) * kx + cx, (p.y - my) * ky + cy, (p.z - lo[2]) * sz + y0) for p in self.v], [], self.f)
        me.normals_split_custom_set_from_vertices([Vector((n.x / kx, n.y / ky, n.z / sz)).normalized() for n in self.n])
        a = me.color_attributes.new("Color", "FLOAT_COLOR", "POINT")
        for i, c in enumerate(self.c): a.data[i].color = c
        me.color_attributes.active_color = a
        o = bpy.data.objects.new(name, me); bpy.context.scene.collection.objects.link(o)
        bpy.ops.object.select_all(action="DESELECT"); o.select_set(True); bpy.context.view_layer.objects.active = o
        file = name + ("_low" if low else "")
        bpy.ops.export_scene.gltf(filepath=os.path.join(OUT, file + ".glb"), export_format="GLB", use_selection=True, export_yup=True, export_materials="NONE",
                                  export_normals=True, export_texcoords=False, export_vertex_color="ACTIVE", export_active_vertex_color_when_no_material=True)
        t = sum(len(f) - 2 for f in self.f)
        bpy.data.objects.remove(o)
        return t


# ------------------------------------------------------------------------------------------------ species (about 1 tall)

def broadleaf(p, low, dark, light, bark=BARK, trunk=0.30, spread=0.36, n=5, tall=1.0, r0=0.045):
    """A round-headed tree: a trunk that forks into a crown of clumps."""
    r = p.rng
    top = trunk + (0.26 if low else 0.12)
    lean = Vector((r.uniform(-0.03, 0.03), r.uniform(-0.03, 0.03), 0))
    p.wood([((0, 0, -0.02), r0 * 1.5), ((0, 0, 0.05), r0 * 1.05), (lean * 0.6 + Vector((0, 0, trunk * 0.6)), r0 * 0.85), (lean + Vector((0, 0, top)), r0 * 0.7)], bark, 4 if low else 7)
    blobs = [((lean.x, lean.y, trunk + 0.33 * tall), (spread * 0.72, spread * 0.72, 0.23 * tall))]
    a = r.random() * 6.28
    blobs.append(((lean.x + math.cos(a) * spread * 0.20, lean.y + math.sin(a) * spread * 0.20, trunk + 0.52 * tall), (spread * 0.50, spread * 0.50, spread * 0.42 * tall ** 0.5)))
    turn = r.random() * 6.28
    for k in range(n):
        a = turn + 2 * math.pi * k / n + r.uniform(-0.25, 0.25)
        z = trunk + (0.17 if k % 2 == 0 else 0.33) * tall + r.uniform(-0.02, 0.03)
        c = Vector((math.cos(a) * spread * 0.56, math.sin(a) * spread * 0.56, z))
        s = spread * r.uniform(0.44, 0.54)
        blobs.append((c, (s, s, s * 0.80 * tall ** 0.5)))
        if not low and k % 2 == 0: p.wood([(lean + Vector((0, 0, trunk * 0.85)), r0 * 0.55), (c * 0.72 + Vector((0, 0, z * 0.25)), r0 * 0.28)], bark, 4)
    p.crown(blobs[:5] if low else blobs, dark, light, 1 if low else 2)


def poplar(p, low, dark, light, bark=BARK):
    """Tall and narrow."""
    p.wood([((0, 0, -0.02), 0.045), ((0, 0, 0.06), 0.032), ((0, 0, 0.30), 0.024)], bark, 4 if low else 6)
    r = p.rng
    blobs = [((r.uniform(-.02, .02), r.uniform(-.02, .02), z), (w, w, 0.17)) for z, w in ((0.30, 0.115), (0.48, 0.135), (0.66, 0.115), (0.84, 0.075))]
    p.crown(blobs[::2] if low else blobs, dark, light, 1 if low else 2, rough=0.2)


def spruce(p, low, dark, light, bark=BARK_DARK, tiers=7, wide=0.17, foot=0.12, drop=0.045):
    """Skirts of branches, tighter towards the top."""
    if low: tiers = max(3, tiers // 2)
    p.wood([((0, 0, -0.02), 0.026), ((0, 0, foot + 0.12), 0.018)], bark, 4 if low else 6)
    seg = 4 if low else 6
    for k in range(tiers):
        t = k / tiers
        z = foot + (1 - foot) * (t ** 0.92)
        r = wide * (1 - t) ** 0.85 + 0.018
        top = min(1.0, z + (1 - foot) * (1.55 if low else 1.9) / tiers)
        p.skirt(z, top, r, drop * (1 - 0.5 * t), seg, dark, light, p.rng.random() * 3, 0.25 + 0.6 * t)


def scots(p, low, dark, light):
    """A pine with a bare ruddy trunk and flat pads of needles."""
    r = p.rng
    p.wood([((0, 0, -0.02), 0.040), ((0.01, 0, 0.25), 0.029), ((-0.01, 0.01, 0.55), 0.022), ((0, 0, 0.82), 0.012)], BARK_PINE, 4 if low else 6)
    blobs = [((0, 0, 0.90), (0.15, 0.15, 0.10))]
    for k in range(5):
        a = 2.4 * k + r.random() * 0.4; z = 0.52 + 0.075 * k; d = 0.17 * (1.12 - z * 0.55)
        c = Vector((math.cos(a) * d, math.sin(a) * d, z))
        blobs.append((c, (0.155, 0.155, 0.075)))
        if not low: p.wood([((0, 0, z - 0.07), 0.011), (c, 0.006)], BARK_PINE, 3)
    p.crown(blobs[:4] if low else blobs, dark, light, 1 if low else 2, rough=0.22)


def gum(p, low, dark, light):
    """A eucalyptus: pale forking trunk, open crown of loose clumps."""
    r = p.rng
    p.wood([((0, 0, -0.02), 0.045), ((0.01, 0, 0.18), 0.032), ((0.03, 0.01, 0.36), 0.026)], BARK_PALE, 4 if low else 7)
    blobs = []
    for k, (a, d, z, s) in enumerate(((0.3, 0.26, 0.62, 0.19), (2.2, 0.28, 0.68, 0.18), (4.1, 0.25, 0.58, 0.18), (5.4, 0.16, 0.86, 0.17), (1.3, 0.12, 0.84, 0.18), (3.2, 0.10, 0.70, 0.16))):
        c = Vector((math.cos(a) * d, math.sin(a) * d, z)); blobs.append((c, (s, s, s * 0.62)))
        if not low or k < 3: p.wood([((0.03, 0.01, 0.33), 0.022), (c * 0.55 + Vector((0, 0, 0.23)), 0.015), (c, 0.007)], BARK_PALE, 3 if low else 5)
    p.crown(blobs[:5] if low else blobs, dark, light, 1 if low else 2, rough=0.26)


def wide_oak(p, low, dark, light):
    """A live oak: far wider than tall, on low heavy limbs."""
    r = p.rng
    p.wood([((0, 0, -0.03), 0.16), ((0, 0, 0.12), 0.11), ((0, 0, 0.55 if low else 0.32), 0.10)], BARK_DARK, 5 if low else 8)
    blobs = [((0, 0, 0.72), (0.52, 0.52, 0.27))]
    for k in range(7):
        a = 2 * math.pi * k / 7 + r.uniform(-.15, .15); d = r.uniform(0.72, 0.88)
        c = Vector((math.cos(a) * d, math.sin(a) * d, r.uniform(0.50, 0.60))); s = r.uniform(0.36, 0.44)
        blobs.append((c, (s, s, 0.24)))
        if not low: p.wood([((0, 0, 0.26), 0.075), (c * 0.5 + Vector((0, 0, 0.14)), 0.05), (c, 0.02)], BARK_DARK, 5)
    p.crown(blobs[:1] + blobs[1::2] if low else blobs, dark, light, 1 if low else 2)


def bush(p, low, dark, light, n=4, flat=0.8):
    r = p.rng
    blobs = [((0, 0, 0.42), (0.40, 0.40, 0.52))]
    for k in range(n):
        a = 2 * math.pi * k / n + r.uniform(-.3, .3); s = r.uniform(0.27, 0.34)
        blobs.append(((math.cos(a) * 0.36, math.sin(a) * 0.36, 0.24 + r.uniform(0, .08)), (s, s, s * flat * 1.15)))
    p.crown(blobs[:2] if low else blobs, dark, light, 1 if low else 2, rough=0.24)


def tuft(p, low, dark, light, n=11, lean=0.42):
    r = p.rng
    for k in range(5 if low else n):
        a = 2.4 * k + r.uniform(-.3, .3); d = 0.05 + 0.16 * r.random(); l = r.uniform(0.62, 1.0) * (1 if k else 1.05)
        q = lean * r.uniform(0.35, 1.0)
        p.blade((math.cos(a) * d, math.sin(a) * d, 0), (math.cos(a) * q, math.sin(a) * q, 0), l * 1.3, 0.058 if low else 0.044, dark, light, 1 if low else 2)


def flower(p, low, petal, heads=3):
    r = p.rng
    d, l = lin("4f7430"), lin("8dab4a")
    for k in range(3 if low else 6): p.blade((0, 0, 0), (math.cos(2.4 * k) * 0.5, math.sin(2.4 * k) * 0.5, 0), 0.55, 0.06, d, l, 1)
    for k in range(1 if low else heads):
        a = 2.1 * k + 0.4; q = 0 if k == 0 else 0.22
        c = Vector((math.cos(a) * q, math.sin(a) * q, 0.93 - 0.17 * k))
        if not low: p.wood([((0, 0, 0), 0.014), (c, 0.012)], d, 3)
        pts, nor, col = [c + Vector((0, 0, 0.0))], [Vector((0, 0, 1))], [(*lin("f2c230"), 0.8)]
        m = 5 if low else 10
        for i in range(m):
            t = 2 * math.pi * i / m; rr = 0.17 if i % 2 == 0 or low else 0.09
            pts.append(c + Vector((math.cos(t) * rr, math.sin(t) * rr, 0.06))); nor.append(Vector((math.cos(t) * .4, math.sin(t) * .4, 1))); col.append((*petal, 0.8))
        p.add(pts, nor, col, [(0, 1 + i, 1 + (i + 1) % m) for i in range(m)])


def palm_crown(p, low, dark, light, n=11, flat=False):
    """The leaves alone (their trunk is another mesh of the kit's palms)."""
    n = 6 if low else n
    for k in range(n):
        ring = k % 2
        p.frond((0, 0, 0.4), 2 * math.pi * k / n + 0.2 * p.rng.random(), 1.0 if ring else 0.9, 0.34 if ring else 0.16, 0.44 if ring else 0.52, 0.13, dark, light, 3 if low else 5)


def palm_trunk(p, low, height, bow):
    """The trunk under the kit's separate crowns: ringed, bowed to one side, its foot and top where the kit's are."""
    n = 4 if low else 9
    path = []
    for i in range(n + 1):
        t = i / n; b = math.sin(math.pi * t) * (1 - 0.35 * t)
        path.append(((bow[0] * b, bow[1] * b, t * height), (0.034 + 0.030 * (1 - t) ** 3) * (1.10 if i % 2 and not low else 0.96)))
    p.wood(path, BARK, 5 if low else 8)


def palm(p, low, dark, light, bark, trunk=0.80, thick=0.035, n=16, reach=0.42):
    p.wood([((0, 0, -0.02), thick * 1.35), ((0.005, 0, 0.08), thick), ((0.012, 0, trunk * 0.6), thick * 0.92), ((0, 0, trunk), thick * 1.12)], bark, 5 if low else 8)
    for k in range(8 if low else n):
        ring = k % 3
        p.frond((0, 0, trunk), 2.4 * k, reach * (0.86, 1, 0.94)[ring], (0.20, 0.10, 0.03)[ring], (0.10, 0.17, 0.24)[ring], reach * 0.15, dark, light, 3 if low else 5)


def saguaro(p, low, dark, light, arms=2):
    def rib(path):
        """A fluted column with a round tip."""
        seg = 6 if low else 10
        a0 = len(p.v); p.wood(path, light, seg)
        for i in range(a0, len(p.v)):
            k = (i - a0) % seg; p.c[i] = (*dark.lerp(light, 0.35 + (0.55 if k % 2 == 0 else 0.0)), 0.0)
    rib([((0, 0, -0.02), 0.10), ((0, 0, 0.3), 0.115), ((0, 0, 0.8), 0.105), ((0, 0, 0.94), 0.075), ((0, 0, 1.0), 0.012)])
    for k in range(arms):
        s = 1 if k == 0 else -1; z = 0.40 + 0.14 * k
        rib([((s * 0.06, 0, z), 0.055), ((s * 0.20, 0, z + 0.03), 0.062), ((s * 0.25, 0, z + 0.12), 0.064), ((s * 0.25, 0, z + 0.30), 0.058), ((s * 0.25, 0, z + 0.36), 0.010)])


def hedge(p, low, dark, light):
    """A clipped hedge along X, round-shouldered, its faces slightly uneven."""
    nx = 6 if low else 13
    prof = [(-0.5, 0.0), (-0.5, 0.72), (-0.36, 0.94), (0.0, 1.0), (0.36, 0.94), (0.5, 0.72), (0.5, 0.0)]
    if low: prof = [prof[0], prof[1], prof[3], prof[5], prof[6]]
    pts, nor, col, faces = [], [], [], []
    for i in range(nx + 1):
        x = -0.5 + i / nx
        for y, z in prof:
            # The two ends meet the next hedge: no unevenness there.
            e = 0 if i in (0, nx) else 1
            q = 0.075 * e * noise.noise(Vector((x * 14, y * 3, z * 3)))
            pts.append(Vector((x * 7.5, y * (1 + 1.6 * q), z * (1 + (q if z > 0.5 else 0)))))
            nor.append(Vector((0, y * 2.0, max(0.15, (z - 0.55) * 2.2))))
            col.append((*dark.lerp(light, max(0, min(1, z ** 1.5 * 0.9 + 3 * q))), 0.12 * z))
    m = len(prof)
    for i in range(nx):
        for k in range(m - 1): faces.append((i * m + k, (i + 1) * m + k, (i + 1) * m + k + 1, i * m + k + 1))
    faces += [tuple(range(m)), tuple(reversed([nx * m + k for k in range(m)]))]
    p.add(pts, nor, col, faces)


L = {k: (lin(a), lin(b)) for k, (a, b) in dict(
    green=("44682c", "93b552"), dark=("34552a", "759c46"), fresh=("527a2f", "a6c25a"), park=("3b5c2a", "7f9f48"), lime=("4b732c", "a0bf52"), hornbeam=("34582b", "6f9743"),
    spruce=("20402c", "4f7f4c"), spruce2=("27482d", "638c50"), larch=("4b6c33", "9db55a"), pine=("2f5033", "6f9552"), gum=("55694a", "a3b07e"), live=("3f5429", "819350"),
    elm=("526a2f", "9dac58"), bush=("3f652b", "86a94b"), bush2=("4a702f", "9bb659"), grass=("5c7a30", "b9c471"), hedge=("2f5226", "648f40"), palm=("47692e", "98b057"), cactus=("3f6b45", "7fa66a")).items()}

# name: (extents, lowest corner) of the original, and how to grow the new one
TREES = {
    "tree_pineTallA": ((0.386, 1.53, 0.392), (-0.179, 0, -0.194), lambda p, l: spruce(p, l, *L["spruce"], tiers=8)),
    "tree_pineTallB": ((0.386, 1.935, 0.392), (-0.179, 0, -0.194), lambda p, l: spruce(p, l, *L["spruce"], tiers=9, foot=0.16)),
    "tree_pineTallC": ((0.48, 1.67, 0.555), (-0.24, 0, -0.277), lambda p, l: spruce(p, l, *L["spruce2"], tiers=7, wide=0.2)),
    "tree_pineDefaultA": ((0.532, 1.546, 0.532), (-0.266, 0, -0.266), lambda p, l: spruce(p, l, *L["spruce2"], tiers=7, wide=0.2, foot=0.10)),
    "tree_pineDefaultB": ((0.532, 1.546, 0.532), (-0.266, 0, -0.266), lambda p, l: spruce(p, l, *L["larch"], tiers=7, wide=0.2, foot=0.14, drop=0.03)),
    "tree_pineSmallA": ((0.5, 0.967, 0.5), (-0.25, 0, -0.25), lambda p, l: spruce(p, l, *L["spruce2"], tiers=5, wide=0.27, foot=0.08, drop=0.06)),
    "tree_pineRoundA": ((0.617, 1.366, 0.712), (-0.309, 0, -0.356), lambda p, l: scots(p, l, *L["pine"])),
    "tree_pineRoundC": ((0.48, 1.253, 0.555), (-0.24, 0, -0.277), lambda p, l: scots(p, l, *L["pine"])),
    "tree_default": ((0.755, 1.708, 0.654), (-0.378, 0, -0.327), lambda p, l: broadleaf(p, l, *L["green"], trunk=0.27, spread=0.30, n=5, tall=1.05)),
    "tree_oak": ((0.641, 1.226, 0.74), (-0.32, 0, -0.37), lambda p, l: broadleaf(p, l, *L["fresh"], trunk=0.24, spread=0.40, n=6, r0=0.055)),
    "tree_detailed": ((0.847, 1.332, 0.762), (-0.432, 0, -0.372), lambda p, l: broadleaf(p, l, *L["green"], trunk=0.26, spread=0.40, n=6)),
    "tree_fat": ((0.755, 1.15, 0.654), (-0.378, 0, -0.327), lambda p, l: broadleaf(p, l, *L["fresh"], trunk=0.18, spread=0.38, n=5, r0=0.05)),
    "tree_tall": ((0.4, 1.688, 0.461), (-0.2, 0, -0.231), lambda p, l: poplar(p, l, *L["dark"])),
    "gum_tree": ((9.186, 12.948, 10.602), (-4.073, -0.5, -5.114), lambda p, l: gum(p, l, *L["gum"])),
    "park_oak": ((12.82, 15.2, 11.062), (-6.244, -0.6, -5.095), lambda p, l: broadleaf(p, l, *L["park"], trunk=0.22, spread=0.44, n=7, r0=0.05)),
    "park_lime": ((7.197, 19.66, 6.875), (-3.508, -0.6, -3.618), lambda p, l: broadleaf(p, l, *L["lime"], trunk=0.20, spread=0.24, n=6, tall=1.25, r0=0.03)),
    "park_hornbeam": ((4.334, 12.92, 4.269), (-2.071, -0.6, -2.22), lambda p, l: poplar(p, l, *L["hornbeam"])),
    "cedar_elm": ((5.931, 8.02, 5.756), (-3.188, -0.5, -2.891), lambda p, l: broadleaf(p, l, *L["elm"], trunk=0.24, spread=0.38, n=5)),
    "live_oak": ((18.372, 7.459, 18.89), (-9.504, -0.5, -10.555), lambda p, l: wide_oak(p, l, *L["live"])),
    "canary_palm": ((9.6, 9.35, 9.6), (-4.8, -0.5, -4.8), lambda p, l: palm(p, l, *L["palm"], BARK, trunk=0.66, thick=0.055, n=20, reach=0.52)),
    "tree_palmTall": ((1.034, 1.356, 1.034), (-0.517, 0, -0.515), lambda p, l: palm(p, l, *L["palm"], BARK, trunk=0.80, thick=0.022, n=13, reach=0.38)),
    "palm_fronds": ((1.034, 0.194, 1.034), (-0.517, 0, -0.517), lambda p, l: palm_crown(p, l, *L["palm"])),
    "palm_trunk_bend": (None, None, lambda p, l: palm_trunk(p, l, 0.95, (-0.06, 0.09))),
    "palm_trunk_tall": (None, None, lambda p, l: palm_trunk(p, l, 1.25, (0.02, 0.08))),
    "plant_bushDetailed": ((0.603, 0.36, 0.603), (-0.301, 0, -0.301), lambda p, l: bush(p, l, *L["bush"], n=5)),
    "plant_bushLarge": ((0.374, 0.243, 0.336), (-0.187, 0, -0.168), lambda p, l: bush(p, l, *L["bush2"], n=3)),
    "plant_bush": ((0.396, 0.244, 0.396), (-0.198, 0, -0.198), lambda p, l: bush(p, l, *L["bush2"], n=3)),
    "plant_bushSmall": ((0.383, 0.207, 0.336), (-0.191, 0, -0.168), lambda p, l: bush(p, l, *L["bush"], n=2)),
    "plant_flatShort": ((0.278, 0.235, 0.278), (-0.139, 0, -0.139), lambda p, l: tuft(p, l, *L["palm"], n=9, lean=0.7)),
    "grass_large": ((0.409, 0.254, 0.408), (-0.199, 0, -0.212), lambda p, l: tuft(p, l, *L["grass"], n=13)),
    "grass_leafs": ((0.234, 0.142, 0.257), (-0.12, 0, -0.13), lambda p, l: tuft(p, l, *L["grass"], n=8, lean=0.6)),
    "flower_redA": ((0.159, 0.292, 0.181), (-0.105, 0, -0.091), lambda p, l: flower(p, l, lin("d8402f"))),
    "flower_yellowB": ((0.207, 0.159, 0.239), (-0.129, 0, -0.12), lambda p, l: flower(p, l, lin("f0c22e"))),
    "flower_purpleA": ((0.159, 0.242, 0.181), (-0.105, 0, -0.091), lambda p, l: flower(p, l, lin("9063c4"))),
    "cactus_tall": ((0.396, 0.75, 0.339), (-0.199, 0, -0.132), lambda p, l: saguaro(p, l, *L["cactus"], arms=2)),
    "cactus_short": ((0.342, 0.533, 0.297), (-0.168, 0, -0.117), lambda p, l: saguaro(p, l, *L["cactus"], arms=1)),
    "hedge": ((10, 2.14, 1.325), (-5, -0.2, -0.675), lambda p, l: hedge(p, l, *L["hedge"])),
}

if __name__ == "__main__":
    bpy.ops.wm.read_factory_settings(use_empty=True)
    for i, (name, (size, low_corner, grow)) in enumerate(TREES.items()):
        n = []
        for low in (False, True):
            p = Plant(100 + i); grow(p, low); n.append(p.export(name, (size, low_corner), low))
        print("GREEN", name, n)
