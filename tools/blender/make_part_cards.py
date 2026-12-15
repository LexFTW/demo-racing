"""
Pictures of the six car parts for the Fábrica cards (assets/ui/parts/<Part>.png), Motorsport Manager style:
each part modelled on its own after the current (2026) F1 car, in carbon fibre with orange and yellow
details and gold heat foil, lit from the side and rendered in three-quarter view on a transparent background.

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
    bg.inputs["Strength"].default_value = 0.3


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
        ck.inputs["Color1"].default_value = (0.045, 0.047, 0.055, 1)
        ck.inputs["Color2"].default_value = (0.09, 0.093, 0.105, 1)
        nt.links.new(tc.outputs["Object"], ck.inputs["Vector"])
        nt.links.new(ck.outputs["Color"], bsdf.inputs["Base Color"])
        for key in ("Coat Weight", "Clearcoat"):
            if key in bsdf.inputs:
                bsdf.inputs[key].default_value = 0.12
                break
    _mats[name] = m
    return m


def CARBON(): return mat("Carbon", (0.05, 0.05, 0.06), 0.55, 0, carbon=True)
def ORANGE(): return mat("Orange", (0.75, 0.13, 0.005), 0.4)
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
    # lights placed relative to the camera: key above and to its right, cool fill to its left, warm rim behind
    def around(az_off, el_deg, dist):
        a_, e_ = az + math.radians(az_off), math.radians(el_deg)
        return Vector((math.sin(a_) * math.cos(e_), -math.cos(a_) * math.cos(e_), math.sin(e_))) * dist
    for (offset, energy, color, size) in (
        (around(45, 50, d * 1.2), 32, (1, 0.97, 0.92), 3),
        (around(-70, 25, d * 1.0), 14, (0.6, 0.75, 1.0), 4),
        (around(180, 40, d * 1.0), 45, (1, 0.85, 0.6), 2),
    ):
        l = bpy.data.lights.new("l", "AREA")
        l.energy = energy * d * d
        l.color = color
        l.size = size
        lo_ = bpy.data.objects.new("l", l)
        bpy.context.collection.objects.link(lo_)
        lo_.location = t + offset
        lo_.rotation_euler = (t - lo_.location).to_track_quat("-Z", "Y").to_euler()


def render(name):
    os.makedirs(OUT, exist_ok=True)
    path = os.path.abspath(os.path.join(OUT, name + ".png"))
    bpy.context.scene.render.filepath = path
    bpy.ops.render.render(write_still=True)
    print("RENDER", path)



def GOLD():
    """Gold heat-shield foil: metallic, crinkled by a noise bump."""
    if "Gold" in _mats: return _mats["Gold"]
    m = mat("Gold", (0.95, 0.68, 0.25), 0.28, 1.0)
    nt = m.node_tree
    bsdf = nt.nodes["Principled BSDF"]
    noise = nt.nodes.new("ShaderNodeTexNoise")
    noise.inputs["Scale"].default_value = 60
    bump = nt.nodes.new("ShaderNodeBump")
    bump.inputs["Strength"].default_value = 0.35
    nt.links.new(noise.outputs["Fac"], bump.inputs["Height"])
    nt.links.new(bump.outputs["Normal"], bsdf.inputs["Normal"])
    return m


def LIGHT():
    if "Light" in _mats: return _mats["Light"]
    m = mat("Light", (1, 0.05, 0.03), 0.3)
    bsdf = m.node_tree.nodes["Principled BSDF"]
    for key in ("Emission Color", "Emission"):
        if key in bsdf.inputs:
            bsdf.inputs[key].default_value = (1, 0.06, 0.03, 1)
            break
    bsdf.inputs["Emission Strength"].default_value = 6
    return m


def smooth(a, b, x):
    t = max(0.0, min(1.0, (x - a) / (b - a)))
    return t * t * (3 - 2 * t)


def element(name, m, x0, x1, y, z, chord, angle, thick=0.07, steps=48):
    """A wing element along X from x0 to x1. y(x), z(x) place its leading edge, chord(x) and angle(x) (radians,
    negative lifts the trailing edge) shape it. Airflow runs from +Y to -Y; the section is cambered for downforce."""
    up, lo = airfoil(1.0, thick)
    ring = up + list(reversed(lo))[1:-1]
    bm = bmesh.new()
    rows = []
    for k in range(steps + 1):
        x = x0 + (x1 - x0) * k / steps
        c, a = chord(x), angle(x)
        rot = Matrix.Rotation(a, 3, "X")
        row = []
        for (cx, cz) in ring:
            v = rot @ Vector((0, -cx * c, -cz * c))
            row.append(bm.verts.new((x, y(x) + v.y, z(x) + v.z)))
        rows.append(row)
    nr = len(ring)
    for k in range(steps):
        for i in range(nr):
            j = (i + 1) % nr
            bm.faces.new((rows[k][i], rows[k][j], rows[k + 1][j], rows[k + 1][i]))
    bm.faces.new(list(reversed(rows[0])))
    bm.faces.new(rows[-1])
    return obj(name, bm, m)


def loft(name, m, sections, n=28):
    """A smooth body through superellipse sections (y, x, z, half width, half height, power) taken along Y."""
    bm = bmesh.new()
    rings = []
    for (y, x, z, w, h, pw) in sections:
        ring = []
        for i in range(n):
            a = 2 * math.pi * i / n
            ca, sa = math.cos(a), math.sin(a)
            ex = 2 / pw
            ring.append(bm.verts.new((x + w * math.copysign(abs(ca) ** ex, ca), y, z + h * math.copysign(abs(sa) ** ex, sa))))
        rings.append(ring)
    for k in range(len(rings) - 1):
        for i in range(n):
            j = (i + 1) % n
            bm.faces.new((rings[k][i], rings[k][j], rings[k + 1][j], rings[k + 1][i]))
    bm.faces.new(list(reversed(rings[0])))
    bm.faces.new(rings[-1])
    return obj(name, bm, m)


def plate(name, m, x, profile, thick=0.015):
    """A flat plate in the YZ plane at x, outlined by (y, z) points."""
    bm = bmesh.new()
    f = bm.faces.new([bm.verts.new((x - thick / 2, yy, zz)) for (yy, zz) in profile])
    ext = bmesh.ops.extrude_face_region(bm, geom=[f])
    bmesh.ops.translate(bm, vec=(thick, 0, 0), verts=[v for v in ext["geom"] if isinstance(v, bmesh.types.BMVert)])
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces[:])
    o = obj(name, bm, m)
    for p in o.data.polygons: p.use_smooth = False
    return o


def arm(name, a, b, r, m, flat=2.6):
    """A suspension arm: a tube from a to b with an aerofoil-like flattened section, wide side horizontal."""
    a, b = Vector(a), Vector(b)
    d = b - a
    bpy.ops.mesh.primitive_cylinder_add(vertices=16, radius=r, depth=d.length, location=(0, 0, 0))
    o = bpy.context.active_object
    o.name = name
    o.scale = (flat, 1 / flat ** 0.5, 1)
    bpy.ops.object.transform_apply(scale=True)
    o.data.materials.append(m)
    for p in o.data.polygons: p.use_smooth = True
    o.location = (a + b) / 2
    o.rotation_mode = "QUATERNION"
    o.rotation_quaternion = d.to_track_quat("Z", "Y")
    return o


# ---------------------------------------------------------------- parts

def front_wing():
    """2026 front wing: a main plane and three flaps (the top two are the active-aero elements), the 500 mm
    neutral centre flat and low, the outboard sections sweeping back and climbing hard to meet tall endplates
    with a footplate under them; the long, narrow nose sits on the main plane."""
    reset()
    c, o, y = CARBON(), ORANGE(), YELLOW()
    half = 0.92
    out = lambda x: smooth(0.3, 0.95, abs(x))     # 0 across the neutral centre, 1 at the endplate
    els = (  # leading edge y, z, chord, angle (deg), outboard: rise, sweep back, extra angle
        (0.00, 0.000, 0.30, -4, 0.03, 0.00, -2),
        (-0.25, 0.040, 0.17, -14, 0.07, 0.04, -8),
        (-0.39, 0.085, 0.145, -26, 0.12, 0.07, -10),
        (-0.50, 0.135, 0.13, -38, 0.17, 0.10, -10),
    )
    for k, (y0, z0, ch, ang, rise, sweep, extra) in enumerate(els):
        element(f"Element{k}", o if k >= 2 else c, -half, half,
                y=lambda x, y0=y0, sweep=sweep: y0 - sweep * out(x),
                z=lambda x, z0=z0, rise=rise: z0 + rise * out(x) ** 1.4,
                chord=lambda x, ch=ch, k=k: ch * (1 - (0.1 if k else 0.25) * out(x)),
                angle=lambda x, ang=ang, extra=extra: math.radians(ang + extra * out(x)),
                thick=0.08 if k == 0 else 0.065)
    for s in (-1, 1):
        plate("Endplate", c, s * (half + 0.01), [(0.06, -0.03), (-0.62, -0.03), (-0.72, 0.08), (-0.74, 0.36), (-0.68, 0.47),
                                                 (-0.55, 0.49), (-0.4, 0.42), (-0.12, 0.16), (0.05, 0.05)], thick=0.02)
        box("Trim", (0.026, 0.2, 0.022), (s * (half + 0.01), -0.62, 0.485), y, rot=(math.radians(-8), 0, 0), b=0.005)
        box("Foot", (0.16, 0.7, 0.014), (s * (half - 0.07), -0.33, -0.034), c, b=0.004)
        box("Canard", (0.1, 0.12, 0.01), (s * (half - 0.07), -0.66, 0.2), c, rot=(math.radians(-25), 0, 0), b=0.003)
    # long, narrow nose: the flat tip on the main plane, rising back towards the chassis
    # the nose rides above the flaps across the centre: tip on the main plane, clear of the top flap behind
    loft("Nose", c, [(0.03, 0, 0.06, 0.055, 0.02, 3.2), (-0.12, 0, 0.095, 0.07, 0.035, 3.0), (-0.35, 0, 0.19, 0.08, 0.055, 2.6),
                     (-0.65, 0, 0.3, 0.09, 0.07, 2.5), (-1.05, 0, 0.38, 0.105, 0.085, 2.5)])
    loft("NoseStripe", o, [(-0.78, 0, 0.329, 0.096, 0.076, 2.5), (-0.88, 0, 0.347, 0.1, 0.08, 2.5)])
    for s in (-1, 1):   # the pillars that hang the flaps under the nose
        box("Pillar", (0.012, 0.3, 0.12), (s * 0.06, -0.4, 0.17), c, rot=(math.radians(-20), 0, 0), b=0.003)
    camera_and_lights(None, None, elev=float(os.environ.get("EL", 30)), azim=float(os.environ.get("AZ", 138)), lens=55)
    render("FrontWing")


def rear_wing():
    """2026 rear wing: a spoon-shaped main plane and flap (the moving element of the active aero), rounded
    endplates, a single swan-neck pylon over the leading edge, the crash structure and its rain light."""
    reset()
    c, o, y = CARBON(), ORANGE(), YELLOW()
    half = 0.48
    edge = lambda x: (abs(x) / half) ** 2
    element("Main", c, -half, half, y=lambda x: 0.0, z=lambda x: 0.6 + 0.05 * edge(x),
            chord=lambda x: 0.34 - 0.05 * edge(x), angle=lambda x: math.radians(-7), thick=0.08)
    element("Flap", o, -half, half, y=lambda x: -0.3, z=lambda x: 0.73 + 0.04 * edge(x),
            chord=lambda x: 0.2, angle=lambda x: math.radians(-34), thick=0.07)
    for s in (-1, 1):
        plate("Endplate", c, s * (half + 0.01), [(0.12, 0.38), (-0.48, 0.38), (-0.6, 0.48), (-0.62, 0.86), (-0.55, 0.97),
                                                 (-0.4, 1.0), (-0.05, 1.0), (0.1, 0.93), (0.15, 0.75)], thick=0.018)
        box("Trim", (0.024, 0.45, 0.02), (s * (half + 0.01), -0.27, 0.995), y, b=0.005)
    # swan neck: up the front of the crash structure, over the leading edge, onto the top of the main plane
    box("Pylon", (0.024, 0.07, 0.42), (0, 0.16, 0.43), c, b=0.008)
    box("Neck", (0.024, 0.2, 0.05), (0, 0.08, 0.66), c, rot=(math.radians(-12), 0, 0), b=0.008)
    loft("Crash", c, [(0.45, 0, 0.2, 0.15, 0.13, 2.2), (0.1, 0, 0.2, 0.12, 0.11, 2.2), (-0.2, 0, 0.2, 0.08, 0.075, 2.2)])
    box("RainLight", (0.1, 0.02, 0.05), (0, -0.2, 0.2), LIGHT(), b=0.004)
    camera_and_lights(None, None, elev=34, azim=-36, lens=55)
    render("RearWing")


def engine():
    """1.6 V6 turbo hybrid: 90° banks with carbon cam covers, gold-foil exhaust headers into the turbo, the
    carbon plenum between the banks, the MGU-K on the side."""
    reset()
    c, o, y, a, ti, d, g = CARBON(), ORANGE(), YELLOW(), ALU(), TITAN(), DARK(), GOLD()
    box("Block", (0.34, 0.68, 0.2), (0, 0, 0.1), a, b=0.02)
    box("Sump", (0.26, 0.6, 0.06), (0, 0, -0.02), d, b=0.015)
    for s in (-1, 1):
        th = s * math.radians(45)
        nrm = Vector((math.sin(th), 0, math.cos(th)))
        head = Vector((s * 0.15, 0, 0.3))
        box("Head", (0.2, 0.64, 0.17), head, a, rot=(0, th, 0), b=0.02)
        box("Cover", (0.15, 0.6, 0.05), head + nrm * 0.105, c, rot=(0, th, 0), b=0.02)
        box("Script", (0.04, 0.3, 0.005), head + nrm * 0.131 + Vector((0, 0.08, 0)), o, rot=(0, th, 0), b=0.002)
        for k in range(3):
            yy = -0.2 + k * 0.2
            port = Vector((s * 0.31, yy, 0.2))
            mid = Vector((s * 0.36, yy - 0.06, 0.08))
            col = Vector((s * 0.3, -0.42, 0.1))
            tube("Header", port, mid, 0.032, g)
            tube("Header", mid, col, 0.032, g)
        tube("Collector", (s * 0.3, -0.42, 0.1), (s * 0.08, -0.5, 0.2), 0.05, g)
        bpy.ops.mesh.primitive_uv_sphere_add(radius=0.055, location=(s * 0.3, -0.42, 0.1))
        bpy.context.active_object.data.materials.append(g)
    loft("Plenum", c, [(0.32, 0, 0.47, 0.06, 0.05, 2.5), (0.2, 0, 0.5, 0.11, 0.09, 2.5), (-0.2, 0, 0.5, 0.11, 0.09, 2.5),
                       (-0.32, 0, 0.47, 0.07, 0.05, 2.5)])
    # turbo at the back: turbine in foil, the tailpipe out of it
    bpy.ops.mesh.primitive_torus_add(major_radius=0.1, minor_radius=0.06, location=(0, -0.52, 0.22), rotation=(math.radians(90), 0, 0))
    t = bpy.context.active_object; t.data.materials.append(g)
    cyl("TurbineCore", 0.1, 0.1, (0, -0.52, 0.22), ti, rot=(math.radians(90), 0, 0), verts=24)
    tube("Tailpipe", (0, -0.55, 0.22), (0, -0.82, 0.3), 0.055, ti, verts=24)
    tube("Wastegate", (0.05, -0.55, 0.28), (0.07, -0.78, 0.4), 0.02, ti)
    cyl("MGUK", 0.08, 0.2, (-0.25, 0.22, 0.08), o, rot=(math.radians(90), 0, 0), verts=28)
    cyl("MGUKcap", 0.06, 0.03, (-0.25, 0.33, 0.08), y, rot=(math.radians(90), 0, 0), verts=24)
    cyl("Flange", 0.17, 0.04, (0, 0.36, 0.15), a, rot=(math.radians(90), 0, 0), verts=40)
    camera_and_lights(None, None, elev=28, azim=-140, lens=55)
    render("Engine")


def gearbox():
    """8-speed seamless-shift gearbox: carbon casing tapering back from the bell housing, driveshafts out
    of the diff, the rear crash structure and rain light, a gold-foil heat shield over the front."""
    reset()
    c, o, y, a, ti, d, g = CARBON(), ORANGE(), YELLOW(), ALU(), TITAN(), DARK(), GOLD()
    loft("Casing", c, [(0.05, 0, 0.17, 0.17, 0.16, 3.0), (-0.15, 0, 0.17, 0.15, 0.15, 3.0), (-0.4, 0, 0.17, 0.11, 0.12, 3.0),
                       (-0.6, 0, 0.17, 0.09, 0.1, 3.0)])
    cyl("Bell", 0.2, 0.06, (0, 0.08, 0.17), a, rot=(math.radians(90), 0, 0), verts=48)
    loft("Shield", g, [(0.05, 0, 0.26, 0.15, 0.08, 3.0), (-0.2, 0, 0.25, 0.135, 0.075, 3.0)], n=32)
    loft("Crash", c, [(-0.6, 0, 0.17, 0.09, 0.1, 2.2), (-0.85, 0, 0.17, 0.075, 0.08, 2.2), (-1.05, 0, 0.17, 0.055, 0.06, 2.2)])
    box("RainLight", (0.07, 0.015, 0.04), (0, -1.06, 0.17), LIGHT(), b=0.004)
    box("Pylon", (0.024, 0.08, 0.3), (0, -0.62, 0.42), c, b=0.008)
    for s in (-1, 1):
        cyl("Diff", 0.075, 0.06, (s * 0.15, -0.25, 0.12), a, rot=(0, math.radians(90), 0), verts=28)
        tube("Driveshaft", (s * 0.18, -0.25, 0.12), (s * 0.62, -0.28, 0.1), 0.026, ti)
        cyl("Tripod", 0.055, 0.09, (s * 0.2, -0.25, 0.12), o, rot=(0, math.radians(90), 0), verts=24)
        cyl("CV", 0.05, 0.09, (s * 0.63, -0.28, 0.1), d, rot=(0, math.radians(90), 0), verts=24)
        for (yy, zz) in ((-0.35, 0.3), (-0.5, 0.05)):
            box("Pickup", (0.05, 0.05, 0.04), (s * 0.1, yy, zz), a, b=0.008)
    box("Hydraulics", (0.12, 0.12, 0.06), (0.1, -0.35, 0.29), o, b=0.012)
    tube("Line", (0.1, -0.35, 0.32), (0.04, -0.1, 0.34), 0.008, y)
    camera_and_lights(None, None, elev=24, azim=-38, lens=55)
    render("Gearbox")


def suspension():
    """Front push-rod suspension: aerofoil wishbones and track rod from the monocoque to the upright, the
    pushrod up to the rocker and the damper on top of the chassis."""
    reset()
    c, o, y, a, ti, d = CARBON(), ORANGE(), YELLOW(), ALU(), TITAN(), DARK()
    up, lo = (0.62, 0.0, 0.2), (0.64, 0.0, -0.13)
    for dy in (-0.24, 0.2):
        arm("Upper", (0.05, dy, 0.32), up, 0.017, c)
    for dy in (-0.32, 0.26):
        arm("Lower", (0.05, dy, 0.02), lo, 0.019, c)
    arm("Track", (0.05, 0.14, 0.12), (0.63, 0.13, 0.06), 0.014, c)
    arm("Pushrod", (0.6, -0.01, -0.1), (0.05, -0.03, 0.47), 0.016, c, flat=1.8)
    box("Upright", (0.06, 0.13, 0.38), (0.66, 0, 0.03), a, b=0.02)
    cyl("Drum", 0.17, 0.13, (0.75, 0, 0.03), c, rot=(0, math.radians(90), 0), verts=40)
    cyl("Hub", 0.07, 0.1, (0.85, 0, 0.03), ti, rot=(0, math.radians(90), 0), verts=32)
    cyl("Nut", 0.045, 0.05, (0.92, 0, 0.03), o, rot=(0, math.radians(90), 0), verts=6)
    # the side of the monocoque with the rocker and damper on top
    # pick-up brackets on the chassis side (the monocoque itself is left out, as on MM4's card)
    for (yy, zz) in ((-0.24, 0.32), (0.2, 0.32), (-0.32, 0.02), (0.26, 0.02), (0.14, 0.12)):
        box("Bracket", (0.05, 0.05, 0.05), (0.03, yy, zz), a, b=0.01)
    box("RockerMount", (0.05, 0.14, 0.04), (0.04, -0.03, 0.455), a, b=0.008)
    box("Rocker", (0.06, 0.12, 0.08), (0.05, -0.03, 0.5), o, b=0.012)
    tube("Damper", (0.04, -0.03, 0.53), (-0.12, -0.32, 0.55), 0.028, y)
    tube("Body", (-0.04, -0.15, 0.54), (-0.1, -0.27, 0.55), 0.038, d)
    camera_and_lights(None, None, elev=float(os.environ.get("EL", 38)), azim=float(os.environ.get("AZ", 135)), lens=50)
    render("Suspension")


def brakes():
    """Carbon-carbon brake: a thick disc drilled with rows of tiny radial cooling holes, the monobloc caliper,
    the bell, and the carbon brake-duct drum cut away to show them."""
    reset()
    c, o, y, a, ti, d = CARBON(), ORANGE(), YELLOW(), ALU(), TITAN(), DARK()
    ax = (0, math.radians(90), 0)
    disc_m = mat("CarbonCeramic", (0.06, 0.055, 0.055), 0.8, 0.0)
    hole = mat("Hole", (0.0, 0.0, 0.0), 1.0)
    R, T = 0.33, 0.08
    cyl("Disc", R, T, (0, 0, 0), disc_m, rot=ax, verts=96)
    bpy.ops.mesh.primitive_torus_add(major_radius=R - 0.065, minor_radius=0.004, location=(T / 2 + 0.001, 0, 0), rotation=ax)
    bpy.context.active_object.data.materials.append(hole)   # the step where the pads stop
    for row in range(3):
        xx = -T / 2 + T * (row + 1) / 4
        for k in range(90):
            ang = 2 * math.pi * (k + 0.5 * row) / 90
            dirv = Vector((0, math.cos(ang), math.sin(ang)))
            tube("Hole", Vector((xx, 0, 0)) + dirv * (R - 0.004), Vector((xx, 0, 0)) + dirv * (R + 0.002), 0.0055, hole, verts=8)
    # bell with its drive pegs
    cyl("Bell", 0.17, 0.12, (0.08, 0, 0), a, rot=ax, verts=48)
    cyl("BellFace", 0.12, 0.02, (0.15, 0, 0), ti, rot=ax, verts=48)
    for k in range(12):
        ang = 2 * math.pi * k / 12
        cyl("Peg", 0.012, 0.03, (0.03, math.cos(ang) * 0.185, math.sin(ang) * 0.185), ti, rot=ax, verts=10)
    # monobloc caliper over the back of the disc
    cal_rot = (math.radians(35), 0, 0)
    box("Caliper", (0.18, 0.3, 0.1), (0, -0.17, 0.27), o, rot=cal_rot, b=0.03)
    box("Logo", (0.185, 0.14, 0.03), (0, -0.16, 0.31), y, rot=cal_rot, b=0.006)
    # brake-duct drum, cut away on the camera side
    bpy.ops.mesh.primitive_cylinder_add(vertices=72, radius=0.44, depth=0.26, location=(-0.1, 0, 0), rotation=ax, end_fill_type="NOTHING")
    drum = bpy.context.active_object
    drum.data.materials.append(c)
    bm = bmesh.new(); bm.from_mesh(drum.data)
    cut = [f for f in bm.faces if f.calc_center_median().y < 0.05 or f.calc_center_median().z < -0.15]
    bmesh.ops.delete(bm, geom=cut, context="FACES"); bm.to_mesh(drum.data); bm.free()
    sol = drum.modifiers.new("s", "SOLIDIFY"); sol.thickness = 0.015
    loft("Scoop", c, [(0.3, -0.18, -0.28, 0.06, 0.09, 2.5), (0.55, -0.18, -0.3, 0.08, 0.12, 2.5)])
    camera_and_lights(None, None, elev=16, azim=62, lens=50)
    render("Brakes")


ONLY = os.environ.get("PART")  # e.g. PART=suspension renders just that one
for part in (front_wing, rear_wing, engine, gearbox, suspension, brakes):
    if not ONLY or part.__name__ == ONLY:
        part()
