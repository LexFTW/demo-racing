"""
Red Bull Ring (Spielberg) scenery for the game, built procedurally in Blender (bpy):

- austria_pits_bay / _end_a / _end_b : the pit building on the infield of the main straight: navy garages,
                 a white band with a red stripe, two floors of dark glass leaning out towards the track and a
                 thin white canopy curving up over the pit lane; taller white towers at the ends.
- styrian_house  : a Styrian farmhouse: white ground floor, timber upper floor with a long balcony and red
                 geraniums, a broad dark roof with deep overhangs and half-hipped gables.
- styrian_barn   : timber barn on a white stone base.
- hay_hut        : a Heustadl, the little timber hay hut of the Alpine meadows.
- steel_bull     : the giant steel bull sculpture on the hillside (plain steel, no logos).

Run:  python3 make_austria.py -- <output folder>     (bpy module, Blender 4.x / 5.x)
Units: metres, Z up in Blender (exported +Y up). Front (towards the track / the street) is -Y in Blender.
Walls go 2 m below ground so the building never floats on a slope (the game sinks it by that much).
"""
import bpy, bmesh, math, os, sys
from mathutils import Vector, Matrix

OUT = sys.argv[sys.argv.index("--") + 1] if "--" in sys.argv else "/tmp/austria_props"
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
FRONT, BACK = -9.0, 10.0     # garage front (track side) and paddock wall


def pits_mats():
    return (material("RbrWhite", (0.92, 0.93, 0.94), 0.4, 0.1),
            material("RbrDoor", (0.18, 0.20, 0.26), 0.5, 0.3),
            material("RbrFrame", (0.10, 0.11, 0.13), 0.5, 0.4),
            material("RbrGlass", (0.07, 0.10, 0.16), 0.06, 0.6),
            material("RbrNavy", (0.09, 0.13, 0.28), 0.5, 0.2),
            material("RbrRoof", (0.80, 0.82, 0.85), 0.35, 0.5),
            CONCRETE(),
            material("RbrRed", (0.78, 0.08, 0.12), 0.5, 0.1))


def pits_core(b, x0, x1, m):
    """Garages at track level in navy, a band of white, two floors of dark glass leaning out towards the
    track, and a thin white canopy curving up over the pit lane."""
    white, door, frame, glass, navy, roof, concrete, red = m
    w = x1 - x0
    b.face([(x0, FRONT, -2), (x1, FRONT, -2), (x1, FRONT, 0), (x0, FRONT, 0)], concrete)
    doors = max(1, round(w / 6.0)); dw = w / doors
    for k in range(doors):
        a = x0 + k * dw
        for xa, xb in ((a, a + 0.45), (a + dw - 0.45, a + dw)):
            b.face([(xa, FRONT, 0), (xb, FRONT, 0), (xb, FRONT, 5.0), (xa, FRONT, 5.0)], navy)
        b.face([(a + 0.45, FRONT + 0.3, 0), (a + dw - 0.45, FRONT + 0.3, 0), (a + dw - 0.45, FRONT + 0.3, 4.3), (a + 0.45, FRONT + 0.3, 4.3)], door)
        b.face([(a + 0.45, FRONT, 4.3), (a + dw - 0.45, FRONT, 4.3), (a + dw - 0.45, FRONT, 5.0), (a + 0.45, FRONT, 5.0)], navy)
        for xx in (a + 0.45, a + dw - 0.45):
            b.face([(xx, FRONT, 0), (xx, FRONT + 0.3, 0), (xx, FRONT + 0.3, 4.3), (xx, FRONT, 4.3)], frame)
    # white band with a red stripe
    b.box(((x0 + x1) / 2, FRONT - 0.3, 5.5), (w, 0.9, 1.0), white)
    b.box(((x0 + x1) / 2, FRONT - 0.77, 5.25), (w, 0.04, 0.22), red)
    # two glazed floors, the facade leaning out 1.2 m towards the track at the top
    lean = 1.2
    b.face([(x0, FRONT, 6.0), (x1, FRONT, 6.0), (x1, FRONT - lean, 13.0), (x0, FRONT - lean, 13.0)], glass)
    n = max(2, round(w / 3.0))
    for k in range(n + 1):
        x = x0 + w * k / n
        b.loft([(x - 0.08, FRONT - 0.05, 6.0), (x + 0.08, FRONT - 0.05, 6.0), (x + 0.08, FRONT + 0.15, 6.0), (x - 0.08, FRONT + 0.15, 6.0)],
               [(x - 0.08, FRONT - lean - 0.05, 13.0), (x + 0.08, FRONT - lean - 0.05, 13.0), (x + 0.08, FRONT - lean + 0.15, 13.0), (x - 0.08, FRONT - lean + 0.15, 13.0)], frame)
    b.box(((x0 + x1) / 2, FRONT - lean * 0.5, 9.5), (w, 0.25, 0.25), frame)    # slab line between the floors
    # canopy: a thin white wing curving up over the pit lane
    prof = []
    for k in range(9):
        t = k / 8
        y = BACK - (BACK - (FRONT - 7.0)) * t
        z = 13.4 + 1.6 * t * t
        prof.append((y, z))
    for (ya, za), (yb, zb) in zip(prof, prof[1:]):
        b.quad2([(x0, ya, za), (x1, ya, za), (x1, yb, zb), (x0, yb, zb)], roof)
    b.box(((x0 + x1) / 2, FRONT - 7.0, 15.0), (w, 0.35, 0.5), white)
    # paddock side
    b.face([(x1, BACK, -2), (x0, BACK, -2), (x0, BACK, 13.4), (x1, BACK, 13.4)], white)
    for z in (1.5, 7.0, 10.3):
        b.face([(x1, BACK + 0.02, z), (x0, BACK + 0.02, z), (x0, BACK + 0.02, z + 2.0), (x1, BACK + 0.02, z + 2.0)], glass)
    # roof deck between the facade top and the canopy
    b.face([(x0, FRONT - lean, 13.0), (x1, FRONT - lean, 13.0), (x1, BACK, 13.4), (x0, BACK, 13.4)], white)


def pits_bay():
    reset()
    b = Builder("RbrPits")
    pits_core(b, -BAY / 2, BAY / 2, pits_mats())
    export("austria_pits_bay", [b.finish()])


def pits_end(name, side):
    """End of the building: a white tower one storey taller, with a slot of glass, closing the bays."""
    reset()
    m = pits_mats()
    b = Builder("RbrPitsEnd")
    pits_core(b, -BAY / 2, BAY / 2, m)
    white, glass, red = m[0], m[3], m[7]
    cx = side * (BAY / 2 - 3.5)
    b.box((cx, 0.5, 7.5), (7.0, BACK - FRONT + 1, 19.0), white)
    b.face([(cx - 1.2, FRONT - 0.02, 1.0), (cx + 1.2, FRONT - 0.02, 1.0), (cx + 1.2, FRONT - 0.02, 16.0), (cx - 1.2, FRONT - 0.02, 16.0)], glass)
    b.box((cx, FRONT - 0.03, 16.6), (7.0, 0.06, 0.5), red)
    export(name, [b.finish()])


# ---------------------------------------------------------------- Styrian farms

def styrian_house():
    """Styrian farmhouse: white rendered ground floor, timber upper floor with a long balcony and red
    geraniums, a wide dark roof with deep overhangs and a little half-hip at the gables."""
    reset()
    render = material("StyrRender", (0.93, 0.91, 0.86), 0.85)
    timber = material("StyrTimber", (0.42, 0.26, 0.14), 0.8)
    dark = material("StyrDarkTimber", (0.30, 0.18, 0.10), 0.8)
    roof = material("StyrRoof", (0.30, 0.20, 0.17), 0.7)
    window = material("StyrWindow", (0.10, 0.12, 0.15), 0.2, 0.3)
    frame = material("StyrFrame", (0.96, 0.95, 0.92), 0.5)
    flowers = material("StyrGeranium", (0.82, 0.10, 0.12), 0.7)
    b = Builder("StyrianHouse")
    W, D, H1, H2 = 12.0, 9.0, 3.2, 6.2
    b.box((0, 0, (H1 - 2) / 2), (W, D, H1 + 2), render)
    b.box((0, 0, (H1 + H2) / 2), (W, D, H2 - H1), timber)
    pitch = math.radians(32)
    R = D / 2 * math.tan(pitch); o = 1.4
    for sx in (-1, 1):
        x = sx * W / 2
        pts = [(x, -D / 2, H2), (x, D / 2, H2), (x, 0, H2 + R)]
        b.face(pts if sx > 0 else list(reversed(pts)), timber)
    for sy in (-1, 1):
        y0 = sy * (D / 2 + o); z0 = H2 - o * math.tan(pitch)
        b.quad2([(-W / 2 - o, y0, z0), (W / 2 + o, y0, z0), (W / 2 + o, 0, H2 + R), (-W / 2 - o, 0, H2 + R)], roof)
    for sx in (-1, 1):   # half-hips at the gable tops
        x = sx * (W / 2 + o)
        b.quad2([(x, -D * 0.22, H2 + R * 0.56), (x, D * 0.22, H2 + R * 0.56), (x - sx * 1.4, 0.0, H2 + R), (x - sx * 1.4, 0.0, H2 + R)], roof)
    # windows on both floors, the long balcony on the front (-Y)
    for sy in (-1, 1):
        y = sy * (D / 2 + 0.02)
        for k in range(4):
            x = -W / 2 + W * (k + 0.5) / 4
            for z in (1.0, H1 + 0.7):
                b.box((x, y, z + 0.65), (1.1, 0.08, 1.3), frame)
                b.box((x, y + sy * 0.03, z + 0.65), (0.85, 0.08, 1.05), window)
    b.box((0, -D / 2 - 0.65, H1 + 0.1), (W + 0.4, 1.3, 0.18), dark)
    b.box((0, -D / 2 - 1.25, H1 + 0.6), (W + 0.4, 0.1, 0.9), dark)
    b.box((0, -D / 2 - 1.35, H1 + 1.15), (W + 0.2, 0.3, 0.3), flowers)
    b.box((W / 2 - 2.0, 1.8, H2 + R * 0.7), (0.8, 0.8, R * 0.8 + 1.2), render)   # chimney
    export("styrian_house", [b.finish()])


def styrian_barn():
    """Timber barn on a white stone base, big doors and a hay ramp, the same broad dark roof."""
    reset()
    base = material("BarnBase", (0.86, 0.84, 0.79), 0.9)
    timber = material("BarnBoards", (0.48, 0.32, 0.18), 0.85)
    roof = material("BarnRoof", (0.32, 0.22, 0.18), 0.7)
    door = material("BarnDoors", (0.30, 0.19, 0.11), 0.85)
    b = Builder("StyrianBarn")
    W, D, H1, H2 = 18.0, 10.0, 2.6, 7.0
    b.box((0, 0, (H1 - 2) / 2), (W, D, H1 + 2), base)
    b.box((0, 0, (H1 + H2) / 2), (W, D, H2 - H1), timber)
    pitch = math.radians(35); R = D / 2 * math.tan(pitch); o = 1.2
    for sx in (-1, 1):
        x = sx * W / 2
        pts = [(x, -D / 2, H2), (x, D / 2, H2), (x, 0, H2 + R)]
        b.face(pts if sx > 0 else list(reversed(pts)), timber)
    for sy in (-1, 1):
        y0 = sy * (D / 2 + o); z0 = H2 - o * math.tan(pitch)
        b.quad2([(-W / 2 - o, y0, z0), (W / 2 + o, y0, z0), (W / 2 + o, 0, H2 + R), (-W / 2 - o, 0, H2 + R)], roof)
    for x in (-4.5, 4.5):
        b.box((x, -D / 2 - 0.08, 1.9), (3.6, 0.12, 3.8), door)
    b.box((0, -D / 2 - 0.08, H1 + 2.0), (3.2, 0.12, 2.8), door)
    export("styrian_barn", [b.finish()])


def hay_hut():
    """A Heustadl: the little open timber hay hut dotted over Alpine meadows."""
    reset()
    timber = material("HutBoards", (0.45, 0.31, 0.19), 0.9)
    roof = material("HutShingles", (0.34, 0.27, 0.22), 0.85)
    b = Builder("HayHut")
    W, D, H = 5.0, 4.0, 2.6
    b.box((0, 0, (H - 1) / 2), (W, D, H + 1), timber)
    pitch = math.radians(40); R = D / 2 * math.tan(pitch); o = 0.5
    for sx in (-1, 1):
        x = sx * W / 2
        pts = [(x, -D / 2, H), (x, D / 2, H), (x, 0, H + R)]
        b.face(pts if sx > 0 else list(reversed(pts)), timber)
    for sy in (-1, 1):
        y0 = sy * (D / 2 + o); z0 = H - o * math.tan(pitch)
        b.quad2([(-W / 2 - o, y0, z0), (W / 2 + o, y0, z0), (W / 2 + o, 0, H + R), (-W / 2 - o, 0, H + R)], roof)
    export("hay_hut", [b.finish()])


def steel_bull():
    """The big steel bull sculpture on the hillside: faceted plates on a stone plinth (no logos)."""
    reset()
    steel = material("BullSteel", (0.55, 0.56, 0.58), 0.3, 0.9)
    dark = material("BullDark", (0.22, 0.23, 0.25), 0.4, 0.8)
    stone = material("BullPlinth", (0.55, 0.54, 0.51), 0.9)
    b = Builder("SteelBull")
    b.box((0, 0, -0.5), (16, 6, 3), stone)
    rot = lambda ax, deg: Matrix.Rotation(math.radians(deg), 3, ax)
    # body: a heavy faceted torso, the shoulders high (it charges towards -X with the head down)
    b.loft([(-5, -2.2, 4.0), (4, -1.8, 4.2), (4, 1.8, 4.2), (-5, 2.2, 4.0)],
           [(-5.5, -1.8, 9.2), (4.5, -1.3, 7.6), (4.5, 1.3, 7.6), (-5.5, 1.8, 9.2)], steel)
    b.face([(-5.5, -1.8, 9.2), (-5.5, 1.8, 9.2), (4.5, 1.3, 7.6), (4.5, -1.3, 7.6)], steel)
    b.face([(-5, -2.2, 4.0), (-5, 2.2, 4.0), (-5.5, 1.8, 9.2), (-5.5, -1.8, 9.2)], steel)
    b.face([(4, -1.8, 4.2), (4.5, -1.3, 7.6), (4.5, 1.3, 7.6), (4, 1.8, 4.2)], steel)
    b.face([(-5, -2.2, 4.0), (4, -1.8, 4.2), (4, 1.8, 4.2), (-5, 2.2, 4.0)], dark)
    # legs: front pair braced forward, hind pair pushing back
    for x, lean in ((-4.0, -12), (-3.0, -18), (3.0, 14), (3.7, 20)):
        for y in (-1.3, 1.3):
            b.box((x, y, 2.0), (1.0, 0.9, 4.6), dark, rot=rot('Y', lean))
    # head low between the shoulders, horns forward and up
    b.box((-7.0, 0, 5.4), (2.8, 2.2, 2.4), steel, rot=rot('Y', 25))
    b.box((-8.4, 0, 4.6), (1.4, 1.6, 1.4), dark, rot=rot('Y', 25))
    for y in (-1, 1):
        b.box((-7.3, y * 1.6, 6.6), (0.5, 1.6, 0.5), steel, rot=rot('X', y * 20))
        b.box((-7.6, y * 2.35, 7.5), (0.38, 0.38, 1.5), steel, rot=rot('Y', -25))
    # tail swishing up
    b.box((5.0, 0, 8.4), (0.4, 0.4, 3.0), dark, rot=rot('Y', 30))
    export("steel_bull", [b.finish()])


pits_bay()
pits_end("austria_pits_end_a", -1)
pits_end("austria_pits_end_b", +1)
styrian_house()
styrian_barn()
hay_hut()
steel_bull()
