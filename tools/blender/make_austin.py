"""
Circuit of the Americas (Austin, Texas) scenery for the game, built procedurally in Blender (bpy):

- austin_pits_bay / _end_a / _end_b : the pit building on the infield of the start straight: charcoal garage
                 doors in a silver-grey frame, two glazed floors of hospitality above (the Paddock Club),
                 a roof terrace and a thin canopy over the pit lane; glazed stair towers at the ends.
- cota_tower    : the observation tower inside the T16-T18 sweep: a slim concrete core with a glazed
                 viewing deck at the top, wrapped in the red steel "veil" of tubes that flare out at its
                 foot like a tent and gather up to the deck (an original simplified form).
- amphitheater  : the outdoor concert stage beside the tower: a white tensile shell over a stage on a
                 terraced lawn.
- live_oak      : a Texas live oak: a short, heavy trunk splitting low into a wide, flat, dark crown.
- cedar_elm     : a smaller, rounder tree of the Hill Country edges (lighter green).
- barn          : a red metal ranch barn with a gable roof, for the farmland round the circuit.

Run:  python3 make_austin.py -- <output folder>     (bpy module, Blender 4.x / 5.x)
Units: metres, Z up in Blender (exported +Y up). Front (towards the track) is -Y in Blender.
Walls go 2 m below ground so the building never floats on a slope (the game sinks it by that much).
"""
import bpy, bmesh, math, os, sys, random
from mathutils import Vector, Matrix

OUT = sys.argv[sys.argv.index("--") + 1] if "--" in sys.argv else "/tmp/austin_props"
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
FRONT, BACK = -9.0, 9.0


def pits_mats():
    return dict(
        clad=material("CotaClad", (0.74, 0.76, 0.78), 0.4, 0.5),
        white=material("CotaWhite", (0.92, 0.93, 0.94), 0.4, 0.1),
        door=material("CotaDoor", (0.17, 0.18, 0.20), 0.5, 0.3),
        frame=material("CotaFrame", (0.10, 0.11, 0.13), 0.5, 0.4),
        glass=material("CotaGlass", (0.09, 0.15, 0.21), 0.08, 0.5),
        red=material("CotaRed", (0.72, 0.08, 0.10), 0.5, 0.2),
        rail=material("CotaRail", (0.72, 0.82, 0.86), 0.05, 0.2, alpha=0.35),
        concrete=material("CotaConcrete", (0.70, 0.70, 0.68), 0.9),
        inner=material("CotaInner", (0.62, 0.64, 0.67), 0.6),
    )


def pits_core(b, x0, x1, m):
    w = x1 - x0
    b.face([(x0, FRONT, -2), (x1, FRONT, -2), (x1, FRONT, 0), (x0, FRONT, 0)], m["concrete"])
    doors = max(1, round(w / 6.0)); dw = w / doors
    for k in range(doors):
        a = x0 + k * dw
        for xa, xb in ((a, a + 0.5), (a + dw - 0.5, a + dw)):
            b.face([(xa, FRONT, 0), (xb, FRONT, 0), (xb, FRONT, 5.0), (xa, FRONT, 5.0)], m["clad"])
        b.face([(a + 0.5, FRONT + 0.3, 0), (a + dw - 0.5, FRONT + 0.3, 0), (a + dw - 0.5, FRONT + 0.3, 4.0), (a + 0.5, FRONT + 0.3, 4.0)], m["door"])
        b.face([(a + 0.5, FRONT + 0.3, 4.0), (a + dw - 0.5, FRONT + 0.3, 4.0), (a + dw - 0.5, FRONT + 0.3, 4.4), (a + 0.5, FRONT + 0.3, 4.4)], m["inner"])
        b.face([(a + 0.5, FRONT, 4.4), (a + dw - 0.5, FRONT, 4.4), (a + dw - 0.5, FRONT, 5.0), (a + 0.5, FRONT, 5.0)], m["clad"])
        for xx in (a + 0.5, a + dw - 0.5):
            b.face([(xx, FRONT, 0), (xx, FRONT + 0.3, 0), (xx, FRONT + 0.3, 4.4), (xx, FRONT, 4.4)], m["frame"])
    # a red band over the garages
    b.box(((x0 + x1) / 2, FRONT - 0.05, 5.15), (w, 0.2, 0.3), m["red"])
    # two glazed hospitality floors, the upper one stepping forward over a balcony
    for z0, z1, y in ((5.4, 9.0, FRONT + 0.8), (9.4, 13.0, FRONT - 0.6)):
        b.face([(x0, y, z0), (x1, y, z0), (x1, y, z1), (x0, y, z1)], m["glass"])
        b.box(((x0 + x1) / 2, (y + BACK) / 2, z0 - 0.2), (w, BACK - y + 1.2, 0.4), m["white"])
        b.face([(x0, y - 1.2, z0), (x1, y - 1.2, z0), (x1, y - 1.2, z0 + 1.0), (x0, y - 1.2, z0 + 1.0)], m["rail"])
        n = max(2, round(w / 3.0))
        for k in range(n + 1):
            x = x0 + w * k / n
            b.box((x, y - 0.05, (z0 + z1) / 2), (0.18, 0.18, z1 - z0), m["frame"])
    # roof slab and the canopy over the pit lane
    b.box(((x0 + x1) / 2, 0, 13.3), (w, BACK - FRONT + 2, 0.5), m["white"])
    prof = [(FRONT - 1.0, 13.5), (FRONT - 4.0, 13.9), (FRONT - 7.0, 14.6)]
    for (ya, za), (yb, zb) in zip(prof, prof[1:]):
        b.quad2([(x0, ya, za), (x1, ya, za), (x1, yb, zb), (x0, yb, zb)], m["white"])
    b.face([(x0, FRONT - 7.0, 14.3), (x1, FRONT - 7.0, 14.3), (x1, FRONT - 7.0, 14.65), (x0, FRONT - 7.0, 14.65)], m["red"])
    b.face([(x0, FRONT + 1.5, 13.55), (x1, FRONT + 1.5, 13.55), (x1, FRONT + 1.5, 14.6), (x0, FRONT + 1.5, 14.6)], m["rail"])
    # paddock side
    b.face([(x1, BACK, -2), (x0, BACK, -2), (x0, BACK, 13.3), (x1, BACK, 13.3)], m["clad"])
    for z in (1.4, 6.2, 10.2):
        b.face([(x1, BACK + 0.02, z), (x0, BACK + 0.02, z), (x0, BACK + 0.02, z + 2.2), (x1, BACK + 0.02, z + 2.2)], m["glass"])


def pits_bay():
    reset()
    b = Builder("AustinPits")
    pits_core(b, -BAY / 2, BAY / 2, pits_mats())
    export("austin_pits_bay", [b.finish()])


def pits_end(name, side):
    reset()
    m = pits_mats()
    b = Builder("AustinPitsEnd")
    pits_core(b, -BAY / 2, BAY / 2, m)
    cx = side * (BAY / 2 - 3.0)
    b.box((cx, 0, 7.5), (6.0, BACK - FRONT, 19.0), m["clad"])
    b.face([(cx - 2.2, FRONT - 0.02, 0.8), (cx + 2.2, FRONT - 0.02, 0.8), (cx + 2.2, FRONT - 0.02, 16.4), (cx - 2.2, FRONT - 0.02, 16.4)], m["glass"])
    b.box((cx, FRONT - 0.06, 16.8), (6.0, 0.12, 0.4), m["red"])
    export(name, [b.finish()])


# ---------------------------------------------------------------- the tower

def tube(b, a, e, r, m):
    """A thin square tube from a to e."""
    d = (e - a)
    rot = d.normalized().to_track_quat('Z', 'Y').to_matrix()
    b.box((a + e) / 2, (r, r, d.length + r * 0.6), m, rot=rot, skip_bottom=False)


def cota_tower():
    reset()
    b = Builder("CotaTower")
    red = material("TowerRed", (0.78, 0.07, 0.08), 0.45, 0.3)
    core = material("TowerCore", (0.82, 0.82, 0.80), 0.8)
    glass = material("TowerGlass", (0.10, 0.17, 0.24), 0.08, 0.6)
    steel = material("TowerSteel", (0.60, 0.62, 0.64), 0.35, 0.8)
    H = 70.0
    b.ring(-2.0, H, 3.4, 3.0, core, seg=12)
    # the viewing deck: a glazed drum under a roof disc, a thin floor disc
    b.ring(H - 0.6, H, 9.5, 9.5, steel, seg=24, cap_top=True)
    b.ring(H - 0.8, H - 0.6, 9.5, 3.0, steel, seg=24)
    b.ring(H, H + 4.0, 9.0, 9.0, glass, seg=24)
    b.ring(H + 4.0, H + 4.6, 10.5, 10.5, steel, seg=24, cap_top=True)
    b.ring(H + 4.6, H + 7.5, 1.5, 0.4, steel, seg=8, cap_top=True)
    # the veil: tubes that flare out at the foot like a tent and wind up to the deck
    tubes = 18
    for k in range(tubes):
        base = 2 * math.pi * k / tubes
        pts = []
        for s in range(13):
            t = s / 12
            r = 4.4 + 12.0 * (1 - t) ** 2.4
            ang = base + 0.55 * t
            z = 0.2 + (H - 1.4) * t ** 0.9
            pts.append(Vector((r * math.cos(ang), r * math.sin(ang), z)))
        for a, e in zip(pts, pts[1:]):
            tube(b, a, e, 0.45, red)
    # a few rings tying the veil together
    for z, r in ((26.0, 5.6), (46.0, 4.8)):
        b.ring(z - 0.25, z + 0.25, r, r, red, seg=18)
    export("cota_tower", [b.finish()])


def amphitheater():
    """A white tensile shell over a stage: masts, a sail of quads lifting to the front, a lawn in tiers."""
    reset()
    b = Builder("Amphitheater")
    sail = material("AmphiSail", (0.95, 0.95, 0.94), 0.7)
    mast = material("AmphiMast", (0.60, 0.62, 0.64), 0.35, 0.8)
    stage = material("AmphiStage", (0.20, 0.21, 0.23), 0.6)
    lawn = material("AmphiLawn", (0.34, 0.50, 0.24), 0.9)
    concrete = material("AmphiConcrete", (0.72, 0.71, 0.68), 0.9)
    b.box((0, 4, -0.5), (34, 14, 3.0), stage)
    b.box((0, 11.5, 4), (34, 1, 9), concrete)
    # the sail: a saddle surface over the stage, high at the front corners
    nx, ny = 8, 5
    def z(u, v):
        return 9.0 + 6.0 * abs(u) ** 1.6 - 3.0 * v + 1.5 * (1 - v)
    grid = [[Vector((u * 20, 12 - v * 18, z(u, v))) for v in [j / ny for j in range(ny + 1)]] for u in [i / nx * 2 - 1 for i in range(nx + 1)]]
    for i in range(nx):
        for j in range(ny):
            b.quad2([grid[i][j], grid[i + 1][j], grid[i + 1][j + 1], grid[i][j + 1]], sail)
    for u in (-1, 1):
        for v in (0, 1):
            p = grid[0 if u < 0 else nx][0 if v == 0 else ny]
            b.ring(-1.0, p.z, 0.4, 0.3, mast, seg=6, cx=p.x, cy=p.y)
    # terraced lawn in front of the stage (-Y)
    for k in range(6):
        y0 = -6 - k * 4.0
        top = 0.3 + k * 0.8
        b.box((0, y0 - 2, (top - 2) / 2), (40 + k * 6, 4.0, top + 2), lawn)
        b.box((0, y0 - 0.1, top + 0.1), (40 + k * 6, 0.25, 0.2), concrete)
    export("amphitheater", [b.finish()])


# ---------------------------------------------------------------- trees and ranch

def live_oak():
    reset()
    random.seed(11)
    b = Builder("LiveOak")
    bark = material("OakBark", (0.30, 0.25, 0.20), 0.9)
    leaf = material("OakLeaf", (0.20, 0.31, 0.15), 0.85)
    leaf2 = material("OakLeafLight", (0.27, 0.38, 0.19), 0.85)
    b.ring(-0.5, 2.4, 0.75, 0.6, bark, seg=8)
    for k, ang in enumerate((0.2, 1.5, 2.8, 4.1, 5.3)):
        d = Vector((math.cos(ang) * 1.6, math.sin(ang) * 1.6, 0.6)).normalized()
        a = Vector((0, 0, 2.2)); e = a + d * 6.0
        rot = d.to_track_quat('Z', 'Y').to_matrix()
        b.box((a + e) / 2, (0.45, 0.45, 6.0), bark, rot=rot)
        for j in range(3):
            c = e + Vector((random.uniform(-2.0, 2.0), random.uniform(-2.0, 2.0), random.uniform(0.6, 1.8)))
            r = random.uniform(2.6, 3.4)
            m = leaf if (k + j) % 2 else leaf2
            b.ring(c.z - r * 0.35, c.z + r * 0.30, r, r * 0.8, m, seg=8, cx=c.x, cy=c.y, cap_top=True)
            b.ring(c.z - r * 0.55, c.z - r * 0.35, r * 0.6, r, m, seg=8, cx=c.x, cy=c.y)
    export("live_oak", [b.finish()])


def cedar_elm():
    reset()
    random.seed(5)
    b = Builder("CedarElm")
    bark = material("ElmBark", (0.36, 0.30, 0.24), 0.9)
    leaf = material("ElmLeaf", (0.33, 0.45, 0.22), 0.85)
    b.ring(-0.5, 3.8, 0.35, 0.25, bark, seg=7)
    for j in range(5):
        c = Vector((random.uniform(-1.2, 1.2), random.uniform(-1.2, 1.2), random.uniform(4.8, 6.8)))
        r = random.uniform(1.6, 2.3)
        b.ring(c.z - r * 0.5, c.z + r * 0.5, r, r * 0.65, leaf, seg=7, cx=c.x, cy=c.y, cap_top=True)
        b.ring(c.z - r * 0.85, c.z - r * 0.5, r * 0.5, r, leaf, seg=7, cx=c.x, cy=c.y)
    export("cedar_elm", [b.finish()])


def barn():
    reset()
    b = Builder("Barn")
    red = material("BarnRed", (0.55, 0.12, 0.10), 0.7, 0.3)
    roof = material("BarnRoof", (0.66, 0.68, 0.70), 0.4, 0.8)
    white = material("BarnTrim", (0.92, 0.92, 0.90), 0.7)
    W, D, H = 14.0, 22.0, 5.5
    b.box((0, 0, (H - 2) / 2), (W, D, H + 2), red)
    for y in (-D / 2 - 0.01, D / 2 + 0.01):
        sgn = 1 if y > 0 else -1
        tri = [(-W / 2, y, H), (W / 2, y, H), (0, y, H + 3.5)]
        b.face(tri if sgn > 0 else list(reversed(tri)), red)
    b.quad2([(-W / 2 - 0.4, -D / 2 - 0.3, H - 0.2), (0, -D / 2 - 0.3, H + 3.5), (0, D / 2 + 0.3, H + 3.5), (-W / 2 - 0.4, D / 2 + 0.3, H - 0.2)], roof)
    b.quad2([(0, -D / 2 - 0.3, H + 3.5), (W / 2 + 0.4, -D / 2 - 0.3, H - 0.2), (W / 2 + 0.4, D / 2 + 0.3, H - 0.2), (0, D / 2 + 0.3, H + 3.5)], roof)
    b.face([(-2.4, -D / 2 - 0.03, 0), (2.4, -D / 2 - 0.03, 0), (2.4, -D / 2 - 0.03, 4.2), (-2.4, -D / 2 - 0.03, 4.2)], white)
    b.face([(-2.0, -D / 2 - 0.05, 0.2), (2.0, -D / 2 - 0.05, 0.2), (2.0, -D / 2 - 0.05, 4.0), (-2.0, -D / 2 - 0.05, 4.0)], red)
    export("barn", [b.finish()])


pits_bay()
pits_end("austin_pits_end_a", -1)
pits_end("austin_pits_end_b", +1)
cota_tower()
amphitheater()
live_oak()
cedar_elm()
barn()
