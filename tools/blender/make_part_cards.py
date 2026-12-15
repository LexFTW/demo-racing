"""
Pictures of the six car parts for the Fábrica cards (assets/ui/parts/<Part>.png), Motorsport Manager style:
each part modelled on its own in carbon fibre with orange and yellow details, lit from the side and rendered
in three-quarter view on a transparent background.

Run: python3 tools/blender/make_part_cards.py [out_dir]   (bpy module; Cycles on the CPU)
"""
import math
import os
import sys

import bpy  # noqa: I001  (bmesh needs bpy loaded first)
import bmesh
from mathutils import Euler, Matrix, Vector

OUT = sys.argv[1] if len(sys.argv) > 1 and not sys.argv[1].startswith("-") else os.path.join(os.path.dirname(__file__), "..", "..", "assets", "ui", "parts")
W, H = 640, 360
_mats = {}


def reset():
    bpy.ops.wm.read_factory_settings(use_empty=True)
    _mats.clear()
    sc = bpy.context.scene
    sc.render.engine = "CYCLES"
    sc.cycles.device = "CPU"
    sc.cycles.samples = 48
    sc.cycles.use_denoising = True
    sc.render.film_transparent = True
    sc.render.resolution_x, sc.render.resolution_y = W, H
    sc.render.image_settings.file_format = "PNG"
    sc.render.image_settings.color_mode = "RGBA"
    names = [v.identifier for v in sc.view_settings.bl_rna.properties["view_transform"].enum_items]
    sc.view_settings.view_transform = "AgX" if "AgX" in names else "Filmic" if "Filmic" in names else "Standard"
    try:
        sc.view_settings.look = "AgX - Medium High Contrast"
    except TypeError:
        pass
    world = bpy.data.worlds.new("w")
    sc.world = world
    world.use_nodes = True
    bg = world.node_tree.nodes["Background"]
    bg.inputs["Color"].default_value = (0.08, 0.1, 0.16, 1)
    bg.inputs["Strength"].default_value = 0.6


def mat(name, color, rough=0.4, metal=0.0, carbon=False):
    if name in _mats: return _mats[name]
    m = bpy.data.materials.new(name)
    m.use_nodes = True
    nt = m.node_tree
    bsdf = nt.nodes["Principled BSDF"]
    bsdf.inputs["Base Color"].default_value = (*color, 1)
    bsdf.inputs["Roughness"].default_value = rough
    bsdf.inputs["Metallic"].default_value = metal
    if carbon:
        # carbon weave: a fine checker between two near-blacks, a clear-coat sheen on top
        tc = nt.nodes.new("ShaderNodeTexCoord")
        ck = nt.nodes.new("ShaderNodeTexChecker")
        ck.inputs["Scale"].default_value = 140
        ck.inputs["Color1"].default_value = (0.018, 0.019, 0.022, 1)
        ck.inputs["Color2"].default_value = (0.04, 0.042, 0.048, 1)
        nt.links.new(tc.outputs["Object"], ck.inputs["Vector"])
        nt.links.new(ck.outputs["Color"], bsdf.inputs["Base Color"])
        for key in ("Coat Weight", "Clearcoat"):
            if key in bsdf.inputs:
                bsdf.inputs[key].default_value = 0.35
                break
    _mats[name] = m
    return m


def CARBON(): return mat("Carbon", (0.05, 0.05, 0.06), 0.42, 0, carbon=True)
def ORANGE(): return mat("Orange", (0.95, 0.30, 0.02), 0.4)
def YELLOW(): return mat("Yellow", (0.98, 0.78, 0.08), 0.35)
def ALU(): return mat("Alu", (0.75, 0.76, 0.78), 0.3, 1.0)
def TITAN(): return mat("Titanium", (0.55, 0.5, 0.45), 0.35, 1.0)
def DARK(): return mat("Dark", (0.12, 0.12, 0.13), 0.6, 0.3)
def DISC(): return mat("Disc", (0.07, 0.065, 0.065), 0.75, 0.1)


def obj(name, bm, m):
    me = bpy.data.meshes.new(name)
    bm.to_mesh(me)
    bm.free()
    o = bpy.data.objects.new(name, me)
    bpy.context.collection.objects.link(o)
    o.data.materials.append(m)
    for p in o.data.polygons:
        p.use_smooth = True
    return o


def bevel(o, w=0.01, seg=2):
    mod = o.modifiers.new("b", "BEVEL")
    mod.width = w
    mod.segments = seg
    mod.limit_method = "ANGLE"
    return o


def box(name, size, loc, m, rot=(0, 0, 0), b=0.01):
    bpy.ops.mesh.primitive_cube_add(size=1, location=loc, rotation=rot)
    o = bpy.context.active_object
    o.name = name
    o.scale = size
    bpy.ops.object.transform_apply(scale=True)
    o.data.materials.append(m)
    if b: bevel(o, b)
    return o


def cyl(name, r, depth, loc, m, rot=(0, 0, 0), verts=32, r2=None):
    if r2 is None:
        bpy.ops.mesh.primitive_cylinder_add(vertices=verts, radius=r, depth=depth, location=loc, rotation=rot)
    else:
        bpy.ops.mesh.primitive_cone_add(vertices=verts, radius1=r, radius2=r2, depth=depth, location=loc, rotation=rot)
    o = bpy.context.active_object
    o.name = name
    o.data.materials.append(m)
    for p in o.data.polygons: p.use_smooth = True
    return o


def tube(name, a, b, r, m, verts=12):
    a, b = Vector(a), Vector(b)
    d = b - a
    o = cyl(name, r, d.length, (a + b) / 2, m, verts=verts)
    o.rotation_mode = "QUATERNION"
    o.rotation_quaternion = d.to_track_quat("Z", "Y")
    return o


def airfoil(chord, thick, n=14):
    """Upper and lower surface points of a cambered wing section (x along the chord, z up)."""
    up, lo = [], []
    for i in range(n + 1):
        x = i / n
        t = 5 * thick * (0.2969 * math.sqrt(x) - 0.126 * x - 0.3516 * x * x + 0.2843 * x ** 3 - 0.1015 * x ** 4)
        camber = 0.06 * math.sin(math.pi * x)
        up.append((x * chord, camber * chord + t * chord))
        lo.append((x * chord, camber * chord - t * chord))
    return up, lo


def wing(name, span, chord, thick, m, pos=(0, 0, 0), angle=0.0, sweep=0.0, dihedral=0.0, steps=24):
    """A wing element along X (span), chord along -Y, from an airfoil swept along the span."""
    up, lo = airfoil(chord, thick)
    ring = up + list(reversed(lo))[1:-1]
    bm = bmesh.new()
    rows = []
    for k in range(steps + 1):
        s = -span / 2 + span * k / steps
        u = abs(s) / (span / 2)
        rot = Matrix.Rotation(angle, 3, "X")
        row = []
        for (cx, cz) in ring:
            v = rot @ Vector((0, -cx, cz))
            row.append(bm.verts.new((pos[0] + s, pos[1] + v.y - sweep * u * u, pos[2] + v.z + dihedral * u * u)))
        rows.append(row)
    nr = len(ring)
    for k in range(steps):
        for i in range(nr):
            j = (i + 1) % nr
            bm.faces.new((rows[k][i], rows[k][j], rows[k + 1][j], rows[k + 1][i]))
    bm.faces.new(list(reversed(rows[0])))
    bm.faces.new(rows[-1])
    return obj(name, bm, m)


def camera_and_lights(target=None, dist=None, elev=22, azim=35, lens=50, fill=0.92):
    """Camera looking from (azim, elev) at the part, pulled back until its bounds fill the frame; key,
    fill and rim area lights around it."""
    pts = [o.matrix_world @ Vector(c) for o in bpy.context.scene.objects if o.type == "MESH" for c in o.bound_box]
    lo = Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)))
    hi = Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))
    t = (lo + hi) / 2
    az, el = math.radians(azim), math.radians(elev)
    fwd = -Vector((math.sin(az) * math.cos(el), -math.cos(az) * math.cos(el), math.sin(el)))
    cam = bpy.data.cameras.new("cam")
    cam.lens = lens
    co = bpy.data.objects.new("cam", cam)
    bpy.context.collection.objects.link(co)
    rot = fwd.to_track_quat("-Z", "Y")
    co.rotation_euler = rot.to_euler()
    right, up = rot @ Vector((1, 0, 0)), rot @ Vector((0, 1, 0))
    # half extents of the bounds seen from the camera, and the distance that fits them
    half_w = max(abs((p - t).dot(right)) for p in pts)
    half_h = max(abs((p - t).dot(up)) for p in pts)
    depth = max(abs((p - t).dot(fwd)) for p in pts)
    sensor = 36.0
    tan_w = sensor / 2 / lens
    tan_h = tan_w * H / W
    d = max(half_w / (tan_w * fill), half_h / (tan_h * fill)) + depth
    co.location = t - fwd * d
    bpy.context.scene.camera = co
    for (offset, energy, color, size) in (
        ((d * 0.8, -d * 0.6, d * 0.9), 120, (1, 0.97, 0.92), 3),     # key, front right
        ((-d * 0.9, -d * 0.2, d * 0.4), 35, (0.6, 0.75, 1.0), 4),    # fill, cool, left
        ((0, d * 0.9, d * 0.6), 110, (1, 0.85, 0.6), 2),             # rim, warm, behind
    ):
        l = bpy.data.lights.new("l", "AREA")
        l.energy = energy * d * d
        l.color = color
        l.size = size
        lo_ = bpy.data.objects.new("l", l)
        bpy.context.collection.objects.link(lo_)
        lo_.location = t + Vector(offset)
        lo_.rotation_euler = (t - lo_.location).to_track_quat("-Z", "Y").to_euler()


def render(name):
    os.makedirs(OUT, exist_ok=True)
    path = os.path.abspath(os.path.join(OUT, name + ".png"))
    bpy.context.scene.render.filepath = path
    bpy.ops.render.render(write_still=True)
    print("RENDER", path)


# ---------------------------------------------------------------- parts

def front_wing():
    reset()
    c, o, y = CARBON(), ORANGE(), YELLOW()
    # three elements stacking up and back, swept and curving up towards the endplates
    wing("Main", 1.9, 0.30, 0.06, c, (0, 0, 0.0), angle=math.radians(-4), sweep=0.10, dihedral=0.05)
    wing("Flap1", 1.85, 0.16, 0.05, c, (0, -0.24, 0.07), angle=math.radians(-16), sweep=0.10, dihedral=0.07)
    wing("Flap2", 1.8, 0.12, 0.05, o, (0, -0.36, 0.15), angle=math.radians(-28), sweep=0.10, dihedral=0.09)
    for s in (-1, 1):
        box("Endplate", (0.02, 0.62, 0.26), (s * 0.97, -0.2, 0.08), c, b=0.008)
        box("Footplate", (0.16, 0.5, 0.012), (s * 0.9, -0.2, -0.03), y, b=0.004)
        box("Pillar", (0.03, 0.05, 0.22), (s * 0.12, -0.1, 0.13), c, b=0.006)
    # the nose tip the wing hangs from
    cyl("Nose", 0.09, 0.7, (0, 0.18, 0.28), c, rot=(math.radians(84), 0, 0), r2=0.05)
    box("Stripe", (0.6, 0.012, 0.035), (0, 0.05, 0.04), y, b=0.003)
    camera_and_lights(None, None, elev=30, azim=28, lens=60)
    render("FrontWing")


def rear_wing():
    reset()
    c, o, y = CARBON(), ORANGE(), YELLOW()
    wing("Main", 1.0, 0.36, 0.08, c, (0, 0, 0.72), angle=math.radians(-6))
    wing("Flap", 0.98, 0.2, 0.06, o, (0, -0.32, 0.84), angle=math.radians(-24))
    wing("Beam", 0.75, 0.16, 0.08, c, (0, -0.05, 0.22), angle=math.radians(-8))
    for s in (-1, 1):
        bm = bmesh.new()
        pts = [(0, 0.2, 0.05), (0, -0.55, 0.05), (0, -0.62, 1.0), (0, 0.15, 1.0)]
        f = bm.faces.new([bm.verts.new((s * 0.51 + x, yy, z)) for (x, yy, z) in pts])
        bmesh.ops.solidify(bm, geom=[f], thickness=0.02)
        bevel(obj("Endplate", bm, c), 0.006)
        box("Louvres", (0.025, 0.3, 0.01), (s * 0.51, -0.25, 0.92), y, b=0.002)
    box("Pylon", (0.05, 0.2, 0.55), (0, 0.0, 0.45), c, b=0.01)
    box("Light", (0.08, 0.03, 0.05), (0, 0.11, 0.12), mat("Red", (0.9, 0.05, 0.04), 0.3), b=0.004)
    camera_and_lights(None, None, elev=30, azim=-38, lens=55)
    render("RearWing")


def engine():
    reset()
    c, o, y, a, ti, d = CARBON(), ORANGE(), YELLOW(), ALU(), TITAN(), DARK()
    box("Sump", (0.34, 0.7, 0.16), (0, 0, 0.08), a, b=0.02)
    for s in (-1, 1):   # two banks of three cylinders in a 90° V
        bank = box("Bank", (0.26, 0.66, 0.2), (s * 0.17, 0, 0.3), a, rot=(0, s * math.radians(45), 0), b=0.025)
        box("Cover", (0.2, 0.6, 0.05), (s * 0.24, 0, 0.42), d, rot=(0, s * math.radians(45), 0), b=0.02)
        for k in range(3):
            cyl("Coil", 0.025, 0.08, (s * 0.25, -0.2 + k * 0.2, 0.47), o, rot=(0, s * math.radians(45), 0), verts=12)
        tube("Exhaust", (s * 0.36, 0.2, 0.22), (s * 0.4, -0.45, 0.12), 0.04, ti)
    cyl("Plenum", 0.11, 0.6, (0, 0, 0.48), c, rot=(math.radians(90), 0, 0), verts=24)
    # turbo: compressor and turbine housings on a shaft at the front, the MGU-H between
    cyl("Shaft", 0.05, 0.3, (0, -0.48, 0.3), a, rot=(math.radians(90), 0, 0), verts=16)
    bpy.ops.mesh.primitive_torus_add(major_radius=0.1, minor_radius=0.05, location=(0, -0.38, 0.3), rotation=(math.radians(90), 0, 0))
    t1 = bpy.context.active_object; t1.data.materials.append(a)
    bpy.ops.mesh.primitive_torus_add(major_radius=0.09, minor_radius=0.045, location=(0, -0.6, 0.3), rotation=(math.radians(90), 0, 0))
    t2 = bpy.context.active_object; t2.data.materials.append(ti)
    cyl("MGUH", 0.07, 0.1, (0, -0.49, 0.3), y, rot=(math.radians(90), 0, 0), verts=20)
    box("ERS", (0.3, 0.2, 0.12), (0, 0.42, 0.12), o, b=0.015)
    cyl("Flange", 0.16, 0.04, (0, 0.37, 0.25), a, rot=(math.radians(90), 0, 0), verts=32)
    camera_and_lights(None, None, elev=28, azim=40, lens=55)
    render("Engine")


def gearbox():
    reset()
    c, o, y, a, ti, d = CARBON(), ORANGE(), YELLOW(), ALU(), TITAN(), DARK()
    # casing tapering back, the bell housing at the front, crash structure behind
    bm = bmesh.new()
    prof = [(-0.16, 0.0, 0.0), (0.16, 0.0, 0.0), (0.16, 0.0, 0.3), (-0.16, 0.0, 0.3)]
    back = [(-0.09, -0.55, 0.05), (0.09, -0.55, 0.05), (0.09, -0.55, 0.22), (-0.09, -0.55, 0.22)]
    vs = [bm.verts.new(p) for p in prof] + [bm.verts.new(p) for p in back]
    for f in ((0, 1, 2, 3), (7, 6, 5, 4), (0, 4, 5, 1), (1, 5, 6, 2), (2, 6, 7, 3), (3, 7, 4, 0)):
        bm.faces.new([vs[i] for i in f])
    bevel(obj("Casing", bm, c), 0.03, 3)
    cyl("Bell", 0.2, 0.1, (0, 0.05, 0.15), a, rot=(math.radians(90), 0, 0), verts=40)
    cyl("Crash", 0.07, 0.4, (0, -0.75, 0.15), c, rot=(math.radians(90), 0, 0), verts=24, r2=0.05)
    box("Wingmount", (0.04, 0.12, 0.25), (0, -0.4, 0.38), c, b=0.008)
    for s in (-1, 1):
        cyl("Diff", 0.08, 0.06, (s * 0.17, -0.3, 0.12), a, rot=(0, math.radians(90), 0), verts=24)
        tube("Shaft", (s * 0.2, -0.3, 0.12), (s * 0.55, -0.32, 0.1), 0.025, ti)
        cyl("CV", 0.05, 0.08, (s * 0.56, -0.32, 0.1), o, rot=(0, math.radians(90), 0), verts=20)
        box("Mount", (0.08, 0.05, 0.05), (s * 0.17, -0.5, 0.25), y, b=0.008)
    box("Hydraulics", (0.14, 0.14, 0.06), (0.05, -0.15, 0.33), o, b=0.01)
    camera_and_lights(None, None, elev=26, azim=35, lens=55)
    render("Gearbox")


def suspension():
    reset()
    c, o, y, a, ti, d = CARBON(), ORANGE(), YELLOW(), ALU(), TITAN(), DARK()
    hub = Vector((0.6, 0, 0.0))
    up = (0.58, 0.02, 0.16)
    lo = (0.6, 0.0, -0.14)
    # wishbones: two arms each from the chassis to the upright
    for (top, z, w) in ((True, 0.14, 0.22), (False, -0.12, 0.3)):
        end = up if top else lo
        for dy in (-w, w):
            tube("Arm", (0.0, dy, z), end, 0.018, c)
    tube("Pushrod", lo, (0.08, -0.05, 0.35), 0.016, c)
    tube("Track", (0.0, 0.18, -0.02), (0.6, 0.16, -0.02), 0.014, c)
    # upright, hub and the rocker + damper on the chassis side
    box("Upright", (0.06, 0.12, 0.36), (0.62, 0, 0.01), a, b=0.015)
    cyl("Hub", 0.09, 0.08, (0.69, 0, 0.0), ti, rot=(0, math.radians(90), 0), verts=32)
    cyl("Nut", 0.04, 0.05, (0.75, 0, 0.0), o, rot=(0, math.radians(90), 0), verts=6)
    box("Rocker", (0.04, 0.12, 0.1), (0.06, -0.05, 0.38), o, b=0.01)
    tube("Damper", (0.06, -0.05, 0.4), (-0.25, -0.05, 0.42), 0.03, y)
    tube("Spring", (-0.05, -0.05, 0.41), (-0.2, -0.05, 0.42), 0.042, d)
    box("Chassis", (0.06, 0.8, 0.7), (-0.03, 0, 0.15), c, b=0.02)
    camera_and_lights(None, None, elev=18, azim=42, lens=50)
    render("Suspension")


def brakes():
    reset()
    c, o, y, a, ti, d = CARBON(), ORANGE(), YELLOW(), ALU(), TITAN(), DARK()
    ax = (0, math.radians(90), 0)
    # carbon disc with its cooling holes as a darker ring of studs, the caliper hugging the top
    disc = cyl("Disc", 0.33, 0.035, (0, 0, 0), DISC(), rot=ax, verts=64)
    cyl("Bell", 0.16, 0.08, (0.04, 0, 0), a, rot=ax, verts=48)
    for k in range(48):
        ang = 2 * math.pi * k / 48
        r = 0.27 if k % 2 else 0.22
        cyl("Hole", 0.008, 0.04, (0.001, math.cos(ang) * r, math.sin(ang) * r), mat("Hole", (0.02, 0.02, 0.02), 0.9), rot=ax, verts=8)
    bm = bmesh.new()
    bmesh.ops.create_circle(bm, cap_ends=False, radius=0.34, segments=48)
    cal = box("Caliper", (0.13, 0.24, 0.1), (0, 0.0, 0.3), o, b=0.025)
    box("Logo", (0.135, 0.12, 0.03), (0, 0.0, 0.33), y, b=0.005)
    # the brake duct drum around the disc (cut away towards the camera)
    bpy.ops.mesh.primitive_cylinder_add(vertices=64, radius=0.42, depth=0.22, location=(-0.12, 0, 0), rotation=ax, end_fill_type="NOTHING")
    drum = bpy.context.active_object
    drum.data.materials.append(c)
    sol = drum.modifiers.new("s", "SOLIDIFY"); sol.thickness = 0.015
    bm = bmesh.new(); bm.from_mesh(drum.data)
    cut = [f for f in bm.faces if f.calc_center_median().y < -0.1 and f.calc_center_median().z > -0.25]
    bmesh.ops.delete(bm, geom=cut, context="FACES"); bm.to_mesh(drum.data); bm.free()
    box("Scoop", (0.18, 0.2, 0.16), (-0.15, 0.38, -0.25), c, b=0.03)
    cyl("Inlet", 0.07, 0.04, (-0.15, 0.48, -0.25), o, rot=(math.radians(90), 0, 0), verts=24)
    camera_and_lights(None, None, elev=12, azim=60, lens=50)
    render("Brakes")


for part in (front_wing, rear_wing, engine, gearbox, suspension, brakes):
    part()
