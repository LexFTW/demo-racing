"""
Yas Marina Circuit scenery for the game, built procedurally in Blender (bpy):

- yas_pits_bay / yas_pits_end_a / yas_pits_end_b : the pit building along the main straight: white
                 cladding, garages at track level, a glazed first floor behind teal fins, a flat silver roof.
- w_hotel      : the hotel the circuit runs under (the W Abu Dhabi - Yas Island): two curved white towers
                 either side of the track with glass bands, joined by a glazed bridge over the road, under a
                 huge wavy gridshell canopy of diamond panels lit with LEDs (material "HotelLed": the game
                 runs the light show on it at night).
- park_roof    : a huge low red roof of a theme park beyond the North Hairpin (no logos), triangular in plan.

Run:  python make_yasmarina.py -- <output folder>     (bpy module, Blender 4.x / 5.x)
Units: metres, Z up in Blender (exported +Y up). For the hotel +X is along the track and the road runs
through the middle (y = 0); for the pits -Y faces the track. Walls go 2 m below ground.
"""
import bpy, bmesh, math, os, sys
from mathutils import Vector, Matrix

OUT = sys.argv[sys.argv.index("--") + 1] if "--" in sys.argv else "/tmp/yas_props"
os.makedirs(OUT, exist_ok=True)


def reset():
    bpy.ops.wm.read_factory_settings(use_empty=True)


def material(name, color, rough=0.6, metal=0.0, alpha=1.0, emit=None, strength=0.0):
    m = bpy.data.materials.get(name) or bpy.data.materials.new(name)
    m.use_nodes = True
    b = m.node_tree.nodes["Principled BSDF"]
    b.inputs["Base Color"].default_value = (*color, 1)
    b.inputs["Roughness"].default_value = rough
    b.inputs["Metallic"].default_value = metal
    if alpha < 1:
        m.blend_method = 'BLEND'
        b.inputs["Alpha"].default_value = alpha
    if emit:
        b.inputs["Emission Color"].default_value = (*emit, 1)
        b.inputs["Emission Strength"].default_value = strength
    return m


class Builder:
    """One object; faces grouped by material (one draw call per material in the game)."""
    def __init__(self, name):
        self.mesh = bpy.data.meshes.new(name)
        self.obj = bpy.data.objects.new(name, self.mesh)
        bpy.context.scene.collection.objects.link(self.obj)
        self.bm = bmesh.new()
        self.mats = []

    def mat(self, m):
        if m not in self.mats:
            self.mats.append(m)
            self.obj.data.materials.append(m)
        return self.mats.index(m)

    def face(self, pts, m):
        f = self.bm.faces.new([self.bm.verts.new(Vector(p)) for p in pts])
        f.material_index = self.mat(m)
        return f

    def quad2(self, pts, m):
        self.face(pts, m)
        self.face(list(reversed(pts)), m)

    def box(self, center, size, m, rot=None, skip_bottom=True):
        c = Vector(center); s = Vector(size) / 2
        corners = [Vector((x * s.x, y * s.y, z * s.z)) for z in (-1, 1) for y in (-1, 1) for x in (-1, 1)]
        if rot: corners = [rot @ p for p in corners]
        v = [c + p for p in corners]
        faces = [(4, 6, 7, 5), (0, 4, 5, 1), (2, 3, 7, 6), (0, 2, 6, 4), (1, 5, 7, 3)]
        if not skip_bottom: faces.append((0, 1, 3, 2))
        for f in faces:
            self.face([v[i] for i in f], m)

    def extrude(self, profile, x0, x1, m, caps=None):
        """A closed (y, z) profile swept along X from x0 to x1 (caps get material `caps`, or none)."""
        n = len(profile)
        for k in range(n):
            (ya, za), (yb, zb) = profile[k], profile[(k + 1) % n]
            self.face([(x0, ya, za), (x1, ya, za), (x1, yb, zb), (x0, yb, zb)], m)
        if caps is not None:
            self.face([(x0, y, z) for y, z in reversed(profile)], caps)
            self.face([(x1, y, z) for y, z in profile], caps)

    def loft(self, a, b, m):
        """Side faces between two closed loops of 3D points with the same count."""
        n = len(a)
        for k in range(n):
            j = (k + 1) % n
            self.face([a[k], a[j], b[j], b[k]], m)

    def ring(self, z0, z1, r0, r1, m, seg=12, cx=0, cy=0, cap_top=False):
        a = [(cx + r0 * math.cos(2 * math.pi * k / seg), cy + r0 * math.sin(2 * math.pi * k / seg), z0) for k in range(seg)]
        c = [(cx + r1 * math.cos(2 * math.pi * k / seg), cy + r1 * math.sin(2 * math.pi * k / seg), z1) for k in range(seg)]
        for k in range(seg):
            j = (k + 1) % seg
            self.face([a[k], a[j], c[j], c[k]], m)
        if cap_top and r1 > 0: self.face(c, m)

    def finish(self):
        bmesh.ops.remove_doubles(self.bm, verts=self.bm.verts, dist=1e-4)
        bmesh.ops.recalc_face_normals(self.bm, faces=[f for f in self.bm.faces])
        self.bm.to_mesh(self.mesh)
        self.bm.free()
        for p in self.mesh.polygons: p.use_smooth = False
        return self.obj


def export(name, objects):
    bpy.ops.object.select_all(action='DESELECT')
    for o in objects: o.select_set(True)
    path = os.path.join(OUT, name + ".glb")
    bpy.ops.export_scene.gltf(filepath=path, export_format='GLB', use_selection=True, export_yup=True, export_apply=True)
    tris = sum(len(p.vertices) - 2 for o in objects for p in o.data.polygons)
    print(f"EXPORT {name}: {tris} tris")


STEEL = lambda: material("Steel", (0.62, 0.64, 0.66), 0.35, 0.8)
GLASS = lambda: material("Glass", (0.10, 0.16, 0.21), 0.08, 0.5)
WHITE = lambda: material("WhiteCladding", (0.93, 0.94, 0.95), 0.35, 0.1)
CONCRETE = lambda: material("Concrete", (0.70, 0.70, 0.68), 0.9)
CHARCOAL = lambda: material("Charcoal", (0.16, 0.17, 0.19), 0.6)



# ---------------------------------------------------------------- pit building

BAY = 12.0
FRONT, BACK = -9.0, 9.0      # garage front (track side) and paddock wall


def pits_core(b, x0, x1, m):
    white, door, frame, glass, fin, roof, concrete = m
    w = x1 - x0
    b.face([(x0, FRONT, -2), (x1, FRONT, -2), (x1, FRONT, 0), (x0, FRONT, 0)], concrete)
    doors = max(1, round(w / 6.0)); dw = w / doors
    for k in range(doors):
        a = x0 + k * dw
        b.face([(a, FRONT, 0), (a + 0.5, FRONT, 0), (a + 0.5, FRONT, 5.2), (a, FRONT, 5.2)], white)
        b.face([(a + dw - 0.5, FRONT, 0), (a + dw, FRONT, 0), (a + dw, FRONT, 5.2), (a + dw - 0.5, FRONT, 5.2)], white)
        b.face([(a + 0.5, FRONT + 0.25, 0), (a + dw - 0.5, FRONT + 0.25, 0), (a + dw - 0.5, FRONT + 0.25, 4.4), (a + 0.5, FRONT + 0.25, 4.4)], door)
        b.face([(a + 0.5, FRONT, 4.4), (a + dw - 0.5, FRONT, 4.4), (a + dw - 0.5, FRONT, 5.2), (a + 0.5, FRONT, 5.2)], white)
        for xx in (a + 0.5, a + dw - 0.5):
            b.face([(xx, FRONT, 0), (xx, FRONT + 0.25, 0), (xx, FRONT + 0.25, 4.4), (xx, FRONT, 4.4)], frame)
    # slab and first floor glazing set back, with vertical fins in front
    b.box(((x0 + x1) / 2, FRONT - 0.4, 5.45), (w, 1.2, 0.5), white)
    b.face([(x0, FRONT + 1.2, 5.7), (x1, FRONT + 1.2, 5.7), (x1, FRONT + 1.2, 9.6), (x0, FRONT + 1.2, 9.6)], glass)
    b.face([(x0, FRONT, 5.2), (x1, FRONT, 5.2), (x1, FRONT + 1.2, 5.7), (x0, FRONT + 1.2, 5.7)], white)
    n = max(2, round(w / 1.5))
    for k in range(n):
        x = x0 + w * (k + 0.5) / n
        b.box((x, FRONT - 0.2, 7.7), (0.18, 0.9, 4.0), fin)
    # thin roof cantilevered over the pit lane
    b.box(((x0 + x1) / 2, (FRONT - 4.5 + BACK) / 2, 10.0), (w, BACK - FRONT + 4.5, 0.4), roof)
    b.box(((x0 + x1) / 2, FRONT - 4.5, 9.95), (w, 0.3, 0.6), white)
    # paddock side
    b.face([(x1, BACK, -2), (x0, BACK, -2), (x0, BACK, 9.8), (x1, BACK, 9.8)], white)
    for z in (1.5, 6.3):
        b.face([(x1, BACK + 0.02, z), (x0, BACK + 0.02, z), (x0, BACK + 0.02, z + 2.0), (x1, BACK + 0.02, z + 2.0)], glass)


def pits_mats():
    return (material("YasWhite", (0.95, 0.95, 0.94), 0.35, 0.1),
            material("YasDoor", (0.30, 0.34, 0.38), 0.5, 0.3),
            material("YasFrame", (0.55, 0.58, 0.62), 0.4, 0.6),
            material("YasGlass", (0.10, 0.24, 0.30), 0.08, 0.5),
            material("YasFin", (0.05, 0.55, 0.62), 0.4, 0.2),
            material("YasRoof", (0.86, 0.88, 0.90), 0.3, 0.6),
            CONCRETE())


def vault(b, x0, x1, y0, y1, z, rise, m, seg=10):
    """A barrel vault along X (the IFEMA halls' curved metal roofs)."""
    prof = [(y0 + (y1 - y0) * k / seg, z + rise * math.sin(math.pi * k / seg)) for k in range(seg + 1)]
    for k in range(seg):
        (ya, za), (yb, zb) = prof[k], prof[k + 1]
        b.quad2([(x0, ya, za), (x1, ya, za), (x1, yb, zb), (x0, yb, zb)], m)


def pits_bay():
    reset()
    b = Builder("YasPits")
    m = pits_mats()
    pits_core(b, -BAY / 2, BAY / 2, m)
    export("yas_pits_bay", [b.finish()])


def pits_end(name, side):
    """End of the building: a stair tower in white with a vertical strip of glass, closing the bays.
    `side` = +1: the tower is on the piece's +X half; -1: on its -X half."""
    reset()
    m = pits_mats()
    b = Builder("YasPitsEnd")
    pits_core(b, -BAY / 2, BAY / 2, m)
    white, glass = m[0], m[3]
    # tower on one half, a little taller, closing the end of the building
    cx = side * (BAY / 2 - 3.0)
    b.box((cx, 0, 5.5), (6.0, BACK - FRONT, 15.0), white)
    b.face([(cx - 1.8, FRONT - 0.02, 1.0), (cx + 1.8, FRONT - 0.02, 1.0), (cx + 1.8, FRONT - 0.02, 12.5), (cx - 1.8, FRONT - 0.02, 12.5)], glass)
    export(name, [b.finish()])






# ---------------------------------------------------------------- the hotel over the track

def rounded_loop(cx, cy, w, d, z, r, seg=4):
    """A rounded rectangle (centre cx, cy; size w x d; corner radius r) at height z."""
    pts = []
    for qx, qy, a0 in ((1, 1, 0), (-1, 1, 90), (-1, -1, 180), (1, -1, 270)):
        ox, oy = cx + qx * (w / 2 - r), cy + qy * (d / 2 - r)
        for k in range(seg + 1):
            a = math.radians(a0 + 90 * k / seg)
            pts.append((ox + r * math.cos(a), oy + r * math.sin(a), z))
    return pts


def w_hotel():
    reset()
    white = material("HotelWhite", (0.94, 0.94, 0.93), 0.35)
    glass = material("HotelGlass", (0.10, 0.18, 0.26), 0.08, 0.5)
    steel = material("HotelSteel", (0.70, 0.72, 0.75), 0.35, 0.7)
    led = material("HotelLed", (0.85, 0.90, 1.0), 0.3, emit=(0.6, 0.75, 1.0), strength=1.2)
    b = Builder("WHotel")
    GAP, L, D, H, FL = 26.0, 58.0, 22.0, 32.0, 4.0
    for side in (-1, 1):
        cy = side * (GAP / 2 + D / 2)
        z = -2.0
        b.loft(rounded_loop(0, cy, L, D, -2.0, 8), rounded_loop(0, cy, L, D, 1.5, 8), white)
        z = 1.5
        k = 0
        while z < H - 0.1:
            b.loft(rounded_loop(0, cy, L, D, z, 8), rounded_loop(0, cy, L, D, z + 2.6, 8), glass)
            b.loft(rounded_loop(0, cy, L, D, z + 2.6, 8), rounded_loop(0, cy, L + 0.8, D + 0.8, z + 3.0, 8), white)
            b.loft(rounded_loop(0, cy, L + 0.8, D + 0.8, z + 3.0, 8), rounded_loop(0, cy, L, D, z + FL, 8), white)
            z += FL
            k += 1
        b.face(rounded_loop(0, cy, L, D, z, 8), white)
    # glazed bridge over the road
    b.box((0, 0, 15.0), (18.0, GAP + 2.0, 1.0), white)
    b.box((0, 0, 19.5), (18.0, GAP + 2.0, 1.0), white)
    for sx in (-1, 1):
        b.quad2([(sx * 9.0, -GAP / 2, 15.5), (sx * 9.0, GAP / 2, 15.5), (sx * 9.0, GAP / 2, 19.0), (sx * 9.0, -GAP / 2, 19.0)], glass)
    # the gridshell: a wavy roof of diamond panels on steel, over both towers and the road
    CL, CW, NX, NY = 150.0, 96.0, 30, 18
    def zc(u, v):
        return 26.0 + 14.0 * math.exp(-((u / (CL * 0.36)) ** 2) - ((v / (CW * 0.6)) ** 2)) + 1.5 * math.sin(u * 0.06)
    def p(i, j):
        u = -CL / 2 + CL * i / NX; v = -CW / 2 + CW * j / NY
        e = 1 - 0.35 * (abs(u) / (CL / 2)) ** 3          # tapering ends, like a leaf
        return (u, v * e, zc(u, v * e))
    for i in range(NX):
        for j in range(NY):
            a, c = p(i, j), p(i + 1, j + 1)
            bq, d = p(i + 1, j), p(i, j + 1)
            mid = tuple((a[k] + c[k] + bq[k] + d[k]) / 4 for k in range(3))
            def toward(q, t=0.82):
                return tuple(mid[k] + (q[k] - mid[k]) * t for k in range(3))
            # diamond: mid-points of the cell edges, shrunk a little (the steel lattice shows between)
            e1 = tuple((a[k] + bq[k]) / 2 for k in range(3)); e2 = tuple((bq[k] + c[k]) / 2 for k in range(3))
            e3 = tuple((c[k] + d[k]) / 2 for k in range(3)); e4 = tuple((d[k] + a[k]) / 2 for k in range(3))
            b.quad2([toward(e1), toward(e2), toward(e3), toward(e4)], led if (i + j) % 3 else steel)
    # the canopy's edge ring and a few legs down to the towers
    for i in range(NX):
        for j in (0, NY):
            a, c = p(i, j), p(i + 1, j)
            m = ((a[0] + c[0]) / 2, (a[1] + c[1]) / 2, (a[2] + c[2]) / 2)
            b.box(m, (abs(c[0] - a[0]) + 0.3, 0.6, 0.6), steel)
    for sx in (-1, 1):
        for side in (-1, 1):
            x, y = sx * L * 0.3, side * (GAP / 2 + D / 2)
            b.box((x, y, (H + zc(x, y)) / 2), (0.8, 0.8, zc(x, y) - H), steel)
    export("w_hotel", [b.finish()])


def park_roof():
    reset()
    red = material("ParkRed", (0.75, 0.08, 0.06), 0.45, 0.3)
    wall = material("ParkWall", (0.88, 0.86, 0.82), 0.6)
    b = Builder("ParkRoof")
    R, SEG = 110.0, 48
    def rad(a):  # rounded-triangle plan
        return R * (0.78 + 0.22 * math.cos(3 * a))
    rings = []
    for k, (t, h) in enumerate(((1.0, 8.0), (0.85, 16.0), (0.62, 24.0), (0.36, 29.0), (0.12, 31.0))):
        rings.append([(rad(2 * math.pi * s / SEG) * t * math.cos(2 * math.pi * s / SEG), rad(2 * math.pi * s / SEG) * t * math.sin(2 * math.pi * s / SEG), h) for s in range(SEG)])
    base = [(x, y, -2.0) for x, y, _ in rings[0]]
    b.loft(base, rings[0], wall)
    for a, c in zip(rings, rings[1:]):
        b.loft(a, c, red)
    b.face(rings[-1], red)
    export("park_roof", [b.finish()])


pits_bay()
pits_end("yas_pits_end_a", -1)
pits_end("yas_pits_end_b", +1)
w_hotel()
park_roof()
