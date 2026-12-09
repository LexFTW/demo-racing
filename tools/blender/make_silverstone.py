"""
Silverstone scenery for the game, built procedurally in Blender (bpy), from photos and footage of the
circuit:

- wing_bay / wing_end_a / wing_end_b : the Wing (2011), the 360 m pit and paddock building along the
                 Hamilton Straight: garages at track level, two glazed floors of Paddock Club set back above
                 them and the long white blade of a roof that gives it its name, cantilevered over the pit
                 lane. Built as 12 m bays chained along the pit lane, with an end piece at each end where
                 the building narrows and the blade sweeps up to a point.
- national_pits_bay : 10 m bay of the old pit building on the National pit straight (Woodcote - Copse):
                 white garages and a spectator terrace on the roof under a light canopy.
- brdc_clubhouse : the BRDC clubhouse at Woodcote, three storeys, curved glass front and a wide flat roof.
- footbridge   : spectator footbridge over the track: two stair towers and a white Warren-truss span.
- hangar       : a wartime T2 aircraft hangar (Silverstone was RAF Silverstone; two big hangars gave the
                 Hangar Straight its name): long corrugated shed, shallow gable roof, sliding doors.
- tent_*       : fans' dome tents for the campsites around the circuit.
- hedge        : 10 m of English hedgerow for the field boundaries.

Run:  python make_silverstone.py -- <output folder>     (bpy module, Blender 4.x / 5.x)
Units: metres, Z up in Blender (exported +Y up). Front (towards the track) is -Y in Blender (= +Z in glTF).
Models are centred on their footprint, base at z = 0 (walls go 2 m below for sloping ground).
"""
import bpy, bmesh, math, os, sys
from mathutils import Vector, Matrix

OUT = sys.argv[sys.argv.index("--") + 1] if "--" in sys.argv else "/tmp/silverstone_props"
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


# ---------------------------------------------------------------- the Wing

WING_BAY = 12.0          # bay width along the pit lane (m)
WING_FRONT = -13.0       # garage front line (y)
WING_BACK = 15.0         # paddock-side wall (y)
BLADE_EDGE = -19.0       # leading edge of the roof blade, over the pit lane


def blade_profile(rise=0.0):
    """Section of the roof blade (y, z): a thin leading edge over the pit lane, thickening towards the back."""
    top = [(BLADE_EDGE, 18.6), (-14, 19.4), (-8, 20.0), (0, 20.3), (8, 20.1), (WING_BACK + 1.0, 19.5)]
    bottom = [(WING_BACK + 1.0, 18.6), (8, 18.2), (0, 18.0), (-8, 17.9), (-14, 18.1), (BLADE_EDGE, 18.45)]
    pts = top + bottom
    return [(y, z + rise * max(0.0, (y - BLADE_EDGE) / (WING_BACK + 1 - BLADE_EDGE) * 0.25 + 0.75)) for y, z in pts]


def wing_core(b, x0, x1, back_y0, back_y1, mats):
    """Garages, Paddock Club floors and service wall between x0 and x1 (back wall may slant: y at x0 / x1)."""
    garage, door, frame, glass, white, concrete, charcoal, rail = mats
    w = x1 - x0
    # ground floor: garage block
    b.face([(x0, WING_FRONT, -2), (x1, WING_FRONT, -2), (x1, WING_FRONT, 0.0), (x0, WING_FRONT, 0.0)], concrete)
    doors = max(1, round(w / 6.0))
    dw = w / doors
    for k in range(doors):
        a = x0 + k * dw
        b.face([(a, WING_FRONT, 0), (a + 0.6, WING_FRONT, 0), (a + 0.6, WING_FRONT, 6), (a, WING_FRONT, 6)], frame)
        b.face([(a + dw - 0.6, WING_FRONT, 0), (a + dw, WING_FRONT, 0), (a + dw, WING_FRONT, 6), (a + dw - 0.6, WING_FRONT, 6)], frame)
        b.face([(a + 0.6, WING_FRONT, 4.8), (a + dw - 0.6, WING_FRONT, 4.8), (a + dw - 0.6, WING_FRONT, 6), (a + 0.6, WING_FRONT, 6)], garage)
        # roller door, slightly recessed
        b.face([(a + 0.6, WING_FRONT + 0.3, 0), (a + dw - 0.6, WING_FRONT + 0.3, 0), (a + dw - 0.6, WING_FRONT + 0.3, 4.8), (a + 0.6, WING_FRONT + 0.3, 4.8)], door)
        for xx in (a + 0.6, a + dw - 0.6):
            b.face([(xx, WING_FRONT, 0), (xx, WING_FRONT + 0.3, 0), (xx, WING_FRONT + 0.3, 4.8), (xx, WING_FRONT, 4.8)], frame)
        b.face([(a + 0.6, WING_FRONT, 4.8), (a + dw - 0.6, WING_FRONT, 4.8), (a + dw - 0.6, WING_FRONT + 0.3, 4.8), (a + 0.6, WING_FRONT + 0.3, 4.8)], frame)
    # fascia (team name band) and the first-floor slab with its glass balustrade
    b.box(((x0 + x1) / 2, WING_FRONT - 0.6, 6.5), (w, 1.4, 1.0), charcoal)
    b.box(((x0 + x1) / 2, WING_FRONT - 0.9, 7.05), (w, 2.0, 0.12), white)
    b.quad2([(x0, WING_FRONT - 1.85, 7.1), (x1, WING_FRONT - 1.85, 7.1), (x1, WING_FRONT - 1.85, 8.2), (x0, WING_FRONT - 1.85, 8.2)], rail)
    # Paddock Club: two glazed floors, set back in steps
    for z0, z1, y in ((7.1, 11.8, WING_FRONT + 1.5), (12.4, 16.8, WING_FRONT + 3.5)):
        b.face([(x0, y, z0), (x1, y, z0), (x1, y, z1), (x0, y, z1)], glass)
        mull = max(1, round(w / 3.0))
        for k in range(mull + 1):
            xx = x0 + w * k / mull
            b.box((xx, y - 0.08, (z0 + z1) / 2), (0.16, 0.18, z1 - z0), frame)
        b.box(((x0 + x1) / 2, y - 0.05, z1 + 0.3), (w, 0.3, 0.6), white)
    b.face([(x0, WING_FRONT, 6), (x1, WING_FRONT, 6), (x1, WING_FRONT + 1.5, 7.1), (x0, WING_FRONT + 1.5, 7.1)], white)
    b.face([(x0, WING_FRONT + 1.5, 11.8), (x1, WING_FRONT + 1.5, 11.8), (x1, WING_FRONT + 3.5, 12.4), (x0, WING_FRONT + 3.5, 12.4)], white)
    b.box(((x0 + x1) / 2, WING_FRONT + 0.2, 12.05), (w, 3.2, 0.12), white)
    b.quad2([(x0, WING_FRONT - 1.2, 12.1), (x1, WING_FRONT - 1.2, 12.1), (x1, WING_FRONT - 1.2, 13.1), (x0, WING_FRONT - 1.2, 13.1)], rail)
    # top of the glazed block up to the blade
    b.face([(x0, WING_FRONT + 3.5, 16.8), (x1, WING_FRONT + 3.5, 16.8), (x1, WING_FRONT + 3.5, 18.1), (x0, WING_FRONT + 3.5, 18.1)], charcoal)
    # paddock-side wall with a band of windows per floor
    b.face([(x1, back_y1, -2), (x0, back_y0, -2), (x0, back_y0, 18.4), (x1, back_y1, 18.4)], white)
    for z in (2.0, 8.5, 13.6):
        b.face([(x1, back_y1 + 0.02, z), (x0, back_y0 + 0.02, z), (x0, back_y0 + 0.02, z + 2.2), (x1, back_y1 + 0.02, z + 2.2)], glass)


def wing_mats():
    return (material("WingGarage", (0.82, 0.84, 0.86), 0.5),
            material("GarageDoor", (0.55, 0.57, 0.60), 0.55, 0.3),
            material("WingFrame", (0.30, 0.32, 0.35), 0.45, 0.5),
            GLASS(), WHITE(), CONCRETE(), CHARCOAL(),
            material("GlassRail", (0.55, 0.70, 0.78), 0.1, 0.2, alpha=0.45))


def wing_bay():
    reset()
    mats = wing_mats()
    blade = material("WingBlade", (0.95, 0.96, 0.97), 0.25, 0.35)
    soffit = material("WingSoffit", (0.80, 0.82, 0.85), 0.5, 0.1)
    b = Builder("WingBay")
    x0, x1 = -WING_BAY / 2, WING_BAY / 2
    wing_core(b, x0, x1, WING_BACK, WING_BACK, mats)
    # the blade: top surface white, underside lighter grey; open ends (bays are chained)
    prof = blade_profile()
    top = prof[:6]
    bot = prof[6:]
    for (ya, za), (yb, zb) in zip(top, top[1:]):
        b.face([(x0, ya, za), (x1, ya, za), (x1, yb, zb), (x0, yb, zb)], blade)
    for (ya, za), (yb, zb) in zip(bot, bot[1:]):
        b.face([(x0, ya, za), (x1, ya, za), (x1, yb, zb), (x0, yb, zb)], soffit)
    # leading-edge and back-edge strips
    b.face([(x0, bot[-1][0], bot[-1][1]), (x1, bot[-1][0], bot[-1][1]), (x1, top[0][0], top[0][1]), (x0, top[0][0], top[0][1])], blade)
    b.face([(x0, top[-1][0], top[-1][1]), (x1, top[-1][0], top[-1][1]), (x1, bot[0][0], bot[0][1]), (x0, bot[0][0], bot[0][1])], blade)
    # slim columns carrying the blade's front over the garage apron
    for x in (x0 + 0.4,):
        b.box((x, -15.5, 12.0), (0.35, 0.35, 12.0), mats[2])
    export("wing_bay", [b.finish()])


def wing_end(name, side):
    """End of the Wing: the building narrows to a point and the blade sweeps up and out past it.
    `side` = -1: the end is on -X (the piece continues the bays on its +X side); +1 the opposite."""
    reset()
    mats = wing_mats()
    blade = material("WingBlade", (0.95, 0.96, 0.97), 0.25, 0.35)
    soffit = material("WingSoffit", (0.80, 0.82, 0.85), 0.5, 0.1)
    b = Builder("WingEnd")
    L = WING_BAY
    # Core: full depth at the joint, the back wall slanting in to 40 % depth at the tip.
    joint, tip = (L / 2, -L / 2) if side < 0 else (-L / 2, L / 2)
    xa, xb = min(joint, tip), max(joint, tip)
    back_tip = WING_FRONT + (WING_BACK - WING_FRONT) * 0.4
    y_at = lambda x: WING_BACK if abs(x - joint) < 1e-6 else back_tip
    wing_core(b, xa, xb, y_at(xa), y_at(xb), mats)
    # end wall (closing the core at the tip)
    b.face([(tip, WING_FRONT, -2), (tip, back_tip, -2), (tip, back_tip, 18.4), (tip, WING_FRONT, 18.4)], mats[4])
    b.face([(tip, WING_FRONT + 1.6, 7.2), (tip, back_tip - 0.5, 7.2), (tip, back_tip - 0.5, 16.6), (tip, WING_FRONT + 1.6, 16.6)], mats[3])
    # Blade: sections from the joint (normal) to past the tip (rising, tapering to a point), lofted.
    steps = 6
    over = 7.0   # how far the blade's point reaches past the end of the building
    loops = []
    for k in range(steps + 1):
        t = k / steps
        x = joint + (tip - joint) * t + (tip - joint) / L * over * t ** 2
        prof = blade_profile(rise=7.5 * t ** 1.6)
        # taper the section (depth shrinks towards the point, from the back)
        depth = 1.0 - 0.82 * t ** 1.3
        prof = [(BLADE_EDGE + (y - BLADE_EDGE) * depth, z) for y, z in prof]
        loops.append([(x, y, z) for y, z in prof])
    for a, c in zip(loops, loops[1:]):
        n = len(a)
        for k in range(n):
            j = (k + 1) % n
            m = blade if k < 6 else soffit
            b.face([a[k], c[k], c[j], a[j]], m)
    b.face(list(reversed(loops[-1])), blade)
    export(name, [b.finish()])


# ---------------------------------------------------------------- National pits and BRDC clubhouse

def national_pits_bay():
    reset()
    white = material("PitWhite", (0.92, 0.92, 0.90), 0.6)
    door = material("PitDoorBlue", (0.12, 0.25, 0.48), 0.5, 0.2)
    concrete = CONCRETE()
    rail = STEEL()
    canopy = material("CanopyWhite", (0.96, 0.96, 0.96), 0.5)
    glass = GLASS()
    b = Builder("NationalPits")
    W, F, B = 10.0, -6.0, 7.0
    b.box((0, (F + B) / 2, 1.5), (W, B - F, 7.0), white)              # block down to -2 (centre 1.5, height 7)
    for k in range(2):
        a = -W / 2 + k * W / 2
        b.face([(a + 0.5, F - 0.02, 0), (a + W / 2 - 0.5, F - 0.02, 0), (a + W / 2 - 0.5, F - 0.02, 3.8), (a + 0.5, F - 0.02, 3.8)], door)
    b.face([(-W / 2, F - 0.02, 4.0), (W / 2, F - 0.02, 4.0), (W / 2, F - 0.02, 4.6), (-W / 2, F - 0.02, 4.6)], glass)
    # roof terrace: railing at the front, canopy on posts
    b.box((0, F + 0.1, 5.5), (W, 0.08, 0.08), rail)
    b.box((0, F + 0.1, 5.1), (W, 0.05, 0.05), rail)
    for x in (-W / 2 + 0.2, 0.0):
        b.box((x, F + 0.6, 6.6), (0.18, 0.18, 3.2), rail)
        b.box((x, B - 0.6, 6.6), (0.18, 0.18, 3.2), rail)
    b.box((0, (F + B) / 2 - 0.5, 8.3), (W, B - F + 1.0, 0.25), canopy)
    b.box((0, B - 0.2, 5.5), (W, 0.3, 1.0), concrete)
    export("national_pits_bay", [b.finish()])


def brdc_clubhouse():
    reset()
    white = WHITE()
    glass = GLASS()
    frame = material("ClubFrame", (0.25, 0.27, 0.30), 0.5, 0.4)
    roof = material("ClubRoof", (0.35, 0.37, 0.40), 0.6, 0.2)
    b = Builder("BRDC")
    W, D = 40.0, 22.0
    # curved glass front: arc in plan bulging towards the track (-Y)
    seg = 10
    front = [(-W / 2 + W * k / seg, -D / 2 - 4.0 * math.sin(math.pi * k / seg)) for k in range(seg + 1)]
    floors = [(-2, 0.6, white), (0.6, 4.4, glass), (4.4, 5.0, white), (5.0, 8.8, glass), (8.8, 9.4, white), (9.4, 13.0, glass)]
    for z0, z1, m in floors:
        for (xa, ya), (xb, yb) in zip(front, front[1:]):
            b.face([(xa, ya, z0), (xb, yb, z0), (xb, yb, z1), (xa, ya, z1)], m)
    for x, y in front[::2]:
        b.box((x, y - 0.1, 5.5), (0.2, 0.2, 15.0), frame)
    # sides and back
    b.face([(-W / 2, D / 2, -2), (-W / 2, front[0][1], -2), (-W / 2, front[0][1], 13.0), (-W / 2, D / 2, 13.0)], white)
    b.face([(W / 2, front[-1][1], -2), (W / 2, D / 2, -2), (W / 2, D / 2, 13.0), (W / 2, front[-1][1], 13.0)], white)
    b.face([(W / 2, D / 2, -2), (-W / 2, D / 2, -2), (-W / 2, D / 2, 13.0), (W / 2, D / 2, 13.0)], white)
    # balconies along the curve
    for z in (4.6, 9.0):
        for (xa, ya), (xb, yb) in zip(front, front[1:]):
            b.face([(xa, ya, z), (xb, yb, z), (xb, yb - 1.6, z), (xa, ya - 1.6, z)], white)
            b.quad2([(xa, ya - 1.6, z), (xb, yb - 1.6, z), (xb, yb - 1.6, z + 1.0), (xa, ya - 1.6, z + 1.0)], material("GlassRail", (0.55, 0.70, 0.78), 0.1, 0.2, alpha=0.45))
    # wide flat roof, overhanging the glass
    ov = [(x * 1.06, y - 2.5) for x, y in front]
    roof_pts = [(x, y, 13.6) for x, y in ov] + [(W / 2 * 1.06, D / 2 + 1, 13.6), (-W / 2 * 1.06, D / 2 + 1, 13.6)]
    b.face(roof_pts, roof)
    b.face([(x, y, 13.0) for x, y in reversed(ov)] + [(-W / 2 * 1.06, D / 2 + 1, 13.0), (W / 2 * 1.06, D / 2 + 1, 13.0)][::-1][::-1], white)
    for (xa, ya), (xb, yb) in zip(ov, ov[1:]):
        b.face([(xa, ya, 13.0), (xb, yb, 13.0), (xb, yb, 13.6), (xa, ya, 13.6)], roof)
    export("brdc_clubhouse", [b.finish()])


# ---------------------------------------------------------------- footbridge

def footbridge():
    reset()
    white = material("BridgeWhite", (0.94, 0.94, 0.94), 0.45, 0.2)
    band = material("BridgeBand", (0.08, 0.20, 0.38), 0.5)
    deck = CONCRETE()
    stair = material("StairGrey", (0.55, 0.57, 0.60), 0.6, 0.3)
    b = Builder("Footbridge")
    SPAN, T = 30.0, 4.5             # clear span between the towers, tower size
    zc, h = 7.0, 2.6                # deck underside, truss height
    half = SPAN / 2
    # towers (stairs inside a frame)
    for sx in (-1, 1):
        cx = sx * (half + T / 2)
        b.box((cx, 0, zc / 2 + h / 2 - 1.0), (T, T, zc + h + 2.0), stair)
        b.box((cx, 0, zc + h + 0.6), (T + 0.6, T + 0.6, 0.4), white)
    # deck and truss
    b.box((0, 0, zc + 0.15), (SPAN + 0.2, 3.0, 0.3), deck)
    for sy in (-1.45, 1.45):
        b.box((0, sy, zc + 0.35), (SPAN, 0.2, 0.3), white)       # bottom chord
        b.box((0, sy, zc + h), (SPAN, 0.2, 0.3), white)          # top chord
        b.face([(-half, sy * 1.07, zc + 0.6), (half, sy * 1.07, zc + 0.6), (half, sy * 1.07, zc + 1.5), (-half, sy * 1.07, zc + 1.5)], band)
        bays = 8
        for k in range(bays):
            x0 = -half + SPAN * k / bays
            x1 = x0 + SPAN / bays
            ax, az, bx, bz = (x0, zc + 0.4, x1, zc + h) if k % 2 == 0 else (x0, zc + h, x1, zc + 0.4)
            ln = math.hypot(bx - ax, bz - az)
            ang = math.atan2(bz - az, bx - ax)
            b.box(((ax + bx) / 2, sy, (az + bz) / 2), (ln, 0.16, 0.16), white, rot=Matrix.Rotation(-ang, 3, 'Y'))
    # roof
    b.box((0, 0, zc + h + 0.2), (SPAN, 3.3, 0.15), white)
    export("footbridge", [b.finish()])


# ---------------------------------------------------------------- wartime hangar

def hangar():
    reset()
    clad = material("HangarCladding", (0.33, 0.38, 0.33), 0.75, 0.3)
    roofm = material("HangarRoof", (0.42, 0.44, 0.45), 0.7, 0.3)
    door = material("HangarDoor", (0.27, 0.31, 0.28), 0.7, 0.3)
    frame = material("HangarFrame", (0.20, 0.22, 0.22), 0.6, 0.4)
    b = Builder("Hangar")
    L, W, H, R = 70.0, 36.0, 10.0, 4.0     # length along the track, depth, eaves, roof rise
    b.face([(-L / 2, -W / 2, -2), (L / 2, -W / 2, -2), (L / 2, -W / 2, H), (-L / 2, -W / 2, H)], clad)
    b.face([(L / 2, W / 2, -2), (-L / 2, W / 2, -2), (-L / 2, W / 2, H), (L / 2, W / 2, H)], clad)
    # corrugation hint: vertical ribs on the long sides
    for k in range(1, 24):
        x = -L / 2 + L * k / 24
        b.box((x, -W / 2 - 0.12, H / 2 - 1), (0.25, 0.25, H + 2), frame)
    # gable ends with the big sliding doors
    for sx in (-1, 1):
        x = sx * L / 2
        pts = [(x, -W / 2, -2), (x, W / 2, -2), (x, W / 2, H), (x, 0, H + R), (x, -W / 2, H)]
        b.face(pts if sx > 0 else list(reversed(pts)), clad)
        for k in range(6):
            y0 = -W / 2 + 1 + (W - 2) * k / 6
            b.face([(x + sx * 0.15, y0 + 0.2, 0), (x + sx * 0.15, y0 + (W - 2) / 6 - 0.2, 0), (x + sx * 0.15, y0 + (W - 2) / 6 - 0.2, H - 1.2), (x + sx * 0.15, y0 + 0.2, H - 1.2)][::sx], door)
        b.box((x + sx * 0.2, 0, H - 0.8), (0.4, W, 0.6), frame)
    # shallow gable roof with eaves
    b.face([(-L / 2 - 0.6, -W / 2 - 0.8, H - 0.2), (L / 2 + 0.6, -W / 2 - 0.8, H - 0.2), (L / 2 + 0.6, 0, H + R), (-L / 2 - 0.6, 0, H + R)], roofm)
    b.face([(L / 2 + 0.6, W / 2 + 0.8, H - 0.2), (-L / 2 - 0.6, W / 2 + 0.8, H - 0.2), (-L / 2 - 0.6, 0, H + R), (L / 2 + 0.6, 0, H + R)], roofm)
    export("hangar", [b.finish()])


# ---------------------------------------------------------------- campsite and hedgerows

def tent(name, color):
    reset()
    fly = material("Tent_" + name, color, 0.8)
    trim = material("TentTrim", (0.15, 0.15, 0.17), 0.8)
    b = Builder("Tent")
    # dome: a squashed 8-sided cone in two rings, porch at the front
    seg = 8
    r, h = 1.6, 1.25
    ring1 = [(r * math.cos(2 * math.pi * k / seg), 1.1 * r * math.sin(2 * math.pi * k / seg), 0) for k in range(seg)]
    ring2 = [(0.7 * x, 0.7 * y, h * 0.75) for x, y, _ in ring1]
    for k in range(seg):
        j = (k + 1) % seg
        b.face([ring1[k], ring1[j], ring2[j], ring2[k]], fly)
        b.face([ring2[k], ring2[j], (0, 0, h)], fly)
    b.face([(-0.5, -1.75, 0.02), (0.5, -1.75, 0.02), (0.5, -1.2, 0.02), (-0.5, -1.2, 0.02)], trim)
    export(name, [b.finish()])


def hedge():
    reset()
    leaf = material("HedgeLeaf", (0.16, 0.30, 0.12), 0.9)
    leaf2 = material("HedgeLeafDark", (0.12, 0.24, 0.10), 0.9)
    b = Builder("Hedge")
    L = 10.0
    b.box((0, 0, 0.55), (L, 1.3, 1.5), leaf)          # from -0.2 to 1.3
    # lumpy top: offset blocks
    for k in range(5):
        x = -L / 2 + 1 + k * 2.0
        b.box((x, 0.1 * (k % 2), 1.45 + 0.12 * ((k * 7) % 3)), (1.9, 1.15, 0.5), leaf2 if k % 2 else leaf)
    export("hedge", [b.finish()])


wing_bay()
wing_end("wing_end_a", -1)
wing_end("wing_end_b", +1)
national_pits_bay()
brdc_clubhouse()
footbridge()
hangar()
tent("tent_orange", (0.92, 0.45, 0.10))
tent("tent_green", (0.20, 0.52, 0.25))
tent("tent_blue", (0.15, 0.35, 0.70))
tent("tent_red", (0.75, 0.15, 0.15))
hedge()
