"""Safety car from the Unity Asset Store pack "ARCADE: FREE Racing Car" (Mena), repainted as a safety car.

The pack is licensed per user under the Asset Store EULA: it may go inside the game, but not be shared as files,
and this repository is public. So neither the pack nor what this script makes is committed: the output goes to
assets/props/local/ (git-ignored) and the game uses it when it is there, else the coupé of make_safety_car.py.

What it does: reads the .unitypackage (a tar of the Unity project files), imports the car's FBX, repaints its
colour atlas (body silver, the bonnet stripes red), adds the light bar on the roof and "SAFETY CAR" on the
doors, and exports one mesh in game units (the F1 car is 2.3 long, ~0.41 per real metre).
Material names the game looks for: SCLights (the light bar, flashed by SafetyCarView).

Run:  python3 tools/blender/make_safety_car_arcade.py "<...>/ARCADE FREE Racing Car.unitypackage" [out.glb]
      (bpy module; or blender -b -P make_safety_car_arcade.py -- <package> [out.glb])
The package is in Unity's download cache once added to your account and downloaded from the Package Manager,
on Windows %AppData%/Unity/Asset Store-5.x/Mena/3D ModelsVehiclesLand/.
"""
import os
import sys
import tarfile
import tempfile

import bpy
from mathutils import Vector
from mathutils.bvhtree import BVHTree

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
args = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else sys.argv[1:]
if not args:
    raise SystemExit(__doc__)
PACKAGE = args[0]
OUT = args[1] if len(args) > 1 else os.path.join(ROOT, "assets", "props", "local", "safety_car_arcade.glb")
FONT = os.path.join(ROOT, "assets", "fonts", "TitilliumWeb-Black.ttf")
SCALE = 0.41
WANT = {
    "Meshes/ARCADE - FREE Racing Car.fbx": "car.fbx",
    "Textures/Color Variations/AFRC_Tex_Col1.png": "atlas.png",
    "Textures/AFRC_Tex_Emission.png": "emission.png",
}


def extract(tmp):
    """A .unitypackage is a gzipped tar of <guid>/asset + <guid>/pathname."""
    found = {}
    with tarfile.open(PACKAGE, "r:gz") as tar:
        members = {m.name: m for m in tar.getmembers()}
        for name, m in members.items():
            if not name.endswith("/pathname"):
                continue
            path = tar.extractfile(m).read().decode("utf-8").splitlines()[0]
            for suffix, out in WANT.items():
                if path.endswith(suffix):
                    asset = members.get(name[: -len("pathname")] + "asset")
                    data = tar.extractfile(asset).read()
                    target = os.path.join(tmp, out)
                    open(target, "wb").write(data)
                    found[out] = target
    missing = set(WANT.values()) - set(found)
    if missing:
        raise SystemExit(f"not in the package: {sorted(missing)}")
    return found


def repaint(src, dst):
    """Body yellows -> silvers (same four shades), the stripe column's blacks -> reds."""
    from PIL import Image
    im = Image.open(src).convert("RGB")
    px = im.load()
    silver = {0xFFCD0B: (0xD9, 0xDC, 0xE1), 0xFFB400: (0xC3, 0xC7, 0xCD), 0xDB9A00: (0xA4, 0xA9, 0xB0), 0xBA8300: (0x86, 0x8C, 0x94)}
    red = {0x1A1A1A: (0xE0, 0x1A, 0x2A), 0x0F0F0F: (0xC4, 0x14, 0x24), 0x000000: (0xA0, 0x0E, 0x1C)}
    w, h = im.size
    # The body block of the atlas: the stripe column sits inside it (blacks elsewhere are tyres and trim).
    body = None
    for y in range(h):
        for x in range(w):
            r, g, b = px[x, y]
            key = (r << 16) | (g << 8) | b
            if key in silver:
                px[x, y] = silver[key]
                body = (min(body[0], x), min(body[1], y), max(body[2], x), max(body[3], y)) if body else (x, y, x, y)
    if body:
        x0, y0, x1, y1 = body
        for y in range(y0, y1 + 1):
            for x in range(x0, x1 + 1):
                r, g, b = px[x, y]
                key = (r << 16) | (g << 8) | b
                if key in red:
                    px[x, y] = red[key]
    im.save(dst)


def text_image():
    from PIL import Image, ImageDraw, ImageFont
    w, h = 512, 96
    img = Image.new("RGBA", (w, h), (0, 0, 0, 0))
    d = ImageDraw.Draw(img)
    d.rectangle((0, 8, w, h - 8), fill=(200, 16, 32, 255))
    f = ImageFont.truetype(FONT, 66)
    tw = d.textlength("SAFETY CAR", font=f)
    d.text(((w - tw) / 2, 2), "SAFETY CAR", font=f, fill=(255, 255, 255, 255))
    path = os.path.join(tempfile.gettempdir(), "safety_car_text.png")
    img.save(path)
    im = bpy.data.images.load(path)
    im.pack()
    im.name = "SafetyCarText"
    return im


def textured(name, image, emission=False, alpha=False):
    m = bpy.data.materials.new(name)
    m.use_nodes = True
    nt = m.node_tree
    b = nt.nodes["Principled BSDF"]
    tex = nt.nodes.new("ShaderNodeTexImage")
    tex.image = image
    tex.interpolation = "Closest"
    nt.links.new(tex.outputs["Color"], b.inputs["Base Color"])
    b.inputs["Roughness"].default_value = 0.35
    if emission:
        nt.links.new(tex.outputs["Color"], b.inputs["Emission Color"])
        b.inputs["Emission Strength"].default_value = 1.5
    if alpha:
        nt.links.new(tex.outputs["Alpha"], b.inputs["Alpha"])
    return m


def plain(name, color, emission=None):
    m = bpy.data.materials.new(name)
    m.use_nodes = True
    b = m.node_tree.nodes["Principled BSDF"]
    b.inputs["Base Color"].default_value = (*color, 1)
    if emission:
        b.inputs["Emission Color"].default_value = (*emission, 1)
        b.inputs["Emission Strength"].default_value = 2.0
    return m


def build(files):
    bpy.ops.wm.read_factory_settings(use_empty=True)
    paint_png = os.path.join(os.path.dirname(files["atlas.png"]), "atlas_safety_car.png")
    repaint(files["atlas.png"], paint_png)
    atlas = bpy.data.images.load(paint_png); atlas.pack(); atlas.name = "SafetyCarAtlas"
    glow = bpy.data.images.load(files["emission.png"]); glow.pack(); glow.name = "SafetyCarLights"
    paint = textured("Paint", atlas)
    lamps = textured("Lights", glow, emission=True)
    bpy.ops.import_scene.fbx(filepath=files["car.fbx"])
    parts = [o for o in bpy.data.objects if o.type == "MESH"]
    for o in parts:
        for slot in o.material_slots:
            slot.material = lamps if slot.material and slot.material.name.startswith("Lights") else paint
    body = next(o for o in parts if o.name.startswith("Body"))
    deps = bpy.context.evaluated_depsgraph_get()
    bvh = BVHTree.FromObject(body, deps)
    mw = body.matrix_world

    def hit(origin, direction):
        loc, nrm, _, _ = bvh.ray_cast(mw.inverted() @ Vector(origin), (mw.inverted().to_3x3() @ Vector(direction)).normalized())
        return mw @ loc if loc else None

    bb = [mw @ Vector(c) for c in body.bound_box]
    y_min, y_max = min(v.y for v in bb), max(v.y for v in bb)
    x_max = max(v.x for v in bb)
    length = y_max - y_min

    # Roof: the highest point along the centre line; the light bar sits on it.
    roof_y, roof_z = None, -1
    for k in range(60):
        y = y_min + length * k / 59
        p = hit((0, y, 10), (0, 0, -1))
        if p and p.z > roof_z:
            roof_y, roof_z = y, p.z
    black = plain("Trim", (0.02, 0.02, 0.02))
    amber = plain("SCLights", (1.0, 0.55, 0.0), emission=(1.0, 0.55, 0.0))
    added = []

    def box(name, size, loc, mat):
        bpy.ops.mesh.primitive_cube_add(size=1, location=loc)
        o = bpy.context.active_object
        o.name = name
        o.scale = size
        o.data.materials.append(mat)
        added.append(o)

    box("LightBarBase", (1.0, 0.20, 0.06), (0, roof_y, roof_z + 0.02), black)
    for x in (-0.38, -0.13, 0.13, 0.38):
        box("LightBarLamp", (0.22, 0.17, 0.07), (x, roof_y, roof_z + 0.08), amber)

    # "SAFETY CAR" on each door: a quad laid onto the flank, centred between the axles at waist height.
    text = textured("SafetyCarText", text_image(), alpha=True)
    try:
        text.blend_method = "CLIP"
    except (AttributeError, TypeError):
        pass
    door_y = y_min + length * 0.52
    side_z = None
    best = 0
    for k in range(40):
        z = 0.2 + 0.9 * k / 39
        p = hit((x_max + 3, door_y, z), (-1, 0, 0))
        if p and p.x > best:
            best, side_z = p.x, z
    zc = (side_z or 0.55) - 0.02
    for side in (1, -1):
        corners = []
        for dy, dz in ((-0.6, 0.11), (0.6, 0.11), (0.6, -0.11), (-0.6, -0.11)):
            p = hit((side * (x_max + 3), door_y + dy, zc + dz), (-side, 0, 0))
            p = p if p else Vector((side * x_max, door_y + dy, zc + dz))
            corners.append(tuple(p + Vector((side * 0.012, 0, 0))))
        me = bpy.data.meshes.new("SafetyCarDoor")
        me.from_pydata(corners, [], [(0, 1, 2, 3)])
        me.materials.append(text)
        uv = me.uv_layers.new()
        for li, c in enumerate([(1, 1), (0, 1), (0, 0), (1, 0)] if side == -1 else [(0, 1), (1, 1), (1, 0), (0, 0)]):
            uv.data[li].uv = c
        o = bpy.data.objects.new("SafetyCarDoor", me)
        bpy.context.scene.collection.objects.link(o)
        added.append(o)

    bpy.ops.object.select_all(action="DESELECT")
    for o in parts + added:
        o.select_set(True)
    bpy.context.view_layer.objects.active = body
    bpy.ops.object.join()
    car = bpy.context.active_object
    car.name = "SafetyCar"
    bpy.ops.object.transform_apply(location=False, rotation=True, scale=True)
    car.scale = (SCALE, SCALE, SCALE)
    bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
    return car


if __name__ == "__main__":
    with tempfile.TemporaryDirectory() as tmp:
        car = build(extract(tmp))
        os.makedirs(os.path.dirname(OUT), exist_ok=True)
        bpy.ops.export_scene.gltf(filepath=OUT, export_format="GLB", use_selection=False, export_yup=True, export_apply=True)
    d = car.dimensions
    print(f"[safety_car_arcade] {OUT}: {d.x:.2f} x {d.y:.2f} x {d.z:.2f} game units, {len(car.data.polygons)} faces")
