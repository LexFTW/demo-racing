"""
Low-poly race-day people for the game, built procedurally in Blender (bpy).
Each model is ONE mesh whose UV.x encodes the body part (0 shirt/overalls, 1 skin, 2 trousers,
3 hair, 4 shoes, 5 cap, 6 dark kit, 7 reflective band); the game's shader colours each part per instance, so a single mesh per
pose gives thousands of different-looking people in a MultiMesh.
Everybody is made of the same rounded shapes as the engineers on the pit wall (figure.py). Fans (fan_*, and fan_*_low for
the stands across the track), marshals (marshal_*, orange overalls with reflective bands) and the pit crew (crew_*): a
full-face helmet and the torso in team colours, dark trousers. The game swings legs and arms by where they are
(CrowdBuilder.RunCode): legs within 0.212 of the middle below 0.87, arms beyond 0.205 below 1.30. Poses: stand, work, gun (kneeling at the wheel with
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

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import figure as fig  # noqa: E402


class Model:
    """One mesh whose UV.x says the body part."""
    def __init__(self, name):
        bpy.ops.wm.read_factory_settings(use_empty=True)
        self.name, self.bm = name, bmesh.new()
        self.uv = self.bm.loops.layers.uv.new("UVMap")
        self.mesh = bpy.data.meshes.new(name)
        self.obj = bpy.data.objects.new(name, self.mesh)
        bpy.context.scene.collection.objects.link(self.obj)
        self.known = {}

    def __call__(self, pts, part):
        # Points shared within a part, so it shades smoothly; parts stay apart.
        vs = []
        for p in pts:
            key = (part, round(p[0], 5), round(p[1], 5), round(p[2], 5))
            v = self.known.get(key)
            if v is None: v = self.known[key] = self.bm.verts.new(Vector(p))
            if v not in vs: vs.append(v)
        if len(vs) < 3: return
        try: f = self.bm.faces.new(vs)
        except ValueError: return
        f.smooth = True
        for loop in f.loops: loop[self.uv].uv = ((part + 0.5) / 8.0, 0.5)

    def export(self):
        bmesh.ops.recalc_face_normals(self.bm, faces=self.bm.faces[:])   # outwards: the game culls back faces
        self.bm.to_mesh(self.mesh); self.bm.free()
        bpy.ops.object.select_all(action='DESELECT')
        self.obj.select_set(True); bpy.context.view_layer.objects.active = self.obj
        bpy.ops.object.shade_smooth_by_angle(angle=math.radians(55))
        for md in list(self.obj.modifiers): bpy.ops.object.modifier_apply(modifier=md.name)
        bpy.ops.export_scene.gltf(filepath=os.path.join(OUT, self.name + ".glb"), export_format='GLB', use_selection=True, export_yup=True,
                                  export_materials='NONE', export_normals=True, export_texcoords=True)
        return sum(len(p.vertices) - 2 for p in self.mesh.polygons)


HIP = 0.86


def person(name, arms="down", marshal=False, build=1.0, low=False):
    """A fan (T-shirt, bare forearms, hair) or a marshal (orange overalls with reflective bands, cap, gloves).
    low: the same one with a third of the faces, for the far side of the track."""
    m = Model(name)
    limb, body = (4, 6) if low else (5, 8) if not marshal else (8, 12)
    w = build
    for sx in (-0.1, 0.1):
        if low: fig.tube(m, [((sx, 0, 0.0), 0.062), ((sx, 0, 0.885), 0.092)], PANTS, 4)
        else:
            fig.leg(m, sx, SHIRT if marshal else PANTS, limb, 1.0 if w == 1 else 1.08)
            fig.shoe(m, sx, SHOES, limb)
        if marshal:
            for z in (0.24, 0.33): fig.column(m, [(0.014, z, 0.069, 0.069), (0.014, z + 0.045, 0.070, 0.070)], BAND, 8, sx)
    if low: fig.column(m, [(0, 0.872, 0.168 * w, 0.115), (0, 1.32, 0.232 * w, 0.122), (0, 1.46, 0.085, 0.07), (0, 1.52, 0.05, 0.05)], SHIRT, body, 0, 2.5)
    else: fig.hips(m, HIP, SHIRT if marshal else PANTS, body, w); fig.torso(m, HIP, SHIRT, body, w)
    if marshal:
        fig.belt(m, HIP, 0.055, 0.045, DARK)
        fig.belt(m, HIP, 0.20, 0.06, BAND); fig.belt(m, HIP, 0.33, 0.06, BAND)
    if low:
        fig.ball(m, (0, -0.01, 1.60), fig.HEAD, SKIN, 6, 4)
        fig.ball(m, (0, 0.004, 1.615), [k * 1.1 for k in fig.HEAD], HAIR, 6, 4, lambda d: d.z > 0.3 and (d.y > -0.3 or d.z > 0.6) or d.y > 0.3 and d.z > -0.5)
    else: fig.head(m, 1.60, SKIN, None if marshal else HAIR, 12 if marshal else 8, 8 if marshal else 6)
    if marshal: fig.cap(m, 1.60, CAP)
    for side in (-1, 1):
        sh = Vector((side * (0.045 + 0.22 * w), 0, HIP + 0.48))
        if arms == "up":                    # cheering: both arms up in a V
            elbow = sh + Vector((side * 0.10, 0, 0.25)); hand = elbow + Vector((side * 0.04, -0.03, 0.26))
        elif arms == "flag" and side > 0:   # the right arm raised with the flag pole (MarshalFlags.Hand)
            elbow = sh + Vector((0.075, 0, 0.30)); hand = Vector((0.392, -0.02, 1.95))
        elif arms == "work":
            elbow = sh + Vector((side * 0.03, -0.02, -0.28)); hand = sh + Vector((-side * 0.02, -0.34, -0.24))
        else:
            elbow = sh + Vector((side * 0.03, 0.01, -0.27)); hand = sh + Vector((side * 0.04, -0.05, -0.51))
        if low:
            fig.tube(m, [(sh + Vector((0, 0, 0.04)), 0.058), (elbow, 0.046)], SHIRT, 4)
            fig.tube(m, [(elbow, 0.042), (hand + (hand - elbow).normalized() * 0.08, 0.036)], SKIN, 4)
        else: fig.arm(m, sh, elbow, hand, SHIRT, SHIRT if marshal else SKIN, DARK if marshal else SKIN, limb)
    return m.export()


def crew(pose, prefix="crew_"):
    """A pit crew member: team overalls, dark trousers and gloves, a full-face helmet; the TV crew, bareheaded with a headset."""
    m = Model(prefix + pose)
    kneel = pose == "gun"
    hip = 0.50 if kneel else HIP
    if kneel:
        fig.tube(m, [((0.10, 0.02, hip + 0.03), 0.092), ((0.11, -0.05, 0.28), 0.080), ((0.11, -0.12, 0.075), 0.068), ((0.11, 0.02, 0.065), 0.064), ((0.11, 0.30, 0.055), 0.050)], DARK)   # knee on the ground
        fig.ball(m, (0.11, 0.36, 0.07), (0.05, 0.06, 0.07), SHOES, 8, 5)
        fig.tube(m, [((-0.10, 0.06, hip + 0.03), 0.092), ((-0.11, -0.20, hip + 0.02), 0.082), ((-0.11, -0.39, hip - 0.01), 0.068), ((-0.11, -0.38, 0.27), 0.064), ((-0.11, -0.36, 0.05), 0.050)], DARK)
        fig.shoe(m, -0.11, SHOES, 8, -0.37)
    else:
        for sx in (-0.1, 0.1): fig.leg(m, sx, DARK, 8); fig.shoe(m, sx, SHOES, 8)
    fig.hips(m, hip, DARK); fig.torso(m, hip, SHIRT)
    fig.belt(m, hip, 0.055, 0.045, SHOES)
    head = hip + 0.745
    if prefix == "crew_":
        fig.helmet(m, head, CAP, DARK, BAND, DARK, k=0.94)
        fig.belt(m, hip, 0.30, 0.035, BAND, grow=1.015)                                 # a pale pinstripe across the chest
    else:
        fig.head(m, head, SKIN, HAIR); fig.headset(m, head, DARK)
    for side in (-1, 1):
        sh = Vector((side * 0.265, 0, hip + 0.48))
        if pose == "gun":
            elbow, hand = sh + Vector((side * 0.02, -0.16, -0.20)), Vector((side * 0.07, -0.47, 0.62))
        elif pose == "carry":
            elbow, hand = sh + Vector((side * 0.15, -0.06, -0.22)), Vector((side * 0.44, -0.34, 1.00))
        elif pose == "work":
            elbow, hand = sh + Vector((side * 0.03, -0.02, -0.28)), sh + Vector((-side * 0.02, -0.34, -0.24))
        elif pose == "film" or pose == "radio" and side < 0:      # the ends of the pan bars
            elbow, hand = sh + Vector((side * 0.06, -0.08, -0.24)), Vector((side * 0.20, -0.34, 1.21))
        elif pose == "radio":
            elbow, hand = sh + Vector((0.12, -0.10, -0.18)), Vector((0.17, -0.05, hip + 0.68))
        elif pose == "lollipop" and side > 0:
            elbow, hand = sh + Vector((0.05, -0.18, -0.14)), sh + Vector((0.06, -0.42, -0.06))
        else:
            elbow, hand = sh + Vector((side * 0.03, 0.01, -0.27)), sh + Vector((side * 0.04, -0.05, -0.51))
        fig.arm(m, sh, elbow, hand, SHIRT, SHIRT, DARK)
    if pose == "gun":
        fig.tube(m, [((0, -0.50, 0.65), 0.040), ((0, -0.52, 0.65), 0.058), ((0, -0.70, 0.65), 0.056), ((0, -0.74, 0.65), 0.036), ((0, -0.82, 0.65), 0.034)], SHOES, 10)
        fig.tube(m, [((0, -0.56, 0.62), 0.026), ((0, -0.55, 0.50), 0.024)], SHOES, 6)
        fig.tube(m, [((0, -0.66, 0.65), 0.060), ((0, -0.68, 0.65), 0.060)], BAND, 10)
    elif pose == "lollipop":
        fig.tube(m, [((0.325, -0.36, 1.27), 0.016), ((0.325, -1.30, 1.38), 0.016)], SHOES, 6)
        ring = lambda y, r: [Vector((0.325 + r * math.cos(2 * math.pi * k / 18), y, 1.42 + r * math.sin(2 * math.pi * k / 18))) for k in range(18)]
        fig.loft(m, [ring(-1.375, 0.17), ring(-1.375, 0.20), ring(-1.325, 0.20), ring(-1.325, 0.17)], BAND, False)
        fig.loft(m, [ring(-1.365, 0.172), ring(-1.335, 0.172)], CAP)
    return m.export()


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
    if not marshal: stats[name + "_low"] = person(name + "_low", arms, marshal, build, low=True)
for pose in ("stand", "work", "gun", "carry", "lollipop"):
    stats["crew_" + pose] = crew(pose)
for pose in ("stand", "work"): stats["staff_" + pose] = crew(pose, "staff_")          # the teams' people in the paddock, without the helmet
for pose in ("film", "radio"):
    stats["cameraman_" + pose] = crew(pose, "cameraman_")
print("STATS", stats)
