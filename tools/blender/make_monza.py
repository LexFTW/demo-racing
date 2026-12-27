"""
Autodromo Nazionale Monza scenery, built procedurally in Blender (bpy):

- monza_pits_bay / _end_a / _end_b : the pit building on the infield of the start straight: two low, long floors in warm
                 plaster, dark garage doors, a glazed hospitality floor behind a terrace with planters, and a white
                 roof on slim columns over it; the ends are brick stair towers.
- monza_podium  : the round platform out over the pit lane, on a walkway from the pit building's terrace.
- park_oak / park_lime / park_hornbeam : the old trees of the Parco di Monza: a wide oak, a tall lime and a narrow
                 hornbeam, with crowns of a few rough blobs.
- cascina       : a Lombard farmhouse of the park: long, plastered, a portico of brick arches and a tiled roof.

Run:  python3 make_monza.py -- <output folder>     (bpy module, Blender 4.x / 5.x)
Units: metres, Z up in Blender (exported +Y up). Front (towards the track) is -Y in Blender.
Walls go 2 m below ground so the buildings never float on a slope (the game sinks them by that much).
"""
import bpy, bmesh, math, os, sys, random
from mathutils import Vector, Matrix

OUT = sys.argv[sys.argv.index("--") + 1] if "--" in sys.argv else "/tmp/monza_props"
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



import random

BAY = 12.0
FRONT, BACK = -9.0, 9.0
ROOF = 10.4


def pits_mats():
    return dict(
        wall=material("MzPlaster", (0.80, 0.70, 0.55), 0.85),
        trim=material("MzTrim", (0.90, 0.88, 0.83), 0.6),
        door=material("MzDoor", (0.13, 0.16, 0.15), 0.5, 0.3),
        slat=material("MzSlat", (0.19, 0.23, 0.21), 0.5, 0.3),
        frame=material("MzFrame", (0.12, 0.13, 0.13), 0.5, 0.4),
        glass=material("MzGlass", (0.09, 0.16, 0.18), 0.08, 0.5),
        white=material("MzWhite", (0.92, 0.92, 0.90), 0.4, 0.1),
        green=material("MzGreen", (0.02, 0.30, 0.12), 0.5, 0.1),
        red=material("MzRed", (0.62, 0.04, 0.05), 0.5, 0.1),
        brick=material("MzBrick", (0.50, 0.24, 0.16), 0.9),
        leaf=material("MzPlanter", (0.10, 0.25, 0.07), 0.9),
        rail=material("MzRail", (0.72, 0.82, 0.86), 0.05, 0.2, alpha=0.35),
        concrete=material("MzConcrete", (0.66, 0.66, 0.64), 0.9),
    )


def beam(b, p, q, r, m):
    d = Vector(q) - Vector(p)
    b.box((Vector(p) + Vector(q)) / 2, (r, r, d.length), m, rot=d.normalized().to_track_quat('Z', 'Y').to_matrix(), skip_bottom=False)


def pits_core(b, x0, x1, m):
    w, cx = x1 - x0, (x0 + x1) / 2
    b.face([(x0, FRONT, -2), (x1, FRONT, -2), (x1, FRONT, 0), (x0, FRONT, 0)], m["concrete"])
    doors = max(1, round(w / 6.0)); dw = w / doors
    for k in range(doors):
        a = x0 + k * dw
        l, r, y = a + 0.55, a + dw - 0.55, FRONT + 0.45
        for xa, xb in ((a, l), (r, a + dw)):
            b.face([(xa, FRONT, 0), (xb, FRONT, 0), (xb, FRONT, 5.3), (xa, FRONT, 5.3)], m["wall"])
        b.face([(l, y, 0), (r, y, 0), (r, y, 4.3), (l, y, 4.3)], m["door"])
        for z in (0.9, 1.8, 2.7, 3.6): b.face([(l, y - 0.02, z), (r, y - 0.02, z), (r, y - 0.02, z + 0.1), (l, y - 0.02, z + 0.1)], m["slat"])
        b.face([(l, FRONT, 4.3), (r, FRONT, 4.3), (r, FRONT, 5.3), (l, FRONT, 5.3)], m["wall"])
        b.face([(l, FRONT, 4.3), (l, y, 4.3), (r, y, 4.3), (r, FRONT, 4.3)], m["trim"])
        for xx in (l, r): b.quad2([(xx, FRONT, 0), (xx, y, 0), (xx, y, 4.3), (xx, FRONT, 4.3)], m["trim"])
    # the terrace: planters between glass rails, and the glazed floor set back
    b.box((cx, FRONT + 0.6, 5.5), (w, 2.6, 0.4), m["trim"], skip_bottom=False)
    b.face([(x0, FRONT - 0.65, 5.7), (x1, FRONT - 0.65, 5.7), (x1, FRONT - 0.65, 6.6), (x0, FRONT - 0.65, 6.6)], m["rail"])
    for k in range(doors):
        x = x0 + (k + 0.5) * dw
        b.box((x, FRONT - 0.2, 6.0), (2.2, 0.6, 0.55), m["brick"])
        b.box((x, FRONT - 0.2, 6.45), (2.1, 0.55, 0.45), m["leaf"])
    gy = FRONT + 2.4
    b.face([(x0, gy, 5.7), (x1, gy, 5.7), (x1, gy, ROOF - 0.3), (x0, gy, ROOF - 0.3)], m["glass"])
    n = max(2, round(w / 2.4))
    for k in range(n + 1): b.box((x0 + w * k / n, gy - 0.05, (5.7 + ROOF) / 2 - 0.1), (0.14, 0.14, ROOF - 5.9), m["frame"])
    # the roof on slim columns, its edge in the national colours
    tip = FRONT - 3.2
    b.box((cx, (tip + BACK + 0.8) / 2, ROOF), (w, BACK + 0.8 - tip, 0.36), m["white"], skip_bottom=False)
    for z, c in ((-0.18, "red"), (-0.06, "white"), (0.06, "green")):
        b.face([(x0, tip - 0.02, ROOF + z), (x1, tip - 0.02, ROOF + z), (x1, tip - 0.02, ROOF + z + 0.12), (x0, tip - 0.02, ROOF + z + 0.12)], m[c])
    for k in range(doors): b.box((x0 + (k + 0.5) * dw + dw / 2 - 0.3, FRONT - 0.55, 8.0), (0.18, 0.18, 4.6), m["white"])
    for k in range(doors): b.box((x0 + (k + 0.5) * dw, 3.0, ROOF + 0.65), (2.8, 2.2, 1.0), m["trim"])
    # paddock side: plaster with two rows of windows, a brick plinth
    b.face([(x1, BACK, -2), (x0, BACK, -2), (x0, BACK, ROOF), (x1, BACK, ROOF)], m["wall"])
    b.face([(x1, BACK + 0.02, 0), (x0, BACK + 0.02, 0), (x0, BACK + 0.02, 0.9), (x1, BACK + 0.02, 0.9)], m["brick"])
    for k in range(4):
        x = x0 + w * (k + 0.5) / 4
        for z, h in ((1.4, 2.6), (6.3, 2.9)):
            b.box((x, BACK + 0.02, z + h / 2), (2.3, 0.08, h + 0.3), m["trim"])
            b.box((x, BACK + 0.04, z + h / 2), (2.0, 0.1, h), m["glass"])


def pits_bay():
    reset()
    b = Builder("MonzaPits")
    pits_core(b, -BAY / 2, BAY / 2, pits_mats())
    export("monza_pits_bay", [b.finish()])


def pits_end(name, side):
    reset()
    m = pits_mats()
    b = Builder("MonzaPitsEnd")
    pits_core(b, -BAY / 2, BAY / 2, m)
    x = side * BAY / 2
    b.quad2([(x, FRONT, -2), (x, BACK, -2), (x, BACK, ROOF), (x, FRONT, ROOF)], m["wall"])
    tx = x + side * 1.8
    b.box((tx, 0, 5.4), (3.6, 7.6, 14.8), m["brick"])
    for z in (1.0, 4.4, 7.8):
        b.box((tx, -3.82, z + 1.3), (1.5, 0.1, 2.5), m["trim"])
        b.box((tx, -3.86, z + 1.3), (1.2, 0.1, 2.2), m["glass"])
    b.box((tx, 0, 12.95), (4.0, 8.0, 0.3), m["trim"])
    export(name, [b.finish()])


def podium():
    """Origin under the edge of the pit building's terrace (its floor at z 5.7), out over the pit lane towards -Y."""
    reset()
    m = pits_mats()
    b = Builder("MonzaPodium")
    steel = material("MzSteel", (0.62, 0.64, 0.66), 0.35, 0.8)
    R, cy, z = 3.6, -10.6, 6.1
    b.box((0, (cy + R) / 2, z - 0.25), (2.6, -(cy + R) + 0.6, 0.3), m["white"], skip_bottom=False)
    for s in (-1, 1): b.quad2([(s * 1.3, 0, z - 0.1), (s * 1.3, cy + R, z - 0.1), (s * 1.3, cy + R, z + 1.0), (s * 1.3, 0, z + 1.0)], m["rail"])
    seg = 20
    ring = lambda r, zz: [(r * math.cos(2 * math.pi * k / seg), cy + r * math.sin(2 * math.pi * k / seg), zz) for k in range(seg)]
    b.loft(ring(R, z - 0.5), ring(R, z), m["white"])
    b.face(ring(R, z), m["trim"]); b.face(list(reversed(ring(R * 0.55, z - 1.0))), m["white"])
    b.loft(ring(R * 0.55, z - 1.0), ring(R, z - 0.5), m["white"])
    top, low = ring(R - 0.05, z + 1.0), ring(R - 0.05, z)
    for k in range(seg):
        j = (k + 1) % seg
        if abs((k + 0.5) / seg - 0.25) < 0.07: continue                     # the way in from the walkway
        b.quad2([low[k], low[j], top[j], top[k]], m["rail"])
    # the three steps, a back board in three plain stripes and the struts from the building
    for x, h, c in ((-1.3, 0.35, "trim"), (0, 0.6, "white"), (1.3, 0.25, "trim")): b.box((x, cy + 0.6, z + h / 2), (1.25, 1.1, h), m[c])
    for x, c in ((-1.1, "green"), (0, "white"), (1.1, "red")): b.box((x, cy + 2.0, z + 1.9), (1.1, 0.12, 2.0), m[c])
    for s in (-1, 1): beam(b, (s * 1.0, 0.2, 2.6), (s * 1.0, cy + 2.4, z - 0.6), 0.28, steel)
    export("monza_podium", [b.finish()])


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
    bark = material("ParkBark", (0.23, 0.17, 0.12), 0.95)
    b.ring(-0.6, height * 0.30, trunk, trunk * 0.72, bark, seg=6)
    b.ring(height * 0.30, height * 0.55, trunk * 0.72, trunk * 0.4, bark, seg=6)
    crown(b, rng, blobs, [material("ParkLeaf%d" % k, c, 0.95) for k, c in enumerate(greens)])
    export(name, [b.finish()])


def cascina():
    reset()
    b = Builder("Cascina")
    plaster, trim = material("CsPlaster", (0.78, 0.60, 0.38), 0.9), material("CsTrim", (0.85, 0.80, 0.70), 0.8)
    brick, tile = material("CsBrick", (0.50, 0.25, 0.17), 0.9), material("CsTile", (0.55, 0.25, 0.14), 0.9)
    dark, green = material("CsDark", (0.10, 0.09, 0.08), 0.9), material("CsShutter", (0.10, 0.22, 0.14), 0.7)
    W, D, H = 26.0, 10.0, 7.0
    b.box((0, 0, H / 2 - 1), (W, D, H + 2), plaster)
    for k in range(5):                                                      # the portico
        x = -W / 2 + 3.2 + k * 4.9
        b.box((x, -D / 2 - 0.03, 1.6), (3.4, 0.1, 3.2), dark)
        arch = [(x + 1.7 * math.cos(math.pi * q / 8), -D / 2 - 0.08, 3.2 + 1.1 * math.sin(math.pi * q / 8)) for q in range(9)]
        b.face(arch, dark)
        b.box((x + 2.45, -D / 2 - 0.15, 1.8), (0.9, 0.5, 3.6), brick)
        for dx in (-0.9, 0.9):
            b.box((x + dx * 1.2, -D / 2 - 0.05, 5.6), (1.0, 0.1, 1.3), dark)
            b.box((x + dx * 1.2 - 0.75, -D / 2 - 0.08, 5.6), (0.45, 0.1, 1.4), green)
    rh = 2.8
    for s in (-1, 1):
        q = [(-W / 2 - 0.6, s * (D / 2 + 0.8), H - 0.4), (W / 2 + 0.6, s * (D / 2 + 0.8), H - 0.4), (W / 2 + 0.6, 0, H + rh), (-W / 2 - 0.6, 0, H + rh)]
        b.quad2(q, tile)
        b.quad2([(s * W / 2, -D / 2, H), (s * W / 2, D / 2, H), (s * W / 2, 0, H + rh)], plaster)
    for x in (-7, 6): b.box((x, 1.6, H + rh), (1.0, 1.0, 1.8), brick)
    b.box((W / 2 + 3.0, 1.0, 3.5), (6.0, 6.0, 13.0), brick)                 # the tower at one end
    b.box((W / 2 + 3.0, 1.0, 10.1), (6.6, 6.6, 0.3), tile)
    export("cascina", [b.finish()])


pits_bay()
pits_end("monza_pits_end_a", -1)
pits_end("monza_pits_end_b", +1)
podium()
G1 = [(0.13, 0.27, 0.08), (0.17, 0.33, 0.10)]
G2 = [(0.20, 0.35, 0.09), (0.25, 0.41, 0.12)]
G3 = [(0.10, 0.23, 0.10), (0.14, 0.29, 0.12)]
tree("park_oak", 3, 15, 0.55, [(0, 0, 10.5, 4.6, 0.8), (3.4, 0.8, 8.8, 3.3, 0.75), (-3.2, 1.4, 9.2, 3.4, 0.75), (0.4, -3.3, 8.6, 3.2, 0.75), (-0.6, 2.6, 12.2, 3.0, 0.8)], G1)
tree("park_lime", 5, 19, 0.45, [(0, 0, 8.5, 3.7, 1.0), (0.5, 0.4, 12.5, 3.5, 1.05), (-0.3, -0.2, 16.3, 2.4, 1.15)], G2)
tree("park_hornbeam", 8, 13, 0.32, [(0, 0, 6.2, 2.5, 1.15), (0.2, -0.2, 9.8, 2.1, 1.2)], G3)
cascina()
