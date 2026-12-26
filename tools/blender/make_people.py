"""
Low-poly race-day people for the game, built procedurally in Blender (bpy).
Each model is ONE mesh whose UV.x encodes the body part (0 shirt/overalls, 1 skin, 2 trousers,
3 hair, 4 shoes, 5 cap, 6 dark kit); the game's shader colours each part per instance, so a single mesh per
pose gives thousands of different-looking people in a MultiMesh.
Pit crew (crew_*): in the style of the engineers on the pit wall (make_pitwall.py): square, a cube head with
a radio headset, the torso in team kit and dark trousers. Poses: stand, work, gun (kneeling at the wheel with
the gun), carry (holding a wheel, which the game takes from the F1 model) and lollipop.
Units: metres, Z up in Blender (exported +Y up), feet at Z=0, facing -Y in Blender (= +Z in glTF/Godot).
"""
import bpy, bmesh, math, sys, os
from mathutils import Vector, Matrix

OUT = sys.argv[sys.argv.index("--") + 1] if "--" in sys.argv else "/tmp/people"
os.makedirs(OUT, exist_ok=True)
SHIRT, SKIN, PANTS, HAIR, SHOES, CAP, DARK = range(7)

def add_box(bm, uv, center, size, part, rot=None, taper=1.0):
    """Box (optionally tapered at the top, rotated about its top centre) tagged with a body part."""
    cx, cy, cz = center; sx, sy, sz = (s / 2 for s in size)
    pts = []
    for z, k in ((-sz, 1.0), (sz, taper)):
        for x, y in ((-sx, -sy), (sx, -sy), (sx, sy), (-sx, sy)):
            pts.append(Vector((x * k, y * k, z)))
    if rot is not None:
        pivot = Vector((0, 0, sz))
        pts = [rot @ (p - pivot) + pivot for p in pts]
    verts = [bm.verts.new(Vector((cx, cy, cz)) + p) for p in pts]
    faces = [(0, 1, 2, 3), (7, 6, 5, 4), (0, 4, 5, 1), (1, 5, 6, 2), (2, 6, 7, 3), (3, 7, 4, 0)]
    for f in faces:
        face = bm.faces.new([verts[i] for i in f])
        for loop in face.loops:
            loop[uv].uv = ((part + 0.5) / 8.0, 0.5)

def add_limb(bm, uv, p0, p1, w, d, part):
    """Box from p0 to p1 (cross-section w x d), for arms and legs in any pose."""
    p0, p1 = Vector(p0), Vector(p1)
    axis = (p1 - p0)
    length = axis.length
    z = axis.normalized()
    ref = Vector((0, 1, 0)) if abs(z.y) < 0.9 else Vector((1, 0, 0))
    x = ref.cross(z).normalized(); y = z.cross(x).normalized()
    pts = []
    for t in (0, length):
        for a, b in ((-1, -1), (1, -1), (1, 1), (-1, 1)):
            pts.append(p0 + z * t + x * (a * w / 2) + y * (b * d / 2))
    verts = [bm.verts.new(q) for q in pts]
    for f in [(0, 1, 2, 3), (7, 6, 5, 4), (0, 4, 5, 1), (1, 5, 6, 2), (2, 6, 7, 3), (3, 7, 4, 0)]:
        face = bm.faces.new([verts[i] for i in f])
        for loop in face.loops:
            loop[uv].uv = ((part + 0.5) / 8.0, 0.5)

def add_head(bm, uv, center, r, part_skin=SKIN, hair=True, cap=False):
    """Low-poly head (8x5 sphere); top rows are hair (or a cap)."""
    seg, rings = 8, 5
    cx, cy, cz = center
    rows = []
    for i in range(rings + 1):
        phi = math.pi * i / rings
        z = r * math.cos(phi); rr = r * math.sin(phi)
        row = []
        for j in range(seg):
            th = 2 * math.pi * j / seg
            row.append(bm.verts.new((cx + rr * math.cos(th), cy + rr * math.sin(th) * 0.95, cz + z * 1.08)))
        rows.append(row)
    for i in range(rings):
        for j in range(seg):
            a, b = rows[i][j], rows[i][(j + 1) % seg]
            c, d = rows[i + 1][(j + 1) % seg], rows[i + 1][j]
            quad = [a, b, c, d] if i else None
            if i == 0:
                face = bm.faces.new([a, c, d]) if a != b else None
                face = bm.faces.new([a, b, c, d]) if face is None else face
            else:
                face = bm.faces.new(quad)
            top = i == 0 or (i == 1 and (cap or (hair and j not in (5, 6))))  # face (front, -Y) stays skin
            part = (CAP if cap else HAIR) if top else part_skin
            for loop in face.loops:
                loop[uv].uv = ((part + 0.5) / 8.0, 0.5)
    if cap:  # peak of the cap, towards the front (-Y)
        add_box(bm, uv, (cx, cy - r * 0.95, cz + r * 0.55), (r * 1.3, r * 0.9, r * 0.12), CAP)

def person(name, arms="down", mechanic=False, build=1.0):
    bpy.ops.wm.read_factory_settings(use_empty=True)
    mesh = bpy.data.meshes.new(name)
    obj = bpy.data.objects.new(name, mesh)
    bpy.context.scene.collection.objects.link(obj)
    bm = bmesh.new()
    uv = bm.loops.layers.uv.new("UVMap")
    w = build
    leg_part = SHIRT if mechanic else PANTS
    # legs + shoes
    for sx in (-0.095, 0.095):
        add_box(bm, uv, (sx * w, 0, 0.47), (0.15 * w, 0.17, 0.82), leg_part, taper=1.08)
        add_box(bm, uv, (sx * w, -0.03, 0.04), (0.15 * w, 0.27, 0.09), SHOES)
    # hips + torso
    add_box(bm, uv, (0, 0, 0.93), (0.36 * w, 0.21, 0.16), leg_part)
    add_box(bm, uv, (0, 0, 1.24), (0.40 * w, 0.23, 0.48), SHIRT, taper=1.12)
    # neck + head
    add_box(bm, uv, (0, 0, 1.52), (0.10, 0.10, 0.08), SKIN)
    add_head(bm, uv, (0, -0.01, 1.66), 0.115, cap=mechanic)
    # arms: upper (sleeve) + forearm (skin for fans in T-shirts, overalls for mechanics)
    fore = SHIRT if mechanic else SKIN
    for side in (-1, 1):
        sh = Vector((side * 0.24 * w, 0, 1.44))
        if arms == "up":          # cheering: both arms up in a V
            elbow = sh + Vector((side * 0.12, 0, 0.26))
            hand = elbow + Vector((side * 0.06, -0.02, 0.27))
        elif arms == "flag" and side > 0:   # marshal: right arm raised, holding the flag pole up
            elbow = sh + Vector((0.10, 0, 0.27))
            hand = elbow + Vector((0.04, -0.02, 0.27))
        elif arms == "work":      # forearms forward, holding a wheel gun / tyre
            elbow = sh + Vector((side * 0.03, 0, -0.29))
            hand = elbow + Vector((-side * 0.02, -0.27, 0.04))
        else:                     # relaxed
            elbow = sh + Vector((side * 0.05, 0, -0.29))
            hand = elbow + Vector((side * 0.02, -0.03, -0.27))
        add_limb(bm, uv, sh + Vector((0, 0, 0.04)), elbow, 0.11, 0.12, SHIRT)
        add_limb(bm, uv, elbow, hand, 0.095, 0.10, fore)
    bm.normal_update()
    bm.to_mesh(mesh)
    bm.free()
    for p in mesh.polygons: p.use_smooth = False
    path = os.path.join(OUT, name + ".glb")
    bpy.ops.object.select_all(action='DESELECT')
    obj.select_set(True)
    bpy.ops.export_scene.gltf(filepath=path, export_format='GLB', use_selection=True, export_yup=True,
                              export_materials='NONE', export_normals=True, export_texcoords=True)
    return path, len(mesh.polygons)

def crew(pose):
    """A pit crew member, built like the pit wall's engineers."""
    name = "crew_" + pose
    bpy.ops.wm.read_factory_settings(use_empty=True)
    mesh = bpy.data.meshes.new(name)
    obj = bpy.data.objects.new(name, mesh)
    bpy.context.scene.collection.objects.link(obj)
    bm = bmesh.new()
    uv = bm.loops.layers.uv.new("UVMap")
    box = lambda c, s, part: add_box(bm, uv, c, s, part)
    kneel = pose == "gun"
    hip = 0.50 if kneel else 0.86
    if kneel:
        add_limb(bm, uv, (0.11, 0.02, hip), (0.11, -0.12, 0.09), 0.19, 0.19, DARK)     # knee on the ground
        add_limb(bm, uv, (0.11, -0.18, 0.09), (0.11, 0.36, 0.09), 0.17, 0.17, DARK)
        add_limb(bm, uv, (-0.11, 0.08, hip), (-0.11, -0.42, hip), 0.19, 0.19, DARK)    # the other foot planted
        add_limb(bm, uv, (-0.11, -0.36, hip + 0.08), (-0.11, -0.36, 0.0), 0.17, 0.17, DARK)
        box((-0.11, -0.41, 0.05), (0.19, 0.30, 0.10), SHOES)
    else:
        for sx in (-0.11, 0.11):
            box((sx, 0, hip / 2 + 0.03), (0.18, 0.21, hip - 0.04), DARK)
            box((sx, -0.04, 0.05), (0.19, 0.30, 0.10), SHOES)
    # torso, cube head, headset
    box((0, 0, hip + 0.28), (0.44, 0.27, 0.58), SHIRT)
    box((0, 0, hip + 0.02), (0.45, 0.28, 0.06), DARK)                                  # belt
    head = hip + 0.72
    box((0, -0.02, head), (0.25, 0.26, 0.28), SKIN)
    box((0, 0.0, head + 0.16), (0.30, 0.07, 0.05), DARK)
    for sx in (-1, 1):
        box((sx * 0.15, -0.01, head), (0.07, 0.15, 0.15), DARK)
    box((-0.09, -0.17, head - 0.08), (0.14, 0.03, 0.03), DARK)                         # microphone
    # arms
    for side in (-1, 1):
        sh = Vector((side * 0.28, 0, hip + 0.48))
        if pose == "gun":
            elbow, hand = sh + Vector((side * 0.02, -0.16, -0.20)), Vector((side * 0.07, -0.50, 0.62))
        elif pose == "carry":
            elbow, hand = sh + Vector((side * 0.15, -0.06, -0.22)), Vector((side * 0.44, -0.36, 1.00))
        elif pose == "work":
            elbow, hand = sh + Vector((side * 0.03, -0.02, -0.28)), sh + Vector((-side * 0.02, -0.34, -0.24))
        elif pose == "lollipop" and side > 0:
            elbow, hand = sh + Vector((0.05, -0.18, -0.14)), sh + Vector((0.05, -0.46, -0.06))
        else:
            elbow, hand = sh + Vector((side * 0.03, 0, -0.28)), sh + Vector((side * 0.04, -0.03, -0.54))
        add_limb(bm, uv, sh + Vector((0, 0, 0.09)), elbow, 0.14, 0.15, SHIRT)
        add_limb(bm, uv, elbow + (elbow - hand).normalized() * 0.05, hand, 0.13, 0.13, SHIRT)
        d = (hand - elbow).normalized()
        add_limb(bm, uv, hand, hand + d * 0.09, 0.11, 0.11, DARK)                      # gloves
    if pose == "gun":
        box((0, -0.62, 0.64), (0.11, 0.24, 0.13), SHOES)
        box((0, -0.77, 0.64), (0.06, 0.10, 0.06), SHOES)
    elif pose == "lollipop":
        add_limb(bm, uv, (0.33, -0.40, 1.24), (0.33, -1.30, 1.36), 0.035, 0.035, SHOES)
        box((0.33, -1.34, 1.40), (0.05, 0.36, 0.36), CAP)
    bm.normal_update()
    bm.to_mesh(mesh)
    bm.free()
    for p in mesh.polygons: p.use_smooth = False
    bpy.ops.object.select_all(action='DESELECT')
    obj.select_set(True)
    bpy.ops.export_scene.gltf(filepath=os.path.join(OUT, name + ".glb"), export_format='GLB', use_selection=True, export_yup=True,
                              export_materials='NONE', export_normals=True, export_texcoords=True)
    return len(mesh.polygons)


def flag():
    """
    Marshal's flag: pole from the hand (origin) upwards, cloth hanging off its top on +X. UV.y = 1 marks
    the cloth (UV.x = 0 at the pole .. 1 at the free edge, for the game's waving shader), 0 the pole.
    """
    bpy.ops.wm.read_factory_settings(use_empty=True)
    mesh = bpy.data.meshes.new("flag")
    obj = bpy.data.objects.new("flag", mesh)
    bpy.context.scene.collection.objects.link(obj)
    bm = bmesh.new()
    uv = bm.loops.layers.uv.new("UVMap")
    def quad(pts, uvs):
        f = bm.faces.new([bm.verts.new(p) for p in pts])
        for loop, t in zip(f.loops, uvs): loop[uv].uv = t
        f2 = bm.faces.new([bm.verts.new(p) for p in reversed(pts)])
        for loop, t in zip(f2.loops, reversed(uvs)): loop[uv].uv = t
    # pole (a thin square tube)
    r, top = 0.018, 1.35
    for a, b in (((-r, -r), (r, -r)), ((r, -r), (r, r)), ((r, r), (-r, r)), ((-r, r), (-r, -r))):
        quad([Vector((a[0], a[1], -0.1)), Vector((b[0], b[1], -0.1)), Vector((b[0], b[1], top)), Vector((a[0], a[1], top))], [(0, 0)] * 4)
    # cloth, subdivided so it can ripple
    W, H, nx, ny = 0.9, 0.6, 6, 3
    for i in range(nx):
        for j in range(ny):
            x0, x1 = W * i / nx, W * (i + 1) / nx
            z0, z1 = top - H + H * j / ny, top - H + H * (j + 1) / ny
            quad([Vector((x0, 0, z0)), Vector((x1, 0, z0)), Vector((x1, 0, z1)), Vector((x0, 0, z1))],
                 [(x0 / W, 1), (x1 / W, 1), (x1 / W, 1), (x0 / W, 1)])
    bm.to_mesh(mesh); bm.free()
    obj.select_set(True)
    bpy.ops.export_scene.gltf(filepath=os.path.join(OUT, "flag.glb"), export_format='GLB', use_selection=True,
                              export_yup=True, export_materials='NONE', export_normals=True, export_texcoords=True)
    return len(mesh.polygons)

stats = {}
stats["flag"] = flag()
for name, arms, mech, build in [
    ("fan_standing", "down", False, 1.0),
    ("fan_cheering", "up", False, 1.0),
    ("fan_standing_wide", "down", False, 1.15),
    ("mechanic", "work", True, 1.05),
    ("mechanic_standing", "down", True, 1.05),
    ("marshal_flag", "flag", True, 1.05),
]:
    p, n = person(name, arms, mech, build)
    stats[name] = n
for pose in ("stand", "work", "gun", "carry", "lollipop"):
    stats["crew_" + pose] = crew(pose)
print("STATS", stats)
