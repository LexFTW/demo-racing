"""
Albert Park (Melbourne) scenery for the game, built procedurally in Blender (bpy):

- melbourne_pits_bay / _end_a / _end_b : the pit building on the lake side of the start straight: white
                 garages with grey doors, a long glazed hospitality floor behind a band of slim blue-grey fins,
                 a roof terrace, and a thin white canopy over the pit lane that lifts at its edge; glazed stair
                 towers at the ends.
- gum_tree      : a eucalyptus: a pale, forking trunk and loose clumps of grey-green leaves.
- canary_palm   : the Canary Island date palms of Lakeside Drive: a thick trunk and a round crown of fronds.
- terrace_row   : a row of four Victorian terrace houses of Middle Park and Albert Park: brick fronts, white
                 cast-iron lace verandas, corrugated roofs and parapets.
- cbd_tower_a/b/c/d : the towers of the Melbourne CBD and Southbank on the skyline (glass, banded, stepped).
- eureka_tower  : the tall Southbank tower with the gold glass crown (an original simple form, no logo).
- boathouse     : a white timber rowing boathouse on the lake shore, with a jetty.

Run:  python3 make_melbourne.py -- <output folder>     (bpy module, Blender 4.x / 5.x)
Units: metres, Z up in Blender (exported +Y up). Front (towards the track / the street) is -Y in Blender.
Walls go 2 m below ground so the building never floats on a slope (the game sinks it by that much).
"""
import bpy, bmesh, math, os, sys, random
from mathutils import Vector, Matrix

OUT = sys.argv[sys.argv.index("--") + 1] if "--" in sys.argv else "/tmp/melbourne_props"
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



# ---------------------------------------------------------------- pit building

BAY = 12.0
FRONT, BACK = -9.0, 9.0


def pits_mats():
    return dict(
        white=material("MelbWhite", (0.93, 0.94, 0.95), 0.4, 0.1),
        door=material("MelbDoor", (0.36, 0.39, 0.43), 0.5, 0.3),
        frame=material("MelbFrame", (0.13, 0.15, 0.18), 0.5, 0.4),
        glass=material("MelbGlass", (0.10, 0.18, 0.24), 0.08, 0.5),
        fin=material("MelbFin", (0.30, 0.42, 0.55), 0.5, 0.3),
        rail=material("MelbRail", (0.72, 0.82, 0.86), 0.05, 0.2, alpha=0.35),
        concrete=material("MelbConcrete", (0.70, 0.70, 0.68), 0.9),
        inner=material("MelbInner", (0.62, 0.64, 0.67), 0.6),
    )


def pits_core(b, x0, x1, m):
    w = x1 - x0
    b.face([(x0, FRONT, -2), (x1, FRONT, -2), (x1, FRONT, 0), (x0, FRONT, 0)], m["concrete"])
    doors = max(1, round(w / 6.0)); dw = w / doors
    for k in range(doors):
        a = x0 + k * dw
        b.face([(a, FRONT, 0), (a + 0.45, FRONT, 0), (a + 0.45, FRONT, 5.0), (a, FRONT, 5.0)], m["white"])
        b.face([(a + dw - 0.45, FRONT, 0), (a + dw, FRONT, 0), (a + dw, FRONT, 5.0), (a + dw - 0.45, FRONT, 5.0)], m["white"])
        b.face([(a + 0.45, FRONT + 0.3, 0), (a + dw - 0.45, FRONT + 0.3, 0), (a + dw - 0.45, FRONT + 0.3, 3.9), (a + 0.45, FRONT + 0.3, 3.9)], m["door"])
        b.face([(a + 0.45, FRONT + 0.3, 3.9), (a + dw - 0.45, FRONT + 0.3, 3.9), (a + dw - 0.45, FRONT + 0.3, 4.3), (a + 0.45, FRONT + 0.3, 4.3)], m["inner"])
        b.face([(a + 0.45, FRONT, 4.3), (a + dw - 0.45, FRONT, 4.3), (a + dw - 0.45, FRONT, 5.0), (a + 0.45, FRONT, 5.0)], m["white"])
        for xx in (a + 0.45, a + dw - 0.45):
            b.face([(xx, FRONT, 0), (xx, FRONT + 0.3, 0), (xx, FRONT + 0.3, 4.3), (xx, FRONT, 4.3)], m["frame"])
    # hospitality floor: glass set back behind slim fins, a balcony with a glass rail
    b.box(((x0 + x1) / 2, FRONT - 0.5, 5.2), (w, 1.6, 0.4), m["white"])
    b.face([(x0, FRONT + 1.0, 5.4), (x1, FRONT + 1.0, 5.4), (x1, FRONT + 1.0, 9.0), (x0, FRONT + 1.0, 9.0)], m["glass"])
    b.face([(x0, FRONT - 1.25, 5.4), (x1, FRONT - 1.25, 5.4), (x1, FRONT - 1.25, 6.4), (x0, FRONT - 1.25, 6.4)], m["rail"])
    n = max(2, round(w / 1.2))
    for k in range(n):
        x = x0 + w * (k + 0.5) / n
        b.box((x, FRONT + 0.5, 7.2), (0.14, 0.7, 3.6), m["fin"])
    # roof slab and the canopy over the pit lane, lifting at its edge
    b.box(((x0 + x1) / 2, 0, 9.3), (w, BACK - FRONT, 0.4), m["white"])
    prof = [(FRONT + 1.0, 9.5), (FRONT - 2.0, 9.9), (FRONT - 4.5, 10.6), (FRONT - 6.0, 11.3)]
    for (ya, za), (yb, zb) in zip(prof, prof[1:]):
        b.quad2([(x0, ya, za), (x1, ya, za), (x1, yb, zb), (x0, yb, zb)], m["white"])
    b.face([(x0, FRONT - 6.0, 11.0), (x1, FRONT - 6.0, 11.0), (x1, FRONT - 6.0, 11.35), (x0, FRONT - 6.0, 11.35)], m["fin"])
    # roof terrace rail
    b.face([(x0, FRONT + 1.6, 9.5), (x1, FRONT + 1.6, 9.5), (x1, FRONT + 1.6, 10.5), (x0, FRONT + 1.6, 10.5)], m["rail"])
    # paddock side
    b.face([(x1, BACK, -2), (x0, BACK, -2), (x0, BACK, 9.3), (x1, BACK, 9.3)], m["white"])
    for z in (1.4, 6.0):
        b.face([(x1, BACK + 0.02, z), (x0, BACK + 0.02, z), (x0, BACK + 0.02, z + 2.2), (x1, BACK + 0.02, z + 2.2)], m["glass"])


def pits_bay():
    reset()
    b = Builder("MelbournePits")
    pits_core(b, -BAY / 2, BAY / 2, pits_mats())
    export("melbourne_pits_bay", [b.finish()])


def pits_end(name, side):
    """End of the building: a glazed stair tower framed in white, a little taller."""
    reset()
    m = pits_mats()
    b = Builder("MelbournePitsEnd")
    pits_core(b, -BAY / 2, BAY / 2, m)
    cx = side * (BAY / 2 - 3.0)
    b.box((cx, 0, 5.5), (6.0, BACK - FRONT, 15.0), m["white"])
    b.face([(cx - 2.2, FRONT - 0.02, 0.8), (cx + 2.2, FRONT - 0.02, 0.8), (cx + 2.2, FRONT - 0.02, 12.6), (cx - 2.2, FRONT - 0.02, 12.6)], m["glass"])
    for z in (4.2, 8.4):
        b.box((cx, FRONT - 0.06, z), (4.6, 0.1, 0.25), m["fin"])
    export(name, [b.finish()])


# ---------------------------------------------------------------- park

def gum_tree():
    """Eucalyptus: a pale trunk forking into a few limbs, loose grey-green clumps at the limb ends."""
    reset()
    random.seed(7)
    b = Builder("GumTree")
    bark = material("GumBark", (0.86, 0.82, 0.74), 0.85)
    leaf = material("GumLeaf", (0.42, 0.52, 0.38), 0.85)
    leaf2 = material("GumLeafDark", (0.33, 0.43, 0.31), 0.85)
    b.ring(-0.5, 5.5, 0.45, 0.32, bark, seg=7)
    ends = []
    for k, (ang, lean, length) in enumerate([(0.3, 0.55, 6.5), (2.4, 0.5, 6.0), (4.3, 0.45, 5.5), (1.4, 0.2, 5.0)]):
        d = Vector((math.cos(ang) * lean, math.sin(ang) * lean, 1.0)).normalized()
        a = Vector((0, 0, 5.3)); e = a + d * length
        # limb as a tapered box along d
        mid = (a + e) / 2
        rot = d.to_track_quat('Z', 'Y').to_matrix()
        b.box(mid, (0.38, 0.38, length), bark, rot=rot)
        ends.append(e)
    for k, e in enumerate(ends):
        for j in range(3):
            c = e + Vector((random.uniform(-1.6, 1.6), random.uniform(-1.6, 1.6), random.uniform(-0.6, 1.0)))
            r = random.uniform(1.6, 2.4)
            b.ring(c.z - r * 0.55, c.z + r * 0.55, r, r * 0.75, leaf if (k + j) % 2 else leaf2, seg=7, cx=c.x, cy=c.y, cap_top=True)
            b.ring(c.z - r * 0.9, c.z - r * 0.55, r * 0.55, r, leaf if (k + j) % 2 else leaf2, seg=7, cx=c.x, cy=c.y)
    export("gum_tree", [b.finish()])


def canary_palm():
    reset()
    b = Builder("CanaryPalm")
    trunk = material("PalmTrunk", (0.45, 0.36, 0.26), 0.9)
    frond = material("PalmFrond", (0.30, 0.48, 0.24), 0.8)
    b.ring(-0.5, 7.5, 0.55, 0.5, trunk, seg=8)
    b.ring(7.5, 8.3, 0.5, 0.75, trunk, seg=8, cap_top=True)
    for k in range(16):
        ang = 2 * math.pi * k / 16
        droop = 0.25 + 0.5 * (k % 2)
        d = Vector((math.cos(ang), math.sin(ang), 0))
        side = Vector((-d.y, d.x, 0)) * 0.55
        base = Vector((0, 0, 8.1))
        mid = base + d * 2.6 + Vector((0, 0, 1.0 - droop))
        tip = base + d * 4.8 + Vector((0, 0, -0.6 - droop * 2))
        b.quad2([base - side * 0.3, base + side * 0.3, mid + side, mid - side], frond)
        b.quad2([mid - side, mid + side, tip + side * 0.2, tip - side * 0.2], frond)
    export("canary_palm", [b.finish()])


def terrace_row():
    """Four Victorian terraces: brick fronts, white cast-iron lace verandas, parapets over corrugated roofs."""
    reset()
    b = Builder("TerraceRow")
    bricks = [material("TerraceBrickA", (0.62, 0.36, 0.28), 0.9), material("TerraceRender", (0.88, 0.84, 0.74), 0.85),
              material("TerraceBrickB", (0.55, 0.40, 0.33), 0.9), material("TerraceCream", (0.92, 0.88, 0.80), 0.85)]
    roof = material("TerraceRoof", (0.58, 0.60, 0.62), 0.5, 0.6)
    lace = material("TerraceLace", (0.95, 0.95, 0.93), 0.6)
    door = material("TerraceDoor", (0.18, 0.28, 0.22), 0.6)
    glass = material("TerraceGlass", (0.12, 0.16, 0.20), 0.1, 0.5)
    W, D, H = 6.0, 12.0, 6.0
    for k in range(4):
        x0 = -12 + k * W
        wall = bricks[k % 4]
        b.box((x0 + W / 2, 0, (H - 2) / 2), (W - 0.05, D, H + 2), wall)
        # parapet with a little pediment
        b.box((x0 + W / 2, -D / 2 + 0.15, H + 0.6), (W, 0.3, 1.2), wall)
        b.box((x0 + W / 2, -D / 2 + 0.15, H + 1.35), (1.6, 0.3, 0.4), wall)
        # skillion corrugated roof behind the parapet
        b.quad2([(x0, -D / 2 + 0.3, H + 0.9), (x0 + W, -D / 2 + 0.3, H + 0.9), (x0 + W, D / 2, H - 0.2), (x0, D / 2, H - 0.2)], roof)
        # front: door and a tall window, upstairs two windows
        b.face([(x0 + 0.8, -D / 2 - 0.02, 0), (x0 + 1.9, -D / 2 - 0.02, 0), (x0 + 1.9, -D / 2 - 0.02, 2.4), (x0 + 0.8, -D / 2 - 0.02, 2.4)], door)
        b.face([(x0 + 2.8, -D / 2 - 0.02, 0.8), (x0 + 5.0, -D / 2 - 0.02, 0.8), (x0 + 5.0, -D / 2 - 0.02, 2.6), (x0 + 2.8, -D / 2 - 0.02, 2.6)], glass)
        for wx in (x0 + 1.0, x0 + 3.6):
            b.face([(wx, -D / 2 - 0.02, 3.6), (wx + 1.4, -D / 2 - 0.02, 3.6), (wx + 1.4, -D / 2 - 0.02, 5.3), (wx, -D / 2 - 0.02, 5.3)], glass)
        # veranda: roof, posts, lace frieze and balcony rail
        b.box((x0 + W / 2, -D / 2 - 1.1, 3.05), (W, 2.2, 0.15), roof)
        for px in (x0 + 0.15, x0 + W - 0.15):
            b.box((px, -D / 2 - 2.1, 1.5), (0.12, 0.12, 3.0), lace)
        b.face([(x0, -D / 2 - 2.18, 2.55), (x0 + W, -D / 2 - 2.18, 2.55), (x0 + W, -D / 2 - 2.18, 2.95), (x0, -D / 2 - 2.18, 2.95)], lace)
        b.face([(x0, -D / 2 - 2.18, 3.15), (x0 + W, -D / 2 - 2.18, 3.15), (x0 + W, -D / 2 - 2.18, 4.0), (x0, -D / 2 - 2.18, 4.0)], lace)
    export("terrace_row", [b.finish()])


def boathouse():
    reset()
    b = Builder("Boathouse")
    white = material("BoatWhite", (0.94, 0.94, 0.92), 0.7)
    roof = material("BoatRoof", (0.20, 0.32, 0.42), 0.5, 0.4)
    timber = material("BoatJetty", (0.52, 0.42, 0.30), 0.9)
    door = material("BoatDoor", (0.30, 0.36, 0.40), 0.6)
    b.box((0, 0, 2.0), (16, 9, 8), white)
    b.quad2([(-8.4, -5.0, 6.0), (8.4, -5.0, 6.0), (8.4, 0, 8.2), (-8.4, 0, 8.2)], roof)
    b.quad2([(-8.4, 0, 8.2), (8.4, 0, 8.2), (8.4, 5.0, 6.0), (-8.4, 5.0, 6.0)], roof)
    for x in (-5, 0, 5):
        b.face([(x - 1.8, 4.52, 0), (x + 1.8, 4.52, 0), (x + 1.8, 4.52, 3.4), (x - 1.8, 4.52, 3.4)], door)
    b.box((0, 9.0, 0.2), (3.0, 9.0, 0.3), timber)
    export("boathouse", [b.finish()])


# ---------------------------------------------------------------- skyline

def tower(name, w, d, h, glass_c, band_c=None, steps=0, crown=None):
    reset()
    b = Builder(name)
    glass = material(name + "Glass", glass_c, 0.15, 0.6)
    band = material(name + "Band", band_c or (0.85, 0.86, 0.88), 0.5, 0.2)
    z = -2.0; cw, cd = w, d
    levels = [h] if steps == 0 else [h * f for f in (0.55, 0.8, 1.0)]
    for top in levels:
        b.box((0, 0, (z + top) / 2), (cw, cd, top - z), glass)
        if band_c:
            for zz in range(int(z) + 6, int(top), 8):
                b.box((0, 0, zz), (cw + 0.2, cd + 0.2, 0.6), band)
        z = top; cw *= 0.78; cd *= 0.78
    if crown:
        cm = material(name + "Crown", crown, 0.25, 0.8)
        b.box((0, 0, z + 6), (cw * 1.1, cd * 1.1, 12), cm)
        z += 12
    b.box((0, 0, z + 0.5), (cw * 0.5, cd * 0.5, 1.0), band)
    export(name, [b.finish()])


pits_bay()
pits_end("melbourne_pits_end_a", -1)
pits_end("melbourne_pits_end_b", +1)
gum_tree()
canary_palm()
terrace_row()
boathouse()
tower("cbd_tower_a", 32, 32, 160, (0.30, 0.42, 0.52), (0.80, 0.82, 0.85))
tower("cbd_tower_b", 26, 40, 120, (0.20, 0.30, 0.38))
tower("cbd_tower_c", 30, 30, 200, (0.42, 0.52, 0.60), None, steps=1)
tower("cbd_tower_d", 40, 24, 90, (0.55, 0.55, 0.52), (0.92, 0.90, 0.85))
tower("eureka_tower", 30, 30, 285, (0.16, 0.22, 0.30), None, crown=(0.85, 0.66, 0.22))
