"""
Interlagos (Sao Paulo) pit building, built procedurally in Blender (bpy):

- brasil_pits_bay / _end_a / _end_b : the rebuilt pits: a steel frame with grey shutters between white portals, one
                 long glazed floor above them (the Paddock Club) behind a balcony, and a thin roof on raking
                 struts reaching out over the pit lane, its edge striped green and yellow. Glazed stair towers at
                 the ends.
- paddock_canopy : the white membrane over the paddock lane behind it, on steel arches (9.6 m long; it spans 9.4 m).

Run:  python3 make_brasil.py -- <output folder>     (bpy module, Blender 4.x / 5.x)
Units: metres, Z up in Blender (exported +Y up). Front (towards the track) is -Y in Blender.
Walls go 2 m below ground so the building never floats on a slope (the game sinks it by that much).
"""
import bpy, bmesh, math, os, sys, random
from mathutils import Vector, Matrix

OUT = sys.argv[sys.argv.index("--") + 1] if "--" in sys.argv else "/tmp/brasil_props"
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
ROOF = 10.6


def pits_mats():
    return dict(
        white=material("SpWhite", (0.90, 0.91, 0.92), 0.4, 0.1),
        grey=material("SpGrey", (0.52, 0.55, 0.58), 0.5, 0.3),
        door=material("SpShutter", (0.24, 0.26, 0.29), 0.5, 0.3),
        slat=material("SpSlat", (0.31, 0.33, 0.36), 0.5, 0.3),
        frame=material("SpFrame", (0.12, 0.13, 0.15), 0.5, 0.4),
        glass=material("SpGlass", (0.08, 0.17, 0.22), 0.08, 0.5),
        green=material("SpGreen", (0.02, 0.33, 0.13), 0.5, 0.1),
        yellow=material("SpYellow", (0.95, 0.66, 0.03), 0.5, 0.1),
        rail=material("SpRail", (0.72, 0.82, 0.86), 0.05, 0.2, alpha=0.35),
        concrete=material("SpConcrete", (0.66, 0.66, 0.64), 0.9),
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
            b.face([(xa, FRONT, 0), (xb, FRONT, 0), (xb, FRONT, 5.4), (xa, FRONT, 5.4)], m["white"])
        b.face([(l, y, 0), (r, y, 0), (r, y, 4.4), (l, y, 4.4)], m["door"])
        for z in (0.9, 1.8, 2.7, 3.6): b.face([(l, y - 0.02, z), (r, y - 0.02, z), (r, y - 0.02, z + 0.12), (l, y - 0.02, z + 0.12)], m["slat"])
        b.face([(l, FRONT, 4.4), (r, FRONT, 4.4), (r, FRONT, 5.4), (l, FRONT, 5.4)], m["white"])
        b.face([(l, FRONT, 4.4), (l, y, 4.4), (r, y, 4.4), (r, FRONT, 4.4)], m["grey"])
        for xx in (l, r): b.quad2([(xx, FRONT, 0), (xx, y, 0), (xx, y, 4.4), (xx, FRONT, 4.4)], m["grey"])
    # the balcony and the glazed floor behind it
    b.box((cx, FRONT + 0.4, 5.6), (w, 2.4, 0.4), m["white"], skip_bottom=False)
    b.face([(x0, FRONT - 0.75, 5.8), (x1, FRONT - 0.75, 5.8), (x1, FRONT - 0.75, 6.8), (x0, FRONT - 0.75, 6.8)], m["rail"])
    b.box((cx, FRONT - 0.75, 6.84), (w, 0.08, 0.08), m["grey"])
    gy = FRONT + 1.4
    b.face([(x0, gy, 5.8), (x1, gy, 5.8), (x1, gy, ROOF - 0.3), (x0, gy, ROOF - 0.3)], m["glass"])
    n = max(2, round(w / 2.0))
    for k in range(n + 1): b.box((x0 + w * k / n, gy - 0.05, (5.8 + ROOF) / 2 - 0.1), (0.12, 0.14, ROOF - 6.0), m["frame"])
    b.box((cx, gy - 0.05, 9.1), (w, 0.12, 0.1), m["frame"])
    # the roof, out over the pit lane, held by raking struts from the balcony
    tip = FRONT - 5.2
    b.box((cx, (tip + BACK + 0.6) / 2, ROOF), (w, BACK + 0.6 - tip, 0.35), m["white"], skip_bottom=False)
    b.face([(x0, tip - 0.02, ROOF - 0.18), (x1, tip - 0.02, ROOF - 0.18), (x1, tip - 0.02, ROOF + 0.02), (x0, tip - 0.02, ROOF + 0.02)], m["green"])
    b.face([(x0, tip - 0.02, ROOF + 0.02), (x1, tip - 0.02, ROOF + 0.02), (x1, tip - 0.02, ROOF + 0.18), (x0, tip - 0.02, ROOF + 0.18)], m["yellow"])
    for k in range(doors):
        x = x0 + (k + 0.5) * dw
        beam(b, (x, FRONT - 0.6, 5.7), (x, tip + 1.0, ROOF - 0.15), 0.22, m["grey"])
        b.box((x, BACK - 5.0, ROOF + 0.6), (2.6, 2.0, 1.0), m["grey"])
    # paddock side: offices with windows
    b.face([(x1, BACK, -2), (x0, BACK, -2), (x0, BACK, ROOF), (x1, BACK, ROOF)], m["white"])
    for z, h in ((1.0, 2.6), (6.2, 3.0)):
        b.face([(x1, BACK + 0.02, z), (x0, BACK + 0.02, z), (x0, BACK + 0.02, z + h), (x1, BACK + 0.02, z + h)], m["glass"])
        for k in range(n): b.box((x0 + w * (k + 0.5) / n, BACK + 0.05, z + h / 2), (0.12, 0.1, h), m["frame"])
    b.face([(x1, BACK + 0.02, 4.7), (x0, BACK + 0.02, 4.7), (x0, BACK + 0.02, 5.2), (x1, BACK + 0.02, 5.2)], m["green"])


def pits_bay():
    reset()
    b = Builder("BrasilPits")
    pits_core(b, -BAY / 2, BAY / 2, pits_mats())
    export("brasil_pits_bay", [b.finish()])


def pits_end(name, side):
    reset()
    m = pits_mats()
    b = Builder("BrasilPitsEnd")
    pits_core(b, -BAY / 2, BAY / 2, m)
    # closes the side, with a glazed stair tower standing out of it
    x = side * BAY / 2
    b.quad2([(x, FRONT, -2), (x, BACK, -2), (x, BACK, ROOF), (x, FRONT, ROOF)], m["white"])
    tx = x + side * 1.7
    b.box((tx, -1.0, 5.6), (3.4, 7.0, 15.2), m["grey"])
    b.face([(tx - 1.3, -4.52, 0.6), (tx + 1.3, -4.52, 0.6), (tx + 1.3, -4.52, 12.4), (tx - 1.3, -4.52, 12.4)], m["glass"])
    b.box((tx, -1.0, 13.3), (3.7, 7.3, 0.35), m["yellow"])
    export(name, [b.finish()])


def paddock_canopy():
    """Centred on the lane, standing at z 0: four legs and a membrane arched across, higher at the middle."""
    reset()
    b = Builder("PaddockCanopy")
    steel = material("CanopySteel", (0.62, 0.64, 0.66), 0.4, 0.6)
    cloth = material("CanopyCloth", (0.95, 0.95, 0.93), 0.8, 0.0, alpha=0.72)
    L, W, seg = 9.6, 9.4, 8
    def z(u, v): return 6.1 + 1.5 * math.sin(math.pi * u) - 0.35 * math.sin(math.pi * v)
    for i in range(4):
        for j in range(seg):
            q = [(-L / 2 + L * (i + a) / 4, -W / 2 + W * (j + c) / seg, z((j + c) / seg, (i + a) / 4)) for a, c in ((0, 0), (1, 0), (1, 1), (0, 1))]
            b.quad2(q, cloth)
    for x in (-L / 2, L / 2):
        pts = [(x, -W / 2 + W * j / seg, z(j / seg, 0) - 0.08) for j in range(seg + 1)]
        for p, q in zip(pts, pts[1:]): beam(b, p, q, 0.14, steel)
        for y in (-W / 2, W / 2): b.box((x, y, 3.0), (0.16, 0.16, 6.2), steel)
    export("paddock_canopy", [b.finish()])


pits_bay()
pits_end("brasil_pits_end_a", -1)
pits_end("brasil_pits_end_b", +1)
paddock_canopy()
