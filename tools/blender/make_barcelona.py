"""
Circuit de Barcelona-Catalunya scenery for the game, built procedurally in Blender (bpy):

- bcn_pits_bay / bcn_pits_end : the pit building along the main straight: white garages at track level, a
                 glazed first floor of hospitality behind a band of vertical sun fins, and a thin flat roof
                 cantilevered over the pit lane. 12 m bays chained along the pit lane, closed by an end
                 piece with its stair tower.
- bcn_tower    : the scoreboard tower by the pit exit: a tall white shaft with the timing board on top
                 (dark screen with lit rows) and a lit band at its crown.
- masia        : a Catalan farmhouse (stone walls, terracotta roof, arched door) for the fields around.
- nave         : a light industrial warehouse with a sawtooth roof (the industrial estates of the Valles).

Run:  python make_barcelona.py -- <output folder>     (bpy module, Blender 4.x / 5.x)
Units: metres, Z up in Blender (exported +Y up). Front (towards the track) is -Y in Blender (= +Z in glTF).
Centred on their footprint, base at z = 0, walls going 2 m below for sloping ground.
"""
import bpy, bmesh, math, os, sys
from mathutils import Vector, Matrix

OUT = sys.argv[sys.argv.index("--") + 1] if "--" in sys.argv else "/tmp/barcelona_props"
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
    return (material("PitsWhite", (0.93, 0.93, 0.92), 0.5),
            material("PitsDoor", (0.36, 0.40, 0.46), 0.5, 0.3),
            material("PitsFrame", (0.22, 0.24, 0.27), 0.5, 0.4),
            GLASS(),
            material("PitsFin", (0.78, 0.80, 0.83), 0.4, 0.5),
            material("PitsRoof", (0.85, 0.86, 0.88), 0.4, 0.3),
            CONCRETE())


def pits_bay():
    reset()
    b = Builder("BcnPits")
    pits_core(b, -BAY / 2, BAY / 2, pits_mats())
    export("bcn_pits_bay", [b.finish()])


def pits_end(name, side):
    """End of the building: a stair tower in white with a vertical strip of glass, closing the bays.
    `side` = +1: the tower is on the piece's +X half; -1: on its -X half."""
    reset()
    m = pits_mats()
    b = Builder("BcnPitsEnd")
    pits_core(b, -BAY / 2, BAY / 2, m)
    white, glass = m[0], m[3]
    # tower on one half, a little taller, closing the end of the building
    cx = side * (BAY / 2 - 3.0)
    b.box((cx, 0, 5.5), (6.0, BACK - FRONT, 15.0), white)
    b.face([(cx - 1.8, FRONT - 0.02, 1.0), (cx + 1.8, FRONT - 0.02, 1.0), (cx + 1.8, FRONT - 0.02, 12.5), (cx - 1.8, FRONT - 0.02, 12.5)], glass)
    export(name, [b.finish()])


# ---------------------------------------------------------------- scoreboard tower

def tower():
    reset()
    white = WHITE()
    dark = material("BoardDark", (0.05, 0.05, 0.07), 0.4)
    lit = material("BoardLit", (0.9, 0.85, 0.5), 0.4, emit=(1.0, 0.85, 0.35), strength=2.0)
    red = material("BoardRed", (0.85, 0.08, 0.08), 0.5, emit=(0.9, 0.1, 0.1), strength=1.2)
    glass = GLASS()
    b = Builder("BcnTower")
    # shaft (tapering slightly) and a glazed lift strip
    b.box((0, 0, 9.0), (3.6, 3.6, 22.0), white)
    b.face([(-0.7, -1.81, 1.0), (0.7, -1.81, 1.0), (0.7, -1.81, 19.0), (-0.7, -1.81, 19.0)], glass)
    # timing board: a block with the screen on the track side, rows of positions
    b.box((0, 0, 24.5), (9.0, 2.2, 9.0), dark)
    for k in range(8):
        z = 21.0 + k * 0.95
        b.face([(-4.0, -1.12, z), (-3.4, -1.12, z), (-3.4, -1.12, z + 0.6), (-4.0, -1.12, z + 0.6)], red)
        b.face([(-3.0, -1.12, z), (3.9 - (k % 3) * 0.6, -1.12, z), (3.9 - (k % 3) * 0.6, -1.12, z + 0.6), (-3.0, -1.12, z + 0.6)], lit)
    # same on the back
    for k in range(8):
        z = 21.0 + k * 0.95
        b.face([(3.4, 1.12, z), (-3.9 + (k % 2) * 0.8, 1.12, z), (-3.9 + (k % 2) * 0.8, 1.12, z + 0.6), (3.4, 1.12, z + 0.6)], lit)
    # crown
    b.box((0, 0, 29.3), (9.6, 2.8, 0.6), white)
    b.box((0, 0, 30.0), (3.0, 1.0, 1.2), red)
    export("bcn_tower", [b.finish()])


# ---------------------------------------------------------------- masia and warehouse

def masia():
    reset()
    stone = material("MasiaStone", (0.78, 0.70, 0.56), 0.95)
    tile = material("Terracotta", (0.72, 0.36, 0.22), 0.85)
    wood = material("MasiaWood", (0.30, 0.20, 0.12), 0.8)
    dark = material("MasiaWindow", (0.10, 0.09, 0.08), 0.8)
    b = Builder("Masia")
    W, D, H = 16.0, 11.0, 8.0
    b.box((0, 0, H / 2 - 1), (W, D, H + 2), stone)
    # two-slope roof, ridge along X (main front under the eaves)
    for sy in (-1, 1):
        b.face([(-W / 2 - 0.5, sy * (D / 2 + 0.6), H - 0.3), (W / 2 + 0.5, sy * (D / 2 + 0.6), H - 0.3), (W / 2 + 0.5, 0, H + 2.6), (-W / 2 - 0.5, 0, H + 2.6)][::sy], tile)
    for sx in (-1, 1):
        b.face([(sx * W / 2, -D / 2, H), (sx * W / 2, D / 2, H), (sx * W / 2, 0, H + 2.4)][::sx], stone)
    # arched door and windows on the front
    b.face([(-1.2, -D / 2 - 0.02, 0), (1.2, -D / 2 - 0.02, 0), (1.2, -D / 2 - 0.02, 2.8), (0, -D / 2 - 0.02, 3.4), (-1.2, -D / 2 - 0.02, 2.8)], wood)
    for x in (-5.0, 5.0, -2.5, 2.5):
        z = 4.8 if abs(x) < 3 else 1.4
        b.face([(x - 0.5, -D / 2 - 0.02, z), (x + 0.5, -D / 2 - 0.02, z), (x + 0.5, -D / 2 - 0.02, z + 1.2), (x - 0.5, -D / 2 - 0.02, z + 1.2)], dark)
    # a lower barn wing
    b.box((W / 2 + 4.0, 1.5, 1.5), (8.0, 8.0, 5.0), stone)
    b.face([(W / 2, -2.8, 4.0), (W / 2 + 8.2, -2.8, 4.0), (W / 2 + 8.2, 5.8, 5.2), (W / 2, 5.8, 5.2)], tile)
    export("masia", [b.finish()])


def nave():
    reset()
    wall = material("NaveWall", (0.82, 0.83, 0.82), 0.7, 0.2)
    roofm = material("NaveRoof", (0.58, 0.60, 0.62), 0.6, 0.4)
    glass = material("NaveGlass", (0.45, 0.55, 0.62), 0.2, 0.3)
    door = material("NaveDoor", (0.25, 0.35, 0.55), 0.6, 0.3)
    b = Builder("Nave")
    W, D, H = 48.0, 30.0, 9.0
    b.box((0, 0, H / 2 - 1), (W, D, H + 2), wall)
    teeth = 6
    for k in range(teeth):
        x0 = -W / 2 + W * k / teeth; x1 = x0 + W / teeth
        b.face([(x0, -D / 2, H), (x1, -D / 2, H), (x1, -D / 2, H + 2.5)], wall)
        b.face([(x0, D / 2, H), (x1, D / 2, H + 2.5), (x1, D / 2, H)], wall)
        b.face([(x0, -D / 2, H), (x0, D / 2, H), (x1, D / 2, H + 2.5), (x1, -D / 2, H + 2.5)], roofm)
        b.face([(x1, -D / 2, H + 2.5), (x1, D / 2, H + 2.5), (x1, D / 2, H), (x1, -D / 2, H)], glass)
    for k in range(3):
        x = -W / 2 + 8 + k * 14
        b.face([(x - 2.5, -D / 2 - 0.02, 0), (x + 2.5, -D / 2 - 0.02, 0), (x + 2.5, -D / 2 - 0.02, 5.0), (x - 2.5, -D / 2 - 0.02, 5.0)], door)
    b.face([(-W / 2, -D / 2 - 0.02, 6.5), (W / 2, -D / 2 - 0.02, 6.5), (W / 2, -D / 2 - 0.02, 7.6), (-W / 2, -D / 2 - 0.02, 7.6)], glass)
    export("nave", [b.finish()])


pits_bay()
pits_end("bcn_pits_end_a", -1)
pits_end("bcn_pits_end_b", +1)
tower()
masia()
nave()
