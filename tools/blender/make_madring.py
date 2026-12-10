"""
Madring scenery for the game, built procedurally in Blender (bpy):

- mad_pits_bay / mad_pits_end_a / mad_pits_end_b : the pit garages in the IFEMA exhibition halls along the
                 main straight: white cladding with blue glass and fins, garages at track level and a curved
                 metal barrel-vault roof like the IFEMA pavilions.
- ifema_hall   : an IFEMA exhibition pavilion (60 x 36 m): white walls, a glazed front with blue mullions
                 and a silver barrel-vault roof.
- madrid_block : a residential block of Hortaleza / Valdebebas (30 x 14 m, seven floors): brick and cream
                 render, balconies with railings, a flat roof with a penthouse.
- spain_flag   : the giant flag at the end of the pit lane: a tall white mast with the red-yellow-red flag.

Run:  python make_madring.py -- <output folder>     (bpy module, Blender 4.x / 5.x)
Units: metres, Z up in Blender (exported +Y up). Front (towards the track / the street) is -Y in Blender.
Walls go 2 m below ground so the building never floats on a slope (the game sinks it by that much).
"""
import bpy, bmesh, math, os, sys
from mathutils import Vector, Matrix

OUT = sys.argv[sys.argv.index("--") + 1] if "--" in sys.argv else "/tmp/madring_props"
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
    return (material("IfemaWhite", (0.94, 0.94, 0.93), 0.4, 0.1),
            material("IfemaDoor", (0.32, 0.36, 0.42), 0.5, 0.3),
            material("IfemaFrame", (0.10, 0.20, 0.40), 0.5, 0.4),
            material("IfemaGlass", (0.12, 0.22, 0.34), 0.08, 0.5),
            material("IfemaFin", (0.10, 0.28, 0.58), 0.5, 0.2),
            material("IfemaRoof", (0.80, 0.82, 0.85), 0.35, 0.6),
            CONCRETE())


def vault(b, x0, x1, y0, y1, z, rise, m, seg=10):
    """A barrel vault along X (the IFEMA halls' curved metal roofs)."""
    prof = [(y0 + (y1 - y0) * k / seg, z + rise * math.sin(math.pi * k / seg)) for k in range(seg + 1)]
    for k in range(seg):
        (ya, za), (yb, zb) = prof[k], prof[k + 1]
        b.quad2([(x0, ya, za), (x1, ya, za), (x1, yb, zb), (x0, yb, zb)], m)


def pits_bay():
    reset()
    b = Builder("MadPits")
    m = pits_mats()
    pits_core(b, -BAY / 2, BAY / 2, m)
    vault(b, -BAY / 2, BAY / 2, FRONT + 1.0, BACK, 10.2, 3.2, m[5])
    export("mad_pits_bay", [b.finish()])


def pits_end(name, side):
    """End of the building: a stair tower in white with a vertical strip of glass, closing the bays.
    `side` = +1: the tower is on the piece's +X half; -1: on its -X half."""
    reset()
    m = pits_mats()
    b = Builder("MadPitsEnd")
    pits_core(b, -BAY / 2, BAY / 2, m)
    vault(b, -BAY / 2, BAY / 2, FRONT + 1.0, BACK, 10.2, 3.2, m[5])
    white, glass = m[0], m[3]
    # tower on one half, a little taller, closing the end of the building
    cx = side * (BAY / 2 - 3.0)
    b.box((cx, 0, 5.5), (6.0, BACK - FRONT, 15.0), white)
    b.face([(cx - 1.8, FRONT - 0.02, 1.0), (cx + 1.8, FRONT - 0.02, 1.0), (cx + 1.8, FRONT - 0.02, 12.5), (cx - 1.8, FRONT - 0.02, 12.5)], glass)
    export(name, [b.finish()])





# ---------------------------------------------------------------- IFEMA and Madrid

def ifema_hall():
    reset()
    white = material("HallWhite", (0.93, 0.93, 0.92), 0.5)
    glass = material("HallGlass", (0.14, 0.24, 0.36), 0.08, 0.5)
    blue = material("HallBlue", (0.10, 0.28, 0.58), 0.5, 0.2)
    roof = material("HallRoof", (0.78, 0.80, 0.83), 0.3, 0.7)
    b = Builder("IfemaHall")
    W, D, H = 60.0, 36.0, 12.0
    b.box((0, 0, (H - 2) / 2), (W, D, H + 2), white)
    # glazed front with blue mullions and a canopy
    b.face([(-W / 2 + 4, -D / 2 - 0.05, 0), (W / 2 - 4, -D / 2 - 0.05, 0), (W / 2 - 4, -D / 2 - 0.05, H - 1.5), (-W / 2 + 4, -D / 2 - 0.05, H - 1.5)], glass)
    for k in range(13):
        x = -W / 2 + 4 + (W - 8) * k / 12
        b.box((x, -D / 2 - 0.15, (H - 1.5) / 2), (0.35, 0.3, H - 1.5), blue)
    b.box((0, -D / 2 - 3.0, 4.6), (W - 10, 6.0, 0.4), white)
    # barrel vault across the depth
    seg = 12
    for k in range(seg):
        a0, a1 = math.pi * k / seg, math.pi * (k + 1) / seg
        ya, yb = -D / 2 * math.cos(a0), -D / 2 * math.cos(a1)
        za, zb = H + 6.0 * math.sin(a0), H + 6.0 * math.sin(a1)
        b.quad2([(-W / 2, ya, za), (W / 2, ya, za), (W / 2, yb, zb), (-W / 2, yb, zb)], roof)
    for sx in (-1, 1):
        pts = [(sx * W / 2, -D / 2 * math.cos(math.pi * k / seg), H + 6.0 * math.sin(math.pi * k / seg)) for k in range(seg + 1)]
        b.face(pts if sx > 0 else list(reversed(pts)), white)
    export("ifema_hall", [b.finish()])


def madrid_block():
    reset()
    brick = material("BlockBrick", (0.62, 0.34, 0.24), 0.85)
    cream = material("BlockCream", (0.90, 0.85, 0.74), 0.8)
    window = material("BlockWindow", (0.12, 0.15, 0.19), 0.2, 0.3)
    rail = material("BlockRail", (0.25, 0.26, 0.28), 0.5, 0.6)
    b = Builder("MadridBlock")
    W, D, F, FH = 30.0, 14.0, 7, 3.1
    H = F * FH
    b.box((0, 0, (H - 2) / 2), (W, D, H + 2), brick)
    b.box((0, 0, H + 0.3), (W + 0.3, D + 0.3, 0.6), cream)
    b.box((W * 0.2, 1.0, H + 1.9), (10.0, 8.0, 3.0), cream)                  # penthouse
    b.box((0, 0, 1.6), (W + 0.1, D + 0.1, 3.4), cream)                         # ground floor shops
    for sy in (-1, 1):
        y = sy * (D / 2 + 0.03)
        for f in range(1, F):
            z = f * FH
            for k in range(6):
                x = -W / 2 + W * (k + 0.5) / 6
                b.box((x, y, z + 1.4), (2.2, 0.08, 1.7), window)
            # a continuous balcony every floor on the street side
            if sy < 0:
                b.box((0, y - 0.7, z + 0.1), (W - 2, 1.4, 0.2), cream)
                b.box((0, y - 1.38, z + 0.6), (W - 2, 0.06, 1.0), rail)
        b.box((0, y + sy * 0.08, 1.6), (W - 4, 0.1, 2.6), window)
    export("madrid_block", [b.finish()])


def spain_flag():
    reset()
    white = material("MastWhite", (0.92, 0.92, 0.92), 0.4, 0.5)
    red = material("FlagRed", (0.78, 0.07, 0.10), 0.8)
    yellow = material("FlagYellow", (0.98, 0.77, 0.0), 0.8)
    b = Builder("SpainFlag")
    b.box((0, 0, 0.5), (3.0, 3.0, 1.0), white)
    b.box((0, 0, 30.0), (0.9, 0.9, 60.0), white)
    L, Hh = 30.0, 20.0
    top = 59.0
    for z0, z1, m in ((top - Hh, top - Hh * 0.75, red), (top - Hh * 0.75, top - Hh * 0.25, yellow), (top - Hh * 0.25, top, red)):
        b.quad2([(0.5, 0, z0), (0.5 + L, 0, z0), (0.5 + L, 0, z1), (0.5, 0, z1)], m)
    export("spain_flag", [b.finish()])


pits_bay()
pits_end("mad_pits_end_a", -1)
pits_end("mad_pits_end_b", +1)
ifema_hall()
madrid_block()
spain_flag()
