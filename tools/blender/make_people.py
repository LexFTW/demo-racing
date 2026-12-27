"""
Low-poly race-day people for the game, built procedurally in Blender (bpy).
Each model is ONE mesh whose UV.x encodes the body part (0 shirt/overalls, 1 skin, 2 trousers,
3 hair, 4 shoes, 5 cap, 6 dark kit, 7 reflective band); the game's shader colours each part per instance, so a single mesh per
pose gives thousands of different-looking people in a MultiMesh.
Everybody is in the style of the engineers on the pit wall (make_pitwall.py): square, with a cube head. Fans
(fan_*), marshals (marshal_*, orange overalls with reflective bands) and the pit crew (crew_*): a radio headset, the torso in team kit and dark trousers. Poses: stand, work, gun (kneeling at the wheel with
the gun), carry (holding a wheel, which the game takes from the F1 model) and lollipop.
TV camera operators (cameraman_*, see make_tv_camera.py): film (both hands on the pan bars) and radio (one of them
on the headset, listening to the director).
Units: metres, Z up in Blender (exported +Y up), feet at Z=0, facing -Y in Blender (= +Z in glTF/Godot).
"""
import bpy, bmesh, math, sys, os
from mathutils import Vector, Matrix

OUT = sys.argv[sys.argv.index("--") + 1] if "--" in sys.argv else "/tmp/people"
os.makedirs(OUT, exist_ok=True)
SHIRT, SKIN, PANTS, HAIR, SHOES, CAP, DARK, BAND = range(8)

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

def export_mesh(name, bm, mesh, obj):
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces[:])   # outwards: the game culls back faces
    bm.to_mesh(mesh)
    bm.free()
    for p in mesh.polygons: p.use_smooth = False
    bpy.ops.object.select_all(action='DESELECT')
    obj.select_set(True)
    bpy.ops.export_scene.gltf(filepath=os.path.join(OUT, name + ".glb"), export_format='GLB', use_selection=True, export_yup=True,
                              export_materials='NONE', export_normals=True, export_texcoords=True)
    return len(mesh.polygons)


def person(name, arms="down", marshal=False, build=1.0):
    """A fan (T-shirt, bare forearms, hair) or a marshal (orange overalls with reflective bands, cap, gloves)."""
    bpy.ops.wm.read_factory_settings(use_empty=True)
    mesh = bpy.data.meshes.new(name)
    obj = bpy.data.objects.new(name, mesh)
    bpy.context.scene.collection.objects.link(obj)
    bm = bmesh.new()
    uv = bm.loops.layers.uv.new("UVMap")
    box = lambda c, s, part: add_box(bm, uv, c, s, part)
    w, hip = build, 0.86
    legs = SHIRT if marshal else PANTS
    for sx in (-0.11 * w, 0.11 * w):
        box((sx, 0, hip / 2 + 0.03), (0.18 * w, 0.21, hip - 0.04), legs)
        box((sx, -0.04, 0.05), (0.19 * w, 0.30, 0.10), SHOES)
        if marshal: box((sx, 0, 0.34), (0.19 * w, 0.22, 0.07), BAND)
    box((0, 0, hip + 0.28), (0.44 * w, 0.27, 0.58), SHIRT)
    if marshal:
        box((0, 0, hip + 0.02), (0.45 * w, 0.28, 0.05), DARK)
        box((0, 0, hip + 0.26), (0.45 * w, 0.28, 0.08), BAND)
    # cube head: hair on top and down the back, or a cap with its peak
    head = hip + 0.72
    box((0, -0.02, head), (0.25, 0.26, 0.28), SKIN)
    if marshal:
        box((0, -0.01, head + 0.13), (0.28, 0.29, 0.11), CAP)
        box((0, -0.21, head + 0.09), (0.24, 0.14, 0.03), CAP)
    else:
        box((0, 0.0, head + 0.14), (0.28, 0.30, 0.08), HAIR)
        box((0, 0.11, head + 0.03), (0.28, 0.08, 0.22), HAIR)
    for side in (-1, 1):
        sh = Vector((side * (0.22 * w + 0.06), 0, hip + 0.48))
        if arms == "up":                    # cheering: both arms up in a V
            elbow = sh + Vector((side * 0.10, 0, 0.27)); hand = elbow + Vector((side * 0.05, -0.02, 0.28))
        elif arms == "flag" and side > 0:   # the right arm raised with the flag pole (MarshalFlags.Hand)
            elbow = sh + Vector((0.07, 0, 0.32)); hand = Vector((0.392, -0.02, 1.98))
        elif arms == "work":
            elbow = sh + Vector((side * 0.03, -0.02, -0.28)); hand = sh + Vector((-side * 0.02, -0.34, -0.24))
        else:
            elbow = sh + Vector((side * 0.03, 0, -0.28)); hand = sh + Vector((side * 0.04, -0.03, -0.54))
        up = (sh - elbow).normalized() * 0.09
        add_limb(bm, uv, sh + up, elbow, 0.14, 0.15, SHIRT)
        add_limb(bm, uv, elbow, hand, 0.12, 0.12, SHIRT if marshal else SKIN)
        if marshal: add_limb(bm, uv, hand, hand + (hand - elbow).normalized() * 0.08, 0.11, 0.11, DARK)
    return export_mesh(name, bm, mesh, obj)


def crew(pose, prefix="crew_"):
    """A pit crew member, built like the pit wall's engineers."""
    name = prefix + pose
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
        elif pose == "film" or pose == "radio" and side < 0:      # the ends of the pan bars
            elbow, hand = sh + Vector((side * 0.06, -0.08, -0.24)), Vector((side * 0.20, -0.36, 1.21))
        elif pose == "radio":
            elbow, hand = sh + Vector((0.14, -0.10, -0.20)), Vector((0.22, -0.06, hip + 0.68))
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
    return export_mesh(name, bm, mesh, obj)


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
for name, arms, marshal, build in [
    ("fan_standing", "down", False, 1.0),
    ("fan_cheering", "up", False, 1.0),
    ("fan_standing_wide", "down", False, 1.15),
    ("marshal_work", "work", True, 1.0),
    ("marshal_standing", "down", True, 1.0),
    ("marshal_flag", "flag", True, 1.0),
]:
    stats[name] = person(name, arms, marshal, build)
for pose in ("stand", "work", "gun", "carry", "lollipop"):
    stats["crew_" + pose] = crew(pose)
for pose in ("film", "radio"):
    stats["cameraman_" + pose] = crew(pose, "cameraman_")
print("STATS", stats)
