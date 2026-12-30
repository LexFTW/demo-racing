"""
Circuit props for the game, built procedurally in Blender (bpy), inspired by the Bahrain International
Circuit: the Sakhir tower, Bedouin-tent style sail canopies for the grandstands, night-race floodlight
masts and the start-light pods that hang from the start gantry.

Run:  blender --background --python make_circuit_props.py -- <output folder>
      (or with the `bpy` module: python make_circuit_props.py -- <output folder>)
Units: metres (the game scales them), Z up in Blender (exported +Y up).
"""
import bpy, bmesh, math, os, sys
from mathutils import Vector, Matrix

OUT = sys.argv[sys.argv.index("--") + 1] if "--" in sys.argv else "/tmp/props"
os.makedirs(OUT, exist_ok=True)

# ---------------------------------------------------------------- helpers

def reset():
    bpy.ops.wm.read_factory_settings(use_empty=True)

def material(name, color, rough=0.6, metal=0.0, emit=None, strength=0.0, alpha=1.0):
    m = bpy.data.materials.get(name) or bpy.data.materials.new(name)
    m.use_nodes = True
    b = m.node_tree.nodes["Principled BSDF"]
    b.inputs["Base Color"].default_value = (*color, 1)
    b.inputs["Roughness"].default_value = rough
    b.inputs["Metallic"].default_value = metal
    if emit:
        b.inputs["Emission Color"].default_value = (*emit, 1)
        b.inputs["Emission Strength"].default_value = strength
    return m

class Builder:
    """Collects geometry into one object per material set (keeps draw calls low in the game)."""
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
        f = self.bm.faces.new([self.bm.verts.new(p) for p in pts])
        f.material_index = self.mat(m)
        return f

    def box(self, center, size, m, rot=None):
        c = Vector(center); s = Vector(size) / 2
        corners = [Vector((x * s.x, y * s.y, z * s.z)) for z in (-1, 1) for y in (-1, 1) for x in (-1, 1)]
        if rot: corners = [rot @ p for p in corners]
        v = [c + p for p in corners]
        for f in [(0, 1, 3, 2), (4, 6, 7, 5), (0, 4, 5, 1), (2, 3, 7, 6), (0, 2, 6, 4), (1, 5, 7, 3)]:
            self.face([v[i] for i in f], m)

    def ring(self, z0, z1, r0, r1, m, seg=24, cap_top=False, cap_bottom=False, cx=0, cy=0):
        """Frustum from radius r0 at z0 to r1 at z1."""
        a = [Vector((cx + r0 * math.cos(2 * math.pi * k / seg), cy + r0 * math.sin(2 * math.pi * k / seg), z0)) for k in range(seg)]
        b = [Vector((cx + r1 * math.cos(2 * math.pi * k / seg), cy + r1 * math.sin(2 * math.pi * k / seg), z1)) for k in range(seg)]
        for k in range(seg):
            j = (k + 1) % seg
            self.face([a[k], a[j], b[j], b[k]], m)
        if cap_top: self.face(b, m)
        if cap_bottom: self.face(list(reversed(a)), m)

    def cylinder(self, z0, z1, r, m, seg=24, caps=True, cx=0, cy=0):
        self.ring(z0, z1, r, r, m, seg, caps, caps, cx, cy)

    def finish(self, smooth=None):
        if smooth: bmesh.ops.remove_doubles(self.bm, verts=self.bm.verts[:], dist=0.0004)
        bmesh.ops.recalc_face_normals(self.bm, faces=self.bm.faces)
        self.bm.to_mesh(self.mesh)
        self.bm.free()
        for p in self.mesh.polygons: p.use_smooth = False
        if smooth:      # rounded shapes: edges flatter than this (degrees) shade smoothly
            bpy.ops.object.select_all(action='DESELECT'); self.obj.select_set(True); bpy.context.view_layer.objects.active = self.obj
            bpy.ops.object.shade_smooth_by_angle(angle=math.radians(smooth))
            for md in list(self.obj.modifiers): bpy.ops.object.modifier_apply(modifier=md.name)
        return self.obj

def export(name, objects):
    bpy.ops.object.select_all(action='DESELECT')
    for o in objects: o.select_set(True)
    path = os.path.join(OUT, name + ".glb")
    bpy.ops.export_scene.gltf(filepath=path, export_format='GLB', use_selection=True, export_yup=True, export_apply=True)
    tris = sum(len(p.vertices) - 2 for o in objects for p in o.data.polygons)
    print(f"EXPORT {name}: {tris} tris")

WHITE = lambda: material("White", (0.92, 0.91, 0.88), 0.5)
SAND = lambda: material("Sandstone", (0.82, 0.70, 0.52), 0.8)
GLASS = lambda: material("Glass", (0.10, 0.22, 0.32), 0.15, 0.3)
STEEL = lambda: material("Steel", (0.55, 0.57, 0.60), 0.35, 0.8)
DARK = lambda: material("Dark", (0.06, 0.06, 0.07), 0.6)
SAIL = lambda: material("Sail", (0.96, 0.95, 0.92), 0.7)

# ---------------------------------------------------------------- Sakhir tower

def sakhir_tower():
    reset()
    b = Builder("SakhirTower")
    white, sand, glass, steel = WHITE(), SAND(), GLASS(), STEEL()
    # podium and entrance
    b.cylinder(0, 4.5, 11, sand, seg=32)
    b.cylinder(4.5, 5.0, 11.6, white, seg=32)
    # shaft with glass bands and vertical fins
    b.cylinder(5, 33, 4.6, white, seg=24, caps=False)
    for z in range(7, 33, 4):
        b.cylinder(z, z + 1.6, 4.75, glass, seg=24, caps=False)
    for k in range(8):
        a = 2 * math.pi * k / 8
        b.box((5.0 * math.cos(a), 5.0 * math.sin(a), 19), (0.5, 0.5, 28), white, rot=Matrix.Rotation(a, 3, 'Z'))
    # the "hat": flared glass observation deck, wide white roof disc, upper drum and spire
    b.ring(33, 34, 4.6, 6.5, white, seg=32)
    b.ring(34, 38.5, 6.5, 12.5, glass, seg=32)
    b.cylinder(38.5, 39.6, 13.2, white, seg=32)
    b.ring(39.6, 40.2, 13.2, 9.6, white, seg=32)
    b.cylinder(40.2, 43.2, 9.0, glass, seg=32, caps=False)
    b.cylinder(43.2, 44.0, 9.8, white, seg=32)
    b.ring(44.0, 46.0, 9.8, 3.0, white, seg=32, cap_top=True)
    b.cylinder(46, 55, 0.35, steel, seg=8)
    export("sakhir_tower", [b.finish()])

# ---------------------------------------------------------------- sail canopy for a grandstand

def stand_canopy():
    """
    Tensile sail roof sized to sit on the Kenney grandstand (1 x 1 footprint, seats rising towards the back):
    three peaked white sails on masts at the back, cantilevered over the seats. Authored in the stand's own
    units so the game scales it exactly like the stand.
    """
    reset()
    b = Builder("StandCanopy")
    sail, steel = SAIL(), STEEL()
    back, front = 0.5, -0.5           # Blender Y: back of the stand (+Y = glTF -Z), front edge over the first row
    low_back, low_front, peak = 1.05, 0.98, 1.32
    bays = 3
    for k in range(bays):
        x0 = -0.5 + k / bays; x1 = x0 + 1 / bays; xm = (x0 + x1) / 2
        p = Vector((xm, (back + front) / 2 + 0.05, peak))
        c = [Vector((x0, back, low_back)), Vector((x1, back, low_back)), Vector((x1, front, low_front)), Vector((x0, front, low_front))]
        for i in range(4):
            b.face([c[i], c[(i + 1) % 4], p], sail)      # top
            b.face([p, c[(i + 1) % 4], c[i]], sail)      # underside
        # mast through the peak, from the back of the stand
        b.box((xm, back + 0.02, (peak + 0.12) / 2), (0.025, 0.025, peak + 0.12), steel)
    for k in range(bays + 1):
        x = -0.5 + k / bays
        b.box((min(max(x, -0.49), 0.49), back, low_back / 2), (0.02, 0.02, low_back), steel)
    export("stand_canopy", [b.finish()])

# ---------------------------------------------------------------- floodlight mast (night races)

def floodlight_mast():
    """Slim tapered mast with a lamp bank leaning towards -X (the game turns it to face the track)."""
    reset()
    b = Builder("FloodlightMast")
    steel, dark = STEEL(), DARK()
    lamp = material("pylon", (1.0, 0.97, 0.88), 0.3, emit=(1.0, 0.95, 0.82), strength=6.0)
    b.ring(0, 0.6, 0.55, 0.45, dark, seg=8, cap_top=True)
    b.ring(0.6, 22, 0.32, 0.14, steel, seg=8, cap_top=True)
    tilt = Matrix.Rotation(math.radians(-25), 3, 'Y')
    head = Vector((-0.6, 0, 22.4))
    b.box(head + tilt @ Vector((0, 0, 0)), (0.25, 3.6, 2.2), dark, rot=tilt)       # frame
    b.box((-0.3, 0, 22.2), (0.8, 0.3, 0.3), steel)                                   # arm
    for row in range(2):
        for col in range(4):
            off = Vector((-0.16, -1.35 + col * 0.9, -0.55 + row * 1.1))
            b.box(head + tilt @ off, (0.12, 0.75, 0.9), lamp, rot=tilt)
    export("floodlight_mast", [b.finish()])

# ---------------------------------------------------------------- start lights (five pods, one node each)

def start_lights():
    """
    The five light pods that hang from the start gantry, facing the grid (-Y in Blender = +Z in the game).
    Each pod's lamps are a separate object named Lamp_1..Lamp_5 so the game can switch them on one by one.
    """
    reset()
    dark, steel = DARK(), STEEL()
    lamp = material("LampOff", (0.20, 0.03, 0.03), 0.4)
    frame = Builder("StartLightsFrame")
    frame.box((0, 0, 0.12), (5.4, 0.25, 0.24), steel)                       # mounting bar
    objs = [None]
    for k in range(5):
        x = (k - 2) * 1.05
        frame.box((x, 0.05, -0.85), (0.8, 0.3, 1.7), dark)                 # pod housing
        frame.box((x, -0.12, -0.05), (0.85, 0.12, 0.08), dark)             # visor
        lamps = Builder(f"Lamp_{k + 1}")
        for row in range(2):
            z = -0.45 - row * 0.75
            # lamp lens: a short cylinder facing -Y
            ring = []
            seg = 12
            for s in range(seg):
                a = 2 * math.pi * s / seg
                ring.append(Vector((x + 0.27 * math.cos(a), -0.12, z + 0.27 * math.sin(a))))
            back_ring = [p + Vector((0, 0.06, 0)) for p in ring]
            lamps.face(list(reversed(ring)), lamp)
            for s in range(seg):
                t = (s + 1) % seg
                lamps.face([ring[s], ring[t], back_ring[t], back_ring[s]], lamp)
        objs.append(lamps.finish())
    export("start_lights", [frame.finish()] + objs[1:])

# ---------------------------------------------------------------- track wall with catch fence

def track_wall():
    """
    One 4 m bay of the circuit's concrete wall with its debris (catch) fence: wall, a post at one end, a
    see-through mesh panel that leans over towards the track at the top and three steel cables. Runs along
    X (centred), the track side is -Y in Blender (= +Z in glTF). The game lines bays up along the track.
    """
    reset()
    concrete = material("Concrete", (0.86, 0.86, 0.84), 0.85)
    cap = material("WallCap", (0.80, 0.08, 0.06), 0.6)
    steel = STEEL()
    mesh_mat = material("Fence", (0.30, 0.32, 0.35), 0.5, 0.6)
    mesh_mat.blend_method = 'BLEND'
    mesh_mat.node_tree.nodes["Principled BSDF"].inputs["Alpha"].default_value = 0.28
    L, H, T = 4.0, 1.05, 0.35
    wall = Builder("TrackWall")
    wall.box((0, 0, H / 2), (L, T, H), concrete)
    wall.box((0, 0, H + 0.04), (L, T + 0.04, 0.08), cap)
    # post: straight up, then leaning over the track
    top, lean = 3.6, 0.7
    wall.box((-L / 2 + 0.06, 0.05, H + (top - H) / 2), (0.1, 0.1, top - H), steel)
    tilt = Matrix.Rotation(math.radians(-35), 3, 'X')
    wall.box(Vector((-L / 2 + 0.06, 0.05, top)) + tilt @ Vector((0, 0, 0.45)), (0.09, 0.09, 0.9), steel, rot=tilt)
    # cables
    for z in (H + 0.6, H + 1.5, top - 0.1):
        wall.box((0, 0.02, z), (L, 0.03, 0.03), steel)
    # see-through panel (both faces), vertical part + leaning top
    y0 = 0.0
    lean_y, lean_z = -lean * math.sin(math.radians(35)) / math.sin(math.radians(35)) * 0.6, top + 0.65
    quads = [
        [Vector((-L / 2, y0, H + 0.08)), Vector((L / 2, y0, H + 0.08)), Vector((L / 2, y0, top)), Vector((-L / 2, y0, top))],
        [Vector((-L / 2, y0, top)), Vector((L / 2, y0, top)), Vector((L / 2, y0 + lean_y, lean_z)), Vector((-L / 2, y0 + lean_y, lean_z))],
    ]
    fence = Builder("CatchFence")
    for q in quads:
        fence.face(q, mesh_mat)
        fence.face(list(reversed(q)), mesh_mat)
    export("track_wall", [wall.finish(), fence.finish()])

# ---------------------------------------------------------------- tyre barrier with catch fence

def tyre_wall(name, belt_color):
    """
    One 4 m bay of tyre barrier: a row of stacks of three tyres (low-poly octagonal stacks with the hole
    showing on top), strapped with a conveyor-belt band in the bay's colour, with the debris fence
    behind it (posts leaning over the track, see-through mesh, cables). Along X (centred); the track side
    is -Y in Blender (= +Z in glTF). Two colours alternate along the track.
    """
    reset()
    rubber = material("Rubber", (0.05, 0.05, 0.055), 0.9)
    hole = material("TyreHole", (0.015, 0.015, 0.02), 1.0)
    belt = material("Belt_" + name, belt_color, 0.7)
    steel = STEEL()
    fence_mat = material("Fence", (0.30, 0.32, 0.35), 0.5, 0.6)
    fence_mat.blend_method = 'BLEND'
    fence_mat.node_tree.nodes["Principled BSDF"].inputs["Alpha"].default_value = 0.28
    L, R, r, H = 4.0, 0.31, 0.13, 0.78          # bay length, tyre radius, hole radius, three tyres high
    cols = 6
    b = Builder("TyreWall")
    for k in range(cols):
        cx = -L / 2 + L / cols * (k + 0.5)
        outer = [Vector((cx + R * math.cos(a), R * math.sin(a), 0)) for a in (2 * math.pi * j / 8 + math.pi / 8 for j in range(8))]
        inner = [Vector((cx + r * math.cos(a), r * math.sin(a), H)) for a in (2 * math.pi * j / 8 + math.pi / 8 for j in range(8))]
        top = [p + Vector((0, 0, H)) for p in outer]
        for j in range(8):
            t = (j + 1) % 8
            b.face([outer[j], outer[t], top[t], top[j]], rubber)          # sides
            b.face([top[j], top[t], inner[t], inner[j]], rubber)          # top ring
        b.face(inner, hole)                                               # the hole
        # grooves between the three tyres: thin dark bands
        for z in (H / 3, 2 * H / 3):
            ring = [Vector((cx + (R + 0.005) * math.cos(a), (R + 0.005) * math.sin(a), z)) for a in (2 * math.pi * j / 8 + math.pi / 8 for j in range(8))]
            ring2 = [q + Vector((0, 0, 0.025)) for q in ring]
            for j in (4, 5, 6, 7):   # only the half facing the track (-Y)
                t = (j + 1) % 8
                b.face([ring[j], ring[t], ring2[t], ring2[j]], hole)
    # conveyor-belt strap across the front of the tyres
    b.box((0, -R - 0.02, 0.40), (L, 0.04, 0.26), belt)
    # fence behind
    top_z, fy = 3.6, R + 0.12
    b.box((-L / 2 + 0.06, fy, top_z / 2), (0.1, 0.1, top_z), steel)
    tilt = Matrix.Rotation(math.radians(-35), 3, 'X')
    b.box(Vector((-L / 2 + 0.06, fy, top_z)) + tilt @ Vector((0, 0, 0.45)), (0.09, 0.09, 0.9), steel, rot=tilt)
    for z in (1.4, 2.4, top_z - 0.1):
        b.box((0, fy - 0.03, z), (L, 0.03, 0.03), steel)
    fence = Builder("CatchFence")
    quads = [
        [Vector((-L / 2, fy, 0.05)), Vector((L / 2, fy, 0.05)), Vector((L / 2, fy, top_z)), Vector((-L / 2, fy, top_z))],
        [Vector((-L / 2, fy, top_z)), Vector((L / 2, fy, top_z)), Vector((L / 2, fy - 0.42, top_z + 0.6)), Vector((-L / 2, fy - 0.42, top_z + 0.6))],
    ]
    for q in quads:
        fence.face(q, fence_mat)
        fence.face(list(reversed(q)), fence_mat)
    export(name, [b.finish(), fence.finish()])

# ---------------------------------------------------------------- modular F1 grandstand

STAND_W, STAND_ROWS = 8.0, 12          # module width (m) and seat rows
ROW0_Y, ROW0_Z, ROW_DEPTH, ROW_RISE = -4.6, 2.3, 0.8, 0.42

def strut(b, p, q, w, h, mat):
    """A straight beam from p to q, w wide and h deep."""
    d = q - p
    b.box((p + q) / 2, (w, h, d.length), mat, rot=d.to_track_quat('Z', 'X').to_matrix())

def stand_module(name, roof):
    """
    One 8 m module of an F1-style grandstand, made to be chained side by side along the track into a
    stand of any length: a raised front parapet with a red band, 12 rows of seats rising to the back on a
    concrete terrace, a steel frame behind, and optionally a roof (flat cantilever or white tent sails).
    Footprint X -4..4, Y -6..6 (front = -Y in Blender = +Z in the game: spectators face +Z).
    Row r: seat edge at y = ROW0_Y + r*ROW_DEPTH, tread height z = ROW0_Z + r*ROW_RISE (the game's crowd uses this).
    """
    reset()
    concrete = material("StandConcrete", (0.80, 0.80, 0.78), 0.85)
    concrete.use_backface_culling = False   # exported double-sided: walls read the same from both sides
    seat = material("Seat", (0.10, 0.28, 0.62), 0.6)
    band = material("StandBand", (0.80, 0.06, 0.05), 0.6)
    steel = STEEL()
    b = Builder("Stand")
    W = STAND_W / 2
    # front parapet (with the red band) from the ground up to the first row
    b.box((0, -5.8, ROW0_Z / 2 + 0.3), (STAND_W, 0.4, ROW0_Z + 0.6), concrete)
    b.box((0, -6.0, ROW0_Z - 0.2), (STAND_W, 0.02, 0.6), band)
    # terrace: tread + riser per row, seats as low blocks along each tread
    for r in range(STAND_ROWS):
        y0 = ROW0_Y + r * ROW_DEPTH - ROW_DEPTH * 0.5
        y1 = y0 + ROW_DEPTH
        z = ROW0_Z + r * ROW_RISE
        b.face([Vector((-W, y0, z)), Vector((W, y0, z)), Vector((W, y1, z)), Vector((-W, y1, z))], concrete)       # tread
        b.face([Vector((-W, y1, z)), Vector((W, y1, z)), Vector((W, y1, z + ROW_RISE)), Vector((-W, y1, z + ROW_RISE))], concrete)  # riser
        b.box((0, y1 - 0.22, z + 0.2), (STAND_W - 0.1, 0.36, 0.4), seat)
    top_z = ROW0_Z + STAND_ROWS * ROW_RISE
    back_y = ROW0_Y + STAND_ROWS * ROW_DEPTH - ROW_DEPTH * 0.5
    # underside slab (seen from behind) and back wall
    b.face([Vector((-W, -5.6, 0.6)), Vector((-W, back_y, top_z)), Vector((W, back_y, top_z)), Vector((W, -5.6, 0.6))], concrete)
    b.box((0, back_y + 0.15, top_z / 2 + 0.5), (STAND_W, 0.3, top_z + 1.0), concrete)
    # steel frame behind
    for x in (-W + 0.2, W - 0.2):
        b.box((x, back_y + 0.6, (top_z + 1) / 2), (0.25, 0.25, top_z + 1), steel)
    if roof == "flat":
        rz = top_z + 3.2
        tilt = Matrix.Rotation(math.radians(-6), 3, 'X')
        # The roof climbs towards the track: its underside at a depth y (everything that holds it or hangs from it
        # is measured from here).
        def under(y): return rz - math.tan(math.radians(6)) * (y + 0.2) - 0.125
        for x in (-W + 0.2, W - 0.2):
            top = under(back_y + 0.6)
            b.box((x, back_y + 0.6, top / 2), (0.25, 0.25, top + 0.06), steel)
            # a beam along the underside, out to the front edge, and a brace up to it from the column
            strut(b, Vector((x, back_y + 0.6, top - 0.12)), Vector((x, -5.6, under(-5.6) - 0.12)), 0.16, 0.28, steel)
            strut(b, Vector((x, back_y + 0.5, top_z + 1.0)), Vector((x, back_y - 2.6, under(back_y - 2.6) - 0.2)), 0.14, 0.14, steel)
        b.box((0, (back_y + 0.8 - 5.8) / 2, rz), (STAND_W, back_y + 0.8 + 5.8, 0.25), material("Roof", (0.93, 0.93, 0.92), 0.5), rot=tilt)
        b.box((0, -5.7, under(-5.7) - 0.17), (STAND_W, 0.2, 0.5), band)          # fascia, against the front edge
    elif roof == "sails":
        sail = SAIL()
        low, peak = top_z + 2.6, top_z + 5.0
        p = Vector((0, -0.6, peak))
        c = [Vector((-W, back_y + 0.6, low)), Vector((W, back_y + 0.6, low)), Vector((W, -5.9, low - 0.4)), Vector((-W, -5.9, low - 0.4))]
        for i in range(4):
            b.face([c[i], c[(i + 1) % 4], p], sail)
            b.face([p, c[(i + 1) % 4], c[i]], sail)
        # a tall mast behind, whose arm holds the peak; cables from its head to the front edge, which has its own rod
        head = peak + 1.6
        b.box((0, back_y + 0.6, head / 2), (0.22, 0.22, head), steel)
        strut(b, Vector((0, back_y + 0.6, peak - 0.9)), Vector((0, -0.6, peak - 0.02)), 0.16, 0.16, steel)
        for x in (-W, W):
            strut(b, Vector((0, back_y + 0.6, head - 0.1)), Vector((x, -5.9, low - 0.4)), 0.05, 0.05, steel)
        b.box((0, -5.9, low - 0.4), (STAND_W, 0.14, 0.14), steel)
        for x in (-W + 0.2, W - 0.2):
            b.box((x, back_y + 0.6, low / 2), (0.2, 0.2, low), steel)
    # the back, seen from behind the stand (nothing hides it: the game carries the walls down to the ground with
    # a concrete base): a glazed concourse between two beams, a red band along the top and ribs down the wall
    wall = back_y + 0.3
    b.box((0, wall + 0.03, 5.35), (STAND_W - 1.0, 0.06, 1.3), material("StandGlass", (0.07, 0.13, 0.19), 0.2, 0.3))
    for x in (-1.2, 1.2):
        b.box((x, wall + 0.07, 5.35), (0.14, 0.14, 1.3), steel)
    b.box((0, wall + 0.03, top_z + 0.45), (STAND_W, 0.06, 0.6), band)
    for z in (4.55, 6.15):
        b.box((0, back_y + 0.6, z), (STAND_W - 0.4, 0.16, 0.18), steel)
    for x in (-W + 0.2, W - 0.2):          # ties from the columns to the wall
        b.box((x, wall + 0.12, 6.15), (0.16, 0.24, 0.18), steel)
    # side walls (the terrace profile), so the ends of a stand are closed; hidden between modules
    # (kept just under the line of the steps, so between modules it never pokes through the terrace)
    profile = [Vector((0, -6.0, 0)), Vector((0, back_y + 0.3, 0)), Vector((0, back_y + 0.3, top_z - 0.05)),
               Vector((0, ROW0_Y - ROW_DEPTH * 0.5, ROW0_Z - 0.05)), Vector((0, -6.0, ROW0_Z - 0.05))]
    for x, flip in ((-W, False), (W, True)):
        pts = [q + Vector((x, 0, 0)) for q in profile]
        b.face(list(reversed(pts)) if flip else pts, concrete)
    # keep the footprint exactly X -4..4, Y -6..6 so modules line up (an invisible-thin edge marker)
    b.box((0, 5.98, 0.02), (STAND_W, 0.04, 0.04), concrete)
    export(name, [b.finish()])

def stand_stairs():
    """
    Way in at the back of a grandstand module: a concrete flight along the wall up to a landing and a door, at the
    height of the first row (ROW0_Z). Same axes as the module. The game stretches everything under the landing so
    the first step always stands on the ground, however far below the stand it is (TrackBuilder.AddStandStairs).
    """
    reset()
    concrete, steel = material("StandBase", (0.50, 0.50, 0.48), 0.9), STEEL()
    b = Builder("StandStairs")
    y0, y1, steps = 4.92, 6.2, 7           # from the wall outwards
    ym, depth = (y0 + y1) / 2, y1 - y0
    x0, x1, x2 = -3.1, 0.7, 2.7            # foot of the flight, landing
    run = (x1 - x0) / steps
    for k in range(steps):
        h = ROW0_Z * (k + 1) / (steps + 1)
        b.box((x0 + run * (k + 0.5), ym, h / 2), (run, depth, h), concrete)
    b.box(((x1 + x2) / 2, ym, ROW0_Z / 2), (x2 - x1, depth, ROW0_Z), concrete)
    b.box(((x1 + x2) / 2, y0 + 0.05, ROW0_Z + 1.05), (1.4, 0.1, 2.1), material("StandDoor", (0.05, 0.06, 0.08), 0.5))
    # handrail: along the flight and round the landing
    def rail(p, q):
        for d in (Vector((0, 0, 0)), Vector((0, 0, -0.08))):
            pts = [p + d, q + d, q + d + Vector((0, 0.06, 0)), p + d + Vector((0, 0.06, 0))]
            b.face(pts, steel)
        for d in (0, 0.06):
            o = Vector((0, d, 0))
            b.face([p + o, q + o, q + o + Vector((0, 0, -0.08)), p + o + Vector((0, 0, -0.08))], steel)
    foot, top, end = Vector((x0, y1 - 0.1, 1.05)), Vector((x1, y1 - 0.1, ROW0_Z + 1.0)), Vector((x2, y1 - 0.1, ROW0_Z + 1.0))
    rail(foot, top)
    rail(top, end)
    b.box((x2 - 0.04, ym, ROW0_Z + 0.96), (0.06, depth, 0.08), steel)
    b.box((x0 + 0.05, y1 - 0.07, 0.65), (0.06, 0.06, 0.8), steel)
    for x in (x1, x2 - 0.04):
        b.box((x, y1 - 0.07, ROW0_Z + 0.5), (0.06, 0.06, 1.0), steel)
    export("stand_stairs", [b.finish()])

# ---------------------------------------------------------------- driver's helmet (for the F1 car's cockpit)

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import figure as fig  # noqa: E402


def driver_helmet():
    """
    Low-poly race helmet, visor facing -Y (the car's nose), centre at the origin, 30 cm across.
    Materials: HelmetPaint (team colour, set by the game), HelmetAccent (driver's colour stripe), Visor, Collar.
    """
    reset()
    paint = material("HelmetPaint", (0.9, 0.9, 0.9), 0.3, 0.2)
    accent = material("HelmetAccent", (1, 1, 1), 0.3)
    visor = material("Visor", (0.02, 0.03, 0.05), 0.05, 0.8)
    collar = material("Collar", (0.05, 0.05, 0.06), 0.8)
    b = Builder("Helmet")
    fig.helmet(b.face, 0.0, paint, visor, accent, collar, seg=24, rings=16, k=0.98)
    # HANS: the yoke over the shoulders
    fig.column(b.face, [(0.02, -0.215, 0.165, 0.125), (0.02, -0.17, 0.15, 0.115), (0.0, -0.135, 0.10, 0.10)], collar, 16)
    export("driver_helmet", [b.finish(48)])

driver_helmet()
stand_module("stand_open", None)
stand_module("stand_roof", "flat")
stand_module("stand_sails", "sails")
stand_stairs()
tyre_wall("tyre_wall_red", (0.78, 0.07, 0.06))
tyre_wall("tyre_wall_white", (0.92, 0.92, 0.90))
track_wall()
sakhir_tower()
stand_canopy()
floodlight_mast()
start_lights()
