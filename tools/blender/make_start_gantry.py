"""
F1-style start/finish gantry with the start lights built in, made procedurally in Blender (bpy).

Two slim pylons outside the track, a box-truss beam across it carrying an LED sponsor board on top, and
the light panel hanging from the middle of the beam: five pods, each a black housing with two red lamps
facing the grid. Each pod's lamps are one object named Lamp_1..Lamp_5 (the game switches them on one by
one: StartLightsGantry). Lamps face +Y in the game (glTF +Z): the game turns that towards the grid.

Units: metres. Pylon centres 18 m apart (the game scales the model to the track width).
Run:  blender --background --python make_start_gantry.py -- <output folder>   (or with the bpy module)
"""
import bpy, bmesh, math, os, sys

OUT = sys.argv[sys.argv.index("--") + 1] if "--" in sys.argv else "/tmp/props"
ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
BOARD_IMAGE = os.path.join(ROOT, "assets", "decals", "sponsor_meridian.png")
os.makedirs(OUT, exist_ok=True)
bpy.ops.wm.read_factory_settings(use_empty=True)

SPAN = 18.0          # between pylon centres
BEAM_Z = 6.2         # underside of the beam
BEAM_H = 1.1
BEAM_D = 1.0
BOARD_H = 2.0


def material(name, color, rough=0.5, metal=0.0, emit=None, strength=0.0):
    m = bpy.data.materials.new(name)
    m.use_nodes = True
    b = m.node_tree.nodes["Principled BSDF"]
    b.inputs["Base Color"].default_value = (*color, 1)
    b.inputs["Roughness"].default_value = rough
    b.inputs["Metallic"].default_value = metal
    if emit:
        b.inputs["Emission Color"].default_value = (*emit, 1)
        b.inputs["Emission Strength"].default_value = strength
    return m


steel = material("GantrySteel", (0.16, 0.17, 0.19), 0.45, 0.6)
dark = material("GantryDark", (0.04, 0.04, 0.05), 0.6)
white = material("GantryWhite", (0.9, 0.9, 0.92), 0.5)
lamp_off = material("LampOff", (0.22, 0.03, 0.03), 0.35)
board = material("GantryBoard", (0.05, 0.05, 0.08), 0.4)

# LED board face: a sponsor wordmark (from the game's decals) on a dark panel.
if os.path.exists(BOARD_IMAGE):
    face = bpy.data.materials.new("GantryBoardFace")
    face.use_nodes = True
    nt = face.node_tree
    bsdf = nt.nodes["Principled BSDF"]
    tex = nt.nodes.new("ShaderNodeTexImage")
    tex.image = bpy.data.images.load(BOARD_IMAGE)
    mix = nt.nodes.new("ShaderNodeMixRGB")
    mix.inputs["Color1"].default_value = (0.03, 0.03, 0.06, 1)
    nt.links.new(tex.outputs["Alpha"], mix.inputs["Fac"])
    nt.links.new(tex.outputs["Color"], mix.inputs["Color2"])
    nt.links.new(mix.outputs["Color"], bsdf.inputs["Base Color"])
    bsdf.inputs["Roughness"].default_value = 0.4
else:
    face = board


def box(name, size, loc, mat, parent=None):
    bpy.ops.mesh.primitive_cube_add(size=1, location=loc)
    o = bpy.context.active_object
    o.name = name
    o.scale = size
    bpy.ops.object.transform_apply(scale=True)
    o.data.materials.append(mat)
    if parent: o.parent = parent
    return o


def cylinder(name, r, depth, loc, rot, mat, verts=16):
    bpy.ops.mesh.primitive_cylinder_add(radius=r, depth=depth, location=loc, rotation=rot, vertices=verts)
    o = bpy.context.active_object
    o.name = name
    o.data.materials.append(mat)
    return o


parts = []
# Pylons: tapered box columns on a base plate.
for side in (-1, 1):
    x = side * SPAN / 2
    parts.append(box(f"PylonBase{side}", (1.6, 1.6, 0.25), (x, 0, 0.125), steel))
    parts.append(box(f"Pylon{side}", (0.7, 0.7, BEAM_Z + BEAM_H + BOARD_H), (x, 0, (BEAM_Z + BEAM_H + BOARD_H) / 2), steel))
    parts.append(box(f"PylonStripe{side}", (0.72, 0.72, 0.25), (x, 0, BEAM_Z - 0.6), white))

# Beam: a box truss (top and bottom chords, verticals and diagonals on both faces).
L = SPAN
for z in (BEAM_Z, BEAM_Z + BEAM_H):
    for y in (-BEAM_D / 2, BEAM_D / 2):
        parts.append(box("Chord", (L, 0.14, 0.14), (0, y, z), steel))
bays = 12
for k in range(bays + 1):
    x = -L / 2 + k * L / bays
    for y in (-BEAM_D / 2, BEAM_D / 2):
        parts.append(box("Post", (0.1, 0.1, BEAM_H), (x, y, BEAM_Z + BEAM_H / 2), steel))

# Mid-height rail along both faces (stiffens the look of the truss).
for y in (-BEAM_D / 2, BEAM_D / 2):
    parts.append(box("Rail", (L, 0.08, 0.08), (0, y, BEAM_Z + BEAM_H / 2), steel))

# LED sponsor board on top of the beam (printed on both faces).
board_w = L - 3.0
parts.append(box("Board", (board_w, 0.3, BOARD_H), (0, 0, BEAM_Z + BEAM_H + BOARD_H / 2), board))
for y, flip in ((-0.16, False), (0.16, True)):
    bpy.ops.mesh.primitive_plane_add(size=1, location=(0, y, BEAM_Z + BEAM_H + BOARD_H / 2))
    p = bpy.context.active_object
    p.name = "BoardFace"
    p.scale = (board_w * 0.92, BOARD_H * 0.8, 1)
    p.rotation_euler = (math.pi / 2, 0, math.pi if flip else 0)
    bpy.ops.object.transform_apply(scale=True)
    p.data.materials.append(face)
    parts.append(p)

# Light panel: a frame under the middle of the beam with five pods facing the grid (+Y in Blender = the
# side the game turns towards the cars).
POD_W, POD_H, POD_D, GAP = 0.55, 1.5, 0.5, 0.85
panel_w = 4 * GAP + POD_W + 0.4
panel_top = BEAM_Z
panel_bottom = BEAM_Z - POD_H - 0.35
parts.append(box("PanelFrame", (panel_w, 0.2, 0.18), (0, 0, panel_top - 0.09), dark))
for side in (-1, 1):
    parts.append(box("PanelHanger", (0.12, 0.12, 0.5), (side * panel_w / 2 * 0.8, 0, panel_top + 0.1), steel))
lamps = []
for k in range(5):
    x = (k - 2) * GAP
    zc = panel_top - 0.2 - POD_H / 2
    parts.append(box(f"Pod_{k + 1}", (POD_W, POD_D, POD_H), (x, 0, zc), dark))
    # Visor-hooded lamps, two per pod (the two red lights of a real pod).
    lamp_objs = []
    for j, dz in enumerate((-0.32, 0.32)):
        l = cylinder(f"Lamp_{k + 1}_{j}", 0.19, 0.08, (x, POD_D / 2 + 0.03, zc + dz), (math.pi / 2, 0, 0), lamp_off, 20)
        lamp_objs.append(l)
        hood = box("Visor", (0.46, 0.18, 0.04), (x, POD_D / 2 + 0.09, zc + dz + 0.23), dark)
        parts.append(hood)
    bpy.ops.object.select_all(action="DESELECT")
    for l in lamp_objs: l.select_set(True)
    bpy.context.view_layer.objects.active = lamp_objs[0]
    bpy.ops.object.join()
    lamp = bpy.context.active_object
    lamp.name = f"Lamp_{k + 1}"
    lamps.append(lamp)

# Merge the structure into one mesh (one object per material keeps it cheap); lamps stay separate.
bpy.ops.object.select_all(action="DESELECT")
for o in parts: o.select_set(True)
bpy.context.view_layer.objects.active = parts[0]
bpy.ops.object.join()
structure = bpy.context.active_object
structure.name = "Gantry"

bpy.ops.object.select_all(action="SELECT")
path = os.path.join(OUT, "start_gantry.glb")
bpy.ops.export_scene.gltf(filepath=path, export_format="GLB", use_selection=True, export_yup=True, export_apply=True)
print("wrote", path)
