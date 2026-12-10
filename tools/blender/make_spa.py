"""
Circuit de Spa-Francorchamps scenery for the game, built procedurally in Blender (bpy):

- spa_pits_bay / spa_pits_end_a / spa_pits_end_b : the pit building on the infield of the start straight
                 (2007): grey cladding, garages at track level, a glazed first floor behind slim red fins and a
                 thin flat roof over the pit lane, stair towers at the ends.
- ardennes_house : a house of the Ardennes villages (Francorchamps, Stavelot): whitewashed walls on a grey
                 stone plinth, a steep blue-grey slate roof with a chimney, dark windows in white frames.
- ardennes_barn  : a long stone farm building with a slate roof and big timber doors.

Run:  python make_spa.py -- <output folder>     (bpy module, Blender 4.x / 5.x)
Units: metres, Z up in Blender (exported +Y up). Front (towards the track / the street) is -Y in Blender.
Walls go 2 m below ground so the building never floats on a slope (the game sinks it by that much).
"""
import bpy, bmesh, math, os, sys
from mathutils import Vector, Matrix

OUT = sys.argv[sys.argv.index("--") + 1] if "--" in sys.argv else "/tmp/spa_props"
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
    return (material("SpaCladding", (0.78, 0.80, 0.82), 0.45, 0.2),
            material("SpaDoor", (0.30, 0.33, 0.37), 0.5, 0.3),
            material("SpaFrame", (0.12, 0.13, 0.15), 0.5, 0.4),
            GLASS(),
            material("SpaFin", (0.62, 0.10, 0.12), 0.5, 0.2),
            material("SpaRoof", (0.88, 0.89, 0.90), 0.4, 0.3),
            CONCRETE())


def pits_bay():
    reset()
    b = Builder("SpaPits")
    pits_core(b, -BAY / 2, BAY / 2, pits_mats())
    export("spa_pits_bay", [b.finish()])


def pits_end(name, side):
    """End of the building: a stair tower in white with a vertical strip of glass, closing the bays.
    `side` = +1: the tower is on the piece's +X half; -1: on its -X half."""
    reset()
    m = pits_mats()
    b = Builder("SpaPitsEnd")
    pits_core(b, -BAY / 2, BAY / 2, m)
    white, glass = m[0], m[3]
    # tower on one half, a little taller, closing the end of the building
    cx = side * (BAY / 2 - 3.0)
    b.box((cx, 0, 5.5), (6.0, BACK - FRONT, 15.0), white)
    b.face([(cx - 1.8, FRONT - 0.02, 1.0), (cx + 1.8, FRONT - 0.02, 1.0), (cx + 1.8, FRONT - 0.02, 12.5), (cx - 1.8, FRONT - 0.02, 12.5)], glass)
    export(name, [b.finish()])




# ---------------------------------------------------------------- Ardennes village

def gable_house(b, W, D, H, pitch, wall, roof, stone, window, frame, door=None, skip=None):
    """Walls from z=-2 (buried) to H, a stone plinth band, gable roof along X with overhangs."""
    b.box((0, 0, (H - 2) / 2), (W, D, H + 2), wall)
    b.box((0, 0, -0.7), (W + 0.1, D + 0.1, 2.6), stone)
    R = D / 2 * math.tan(math.radians(pitch))
    o = 0.45
    # gable ends
    for sx in (-1, 1):
        x = sx * W / 2
        pts = [(x, -D / 2, H), (x, D / 2, H), (x, 0, H + R)]
        b.face(pts if sx > 0 else list(reversed(pts)), wall)
    # roof planes
    for sy in (-1, 1):
        y0 = sy * (D / 2 + o); z0 = H - o * math.tan(math.radians(pitch))
        b.quad2([(-W / 2 - o, y0, z0), (W / 2 + o, y0, z0), (W / 2 + o, 0, H + R), (-W / 2 - o, 0, H + R)], roof)
    # windows on the long faces, two rows
    n = max(2, int(W / 3.0))
    for sy in (-1, 1):
        y = sy * (D / 2 + 0.02)
        for k in range(n):
            x = -W / 2 + W * (k + 0.5) / n
            for z in (1.0, H - 1.6):
                if skip and skip(x, z, sy):
                    continue
                if door and sy < 0 and k == n // 2 and z == 1.0:
                    b.box((x, y, 1.05), (1.1, 0.08, 2.1), door)
                    continue
                b.box((x, y, z + 0.6), (1.1, 0.08, 1.4), frame)
                b.box((x, y + sy * 0.03, z + 0.6), (0.85, 0.08, 1.15), window)
    return R


def ardennes_house():
    reset()
    wall = material("HouseWhite", (0.90, 0.89, 0.85), 0.8)
    stone = material("HouseStone", (0.45, 0.44, 0.42), 0.9)
    roof = material("HouseSlate", (0.22, 0.25, 0.30), 0.6)
    window = material("HouseWindow", (0.10, 0.12, 0.15), 0.2, 0.3)
    frame = material("HouseFrame", (0.95, 0.95, 0.94), 0.5)
    door = material("HouseDoor", (0.35, 0.18, 0.10), 0.7)
    b = Builder("ArdennesHouse")
    W, D, H = 10.0, 8.0, 5.6
    R = gable_house(b, W, D, H, 48, wall, roof, stone, window, frame, door)
    b.box((W / 2 - 1.6, 1.2, H + R * 0.75), (0.8, 0.8, R * 0.9 + 1.0), stone)   # chimney
    export("ardennes_house", [b.finish()])


def ardennes_barn():
    reset()
    wall = material("BarnStone", (0.55, 0.52, 0.47), 0.9)
    stone = material("BarnPlinth", (0.40, 0.39, 0.37), 0.9)
    roof = material("BarnSlate", (0.24, 0.26, 0.30), 0.6)
    window = material("BarnWindow", (0.12, 0.13, 0.15), 0.3, 0.2)
    frame = material("BarnFrame", (0.86, 0.85, 0.82), 0.6)
    timber = material("BarnTimber", (0.38, 0.24, 0.14), 0.8)
    b = Builder("ArdennesBarn")
    W, D, H = 18.0, 9.0, 4.8
    gable_house(b, W, D, H, 42, wall, roof, stone, window, frame, skip=lambda x, z, sy: sy < 0 and z < 2 and min(abs(x - 4), abs(x + 4)) < 2.6)
    for x in (-4.0, 4.0):
        b.box((x, -D / 2 - 0.16, 1.6), (3.6, 0.12, 4.0), timber)
    export("ardennes_barn", [b.finish()])


pits_bay()
pits_end("spa_pits_end_a", -1)
pits_end("spa_pits_end_b", +1)
ardennes_house()
ardennes_barn()
