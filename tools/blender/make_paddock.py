"""
The paddock behind the pit building (src/Game/Paddock.cs places it), built procedurally in Blender (bpy):

- truck          : a team's race truck (tractor and trailer), parked nose out behind its garage.
- tyre_rack      : stacks of tyres between the trucks.
- motorhome_a/b/c: three designs of team hospitality, two or three floors, with terraces.
- media_centre, interview_pen, ob_truck, dish, mast : press and television.
- gate, fence    : the turnstiles at the end of the walkway and the fence around it all.
- hall, expo_hall, padel : Madring's: an IFEMA hall open to the motorhomes inside it (frames, glass and metal
                   roof with a skylight), the closed one between them, and the padel court.
- cabin_a/b, boardwalk, freight, barrier, arch : the races overseas, without trucks. Two-floor modular units (8.8 m
                   wide), Melbourne's deck over the lake, flight cases, and the fans' walk with its arch.
- villa_a/b      : Yas Marina's permanent team villas, with a roof terrace; they look both ways.
- palm_island    : Bahrain's beds of four palms with fairy lights along the walkway.
- buggy, table, planter, medical_centre, ambulance, helipad, helicopter.

Everything that takes the team's colour uses the material "Team" (white here): the game multiplies it by the
colour of each instance. The signs with the badges are quads the game adds (tools/paddock/make_signs.py).

Run:  python make_paddock.py -- ../../assets/props/paddock     (bpy module, Blender 4.x / 5.x)
Units: metres, Z up in Blender (exported +Y up). Front (towards the walkway) is -Y in Blender (= +Z in glTF).
Centred on their footprint, base at z = 0; buildings go 2 m below for sloping ground.
"""
import bpy, bmesh, math, os, sys
from mathutils import Vector, Matrix

OUT = sys.argv[sys.argv.index("--") + 1] if "--" in sys.argv else "/tmp/paddock_props"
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

TEAM = lambda: material("Team", (1, 1, 1), 0.45, 0.05)
DARK = lambda: material("Dark", (0.045, 0.05, 0.058), 0.6)
RUBBER = lambda: material("Rubber", (0.02, 0.02, 0.022), 0.9)
DECK = lambda: material("Deck", (0.36, 0.25, 0.16), 0.8)
PAINT = lambda n, c: material("Paint" + n, c, 0.6)
LAMP = lambda: material("Lamp", (1, 0.96, 0.86), 0.4, emit=(1, 0.95, 0.82), strength=2.5)
GREEN = lambda: material("Leaves", (0.10, 0.26, 0.07), 0.9)


def wheel(b, x, y, r, w, m, hub=None, seg=10):
    """A wheel (axle along X), outer faces closed."""
    ring = lambda px, rr: [(px, y + rr * math.cos(2 * math.pi * k / seg), r + rr * math.sin(2 * math.pi * k / seg)) for k in range(seg)]
    a, c = ring(x - w / 2, r), ring(x + w / 2, r)
    b.loft(a, c, m)
    b.face(a, m); b.face(c, m)
    if hub:
        for px in (x - w / 2 - 0.01, x + w / 2 + 0.01): b.quad2(ring(px, r * 0.5), hub)


def rail(b, x0, x1, y, z, m, h=1.0, step=1.5):
    b.box(((x0 + x1) / 2, y, z + h), (x1 - x0, 0.06, 0.06), m)
    n = max(1, round((x1 - x0) / step))
    for k in range(n + 1): b.box((x0 + (x1 - x0) * k / n, y, z + h / 2), (0.05, 0.05, h), m)


def rail_y(b, x, y0, y1, z, m, h=1.0, step=1.5):
    b.box((x, (y0 + y1) / 2, z + h), (0.06, y1 - y0, 0.06), m)
    n = max(1, round((y1 - y0) / step))
    for k in range(n + 1): b.box((x, y0 + (y1 - y0) * k / n, z + h / 2), (0.05, 0.05, h), m)


def parasol(b, x, y, z, m, r=1.25, h=2.5):
    b.box((x, y, z + h / 2), (0.06, 0.06, h), STEEL())
    b.ring(z + h - 0.35, z + h + 0.1, r, 0.0, m, seg=8, cx=x, cy=y)
    b.ring(z + h - 0.36, z + h - 0.05, r, 0.05, m, seg=8, cx=x, cy=y)


def table(b, x, y, z, seats=4):
    b.ring(z + 0.70, z + 0.76, 0.42, 0.42, WHITE(), seg=8, cx=x, cy=y, cap_top=True)
    b.box((x, y, z + 0.35), (0.07, 0.07, 0.7), STEEL())
    for k in range(seats):
        a = math.pi / 4 + k * 2 * math.pi / seats
        b.box((x + 0.85 * math.cos(a), y + 0.85 * math.sin(a), z + 0.24), (0.42, 0.42, 0.48), DARK())


# ---------------------------------------------------------------- trucks and tyres

def truck():
    b = Builder("truck")
    team, white, dark, glass, steel, rub = TEAM(), WHITE(), DARK(), GLASS(), STEEL(), RUBBER()
    # Trailer: box body with a white band along the bottom, skirts, and its roof edge.
    b.box((0, 1.9, 2.65), (2.55, 9.6, 2.7), team)
    b.box((0, 1.9, 1.28), (2.58, 9.62, 0.34), white)
    b.box((0, 2.6, 0.78), (2.3, 7.6, 0.7), dark)
    b.box((0, 1.9, 4.02), (2.35, 9.4, 0.06), white)
    b.box((0, 6.73, 2.6), (2.2, 0.05, 2.3), white)             # tail lift
    for y in (4.2, 5.4):
        for x in (-1.08, 1.08): wheel(b, x, y, 0.5, 0.4, rub, steel)
    # Tractor: cab with its sleeper roof, windscreen, grille, sun visor and tanks.
    prof = [(-3.35, 0.75), (-3.35, 3.55), (-4.2, 3.75), (-5.3, 3.15), (-5.62, 1.9), (-5.66, 0.75)]
    b.extrude(prof, -1.22, 1.22, team, team)
    b.quad2([(-1.08, -5.645, 1.98), (1.08, -5.645, 1.98), (1.02, -5.37, 3.02), (-1.02, -5.37, 3.02)], glass)
    b.box((0, -5.66, 1.25), (1.7, 0.08, 0.75), dark)
    b.box((0, -5.62, 0.62), (2.44, 0.35, 0.42), white)
    b.box((0, -5.42, 3.22), (2.2, 0.35, 0.10), dark)
    for x in (-1, 1):
        b.box((x * 0.95, -5.72, 0.98), (0.36, 0.08, 0.2), LAMP())
        b.quad2([(x * 1.235, -5.3, 1.95), (x * 1.235, -4.35, 1.95), (x * 1.235, -4.35, 2.85), (x * 1.235, -5.05, 2.85)], glass)
        b.box((x * 1.42, -5.45, 2.35), (0.12, 0.16, 0.7), dark)
        for y in (-4.75, -2.45): wheel(b, x * 1.05, y, 0.5, 0.36, rub, steel)
        b.box((x * 1.0, -3.55, 0.72), (0.36, 1.1, 0.5), steel)
    b.box((0, -3.0, 0.85), (1.0, 2.6, 0.3), dark)
    export("truck", [b.finish()])


def tyre_rack():
    b = Builder("tyre_rack")
    rub = RUBBER()
    bands = [PAINT("Soft", (0.75, 0.02, 0.02)), PAINT("Medium", (0.85, 0.62, 0.02)), PAINT("Hard", (0.85, 0.85, 0.85))]
    for i in range(2):
        for j in range(3):
            cx, cy = (i - 0.5) * 0.78, (j - 1) * 0.78
            for k in range(5 - (i + j) % 2):
                z = k * 0.33
                b.ring(z, z + 0.05, 0.30, 0.36, rub, seg=10, cx=cx, cy=cy)
                b.ring(z + 0.05, z + 0.28, 0.36, 0.36, rub, seg=10, cx=cx, cy=cy)
                b.ring(z + 0.28, z + 0.33, 0.36, 0.30, rub, seg=10, cx=cx, cy=cy)
            top = (5 - (i + j) % 2) * 0.33
            b.ring(top, top, 0.30, 0.22, bands[j], seg=10, cx=cx, cy=cy)
            b.ring(top - 0.02, top - 0.02, 0.22, 0.0, DARK(), seg=10, cx=cx, cy=cy)
    export("tyre_rack", [b.finish()])


# ---------------------------------------------------------------- motorhomes (9.6 x 9.6 m)

W2, FR, BK = 4.8, -4.0, 4.8          # half width, front wall (a 0.8 m deck in front) and back wall


def deck(b, m):
    b.box((0, FR - 0.4, -0.9), (2 * W2, 0.8, 2.1), m)
    b.box((0, FR - 0.95, -0.95), (3.0, 0.3, 2.0), m)


def glazing(b, x0, x1, y, z0, z1, frame, glass, step=1.2):
    """A glazed front with its mullions."""
    b.quad2([(x0, y, z0), (x1, y, z0), (x1, y, z1), (x0, y, z1)], glass)
    n = max(1, round((x1 - x0) / step))
    for k in range(n + 1): b.box((x0 + (x1 - x0) * k / n, y - 0.03, (z0 + z1) / 2), (0.08, 0.1, z1 - z0), frame)


def door(b, y, z=0.15):
    b.box((0, y - 0.08, z + 1.2), (2.2, 0.12, 2.4), DARK())
    for x in (-0.52, 0.52): b.box((x, y - 0.15, z + 1.15), (0.95, 0.04, 2.2), GLASS())


def side_windows(b, z, m, y0=-3.2, y1=4.0):
    for x in (-1, 1):
        b.quad2([(x * (W2 + 0.012), y0, z), (x * (W2 + 0.012), y1, z), (x * (W2 + 0.012), y1, z + 1.3), (x * (W2 + 0.012), y0, z + 1.3)], m)


def motorhome_a():
    """Three floors of glass between white floor slabs, coloured flanks and a roof terrace."""
    b = Builder("motorhome_a")
    team, white, glass, steel, dark = TEAM(), WHITE(), GLASS(), STEEL(), DARK()
    b.box((0, 0.4, 4.0), (2 * W2 - 0.1, BK - FR - 0.1, 12.0), white)          # body, 2 m below to z = 10
    for x in (-1, 1): b.box((x * (W2 - 0.25), 0.1, 4.05), (0.5, BK - FR + 0.6, 12.1), team)
    glazing(b, -4.3, 4.3, FR - 0.02, 0.2, 2.9, dark, glass)
    door(b, FR)
    glazing(b, -4.3, 4.3, FR - 0.02, 4.9, 6.7, steel, glass)
    glazing(b, -4.3, 4.3, FR - 0.02, 7.2, 9.4, steel, glass)
    b.box((0, FR - 0.35, 3.12), (2 * W2, 0.8, 0.22), white)
    b.box((0, FR - 0.12, 3.98), (8.7, 0.24, 1.56), team)                      # sign band (sign at y -4.26)
    b.box((0, FR - 0.35, 6.95), (2 * W2, 0.8, 0.22), white)
    side_windows(b, 5.2, glass); side_windows(b, 7.7, glass)
    rail(b, -W2 + 0.1, W2 - 0.1, FR + 0.1, 10.1, steel)
    for x in (-1, 1): rail_y(b, x * (W2 - 0.1), FR + 0.1, BK - 0.1, 10.1, steel)
    b.box((2.6, 3.3, 11.0), (3.6, 2.4, 1.9), team)                            # stair and lift head
    for x, y in ((-3.3, -2.6), (-0.4, -2.6), (2.6, -2.6)): parasol(b, x, y, 10.05, team); table(b, x, y, 10.05, 3)
    b.box((-2.2, 3.4, 10.4), (2.6, 1.6, 0.7), steel)
    deck(b, DECK())
    export("motorhome_a", [b.finish()])


def motorhome_b():
    """Two floors under a big white blade roof, the upper one leaning out over a coloured band."""
    b = Builder("motorhome_b")
    team, white, glass, steel, dark = TEAM(), WHITE(), GLASS(), STEEL(), DARK()
    b.box((0, 0.6, 0.6), (2 * W2 - 0.5, BK - FR - 0.5, 5.2), dark)
    glazing(b, -4.4, 4.4, FR + 0.03, 0.2, 3.0, steel, glass)
    door(b, FR + 0.05)
    # Upper floor: a coloured prism whose front leans out.
    b.extrude([(BK, 3.2), (FR - 0.1, 3.2), (FR - 0.2, 4.9), (FR - 0.75, 7.6), (BK, 7.6)], -W2, W2, team, team)
    b.quad2([(-4.3, FR - 0.26, 5.1), (4.3, FR - 0.26, 5.1), (4.3, FR - 0.74, 7.3), (-4.3, FR - 0.74, 7.3)], glass)
    for k in range(9):
        x = -4.3 + k * 8.6 / 8
        b.quad2([(x - 0.05, FR - 0.30, 5.1), (x + 0.05, FR - 0.30, 5.1), (x + 0.05, FR - 0.78, 7.3), (x - 0.05, FR - 0.78, 7.3)], white)
    side_windows(b, 5.2, glass)
    # Blade roof on fins, with the terrace under its back half open to the sides.
    b.box((0, 0.1, 7.75), (2 * W2, BK - FR + 1.2, 0.3), white)
    for x in (-1, 1):
        for y in (-3.6, 0.2, 4.0): b.box((x * 4.45, y, 9.0), (0.16, 0.5, 2.3), white)
    b.box((0, 0.0, 10.25), (2 * W2 + 0.0, BK - FR + 1.0, 0.24), white)
    b.box((0, 0.0, 10.25), (2 * W2 + 0.04, BK - FR + 1.04, 0.10), team)
    rail(b, -4.6, 4.6, FR - 0.35, 7.9, steel)
    for x in (-2.8, 0, 2.8): table(b, x, -2.4, 7.9)
    b.box((0, 3.0, 9.0), (4.2, 2.2, 2.3), dark)
    deck(b, DECK())
    export("motorhome_b", [b.finish()])


def motorhome_c():
    """Two coloured towers of stacked modules with a tall glazed hall and its arched roof between them."""
    b = Builder("motorhome_c")
    team, white, glass, steel, dark = TEAM(), WHITE(), GLASS(), STEEL(), DARK()
    for x in (-1, 1):
        cx = x * (W2 - 1.3)
        b.box((cx, 0.4, -0.95), (2.6, BK - FR, 2.1), dark)
        for k in range(3):
            z = 0.15 + k * 2.95
            b.box((cx, 0.4 + (0.0 if k != 1 else -0.25), z + 1.4), (2.6, BK - FR, 2.8), team if k != 1 else white)
            y = FR - 0.02 - (0.0 if k != 1 else 0.25)
            b.quad2([(cx - 0.95, y, z + 0.6), (cx + 0.95, y, z + 0.6), (cx + 0.95, y, z + 2.2), (cx - 0.95, y, z + 2.2)], glass)
        rail(b, cx - 1.2, cx + 1.2, FR + 0.1, 9.0, steel)
        parasol(b, cx, -2.4, 9.0, white, r=1.1); table(b, cx, -2.4, 9.0, 3)
    # Hall: floor, glass front, arch.
    hw = W2 - 2.6
    b.box((0, 0.6, 0.5), (2 * hw, BK - FR - 0.6, 5.0), dark)
    arc = [(hw * math.cos(a), 7.6 + 1.7 * math.sin(a)) for a in [math.pi * k / 8 for k in range(9)]]
    front = [(-hw, FR + 0.3, 0.2), (hw, FR + 0.3, 0.2)] + [(x, FR + 0.3, z) for x, z in arc]
    b.quad2(front, glass)
    b.quad2([(x, BK - 0.05, z) for x, _, z in front], white)
    for (xa, za), (xb, zb) in zip(arc, arc[1:]):
        b.quad2([(xa, FR - 0.5, za), (xb, FR - 0.5, zb), (xb, BK, zb), (xa, BK, za)], white)
    for x in (-hw / 3, hw / 3): b.box((x, FR + 0.26, 4.5), (0.1, 0.12, 8.8), steel)
    for z in (3.0, 5.0): b.box((0, FR + 0.24, z), (2 * hw, 0.14, 0.14), steel)
    door(b, FR + 0.28)
    b.box((0, FR - 0.42, 3.98), (8.7, 0.24, 1.56), team)                      # sign band (sign at y -4.56)
    deck(b, DECK())
    export("motorhome_c", [b.finish()])


# ---------------------------------------------------------------- press and television

def media_centre():
    b = Builder("media_centre")
    white, glass, steel, dark, con = WHITE(), GLASS(), STEEL(), DARK(), CONCRETE()
    b.box((0, 0.2, 2.0), (20, 9.6, 8.0), con)
    for z0 in (0.3, 3.4): glazing(b, -9.6, 9.6, -4.63, z0, z0 + 2.4, steel, glass, 1.6)
    b.box((0, -4.9, 3.05), (20.4, 0.9, 0.3), white)
    b.box((0, -0.1, 6.15), (21.0, 11.0, 0.35), white)
    b.box((0, -4.95, 6.95), (10.2, 0.25, 1.9), white)                         # sign panel (sign at y -5.09)
    for k in range(6): b.box((-7.5 + k * 3.0, 2.6, 6.75), (1.6, 1.3, 0.8), steel)
    for x in (-8.6, 8.2): b.ring(6.3, 6.9, 0.25, 1.1, white, seg=10, cx=x, cy=-1.5)
    door(b, -4.65)
    b.box((0, -5.2, -0.9), (20, 1.0, 2.1), con)
    export("media_centre", [b.finish()])


def interview_pen():
    """The "corralito": a sponsors' wall, a zigzag of barriers and the cameras pointing at it."""
    b = Builder("interview_pen")
    steel, dark, white = STEEL(), DARK(), WHITE()
    red = PAINT("Red", (0.60, 0.01, 0.01))
    b.box((0, 0, 0.03), (9.4, 5.2, 0.06), PAINT("Carpet", (0.10, 0.11, 0.13)))
    b.box((0, 2.45, 1.45), (9.2, 0.16, 2.7), white)                           # wall (sign at y 2.36)
    for k in range(6): b.box((-4.6 + k * 1.84, 2.42, 1.45), (0.08, 0.2, 2.8), dark)
    for x0, x1 in ((-4.6, -1.8), (-1.4, 1.4), (1.8, 4.6)):
        b.box(((x0 + x1) / 2, 0.55, 0.98), (x1 - x0, 0.10, 0.10), red)
        b.box(((x0 + x1) / 2, 0.55, 0.55), (x1 - x0, 0.04, 0.72), dark)
    for x in (-3.2, 0.1, 3.3):                                                # cameras on tripods
        for a in (0.5, 2.6, 4.7): b.box((x + 0.25 * math.cos(a), -0.9 + 0.25 * math.sin(a), 0.68), (0.05, 0.05, 1.36), dark)
        b.box((x, -0.85, 1.52), (0.26, 0.62, 0.32), dark)
        b.box((x, -0.42, 1.52), (0.18, 0.26, 0.18), steel)
    for x in (-4.4, 4.4):                                                     # light stands
        b.box((x, -0.6, 1.4), (0.06, 0.06, 2.8), steel)
        b.box((x, -0.6, 2.75), (0.8, 0.16, 0.5), dark)
        b.quad2([(x - 0.35, -0.51, 2.55), (x + 0.35, -0.51, 2.55), (x + 0.35, -0.51, 2.95), (x - 0.35, -0.51, 2.95)], LAMP())
    export("interview_pen", [b.finish()])


def ob_truck():
    b = Builder("ob_truck")
    white, dark, steel, rub = WHITE(), DARK(), STEEL(), RUBBER()
    blue = PAINT("Blue", (0.03, 0.12, 0.40))
    b.box((0, 0, 2.35), (2.6, 11.0, 3.0), white)
    b.box((0, 0, 1.45), (2.63, 11.03, 0.55), blue)
    b.box((0, 0, 0.6), (2.2, 9.5, 0.6), dark)
    b.box((1.75, 1.0, 2.2), (0.95, 5.6, 2.5), white)                          # expanded side
    for y in (-3.6, -2.0, 0.6): b.box((0, y, 4.1), (1.6, 1.1, 0.55), steel)
    b.box((-1.45, 2.6, 1.0), (0.5, 1.4, 0.2), steel)
    b.box((-1.32, 2.6, 2.3), (0.05, 0.9, 1.9), dark)
    for y in (3.0, 4.2):
        for x in (-1.1, 1.1): wheel(b, x, y, 0.5, 0.36, rub, steel)
    export("ob_truck", [b.finish()])


def dish():
    b = Builder("dish")
    white, steel, dark = WHITE(), STEEL(), DARK()
    b.box((0, 0, 0.55), (1.9, 2.8, 0.35), dark)
    for x in (-0.95, 0.95): wheel(b, x, 0.4, 0.36, 0.24, RUBBER(), steel, 8)
    b.box((0, 0.2, 1.3), (0.35, 0.35, 1.3), steel)
    tilt = Matrix.Rotation(math.radians(48), 3, "X")
    c = Vector((0, 0.1, 2.5))
    rings = []
    for r, d in ((0.0, 0.0), (0.7, 0.08), (1.35, 0.30), (1.9, 0.62)):
        rings.append([c + tilt @ Vector((r * math.cos(2 * math.pi * k / 14), r * math.sin(2 * math.pi * k / 14), d)) for k in range(14)])
    for a, d in zip(rings, rings[1:]):
        for k in range(14):
            j = (k + 1) % 14
            pts = [a[k], a[j], d[j], d[k]] if a is not rings[0] else [a[0], d[j], d[k]]
            b.quad2(pts, white)
    tip = c + tilt @ Vector((0, 0, 1.5))
    b.box(tip, (0.22, 0.22, 0.3), dark, rot=tilt)
    for k in (0, 5, 9):
        e = rings[3][k]; m = (tip + e) / 2; v = tip - e
        b.box(m, (0.05, 0.05, v.length), steel, rot=v.to_track_quat("Z", "X").to_matrix())
    export("dish", [b.finish()])


def mast():
    b = Builder("mast")
    steel, white = STEEL(), WHITE()
    for x, y in ((-0.35, -0.35), (0.35, -0.35), (0, 0.4)): b.box((x, y, 7.0), (0.09, 0.09, 14), steel)
    for k in range(12):
        z = 0.6 + k * 1.15
        b.box((0, -0.35, z), (0.7, 0.05, 0.05), steel)
        for s in (-1, 1): b.box((s * 0.175, 0.025, z), (0.05, 0.83, 0.05), steel, rot=Matrix.Rotation(s * 0.43, 3, "Z"))
    for z, a in ((13.2, 0.0), (12.2, 2.1), (11.4, 4.2)):
        b.ring(z - 0.4, z + 0.4, 0.42, 0.42, white, seg=8, cx=0.6 * math.cos(a), cy=0.6 * math.sin(a), cap_top=True)
    b.box((0, 0, 14.6), (0.04, 0.04, 1.4), white)
    export("mast", [b.finish()])


# ---------------------------------------------------------------- access

def gate():
    """Turnstiles across the walkway (along X), under a canopy with its sign."""
    b = Builder("gate")
    white, dark, steel, glass = WHITE(), DARK(), STEEL(), GLASS()
    for x in (-4.3, 4.3): b.box((x, 0, 1.0), (0.45, 1.6, 5.2), dark)
    b.box((0, 0, 3.75), (9.6, 3.2, 0.3), white)
    b.box((0, -1.55, 4.35), (9.2, 0.2, 1.7), dark)                            # sign panel (sign at y -1.67)
    b.box((0, 1.55, 4.35), (9.2, 0.2, 1.7), dark)                             # and the one inside (y 1.67)
    for k in range(6):
        x = -3.5 + k * 1.4
        b.box((x, 0, 0.55), (0.28, 1.5, 1.1), steel)
        b.box((x, -0.55, 1.18), (0.2, 0.25, 0.16), PAINT("Go", (0.05, 0.6, 0.15)) if k % 3 else PAINT("Red", (0.60, 0.01, 0.01)))
        if k < 5: b.quad2([(x + 0.2, 0, 0.3), (x + 1.2, 0, 0.3), (x + 1.2, 0, 1.3), (x + 0.2, 0, 1.3)], glass)
    export("gate", [b.finish()])


def fence():
    """4 m of welded-mesh fence (along X)."""
    b = Builder("fence")
    m = PAINT("Fence", (0.10, 0.16, 0.13))
    for x in (-2, 0): b.box((x, 0, 0.5), (0.08, 0.08, 3.2), m)
    for z in (0.15, 0.75, 1.35, 1.95): b.box((0, 0, z), (4, 0.05, 0.05), m)
    for k in range(20): b.quad2([(-1.9 + k * 0.2, 0, 0.1), (-1.87 + k * 0.2, 0, 0.1), (-1.87 + k * 0.2, 0, 2.0), (-1.9 + k * 0.2, 0, 2.0)], m)
    export("fence", [b.finish()])


# ---------------------------------------------------------------- Madring: the paddock inside IFEMA

HALL_W, HALL_D, HALL_H, HALL_RISE = 33.4, 32.0, 13.6, 5.2     # inside: three motorhomes, the walkway and the trucks
GATE_Y0, GATE_Y1, GATE_H = -3.4, 5.6, 6.6                      # where the walkway goes through both gable ends (y)


def hall_z(y):
    return HALL_H + HALL_RISE * math.cos(math.pi * y / HALL_D)


def hall():
    """Three bays of an exhibition hall: blue frames across it, glazed walls and a metal roof with a wide skylight."""
    b = Builder("hall")
    white, blue = WHITE(), PAINT("IfemaBlue", (0.05, 0.16, 0.42))
    roof = material("HallRoof", (0.74, 0.77, 0.81), 0.35, 0.5)
    clear = material("ClearGlass", (0.55, 0.72, 0.82), 0.05, 0.1, alpha=0.16)
    hw, hd, seg = HALL_W / 2, HALL_D / 2, 14
    ys = [-hd + HALL_D * k / seg for k in range(seg + 1)]
    # Roof: metal over the sides, glass along the middle.
    for k in range(seg):
        ya, yb = ys[k], ys[k + 1]
        b.quad2([(-hw, ya, hall_z(ya)), (hw, ya, hall_z(ya)), (hw, yb, hall_z(yb)), (-hw, yb, hall_z(yb))], clear if 3 <= k <= 10 else roof)
    # Frames: columns and an arched truss every 8 m or so, purlins along the hall.
    for x in (-hw, -hw / 3, hw / 3, hw):
        for y in (-hd, hd): b.box((x, y, (HALL_H - 2) / 2), (0.5, 0.5, HALL_H + 2), white)
        for k in range(seg):
            ya, yb = ys[k], ys[k + 1]
            za, zb = hall_z(ya) - 0.35, hall_z(yb) - 0.35
            v = Vector((0, yb - ya, zb - za))
            b.box((x, (ya + yb) / 2, (za + zb) / 2), (0.35, v.length + 0.1, 0.6), blue, rot=v.to_track_quat("Y", "Z").to_matrix(), skip_bottom=False)
    for k in (3, 7, 11): b.box((0, ys[k], hall_z(ys[k]) - 0.3), (HALL_W, 0.25, 0.3), blue)
    b.box((0, -hd, HALL_H), (HALL_W + 0.4, 0.6, 0.7), white); b.box((0, hd, HALL_H), (HALL_W + 0.4, 0.6, 0.7), white)
    # Back: glass between mullions. The front stands against the pit building: only a band under the eaves there.
    b.quad2([(-hw, hd, 0), (hw, hd, 0), (hw, hd, HALL_H), (-hw, hd, HALL_H)], clear)
    for k in range(1, 12): b.box((-hw + HALL_W * k / 12, hd, HALL_H / 2), (0.16, 0.3, HALL_H), blue)
    b.box((0, hd, 5.2), (HALL_W, 0.3, 0.25), blue)
    # Gable ends: glazed, with a wide doorway for the walkway.
    for sx in (-1, 1):
        x = sx * hw
        cols = [-hd, -10.2, GATE_Y0, GATE_Y1, 10.8, hd]
        for y0, y1 in zip(cols, cols[1:]):
            low = GATE_H if y0 == GATE_Y0 else 0.0
            n = 4
            pts = [(x, y0, low), (x, y1, low)] + [(x, y1 + (y0 - y1) * j / n, hall_z(y1 + (y0 - y1) * j / n)) for j in range(n + 1)]
            b.quad2(pts, clear)
        for y in cols[1:-1]: b.box((x, y, hall_z(y) / 2), (0.3, 0.3, hall_z(y)), blue)
        b.box((x, 0, HALL_H - 0.2), (0.3, HALL_D, 0.3), blue)
        b.box((x, (GATE_Y0 + GATE_Y1) / 2, GATE_H + 0.9), (0.5, GATE_Y1 - GATE_Y0 + 0.6, 1.8), white)       # sign over the way in
    # Lines of light over the walkway and the motorhomes.
    for y in (-6.5, 1.1, 8.5): b.box((0, y, 13.4), (HALL_W - 4, 0.35, 0.14), LAMP(), skip_bottom=False)
    export("hall", [b.finish()])


def expo_hall():
    """The closed pavilion between the two halls: the media centre is behind its glazed front."""
    b = Builder("expo_hall")
    white, glass, blue = WHITE(), GLASS(), PAINT("IfemaBlue", (0.05, 0.16, 0.42))
    roof = material("HallRoof", (0.74, 0.77, 0.81), 0.35, 0.5)
    W, D, H, seg = 26.0, 12.4, 12.0, 10
    b.box((0, 0, (H - 2) / 2), (W, D, H + 2), white)
    glazing(b, -W / 2 + 1, W / 2 - 1, -D / 2 - 0.02, 0.2, 7.4, blue, glass, 2.0)
    glazing(b, -W / 2 + 1, W / 2 - 1, D / 2 + 0.02, 2.0, 7.0, blue, glass, 2.0)
    b.quad2([(-W / 2 + 1, D / 2 + 0.03, 2.0), (W / 2 - 1, D / 2 + 0.03, 2.0), (W / 2 - 1, D / 2 + 0.03, 7.0), (-W / 2 + 1, D / 2 + 0.03, 7.0)], glass)
    prof = [(-D / 2 + D * k / seg, H + 3.0 * math.sin(math.pi * k / seg)) for k in range(seg + 1)]
    for (ya, za), (yb, zb) in zip(prof, prof[1:]): b.quad2([(-W / 2, ya, za), (W / 2, ya, za), (W / 2, yb, zb), (-W / 2, yb, zb)], roof)
    for sx in (-1, 1): b.quad2([(sx * W / 2, y, z) for y, z in prof], white)
    door(b, -D / 2 - 0.05)
    export("expo_hall", [b.finish()])


def padel():
    """A padel court: blue carpet, glass at the ends and the fence in red and yellow."""
    b = Builder("padel")
    steel = STEEL()
    clear = material("ClearGlass", (0.55, 0.72, 0.82), 0.05, 0.1, alpha=0.16)
    red, yellow = PAINT("Red", (0.60, 0.01, 0.01)), PAINT("Yellow", (0.85, 0.60, 0.03))
    b.box((0, 0, 0.02), (20.4, 10.4, 0.2), PAINT("Court", (0.03, 0.16, 0.48)))
    for x in (-6.95, 6.95): b.box((x, 0, 0.125), (0.07, 10, 0.02), WHITE())
    b.box((0, 0, 0.125), (13.9, 0.07, 0.02), WHITE())
    b.box((0, 0, 0.58), (0.05, 10, 0.88), DARK())
    for sx in (-1, 1):
        b.quad2([(sx * 10, -5, 0.1), (sx * 10, 5, 0.1), (sx * 10, 5, 3.1), (sx * 10, -5, 3.1)], clear)
        for sy in (-1, 1):
            b.quad2([(sx * 10, sy * 5, 0.1), (sx * 8, sy * 5, 0.1), (sx * 8, sy * 5, 3.1), (sx * 10, sy * 5, 3.1)], clear)
            for x in (10, 8, 2): b.box((sx * x, sy * 5, 2.0), (0.10, 0.10, 4.0), steel)
            for z, m in ((0.5, red), (1.1, yellow), (1.7, red)): b.box((sx * 5, sy * 5, z), (6, 0.05, 0.42), m)
        b.box((sx * 10, 0, 3.6), (0.05, 10, 0.9), red)
        b.box((sx * 6, 5.1, 3.0), (0.1, 0.1, 6), steel); b.box((sx * 6, 4.8, 6.0), (0.9, 0.5, 0.18), LAMP(), skip_bottom=False)
    export("padel", [b.finish()])


# ---------------------------------------------------------------- overseas: cabins and villas (8.8 x 8.6 m)

CW, CF, CB = 4.4, -3.5, 4.3          # half width, front and back walls (a 0.8 m deck in front)


def cabin_base(b):
    b.box((0, CF - 0.4, -0.9), (2 * CW, 0.8, 2.1), DECK())


def cabin_a():
    """Two floors of modules: glass below, a white upper floor with the team's band, and a balcony at the back."""
    b = Builder("cabin_a")
    team, white, glass, steel, dark = TEAM(), WHITE(), GLASS(), STEEL(), DARK()
    b.box((0, 0.4, 0.6), (2 * CW, CB - CF, 5.2), white)
    glazing(b, -4.1, 4.1, CF - 0.02, 0.2, 2.8, dark, glass)
    door(b, CF)
    b.box((0, CF - 0.12, 3.95), (2 * CW, 0.24, 1.5), team)                     # sign band (sign at y -3.75)
    b.box((0, 0.4, 5.9), (2 * CW, CB - CF, 2.6), white)
    b.box((0, 0.4, 3.9), (2 * CW - 0.06, CB - CF - 0.02, 1.5), white)            # the floor between them
    glazing(b, -4.1, 4.1, CF - 0.02, 5.0, 6.8, team, glass, 2.05)
    b.box((0, 0.1, 7.3), (2 * CW + 0.5, CB - CF + 1.2, 0.24), team)
    b.quad2([(-4.0, CB + 0.02, 0.5), (4.0, CB + 0.02, 0.5), (4.0, CB + 0.02, 2.8), (-4.0, CB + 0.02, 2.8)], glass)
    b.quad2([(-4.0, CB + 0.02, 5.4), (4.0, CB + 0.02, 5.4), (4.0, CB + 0.02, 6.9), (-4.0, CB + 0.02, 6.9)], glass)
    for x in (-2.4, 0.6): b.box((x, 1.6, 7.8), (1.5, 1.2, 0.7), steel)
    b.box((0, CF - 1.5, 3.05), (2 * CW, 2.4, 0.1), team)                       # awning
    for x in (-CW + 0.1, CW - 0.1): b.box((x, CF - 2.6, 1.5), (0.08, 0.08, 3.0), steel)
    cabin_base(b)
    export("cabin_a", [b.finish()])


def cabin_b():
    """One floor and a half: a coloured block upstairs and an open terrace beside it."""
    b = Builder("cabin_b")
    team, white, glass, steel, dark = TEAM(), WHITE(), GLASS(), STEEL(), DARK()
    b.box((0, 0.4, 0.6), (2 * CW, CB - CF, 5.2), dark)
    glazing(b, -4.1, 4.1, CF - 0.02, 0.2, 2.8, white, glass)
    door(b, CF)
    b.box((0, CF - 0.12, 3.95), (2 * CW, 0.24, 1.5), team)                     # sign band (sign at y -3.75)
    b.box((-2.3, 0.5, 5.9), (4.2, CB - CF - 0.2, 3.0), team)
    b.box((-2.3, 0.5, 3.8), (4.16, CB - CF - 0.24, 1.3), team)
    b.box((0, CB - 0.12, 3.95), (2 * CW, 0.24, 1.5), team)                      # parapet behind the sign at the back
    b.quad2([(-4.0, CF - 0.02 + 0.2, 5.0), (-0.6, CF - 0.02 + 0.2, 5.0), (-0.6, CF - 0.02 + 0.2, 6.9), (-4.0, CF - 0.02 + 0.2, 6.9)], glass)
    b.quad2([(-0.18, -2.4, 4.9), (-0.18, 3.6, 4.9), (-0.18, 3.6, 6.9), (-0.18, -2.4, 6.9)], glass)
    b.box((-2.3, 0.5, 7.5), (4.6, CB - CF + 0.3, 0.22), white)
    rail(b, -0.1, CW - 0.1, CF + 0.1, 3.2 + 1.5 - 1.5, steel, h=2.4)
    rail_y(b, CW - 0.1, CF + 0.1, CB - 0.1, 3.2, steel)
    rail(b, -0.1, CW - 0.1, CB - 0.1, 3.2, steel)
    for y in (-1.0, 2.2): parasol(b, 2.2, y, 3.2, white, r=1.15); table(b, 2.2, y, 3.2, 3)
    b.quad2([(-4.0, CB + 0.02, 0.5), (4.0, CB + 0.02, 0.5), (4.0, CB + 0.02, 2.8), (-4.0, CB + 0.02, 2.8)], glass)
    cabin_base(b)
    export("cabin_b", [b.finish()])


def boardwalk():
    """A timber terrace on piles behind a cabin, out over the water (9.5 m wide, 12 m deep, its deck at 0.15)."""
    b = Builder("boardwalk")
    deck_m, steel, pile = DECK(), STEEL(), PAINT("Pile", (0.16, 0.11, 0.07))
    b.box((0, 0, 0.0), (9.5, 12.0, 0.3), deck_m, skip_bottom=False)
    for k in range(12): b.box((0, -5.5 + k, 0.155), (9.5, 0.06, 0.02), pile)
    for x in (-4.3, 0, 4.3):
        for y in (-1.0, 2.4, 5.6): b.ring(-9.0, 0.0, 0.2, 0.2, pile, seg=6, cx=x, cy=y)
    rail(b, -4.75, 4.75, 5.9, 0.15, steel)
    export("boardwalk", [b.finish()])


def freight():
    """Flight cases and wrapped air pallets behind a garage (4.4 x 3 m)."""
    b = Builder("freight")
    team, dark, steel, white = TEAM(), DARK(), STEEL(), WHITE()
    def case(x, y, w, d, h, m, z=0.12):
        b.box((x, y, z + h / 2), (w, d, h), m)
        for sx in (-1, 1): b.box((x + sx * w / 2, y, z + h / 2), (0.05, d + 0.04, h + 0.04), steel)
        b.box((x, y, z + h), (w + 0.04, d + 0.04, 0.05), steel)
    case(-1.4, 0.4, 1.3, 1.9, 1.5, team); case(0.0, 0.5, 1.2, 1.7, 1.1, dark); case(1.4, 0.3, 1.2, 2.0, 1.7, team)
    case(0.0, 0.6, 1.1, 1.3, 0.7, team, 1.25); case(-1.3, -1.0, 1.1, 0.7, 0.9, dark); case(1.3, -1.1, 0.9, 0.6, 0.8, white)
    export("freight", [b.finish()])


def barrier():
    """2.5 m of crowd barrier (along X)."""
    b = Builder("barrier")
    m = STEEL()
    for z in (0.2, 1.1): b.box((0, 0, z), (2.4, 0.05, 0.05), m)
    for k in range(9): b.box((-1.2 + 0.3 * k, 0, 0.65), (0.03, 0.03, 0.9), m)
    for x in (-0.9, 0.9): b.box((x, 0, 0.04), (0.08, 0.7, 0.05), m)
    export("barrier", [b.finish()])


def arch():
    """An arch over a walk 7 m wide (along X), with room for a sign on both faces (y -0.42 and 0.42, z 4.6)."""
    b = Builder("arch")
    blue, white = PAINT("ArchBlue", (0.01, 0.08, 0.25)), WHITE()
    for x in (-4.0, 4.0): b.box((x, 0, 1.7), (0.7, 0.7, 5.4), blue)
    b.box((0, 0, 4.6), (9.6, 0.8, 1.9), white)
    export("arch", [b.finish()])


def pergola(b, x0, x1, y0, y1, z, m, h=2.5):
    for x in (x0, x1):
        for y in (y0, y1): b.box((x, y, z + h / 2), (0.14, 0.14, h), m)
    n = max(3, round((x1 - x0) / 0.45))
    for k in range(n + 1): b.box((x0 + (x1 - x0) * k / n, (y0 + y1) / 2, z + h + 0.08), (0.12, y1 - y0 + 0.6, 0.16), m, skip_bottom=False)


def screen(b, x0, x1, y, z0, z1, m, step=0.42):
    """A pierced screen: a lattice standing off the wall."""
    nx, nz = max(2, round((x1 - x0) / step)), max(2, round((z1 - z0) / step))
    for k in range(nx + 1): b.box((x0 + (x1 - x0) * k / nx, y, (z0 + z1) / 2), (0.09, 0.08, z1 - z0), m)
    for k in range(nz + 1): b.box(((x0 + x1) / 2, y, z0 + (z1 - z0) * k / nz), (x1 - x0, 0.08, 0.09), m)


def villa(name, tower):
    b = Builder(name)
    team, glass, dark = TEAM(), GLASS(), DARK()
    sand, pale, wood = PAINT("Sand", (0.66, 0.52, 0.36)), PAINT("PaleStone", (0.85, 0.78, 0.66)), PAINT("Teak", (0.30, 0.17, 0.08))
    b.box((0, 0.4, 2.35), (2 * CW, CB - CF, 8.7), pale)
    for x in (-1, 1): b.box((x * (CW - 0.35), 0.3, 2.6), (0.7, CB - CF + 0.7, 9.2), sand)
    for y, s in ((CF, -1), (CB, 1)):                                           # both fronts: glass, screens, eaves
        b.quad2([(-3.6, y + s * 0.02, 0.2), (3.6, y + s * 0.02, 0.2), (3.6, y + s * 0.02, 2.9), (-3.6, y + s * 0.02, 2.9)], glass)
        for x in (-3.6, -1.8, 1.8, 3.6): b.box((x, y + s * 0.05, 1.55), (0.1, 0.1, 2.7), wood)
        b.box((0, y + s * 0.14, 3.95), (7.4, 0.28, 1.5), team)                 # sign bands (signs at y -3.79 and 4.59)
        b.quad2([(-3.6, y + s * 0.02, 5.0), (3.6, y + s * 0.02, 5.0), (3.6, y + s * 0.02, 6.4), (-3.6, y + s * 0.02, 6.4)], glass)
        screen(b, -3.6, -1.3 if tower else -0.4, y + s * 0.14, 5.0, 6.4, wood)
        if not tower: screen(b, 0.4, 3.6, y + s * 0.14, 5.0, 6.4, wood)
    door(b, CF - 0.05)
    for x in (-1, 1): rail_y(b, x * (CW - 0.5), CF + 0.3, CB - 0.3, 7.0, wood, h=0.8)
    if tower:                                                                  # a wind tower on one corner
        b.box((2.7, 2.5, 8.4), (2.4, 2.4, 3.4), sand)
        for z in (8.4, 9.2): b.box((2.7, 2.5, z), (2.5, 1.5, 0.35), dark); b.box((2.7, 2.5, z), (1.5, 2.5, 0.35), dark)
        b.box((2.7, 2.5, 10.2), (2.8, 2.8, 0.3), pale)
        pergola(b, -3.4, 1.0, -2.6, 2.8, 6.7, wood)
        for y in (-1.2, 1.6): table(b, -1.2, y, 6.7, 3)
    else:
        pergola(b, -3.4, 3.4, -0.6, 3.2, 6.7, wood)
        for x in (-2.0, 1.8): table(b, x, 1.2, 6.7, 3)
    b.box((0, CF - 0.4, -0.9), (2 * CW, 0.8, 2.1), pale)
    export(name, [b.finish()])


def villa_a(): villa("villa_a", False)


def villa_b(): villa("villa_b", True)


# ---------------------------------------------------------------- dressing

def palm_island():
    """A bed of four tall palms with strings of lights between them and a bench round it (6 x 6 m; 11 m high)."""
    b = Builder("palm_island")
    trunk, leaf, dead, soil, stone = PAINT("PalmTrunk", (0.30, 0.20, 0.12)), PAINT("PalmLeaf", (0.10, 0.26, 0.08)), PAINT("PalmSkirt", (0.42, 0.32, 0.17)), PAINT("Lawn", (0.10, 0.24, 0.07)), WHITE()
    bulb = material("FairyLight", (1.0, 0.82, 0.5), emit=(1.0, 0.72, 0.36), strength=3.0)
    b.box((0, 0, 0.1), (6.0, 6.0, 0.8), stone)
    b.box((0, 0, 0.12), (5.2, 5.2, 0.9), soil)
    tops = []
    for k, (x, y, h) in enumerate([(-1.7, -1.7, 8.6), (1.7, -1.6, 9.6), (1.6, 1.7, 8.2), (-1.6, 1.6, 9.2)]):
        n = 5
        for j in range(n):
            z0, z1 = 0.5 + (h - 0.5) * j / n, 0.5 + (h - 0.5) * (j + 1) / n
            b.ring(z0, z1, 0.27 - 0.018 * j, 0.21 - 0.018 * j, trunk, seg=6, cx=x, cy=y)
        b.ring(h - 0.7, h + 0.1, 0.2, 0.42, dead, seg=6, cx=x, cy=y)
        for j in range(9):
            t = 2 * math.pi * (j + 0.37 * k) / 9
            dx, dy = math.cos(t), math.sin(t)
            up = 0.75 if j % 2 else 0.2
            path = [(0, 0.0), (1.1, 0.55 * up + 0.35), (2.2, 0.35 * up + 0.15), (3.0, -0.75 + 0.5 * up)]
            wide = [0.10, 0.42, 0.36, 0.05]
            for i in range(3):
                (r0, z0), (r1, z1) = path[i], path[i + 1]
                for s in (-1, 1):                                     # two leaves of a V along the rib
                    p = [(x + dx * r0, y + dy * r0, h + z0), (x + dx * r1, y + dy * r1, h + z1),
                         (x + dx * r1 - s * dy * wide[i + 1], y + dy * r1 + s * dx * wide[i + 1], h + z1 - wide[i + 1] * 0.45),
                         (x + dx * r0 - s * dy * wide[i], y + dy * r0 + s * dx * wide[i], h + z0 - wide[i] * 0.45)]
                    b.quad2(p, leaf)
        tops.append((x, y, h))
        for j in range(16):                                           # wound round the trunk
            t = j * 1.15
            b.box((x + 0.27 * math.cos(t), y + 0.27 * math.sin(t), 0.9 + j * 0.26), (0.10, 0.10, 0.10), bulb, skip_bottom=False)
    for k in range(4):
        (x0, y0, _), (x1, y1, _) = tops[k], tops[(k + 1) % 4]
        for j in range(1, 9):
            u = j / 9
            b.box((x0 + (x1 - x0) * u, y0 + (y1 - y0) * u, 4.9 - 1.0 * math.sin(math.pi * u)), (0.12, 0.12, 0.12), bulb, skip_bottom=False)
    export("palm_island", [b.finish()])


def buggy():
    b = Builder("buggy")
    white, dark, steel, rub = WHITE(), DARK(), STEEL(), RUBBER()
    b.box((0, 0, 0.42), (1.2, 2.5, 0.25), white)
    b.extrude([(-1.3, 0.35), (-1.28, 0.75), (-0.85, 0.98), (-0.75, 0.5)], -0.58, 0.58, white, white)
    for y in (0.05, 0.85):
        b.box((0, y, 0.72), (1.1, 0.5, 0.2), dark); b.box((0, y + 0.27, 1.0), (1.1, 0.1, 0.5), dark)
    for x in (-0.55, 0.55):
        for y in (-0.85, 1.15): b.box((x, y, 1.35), (0.05, 0.05, 1.2), steel)
        for y in (-0.85, 0.85): wheel(b, x, y, 0.25, 0.18, rub, steel, 8)
    b.box((0, 0.15, 1.98), (1.25, 2.3, 0.08), white)
    export("buggy", [b.finish()])


def table_set():
    b = Builder("table_set")
    table(b, 0, 0, 0); parasol(b, 0, 0, 0, TEAM())
    export("table_set", [b.finish()])


def planter():
    b = Builder("planter")
    b.box((0, 0, 0.3), (1.6, 0.6, 0.6), WHITE())
    for x in (-0.5, 0, 0.5): b.ring(0.6, 1.3, 0.32, 0.16, GREEN(), seg=6, cx=x, cap_top=True)
    export("planter", [b.finish()])


def medical_centre():
    b = Builder("medical_centre")
    white, glass, green, steel = WHITE(), GLASS(), PAINT("Medical", (0.01, 0.30, 0.10)), STEEL()
    b.box((0, 0.3, 0.9), (11, 7.4, 5.8), white)
    b.box((0, 0.3, 3.86), (11.3, 7.8, 0.22), green)
    glazing(b, -5.1, 5.1, -3.43, 0.9, 2.3, steel, glass, 1.7)
    door(b, -3.45)
    for w, h in ((2.6, 0.8), (0.8, 2.6)): b.box((-3.2, 1.2, 4.0), (w, h, 0.06), white)       # cross on the roof
    b.box((3.0, 1.8, 4.3), (2.0, 1.3, 0.7), steel)
    b.box((0, -3.6, 4.5), (7.0, 0.2, 1.3), white)                             # sign panel (sign at y -3.72)
    export("medical_centre", [b.finish()])


def ambulance():
    b = Builder("ambulance")
    white, glass, orange, rub, steel = WHITE(), GLASS(), PAINT("Orange", (0.90, 0.25, 0.02)), RUBBER(), STEEL()
    b.extrude([(2.7, 0.45), (2.7, 2.6), (-1.0, 2.6), (-1.9, 1.7), (-2.7, 1.35), (-2.75, 0.45)], -1.0, 1.0, white, white)
    b.quad2([(-0.92, -1.10, 2.52), (0.92, -1.10, 2.52), (0.92, -1.92, 1.72), (-0.92, -1.92, 1.72)], glass)
    b.box((0, 0.4, 1.35), (2.03, 4.4, 0.3), orange)
    b.box((0, -0.7, 2.7), (1.5, 0.3, 0.18), PAINT("Beacon", (0.02, 0.10, 0.80)))
    for x in (-0.92, 0.92):
        for y in (-1.8, 1.7): wheel(b, x, y, 0.36, 0.24, rub, steel, 8)
    export("ambulance", [b.finish()])


def helipad():
    b = Builder("helipad")
    con, white, yel = PAINT("Pad", (0.16, 0.17, 0.18)), WHITE(), PAINT("Yellow", (0.85, 0.60, 0.03))
    b.ring(-2.0, 0.10, 6.4, 6.4, con, seg=20, cap_top=True)
    b.ring(0.115, 0.115, 5.9, 5.5, yel, seg=20)
    for x in (-1.0, 1.0): b.box((x, 0, 0.12), (0.5, 3.4, 0.02), white)
    b.box((0, 0, 0.12), (1.6, 0.5, 0.02), white)
    for k in range(10):
        a = 2 * math.pi * k / 10
        b.box((6.2 * math.cos(a), 6.2 * math.sin(a), 0.16), (0.2, 0.2, 0.14), LAMP())
    export("helipad", [b.finish()])


def helicopter():
    b = Builder("helicopter")
    white, glass, red, dark = WHITE(), GLASS(), PAINT("Red", (0.60, 0.01, 0.01)), DARK()
    def loop(y, r, z, sx=1.0, n=8): return [(sx * r * math.cos(2 * math.pi * (k + 0.5) / n), y, z + r * math.sin(2 * math.pi * (k + 0.5) / n)) for k in range(n)]
    s = [loop(-2.9, 0.25, 1.25), loop(-2.3, 0.75, 1.4), loop(-1.2, 1.02, 1.6), loop(0.6, 1.05, 1.65), loop(1.6, 0.6, 1.9), loop(5.6, 0.18, 2.25)]
    mats = [glass, glass, white, white, red]
    for a, c, m in zip(s, s[1:], mats): b.loft(a, c, m)
    b.face(s[0], glass); b.face(s[-1], red)
    b.box((0, 5.5, 2.85), (0.10, 0.8, 1.5), red)
    b.box((0, 5.0, 2.3), (1.9, 0.4, 0.06), red)
    b.box((0, -0.2, 2.8), (0.8, 1.6, 0.35), white)
    b.box((0, -0.2, 3.1), (0.14, 0.14, 0.5), dark)
    for a in (0.5, 0.5 + math.pi / 2): b.box((0, -0.2, 3.36), (8.6, 0.24, 0.04), dark, rot=Matrix.Rotation(a, 3, "Z"), skip_bottom=False)
    for x in (-0.95, 0.95):
        b.box((x, -0.4, 0.06), (0.10, 3.4, 0.10), dark)
        for y in (-1.3, 0.5): b.box((x * 0.8, y, 0.45), (0.08, 0.08, 0.75), dark, rot=Matrix.Rotation(-0.35 * x, 3, "Y"))
    export("helicopter", [b.finish()])


for make in (truck, tyre_rack, motorhome_a, motorhome_b, motorhome_c, media_centre, interview_pen, ob_truck, dish, mast, gate, fence, hall, expo_hall, padel,
             cabin_a, cabin_b, boardwalk, freight, barrier, arch, villa_a, villa_b, palm_island,
             buggy, table_set, planter, medical_centre, ambulance, helipad, helicopter):
    reset()
    make()
