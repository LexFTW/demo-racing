"""
Suzuka Circuit scenery, built procedurally in Blender (bpy):

- suzuka_pits_bay / _end_a / _end_b : the pit building inside the start straight: white garages, a glazed hospitality
                 floor leaning out over them, a viewing deck on top under a thin white roof that lifts towards the track;
                 the ends are glass stair towers, one of them (b) with the control room on top.
- sakura        : a cherry tree in blossom.
- sugi          : a Japanese cedar, tall and narrow.
- kusunoki      : a broad evergreen (camphor).

Run:  python3 make_suzuka.py -- <output folder>     (bpy module, Blender 4.x / 5.x)
Units: metres, Z up in Blender (exported +Y up). Front (towards the track) is -Y in Blender.
Walls go 2 m below ground so the buildings never float on a slope (the game sinks them by that much).
"""
import bpy, bmesh, math, os, sys, random
from mathutils import Vector, Matrix

OUT = sys.argv[sys.argv.index("--") + 1] if "--" in sys.argv else "/tmp/suzuka_props"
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




BAY = 12.0
FRONT, BACK = -9.0, 9.0
FLOOR2, DECK, ROOF = 5.2, 8.9, 12.2


def pits_mats():
    return dict(
        wall=material("SzWall", (0.86, 0.87, 0.88), 0.6),
        grey=material("SzGrey", (0.45, 0.47, 0.50), 0.7),
        door=material("SzDoor", (0.16, 0.17, 0.19), 0.5, 0.3),
        slat=material("SzSlat", (0.24, 0.25, 0.28), 0.5, 0.3),
        frame=material("SzFrame", (0.80, 0.81, 0.83), 0.4, 0.4),
        glass=material("SzGlass", (0.08, 0.15, 0.22), 0.06, 0.5),
        white=material("SzWhite", (0.95, 0.95, 0.95), 0.4, 0.1),
        red=material("SzRed", (0.68, 0.03, 0.06), 0.45, 0.1),
        rail=material("SzRail", (0.72, 0.82, 0.88), 0.05, 0.2, alpha=0.35),
        concrete=material("SzConcrete", (0.62, 0.62, 0.61), 0.9),
    )


def roof_z(y):
    """The roof lifts from the paddock side towards the track, a little curved."""
    u = (BACK + 0.6 - y) / (BACK + 0.6 + 12.4)
    return ROOF - 1.5 + 1.7 * u * u


def beam(b, p, q, r, m):
    d = Vector(q) - Vector(p)
    b.box((Vector(p) + Vector(q)) / 2, (r, r, d.length), m, rot=d.normalized().to_track_quat('Z', 'Y').to_matrix(), skip_bottom=False)


def pits_core(b, x0, x1, m):
    w, cx = x1 - x0, (x0 + x1) / 2
    b.face([(x0, FRONT, -2), (x1, FRONT, -2), (x1, FRONT, 0), (x0, FRONT, 0)], m["concrete"])
    doors = max(1, round(w / 6.0)); dw = w / doors
    for k in range(doors):
        a = x0 + k * dw
        l, r, y = a + 0.45, a + dw - 0.45, FRONT + 0.5
        for xa, xb in ((a, l), (r, a + dw)):
            b.face([(xa, FRONT, 0), (xb, FRONT, 0), (xb, FRONT, FLOOR2), (xa, FRONT, FLOOR2)], m["wall"])
        b.face([(l, y, 0), (r, y, 0), (r, y, 4.3), (l, y, 4.3)], m["door"])
        for z in (0.9, 1.8, 2.7, 3.6): b.face([(l, y - 0.02, z), (r, y - 0.02, z), (r, y - 0.02, z + 0.1), (l, y - 0.02, z + 0.1)], m["slat"])
        b.face([(l, FRONT, 4.3), (r, FRONT, 4.3), (r, FRONT, FLOOR2), (l, FRONT, FLOOR2)], m["wall"])
        b.face([(l, FRONT, 4.3), (l, y, 4.3), (r, y, 4.3), (r, FRONT, 4.3)], m["grey"])
        for xx in (l, r): b.quad2([(xx, FRONT, 0), (xx, y, 0), (xx, y, 4.3), (xx, FRONT, 4.3)], m["grey"])
    # the hospitality floor: a slab with a red edge, glass leaning out over the pit lane
    b.box((cx, FRONT + 0.3, FLOOR2 + 0.1), (w, 2.4, 0.5), m["white"], skip_bottom=False)
    b.face([(x0, FRONT - 0.92, FLOOR2 - 0.05), (x1, FRONT - 0.92, FLOOR2 - 0.05), (x1, FRONT - 0.92, FLOOR2 + 0.2), (x0, FRONT - 0.92, FLOOR2 + 0.2)], m["red"])
    g0, g1 = FRONT - 0.2, FRONT - 1.3
    b.face([(x0, g0, FLOOR2 + 0.35), (x1, g0, FLOOR2 + 0.35), (x1, g1, DECK - 0.3), (x0, g1, DECK - 0.3)], m["glass"])
    n = max(2, round(w / 2.0))
    for k in range(n + 1):
        x = x0 + w * k / n
        beam(b, (x, g0 - 0.05, FLOOR2 + 0.35), (x, g1 - 0.05, DECK - 0.3), 0.13, m["frame"])
    # the viewing deck and the roof over it
    b.box((cx, (g1 + BACK) / 2, DECK - 0.12), (w, BACK - g1 + 0.3, 0.36), m["white"], skip_bottom=False)
    b.face([(x0, g1 - 0.1, DECK + 0.06), (x1, g1 - 0.1, DECK + 0.06), (x1, g1 - 0.1, DECK + 1.1), (x0, g1 - 0.1, DECK + 1.1)], m["rail"])
    b.box((cx, g1 - 0.1, DECK + 1.13), (w, 0.08, 0.08), m["frame"])
    for q in range(4):                                                      # rows of seats
        b.box((cx, FRONT + 1.2 + q * 1.3, DECK + 0.25 + q * 0.28), (w - 1.2, 0.55, 0.5 + q * 0.5), m["red" if q % 2 else "grey"])
    b.box((cx, 5.2, DECK + 1.0), (w, 7.0, 1.9), m["wall"])
    b.face([(x0, 1.68, DECK + 0.5), (x1, 1.68, DECK + 0.5), (x1, 1.68, DECK + 1.7), (x0, 1.68, DECK + 1.7)], m["glass"])
    steps = 8
    ys = [-12.4 + (BACK + 0.6 + 12.4) * k / steps for k in range(steps + 1)]
    for ya, yb in zip(ys, ys[1:]):
        za, zb = roof_z(ya), roof_z(yb)
        b.face([(x0, ya, za + 0.28), (x1, ya, za + 0.28), (x1, yb, zb + 0.28), (x0, yb, zb + 0.28)], m["white"])
        b.face([(x0, yb, zb), (x1, yb, zb), (x1, ya, za), (x0, ya, za)], m["frame"])
    za = roof_z(ys[0])
    b.face([(x0, ys[0], za), (x1, ys[0], za), (x1, ys[0], za + 0.28), (x0, ys[0], za + 0.28)], m["red"])
    for k in range(doors):
        x = x0 + (k + 1) * dw - 0.3
        beam(b, (x, FRONT + 0.6, DECK), (x, -11.0, roof_z(-11.0)), 0.2, m["white"])
        beam(b, (x, FRONT + 0.6, DECK), (x, -3.0, roof_z(-3.0)), 0.2, m["white"])
    # paddock side: two rows of windows between white bands
    b.face([(x1, BACK, -2), (x0, BACK, -2), (x0, BACK, DECK), (x1, BACK, DECK)], m["wall"])
    for z, h in ((1.0, 3.0), (5.7, 2.4)):
        b.face([(x1, BACK + 0.05, z), (x0, BACK + 0.05, z), (x0, BACK + 0.05, z + h), (x1, BACK + 0.05, z + h)], m["glass"])
        for k in range(5): b.box((x0 + w * (k + 0.5) / 5, BACK + 0.06, z + h / 2), (0.14, 0.12, h), m["frame"])
    b.box((cx, BACK + 0.1, FLOOR2), (w, 0.3, 0.35), m["red"])


def pits_bay():
    reset()
    b = Builder("SuzukaPits")
    pits_core(b, -BAY / 2, BAY / 2, pits_mats())
    export("suzuka_pits_bay", [b.finish()])


def pits_end(name, side, control):
    reset()
    m = pits_mats()
    b = Builder("SuzukaPitsEnd")
    pits_core(b, -BAY / 2, BAY / 2, m)
    x = side * BAY / 2
    b.quad2([(x, FRONT, -2), (x, BACK, -2), (x, BACK, DECK), (x, FRONT, DECK)], m["wall"])
    tx, top = x + side * 2.0, 17.0 if control else 12.6
    b.box((tx, 0, top / 2 - 1), (4.0, 8.0, top + 2), m["wall"])
    for face, sx in ((-4.03, 1), (4.03, 1)):
        b.quad2([(tx - 1.5, face, 0.6), (tx + 1.5, face, 0.6), (tx + 1.5, face, top - 1.0), (tx - 1.5, face, top - 1.0)], m["glass"])
    for z in range(3, int(top) - 1, 3): b.box((tx, 0, z), (4.1, 8.14, 0.16), m["frame"])
    b.box((tx, 0, top + 0.15), (4.4, 8.4, 0.3), m["red"])
    if control:
        b.box((tx, -0.6, top + 1.9), (6.4, 10.4, 3.0), m["glass"])
        b.box((tx, -0.6, top + 0.5), (6.8, 10.8, 0.4), m["white"], skip_bottom=False)
        b.box((tx, -0.6, top + 3.55), (7.4, 11.4, 0.4), m["white"], skip_bottom=False)
        for dx in (-3.2, 0, 3.2):
            for dy in (-5.2, 5.2): b.box((tx + dx, -0.6 + dy, top + 1.95), (0.16, 0.16, 2.9), m["frame"])
        b.box((tx, 1.5, top + 6.0), (0.14, 0.14, 4.6), m["frame"])
    export(name, [b.finish()])


def crown(b, rng, blobs, mats):
    for k, (x, y, z, r, flat) in enumerate(blobs):
        bm = bmesh.new()
        bmesh.ops.create_icosphere(bm, subdivisions=1, radius=1)
        spin = Matrix.Rotation(rng.random() * 6.28, 3, 'Z')
        pts = {v.index: Vector((x, y, z)) + Vector((*(spin @ v.co * r * rng.uniform(0.88, 1.12)).to_2d(), v.co.z * r * flat)) for v in bm.verts}
        for f in bm.faces: b.face([pts[v.index] for v in f.verts], mats[k % len(mats)])
        bm.free()


def tree(name, seed, height, trunk, blobs, greens):
    reset()
    rng = random.Random(seed)
    b = Builder(name)
    bark = material("SzBark", (0.23, 0.17, 0.12), 0.95)
    b.ring(-0.6, height * 0.30, trunk, trunk * 0.72, bark, seg=6)
    b.ring(height * 0.30, height * 0.55, trunk * 0.72, trunk * 0.4, bark, seg=6)
    crown(b, rng, blobs, [material("%sLeaf%d" % (name, k), c, 0.95) for k, c in enumerate(greens)])
    export(name, [b.finish()])



def sugi():
    """Stacked cones, each a little turned and wider than the one above."""
    reset()
    b = Builder("sugi")
    bark = material("SzBark", (0.26, 0.15, 0.10), 0.95)
    greens = [material("sugiLeaf%d" % k, c, 0.95) for k, c in enumerate([(0.05, 0.16, 0.07), (0.07, 0.21, 0.09)])]
    b.ring(-0.6, 3.6, 0.42, 0.34, bark, seg=6)
    z, r = 2.6, 2.7
    for k in range(5):
        b.ring(z, z + 4.6 - k * 0.3, r, r * 0.18, greens[k % 2], seg=8, cx=0.12 * (k % 2), cy=-0.1 * (k % 3))
        b.ring(z - 0.35, z, r * 0.45, r, greens[1], seg=8, cx=0.12 * (k % 2), cy=-0.1 * (k % 3))
        z += 3.0; r *= 0.80
    b.ring(z, z + 2.8, r * 0.9, 0.05, greens[0], seg=6)
    export("sugi", [b.finish()])


pits_bay()
pits_end("suzuka_pits_end_a", -1, False)
pits_end("suzuka_pits_end_b", +1, True)
PINK = [(0.90, 0.55, 0.66), (0.95, 0.70, 0.78), (0.86, 0.46, 0.60)]
CAMPHOR = [(0.13, 0.27, 0.08), (0.20, 0.35, 0.10)]
tree("sakura", 4, 8, 0.34, [(0, 0, 5.4, 2.7, 0.62), (2.3, 0.6, 4.6, 2.1, 0.6), (-2.2, 0.9, 4.8, 2.2, 0.6), (0.4, -2.3, 4.5, 2.1, 0.6), (-0.5, 1.9, 6.0, 1.9, 0.65)], PINK)
tree("kusunoki", 9, 13, 0.55, [(0, 0, 9.0, 4.2, 0.85), (3.0, 1.0, 7.4, 3.0, 0.8), (-2.9, 0.6, 7.8, 3.1, 0.8), (0.3, -3.0, 7.2, 2.9, 0.8)], CAMPHOR)
sugi()
