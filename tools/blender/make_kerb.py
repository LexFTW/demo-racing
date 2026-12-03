"""
F1-style kerb segment for the circuit, built procedurally in Blender (bpy).

One segment = one red + one white stripe. The game repeats and bends it along every bend
(TrackBuilder.AddF1Kerbs), so the GLB is laid out in a normalised strip:
  X across 0 .. 0.9   (0 = road side, flush with the white edge line)
  Z along  0 .. -1    (Blender -Y; one red stripe 0..-0.5, one white -0.5..-1)
  Y up, absolute heights in game units (road 0.05, edge line top 0.10).
Profile across: bevel up from the line, a flat top with transverse ribs (the "rumble"),
then a sloped outer edge dropping into the grass.

Run:  blender --background --python make_kerb.py -- <output folder>
"""
import bpy, bmesh, os, sys

OUT = sys.argv[sys.argv.index("--") + 1] if "--" in sys.argv else "/tmp/props"
os.makedirs(OUT, exist_ok=True)

if bpy.app.background:
    bpy.ops.wm.read_factory_settings(use_empty=True)
else:
    # Interactive Blender: build in a scratch scene so the open file is left alone.
    scratch = bpy.data.scenes.new("kerb_build")
    bpy.context.window.scene = scratch

def material(name, color, rough=0.75):
    m = bpy.data.materials.new(name)
    m.use_nodes = True
    b = m.node_tree.nodes["Principled BSDF"]
    b.inputs["Base Color"].default_value = (*color, 1)
    b.inputs["Roughness"].default_value = rough
    return m

red = material("kerb_red", (0.80, 0.06, 0.05))
white = material("kerb_white", (0.92, 0.92, 0.90))

# Cross-section (x, height) from road side to grass side.
BASE = 0.10
profile = [(0.00, BASE), (0.10, BASE + 0.035), (0.74, BASE + 0.035), (0.90, 0.06)]
RIB_H = 0.014          # transverse ribs on the flat top
RIBS_PER_STRIPE = 3

mesh = bpy.data.meshes.new("kerb_f1")
obj = bpy.data.objects.new("kerb_f1", mesh)
bpy.context.scene.collection.objects.link(obj)
obj.data.materials.append(red)
obj.data.materials.append(white)
bm = bmesh.new()

def quad(a, b, c, d, mat):
    f = bm.faces.new([bm.verts.new(v) for v in (a, b, c, d)])
    f.material_index = mat

# Blender: X across, -Y along (exports as -Z), Z up.
def strip(y0, y1, mat, ribbed):
    for (xa, ha), (xb, hb) in zip(profile, profile[1:]):
        flat = ribbed and abs(ha - hb) < 1e-6
        if not flat:
            quad((xa, -y0, ha), (xa, -y1, ha), (xb, -y1, hb), (xb, -y0, hb), mat)
            continue
        # Flat top: alternating raised ribs and grooves along the stripe.
        n = RIBS_PER_STRIPE * 2
        for k in range(n):
            ya = y0 + (y1 - y0) * k / n
            yb = y0 + (y1 - y0) * (k + 1) / n
            h = ha + (RIB_H if k % 2 == 0 else 0.0)
            quad((xa, -ya, h), (xa, -yb, h), (xb, -yb, h), (xb, -ya, h), mat)
            if k % 2 == 0:
                # Rib faces (front and back) so the ribs read as steps.
                quad((xa, -ya, ha), (xa, -ya, h), (xb, -ya, h), (xb, -ya, ha), mat)
                quad((xa, -yb, h), (xa, -yb, ha), (xb, -yb, ha), (xb, -yb, h), mat)
    # Outer side wall down into the grass.
    xo, ho = profile[-1]
    quad((xo, -y0, ho), (xo, -y1, ho), (xo, -y1, 0.0), (xo, -y0, 0.0), mat)

strip(0.0, 0.5, 0, True)
strip(0.5, 1.0, 1, True)

bmesh.ops.remove_doubles(bm, verts=bm.verts, dist=1e-5)
bm.to_mesh(mesh)
bm.free()
for p in mesh.polygons:
    p.use_smooth = False

bpy.ops.object.select_all(action="DESELECT")
obj.select_set(True)
bpy.context.view_layer.objects.active = obj
path = os.path.join(OUT, "kerb_f1.glb")
bpy.ops.export_scene.gltf(filepath=path, export_format="GLB", use_selection=True, export_yup=True, export_apply=True)
print("wrote", path)
if not bpy.app.background:
    prev = [sc for sc in bpy.data.scenes if sc != scratch][0]
    bpy.context.window.scene = prev
    bpy.data.objects.remove(obj)
    bpy.data.meshes.remove(mesh)
    for m in (red, white): bpy.data.materials.remove(m)
    bpy.data.scenes.remove(scratch)
