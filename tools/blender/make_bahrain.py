"""
Bahrain International Circuit scenery for the game, built procedurally in Blender (bpy):

- bhr_pits_bay / bhr_pits_end_a / bhr_pits_end_b : the pit building along the main straight in desert
                 sand tones: garages at track level, a glazed first floor behind a carved screen (a
                 mashrabiya-like band of vertical slats), a thin flat roof over the pit lane, stair towers
                 at the ends.
- pumpjack     : an oil-field pumpjack ("nodding donkey"); the Sakhir desert around the circuit is an oil field.
- majlis_tent  : a Bedouin-style hospitality tent (black and white striped canvas on poles).
- sakhir_tower : the Sakhir Tower (BIC Tower) inside Turn 1-2: nine barrel-shaped floors with LED-lit white
                 parapets, a glazed lobby under a wide canopy and a spired tent roof with the flag.

Run:  python make_bahrain.py -- <output folder>     (bpy module, Blender 4.x / 5.x)
Units: metres, Z up in Blender (exported +Y up). Front (towards the track) is -Y in Blender (= +Z in glTF).
"""
import bpy, bmesh, math, os, sys
from mathutils import Vector, Matrix

OUT = sys.argv[sys.argv.index("--") + 1] if "--" in sys.argv else "/tmp/bahrain_props"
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
    return (material("BhrSand", (0.86, 0.78, 0.64), 0.7),
            material("BhrDoor", (0.36, 0.40, 0.46), 0.5, 0.3),
            material("BhrFrame", (0.22, 0.24, 0.27), 0.5, 0.4),
            GLASS(),
            material("BhrScreen", (0.74, 0.60, 0.42), 0.6, 0.2),
            material("BhrRoof", (0.92, 0.90, 0.85), 0.4, 0.2),
            CONCRETE())


def pits_bay():
    reset()
    b = Builder("BhrBhr")
    pits_core(b, -BAY / 2, BAY / 2, pits_mats())
    export("bhr_pits_bay", [b.finish()])


def pits_end(name, side):
    """End of the building: a stair tower in white with a vertical strip of glass, closing the bays.
    `side` = +1: the tower is on the piece's +X half; -1: on its -X half."""
    reset()
    m = pits_mats()
    b = Builder("BhrBhrEnd")
    pits_core(b, -BAY / 2, BAY / 2, m)
    white, glass = m[0], m[3]
    # tower on one half, a little taller, closing the end of the building
    cx = side * (BAY / 2 - 3.0)
    b.box((cx, 0, 5.5), (6.0, BACK - FRONT, 15.0), white)
    b.face([(cx - 1.8, FRONT - 0.02, 1.0), (cx + 1.8, FRONT - 0.02, 1.0), (cx + 1.8, FRONT - 0.02, 12.5), (cx - 1.8, FRONT - 0.02, 12.5)], glass)
    export(name, [b.finish()])



# ---------------------------------------------------------------- oil field and tents

def pumpjack():
    reset()
    steel = material("JackSteel", (0.30, 0.31, 0.33), 0.5, 0.6)
    yellow = material("JackYellow", (0.86, 0.66, 0.12), 0.5, 0.3)
    concrete = CONCRETE()
    b = Builder("Pumpjack")
    b.box((0, 0, 0.2), (9.0, 3.0, 0.6), concrete)
    # samson post (A-frame)
    for sy in (-0.8, 0.8):
        b.box((0.5, sy, 2.8), (0.3, 0.3, 5.4), steel, rot=Matrix.Rotation(math.radians(-8 if sy > 0 else 8), 3, 'X'))
    # walking beam with the horse head
    b.box((0.2, 0, 5.6), (8.0, 0.5, 0.6), yellow, rot=Matrix.Rotation(math.radians(6), 3, 'Y'))
    b.box((-3.9, 0, 5.0), (0.8, 0.6, 2.2), yellow)
    # crank, counterweights, motor
    b.box((3.6, 0, 1.8), (1.6, 1.4, 2.4), yellow)
    b.box((4.2, 0, 3.6), (0.3, 0.3, 3.4), steel)
    b.box((3.8, 0, 0.9), (1.4, 1.2, 1.0), steel)
    # well head and polished rod
    b.box((-3.9, 0, 1.0), (0.5, 0.5, 1.6), steel)
    b.box((-3.9, 0, 2.9), (0.08, 0.08, 3.0), steel)
    export("pumpjack", [b.finish()])


def majlis_tent():
    reset()
    black = material("TentBlack", (0.10, 0.09, 0.08), 0.9)
    white = material("TentWhite", (0.90, 0.87, 0.80), 0.9)
    pole = material("TentPole", (0.45, 0.32, 0.18), 0.8)
    rug = material("TentRug", (0.55, 0.12, 0.10), 0.9)
    b = Builder("Majlis")
    W, D = 12.0, 7.0
    # roof: stripes along X, peaked in the middle, open front
    stripes = 6
    for k in range(stripes):
        x0 = -W / 2 + W * k / stripes; x1 = x0 + W / stripes
        m = black if k % 2 == 0 else white
        b.quad2([(x0, -D / 2, 2.4), (x1, -D / 2, 2.4), (x1, 0, 3.4), (x0, 0, 3.4)], m)
        b.quad2([(x0, 0, 3.4), (x1, 0, 3.4), (x1, D / 2, 2.4), (x0, D / 2, 2.4)], m)
    b.quad2([(-W / 2, D / 2, 0), (W / 2, D / 2, 0), (W / 2, D / 2, 2.4), (-W / 2, D / 2, 2.4)], black)
    for sx in (-1, 1):
        b.quad2([(sx * W / 2, -D / 2, 0), (sx * W / 2, D / 2, 0), (sx * W / 2, D / 2, 2.4), (sx * W / 2, -D / 2, 2.4)], black)
    for x in (-W / 2, 0, W / 2):
        for y in (-D / 2, 0):
            b.box((x, y, 1.7 if y else 1.2), (0.12, 0.12, 3.4 if y == 0 else 2.4), pole)
    b.face([(-W / 2 + 0.5, -D / 2 + 0.5, 0.03), (W / 2 - 0.5, -D / 2 + 0.5, 0.03), (W / 2 - 0.5, D / 2 - 0.5, 0.03), (-W / 2 + 0.5, D / 2 - 0.5, 0.03)], rug)
    export("majlis_tent", [b.finish()])


# ---------------------------------------------------------------- Sakhir Tower (BIC Tower)

def sakhir_tower():
    """
    The Sakhir Tower (BIC Tower), the VIP tower outside Turn 1 (~58 m with the flag mast), after reference photos:
    a round, slightly barrel-shaped tower of nine stacked hospitality floors, each a cantilevered slab with a
    white parapet band (LED-lit at night) in front of dark recessed glass; the floors widen towards the top.
    A glazed lobby under a thin wide canopy at the base, and on the roof a tent canopy with a ring of sharp
    spikes around a taller central one, flying the flag. Front (towards the track) is -Y.
    """
    reset()
    stone = material("SakhirStone", (0.80, 0.74, 0.62), 0.7)
    white = material("SakhirWhite", (0.95, 0.95, 0.93), 0.4)
    band_m = material("SakhirBand", (0.96, 0.96, 0.95), 0.4, emit=(1.0, 0.96, 0.9), strength=1.2)
    glass = material("SakhirGlass", (0.08, 0.12, 0.16), 0.15, 0.5)
    lobby = material("SakhirLobby", (0.55, 0.62, 0.66), 0.2, 0.3, emit=(1.0, 0.9, 0.7), strength=0.6)
    tent = material("SakhirTent", (0.93, 0.89, 0.80), 0.8)
    steel = material("SakhirSteel", (0.75, 0.76, 0.78), 0.4, 0.6)
    red = material("SakhirFlagRed", (0.80, 0.06, 0.10), 0.7)
    b = Builder("SakhirTower")
    SEG = 32

    def circ(z, r):
        return [(r * math.cos(2 * math.pi * k / SEG), r * math.sin(2 * math.pi * k / SEG), z) for k in range(SEG)]

    def band(z0, z1, r0, r1, m, cap=False):
        hi = circ(z1, r1)
        b.loft(circ(z0, r0), hi, m)
        if cap: b.face(hi, m)

    # podium: stone plinth, glazed lobby, thin wide canopy disc
    band(0, 1.0, 13.0, 13.0, stone, cap=True)
    band(1.0, 5.0, 10.5, 10.5, lobby)
    band(5.0, 5.5, 15.0, 15.0, white)
    b.loft(circ(5.0, 10.5), circ(5.0, 15.0), white)        # canopy underside
    b.face(circ(5.5, 15.0), white)
    # nine floors, widening towards the top (barrel profile)
    FLOORS, H = 9, 4.2
    z = 5.5
    for k in range(FLOORS):
        t = k / (FLOORS - 1)
        r = 11.5 + 3.6 * math.sin(t * math.pi * 0.62)      # widest near the top
        band(z, z + H, r - 1.8, r - 1.8, glass)               # recessed glazing
        band(z, z + 0.35, r - 1.8, r, white)                  # slab underside / edge
        band(z + 0.35, z + 0.55, r, r, white, cap=False)
        b.loft(circ(z + 0.55, r), circ(z + 0.55, r - 0.25), white)
        band(z + 0.55, z + 1.9, r, r, band_m)                 # lit parapet band
        b.loft(circ(z + 1.9, r), circ(z + 1.9, r - 0.25), white)
        z += H
    # roof slab
    rtop = 11.5 + 3.6 * math.sin(math.pi * 0.62) - 0.3
    band(z, z + 0.6, rtop - 1.1, rtop, white, cap=True)
    roof = z + 0.6
    # tent canopy: a ring of eight sharp spires on posts, valleys between them, a taller spire in the middle
    P = 8
    R = rtop - 0.6
    ang = lambda u: 2 * math.pi * u / P
    rim = [(R * math.cos(ang(k / 2)), R * math.sin(ang(k / 2)), roof + 1.6) for k in range(2 * P)]
    tips = [(0.8 * R * math.cos(ang(k)), 0.8 * R * math.sin(ang(k)), roof + 8.5) for k in range(P)]
    vals = [(0.5 * R * math.cos(ang(k + 0.5)), 0.5 * R * math.sin(ang(k + 0.5)), roof + 4.0) for k in range(P)]
    centre = (0, 0, roof + 11.0)
    def tri(p, q, r_):
        b.face([p, q, r_], tent); b.face([r_, q, p], tent)
    for k in range(P):
        t, a0, a1, a2 = tips[k], rim[(2 * k - 1) % (2 * P)], rim[2 * k], rim[2 * k + 1]
        tri(a0, a1, t); tri(a1, a2, t)
        tri(a2, vals[k], t); tri(vals[(k - 1) % P], a0, t)
        tri(t, vals[k], centre); tri(vals[(k - 1) % P], t, centre)
    for k in range(P):
        # the rim between two spires dips to the valley: close that gap
        a2, a3 = rim[2 * k + 1], rim[(2 * k + 2) % (2 * P)]
        tri(a2, a3, vals[k])
    for k in range(0, 2 * P):
        b.box((rim[k][0], rim[k][1], roof + 0.8), (0.3, 0.3, 1.6), steel)
    for x, y, zz in tips + [centre]:
        b.box((x, y, zz + 1.2), (0.16, 0.16, 2.6), steel)    # spire tips
    # flag mast and the flag (red with a white band at the hoist)
    b.box((0, 0, roof + 14.5), (0.3, 0.3, 7.0), steel)
    b.box((0.9, 0, roof + 16.6), (1.6, 0.12, 2.6), white)
    b.box((3.5, 0, roof + 16.6), (3.6, 0.12, 2.6), red)
    export("sakhir_tower", [b.finish()])


pits_bay()
pits_end("bhr_pits_end_a", -1)
pits_end("bhr_pits_end_b", +1)
pumpjack()
majlis_tent()
sakhir_tower()
