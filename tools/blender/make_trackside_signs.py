"""
Trackside signs, made procedurally in Blender (bpy), with their faces drawn with Pillow:

- brake_150 / brake_100 / brake_50: braking-distance boards, low white blocks with big black numbers.
- led_panel: a marshal LED flag panel on a pole; its face is a separate object named "Screen" that the
  game lights in the flag colour (yellow, red, blue...).
- board_ot / board_sm / board_drs: low white blocks with big black letters: OT (or DRS, by regulation) where it can be
  activated, SM where Straight Mode starts.

Faces point to Blender -Y (glTF +Z): the game turns that towards the oncoming cars.
Units: metres. Run:  blender --background --python make_trackside_signs.py -- <output folder>
"""
import bpy, os, sys, tempfile
from PIL import Image, ImageDraw, ImageFont

OUT = sys.argv[sys.argv.index("--") + 1] if "--" in sys.argv else "/tmp/props"
ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
FONT = os.path.join(ROOT, "assets", "fonts", "TitilliumWeb-Black.ttf")
TMP = tempfile.mkdtemp()
os.makedirs(OUT, exist_ok=True)


def face_image(name, text, w, h, bg, fg, border=None, size=None):
    img = Image.new("RGB", (w, h), bg)
    d = ImageDraw.Draw(img)
    if border:
        bw = int(min(w, h) * 0.08)
        d.rectangle([0, 0, w - 1, h - 1], outline=border, width=bw)
    s = size or int(h * 0.7)
    font = ImageFont.truetype(FONT, s)
    l, t, r, b = d.textbbox((0, 0), text, font=font)
    while r - l > w * 0.84 and s > 10:
        s -= 4
        font = ImageFont.truetype(FONT, s)
        l, t, r, b = d.textbbox((0, 0), text, font=font)
    d.text(((w - (r - l)) / 2 - l, (h - (b - t)) / 2 - t), text, font=font, fill=fg)
    path = os.path.join(TMP, name + ".png")
    img.save(path)
    return path


def reset():
    bpy.ops.wm.read_factory_settings(use_empty=True)


def material(name, color, rough=0.5, metal=0.0, image=None):
    m = bpy.data.materials.new(name)
    m.use_nodes = True
    b = m.node_tree.nodes["Principled BSDF"]
    b.inputs["Base Color"].default_value = (*color, 1)
    b.inputs["Roughness"].default_value = rough
    b.inputs["Metallic"].default_value = metal
    if image:
        tex = m.node_tree.nodes.new("ShaderNodeTexImage")
        tex.image = bpy.data.images.load(image)
        m.node_tree.links.new(tex.outputs["Color"], b.inputs["Base Color"])
    return m


def box(name, size, loc, mat):
    bpy.ops.mesh.primitive_cube_add(size=1, location=loc)
    o = bpy.context.active_object
    o.name = name
    o.scale = size
    bpy.ops.object.transform_apply(scale=True)
    o.data.materials.append(mat)
    return o


def face(name, w, h, loc, mat):
    """A picture facing -Y (towards the cars), UVs covering the whole image."""
    bpy.ops.mesh.primitive_plane_add(size=1, location=loc, rotation=(1.5707963, 0, 0))
    o = bpy.context.active_object
    o.name = name
    o.scale = (w, h, 1)
    bpy.ops.object.transform_apply(scale=True, rotation=True)
    # Plane normal is now -Y after rotating +90 deg about X? Make sure it faces -Y.
    if o.data.polygons[0].normal.y > 0:
        bpy.ops.object.mode_set(mode="EDIT")
        bpy.ops.mesh.flip_normals()
        bpy.ops.object.mode_set(mode="OBJECT")
    o.data.materials.append(mat)
    return o


def join(objs, name):
    bpy.ops.object.select_all(action="DESELECT")
    for o in objs: o.select_set(True)
    bpy.context.view_layer.objects.active = objs[0]
    bpy.ops.object.join()
    o = bpy.context.active_object
    o.name = name
    return o


def export(name):
    bpy.ops.object.select_all(action="SELECT")
    path = os.path.join(OUT, name + ".glb")
    bpy.ops.export_scene.gltf(filepath=path, export_format="GLB", use_selection=True, export_yup=True, export_apply=True)
    print("wrote", path)


# ---------------------------------------------------------------- braking boards
# Same style as the OT / SM boards: low white blocks with big black numbers.
for n in (150, 100, 50):
    reset()
    white = material("BoardWhite", (0.93, 0.93, 0.92), 0.55)
    img = face_image(f"brake_{n}", str(n), 600, 420, (238, 238, 236), (14, 14, 16), size=300)
    pic = material("BrakeFace", (1, 1, 1), 0.55, image=img)
    W, H, D = 1.5, 1.05, 0.4
    parts = [box("Block", (W, D, H), (0, 0, H / 2), white)]
    parts.append(face("Face", W * 0.98, H * 0.96, (0, -D / 2 - 0.004, H / 2), pic))
    join(parts, f"Brake_{n}")
    export(f"brake_{n}")

# ---------------------------------------------------------------- LED flag panel
reset()
steel = material("PanelSteel", (0.3, 0.31, 0.33), 0.5, 0.5)
housing = material("PanelHousing", (0.05, 0.05, 0.06), 0.5)
screen = material("PanelScreen", (0.02, 0.02, 0.025), 0.3)
POLE = 2.4
parts = [
    box("Base", (0.5, 0.5, 0.08), (0, 0, 0.04), steel),
    box("Pole", (0.12, 0.12, POLE), (0, 0.12, POLE / 2), steel),
    box("Housing", (1.25, 0.18, 0.85), (0, 0, POLE + 0.3), housing),
]
join(parts, "Panel")
scr = face("Screen", 1.1, 0.7, (0, -0.095, POLE + 0.3), screen)
export("led_panel")

# ---------------------------------------------------------------- OT / SM boards (2026 style)
# Low white blocks standing on the grass with big black letters: OT where Overtake Mode can be activated,
# SM where Straight Mode (open wings) starts.
for code in ("OT", "SM", "DRS"):
    reset()
    white = material("BoardWhite", (0.93, 0.93, 0.92), 0.55)
    img = face_image(f"board_{code}", code, 600, 420, (238, 238, 236), (14, 14, 16), size=330)
    pic = material(f"Board{code}Face", (1, 1, 1), 0.55, image=img)
    W, H, D = 1.5, 1.05, 0.4
    parts = [box("Block", (W, D, H), (0, 0, H / 2), white)]
    parts.append(face("Face", W * 0.98, H * 0.96, (0, -D / 2 - 0.004, H / 2), pic))
    join(parts, f"Board_{code}")
    export(f"board_{code.lower()}")
