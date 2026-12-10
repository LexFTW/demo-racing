"""Close-up driver helmet for the Pilotos portrait (assets/props/driver_helmet_hd.glb).

A smooth shell painted with the material HelmetPaint (team colour), a stripe over the crown and round the
sides with HelmetAccent (the driver's colour), a dark tinted visor, a chin intake, an air scoop on the crown,
a small rear spoiler and the neck opening. The game repaints HelmetPaint and HelmetAccent (CarView.Repaint).

Run: python3 tools/blender/make_helmet_hd.py  (bpy module) — writes the glb next to the other props.
"""
import math
import os

import bpy  # noqa: I001  (bmesh needs bpy loaded first)
import bmesh

OUT = os.path.join(os.path.dirname(__file__), "..", "..", "assets", "props", "driver_helmet_hd.glb")

bpy.ops.wm.read_factory_settings(use_empty=True)


def mat(name, color, rough=0.35, metal=0.0, alpha=1.0):
    m = bpy.data.materials.new(name)
    m.use_nodes = True
    bsdf = m.node_tree.nodes["Principled BSDF"]
    bsdf.inputs["Base Color"].default_value = (*color, 1)
    bsdf.inputs["Roughness"].default_value = rough
    bsdf.inputs["Metallic"].default_value = metal
    return m


paint = mat("HelmetPaint", (0.8, 0.05, 0.05), 0.3)
accent = mat("HelmetAccent", (1.0, 0.85, 0.0), 0.3)
visor = mat("HelmetVisor", (0.02, 0.025, 0.035), 0.06, 0.6)
dark = mat("HelmetTrim", (0.05, 0.05, 0.06), 0.55)
liner = mat("HelmetLiner", (0.12, 0.12, 0.13), 0.9)
pin = mat("HelmetPin", (0.95, 0.95, 0.95), 0.3)

# Shell: a sphere stretched front to back (+Y is the face), cut flat at the neck.
bm = bmesh.new()
bmesh.ops.create_uvsphere(bm, u_segments=192, v_segments=96, radius=1.0)
for v in bm.verts:
    x, y, z = v.co
    # Longer at the back, a fuller crown, narrower at the jaw.
    sy = 1.12 if y < 0 else 1.0
    jaw = 1.0 - 0.08 * max(0.0, -z)
    v.co = (x * 0.86 * jaw, y * sy, z * 0.95)
cut = [f for f in bm.faces if f.calc_center_median().z < -0.62]
bmesh.ops.delete(bm, geom=cut, context="FACES")


def region(c):
    """Material for a face centre: visor window, stripes, trim, or shell."""
    x, y, z = c
    az = math.degrees(math.atan2(x, y))          # 0 = straight ahead
    if y > 0.25 and abs(az) < 62 and -0.08 < z < 0.33:
        return 2                                  # visor
    if y > 0.25 and abs(az) < 62 and (0.33 <= z < 0.37 or -0.12 < z <= -0.08):
        return 3                                  # visor seal
    side = not (y > 0.6 and abs(az) < 30)
    if abs(x) < 0.2 and z > 0.12:
        return 1                                  # crown stripe
    if 0.2 <= abs(x) < 0.25 and z > 0.12:
        return 4                                  # its white pinstripes
    if -0.36 < z < -0.18 and side:
        return 1                                  # side band
    if (-0.41 < z <= -0.36 or -0.18 <= z < -0.13) and side:
        return 4                                  # its pinstripes
    if y > 0.55 and abs(az) < 18 and -0.5 < z < -0.25:
        return 3                                  # chin intake
    return 0


shell = bpy.data.meshes.new("HelmetShell")
bm.to_mesh(shell)
bm.free()
obj = bpy.data.objects.new("Helmet", shell)
bpy.context.collection.objects.link(obj)
for m in (paint, accent, visor, dark, pin):
    shell.materials.append(m)
for p in shell.polygons:
    p.material_index = region(p.center)
    p.use_smooth = True

# Air scoop on the crown, rear spoiler, neck liner.
def box(name, size, loc, material, rot=(0, 0, 0), bevel=0.02):
    bpy.ops.mesh.primitive_cube_add(size=1, location=loc, rotation=rot)
    o = bpy.context.active_object
    o.name = name
    o.scale = size
    bpy.ops.object.transform_apply(scale=True)
    o.data.materials.append(material)
    mod = o.modifiers.new("bevel", "BEVEL")
    mod.width = bevel
    mod.segments = 3
    for p in o.data.polygons:
        p.use_smooth = True
    return o

box("Scoop", (0.2, 0.34, 0.07), (0, 0.32, 0.92), dark, rot=(math.radians(-14), 0, 0), bevel=0.03)
box("Spoiler", (0.62, 0.1, 0.04), (0, -1.08, 0.42), accent, rot=(math.radians(18), 0, 0), bevel=0.015)
bpy.ops.mesh.primitive_cylinder_add(vertices=64, radius=0.55, depth=0.06, location=(0, -0.05, -0.6))
ring = bpy.context.active_object
ring.name = "Neck"
ring.scale = (0.86 * 0.95, 1.05, 1)
ring.data.materials.append(liner)

os.makedirs(os.path.dirname(OUT), exist_ok=True)
bpy.ops.export_scene.gltf(filepath=os.path.abspath(OUT), export_format="GLB", export_apply=True)
print("wrote", os.path.abspath(OUT))
