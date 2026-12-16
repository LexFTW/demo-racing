"""Safety car: a low-poly two-door GT coupé (long bonnet, cab set back, fastback roof falling to a short tail,
wide rear haunches, fixed rear wing) in silver with the safety-car light bar on the roof. No maker badges.

Writes assets/props/safety_car.glb in game units (the F1 car is 2.3 long, so ~0.41 per real metre; the coupé
is 4.73 m long -> ~1.95). Material names the game looks for:
  SCLights    the light bar's lamps (flashed by SafetyCarView)
  Headlights  white LED strips (emissive)
  Taillights  red LED strip (emissive)

Run:  python3 tools/blender/make_safety_car.py [out.glb]      (bpy module; or blender -b -P ... -- [out.glb])
Blender frame: X across, Y along (nose at -Y, as glTF +Z), Z up.
"""
import math
import os
import sys

import bpy
import bmesh
from mathutils import Vector

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
args = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else sys.argv[1:]
OUT = args[0] if args and args[0].endswith(".glb") else os.path.join(ROOT, "assets", "props", "safety_car.glb")
FONT = os.path.join(ROOT, "assets", "fonts", "TitilliumWeb-Black.ttf")

L = 4.73            # length (m)
SCALE = 0.41        # real metres -> game units
FRONT_AXLE, REAR_AXLE = 0.19, 0.79   # fraction of the length from the nose
WHEEL_R, WHEEL_W = 0.355, 0.30

# Body stations from nose (t=0) to tail (t=1): bottom, belt line, top (bonnet/roof/deck), half width of the
# body, half width of the roof (0: no glasshouse there).
STATIONS = [
    # t     bottom belt  top   w     roof_w
    (0.000, 0.22, 0.50, 0.56, 0.78, 0),
    (0.025, 0.15, 0.62, 0.66, 0.90, 0),
    (0.080, 0.13, 0.70, 0.73, 0.95, 0),
    (0.170, 0.13, 0.76, 0.79, 0.985, 0),
    (0.260, 0.13, 0.80, 0.83, 0.97, 0),
    (0.345, 0.13, 0.84, 0.87, 0.95, 0),     # base of the windscreen
    (0.440, 0.13, 0.87, 1.27, 0.95, 0.58),  # top of the windscreen
    (0.540, 0.13, 0.89, 1.35, 0.955, 0.62),
    (0.640, 0.13, 0.91, 1.30, 0.975, 0.62),
    (0.740, 0.13, 0.94, 1.15, 0.99, 0.58),  # rear haunches
    (0.840, 0.14, 0.95, 1.00, 0.985, 0),    # base of the rear window: fastback deck
    (0.930, 0.18, 0.94, 0.97, 0.94, 0),
    (1.000, 0.32, 0.90, 0.93, 0.84, 0),
]
GLASS_FROM, GLASS_TO = 0.345, 0.84


def catmull(p0, p1, p2, p3, u):
    return 0.5 * ((2 * p1) + (-p0 + p2) * u + (2 * p0 - 5 * p1 + 4 * p2 - p3) * u * u + (-p0 + 3 * p1 - 3 * p2 + p3) * u ** 3)


def sample_stations(per=4):
    """Smooth the stations along the car. Each row: t, bottom, belt, top, w, roof half width, g (0 bonnet/deck,
    1 glasshouse; blended linearly so the windscreen and the rear window sweep between the two)."""
    out = []
    n = len(STATIONS)
    eff = [(s[5] or s[4] * 0.55, 1.0 if s[5] else 0.0) for s in STATIONS]
    for i in range(n - 1):
        for k in range(per):
            u = k / per
            a, b = STATIONS[max(i - 1, 0)], STATIONS[i]
            c, d = STATIONS[i + 1], STATIONS[min(i + 2, n - 1)]
            row = [catmull(a[j], b[j], c[j], d[j], u) for j in range(5)]
            (rb, gb), (rc, gc) = eff[i], eff[i + 1]
            out.append(row + [rb + (rc - rb) * u, gb + (gc - gb) * u])
    out.append(list(STATIONS[-1][:5]) + list(eff[-1]))
    return out


def arch(y, axle_y):
    """Height of the wheel-arch opening above the ground at y (0 outside the arch)."""
    r = WHEEL_R + 0.07
    dy = abs(y - axle_y)
    return WHEEL_R + math.sqrt(r * r - dy * dy) if dy < r else 0


def material(name, color, emission=None, metallic=0.0, rough=0.5, image=None):
    m = bpy.data.materials.new(name)
    m.use_nodes = True
    b = m.node_tree.nodes["Principled BSDF"]
    b.inputs["Base Color"].default_value = (*color, 1)
    b.inputs["Metallic"].default_value = metallic
    b.inputs["Roughness"].default_value = rough
    if emission:
        b.inputs["Emission Color"].default_value = (*emission, 1)
        b.inputs["Emission Strength"].default_value = 2.0
    if image:
        tex = m.node_tree.nodes.new("ShaderNodeTexImage")
        tex.image = image
        m.node_tree.links.new(tex.outputs["Color"], b.inputs["Base Color"])
        m.node_tree.links.new(tex.outputs["Alpha"], b.inputs["Alpha"])
        m.blend_method = "CLIP"
    return m


def text_image():
    """'SAFETY CAR' in white on a red band, for the doors and the tail."""
    from PIL import Image, ImageDraw, ImageFont
    w, h = 512, 96
    img = Image.new("RGBA", (w, h), (0, 0, 0, 0))
    d = ImageDraw.Draw(img)
    d.rectangle((0, 8, w, h - 8), fill=(200, 16, 32, 255))
    f = ImageFont.truetype(FONT, 66)
    tw = d.textlength("SAFETY CAR", font=f)
    d.text(((w - tw) / 2, 2), "SAFETY CAR", font=f, fill=(255, 255, 255, 255))
    path = "/tmp/safety_car_text.png"
    img.save(path)
    im = bpy.data.images.load(path)
    im.pack()
    im.name = "SafetyCarText"
    return im


def build():
    bpy.ops.wm.read_factory_settings(use_empty=True)
    paint = material("Paint", (0.62, 0.64, 0.67), metallic=0.8, rough=0.3)
    glass = material("Glass", (0.03, 0.04, 0.05), metallic=0.2, rough=0.1)
    black = material("Trim", (0.02, 0.02, 0.02), rough=0.6)
    tyre = material("Tyre", (0.03, 0.03, 0.03), rough=0.9)
    rim = material("Rim", (0.10, 0.10, 0.11), metallic=0.9, rough=0.3)
    lights = material("SCLights", (1.0, 0.55, 0.0), emission=(1.0, 0.55, 0.0))
    head = material("Headlights", (0.9, 0.95, 1.0), emission=(0.9, 0.95, 1.0))
    tail = material("Taillights", (0.8, 0.02, 0.02), emission=(1.0, 0.02, 0.02))
    red = material("Stripe", (0.78, 0.06, 0.12), rough=0.4)
    text = material("SafetyCarText", (1, 1, 1), image=text_image())

    mesh = bpy.data.meshes.new("SafetyCarBody")
    obj = bpy.data.objects.new("SafetyCar", mesh)
    bpy.context.scene.collection.objects.link(obj)
    for m in (paint, glass, black):
        mesh.materials.append(m)
    bm = bmesh.new()
    rows = sample_stations()
    rings = []
    for t, zb, belt, top, w, rw, g in rows:
        y = -L / 2 + t * L
        a = max(arch(t * L, FRONT_AXLE * L), arch(t * L, REAR_AXLE * L))
        sill = max(zb + 0.16, a)                   # lower side edge: follows the wheel arches
        lower_w = w - 0.02 if a == 0 else w - 0.05
        hood_sh, glass_sh = (w - 0.12, top - 0.015), (w - 0.10, belt + 0.03)
        hood_edge, glass_edge = (w * 0.55, top + 0.01), (rw, top - 0.07)
        shoulder = tuple(h + (q - h) * g for h, q in zip(hood_sh, glass_sh))
        edge = tuple(h + (q - h) * g for h, q in zip(hood_edge, glass_edge))
        crown = top + 0.02 * (1 - g)
        half = [(0.0, zb), (w - 0.18, zb), (lower_w, sill), (w, (sill + belt) / 2 + 0.05), (w - 0.03, belt),
                shoulder, edge, (0.0, crown)]
        ring = []
        for side in (1, -1):
            pts = half if side == 1 else list(reversed(half[1:-1]))
            ring += [(side * x, y, z) for x, z in pts]
        rings.append(([bm.verts.new(p) for p in ring], t, g))
    # ring order: right side bottom->top centre (8), then left side top->bottom (6): 14 vertices.
    n = len(rings[0][0])
    for (ra, ta, rwa), (rb, tb, rwb) in zip(rings, rings[1:]):
        tm = (ta + tb) / 2
        glassy = GLASS_FROM <= tm <= GLASS_TO
        for k in range(n):
            k2 = (k + 1) % n
            f = bm.faces.new((ra[k], ra[k2], rb[k2], rb[k]))
            # band index on the right side: 0 underside, 1 lower side, 2 side, 3 upper side, 4 belt->shoulder,
            # 5 shoulder->roof edge (side window), 6 roof edge->crown (windscreen/roof/rear window)
            band = k if k < 7 else 13 - k
            f.material_index = 0
            if band == 0 or k == 13:
                f.material_index = 2
            if glassy and band == 5 and min(rwa, rwb) > 0.2:
                f.material_index = 1
            if glassy and band == 6 and (tm < 0.46 or tm > 0.68):
                f.material_index = 1
    # Nose and tail caps.
    for ring, flip in ((rings[0][0], True), (rings[-1][0], False)):
        f = bm.faces.new(list(reversed(ring)) if flip else ring)
        f.material_index = 2 if flip else 0
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    bm.to_mesh(mesh)
    bm.free()
    for p in mesh.polygons:
        p.use_smooth = True
    mesh.shade_smooth()
    try:
        obj.modifiers.new("smooth", "SMOOTH_BY_ANGLE")
    except Exception:
        pass

    parts = [obj]
    from mathutils.bvhtree import BVHTree
    bvh = BVHTree.FromObject(obj, bpy.context.evaluated_depsgraph_get())

    def stick(points, direction, lift=0.012):
        """Each point moved onto the body along `direction` (cast from 6 m outside), lifted off the paint."""
        d = Vector(direction).normalized()
        out = []
        for p in points:
            hit, nrm, _, _ = bvh.ray_cast(Vector(p) - d * 6.0, d)
            out.append(tuple(hit - d * lift) if hit else p)
        return out

    def box(name, size, loc, mat, rot=(0, 0, 0)):
        bpy.ops.mesh.primitive_cube_add(size=1, location=loc, rotation=rot)
        o = bpy.context.active_object
        o.name = name
        o.scale = size
        o.data.materials.append(mat)
        parts.append(o)
        return o

    def quad(name, corners, mat, uv=None):
        me = bpy.data.meshes.new(name)
        me.from_pydata(corners, [], [(0, 1, 2, 3)])
        me.materials.append(mat)
        if uv:
            layer = me.uv_layers.new()
            for li, (u, v) in enumerate(uv):
                layer.data[li].uv = (u, v)
        o = bpy.data.objects.new(name, me)
        bpy.context.scene.collection.objects.link(o)
        parts.append(o)
        return o

    def body_at(t):
        """Station values at fraction t (linear between the smoothed rows)."""
        for a, b in zip(rows, rows[1:]):
            if a[0] <= t <= b[0]:
                u = (t - a[0]) / max(b[0] - a[0], 1e-6)
                return [a[j] + (b[j] - a[j]) * u for j in range(7)]
        return rows[-1]

    # Wheels: tyre + rim disc, outer face just inside the body side.
    for t_ax in (FRONT_AXLE, REAR_AXLE):
        y = -L / 2 + t_ax * L
        w = body_at(t_ax)[4]
        for side in (1, -1):
            x = side * (w - WHEEL_W / 2 - 0.04)
            bpy.ops.mesh.primitive_cylinder_add(vertices=20, radius=WHEEL_R, depth=WHEEL_W, location=(x, y, WHEEL_R),
                                                rotation=(0, math.pi / 2, 0))
            t_ = bpy.context.active_object; t_.name = "Tyre"; t_.data.materials.append(tyre); parts.append(t_)
            bpy.ops.mesh.primitive_cylinder_add(vertices=10, radius=WHEEL_R * 0.72, depth=0.02,
                                                location=(x + side * WHEEL_W / 2, y, WHEEL_R), rotation=(0, math.pi / 2, 0))
            r_ = bpy.context.active_object; r_.name = "Rim"; r_.data.materials.append(rim); parts.append(r_)

    # Light bar on the roof: black base, amber lamps at the ends and the middle.
    tr = 0.53
    roof = body_at(tr)[3]
    y = -L / 2 + tr * L
    box("LightBarBase", (1.0, 0.20, 0.06), (0, y, roof + 0.02), black)
    for x in (-0.38, -0.13, 0.13, 0.38):
        box("LightBarLamp", (0.22, 0.17, 0.07), (x, y, roof + 0.08), lights)

    # Grille and splitter at the nose, diffuser at the tail.
    ny = -L / 2
    box("Grille", (0.95, 0.06, 0.26), (0, ny + 0.06, 0.38), black)
    box("Splitter", (1.55, 0.18, 0.04), (0, ny + 0.10, 0.12), black)
    box("Diffuser", (1.40, 0.22, 0.16), (0, L / 2 - 0.10, 0.24), black)
    for x in (-0.55, -0.42, 0.42, 0.55):  # four exhaust tips
        bpy.ops.mesh.primitive_cylinder_add(vertices=10, radius=0.045, depth=0.08, location=(x, L / 2 + 0.01, 0.27),
                                            rotation=(math.pi / 2, 0, 0))
        e = bpy.context.active_object; e.data.materials.append(rim); parts.append(e)

    # Headlights: slim strips on the front corners, swept back; the tail light strip across the back.
    for side in (1, -1):
        pts = [(side * 0.36, 0, 0.60), (side * 0.80, 0, 0.62), (side * 0.80, 0, 0.56), (side * 0.38, 0, 0.53)]
        quad("Headlight", stick(pts, (0, 1, 0)), head)
    quad("Taillight", stick([(-0.80, 0, 0.84), (0.80, 0, 0.84), (0.80, 0, 0.79), (-0.80, 0, 0.79)], (0, -1, 0)), tail)

    # Fixed rear wing on two pylons.
    t_w = 0.93
    deck = body_at(t_w)[3]
    yw = -L / 2 + t_w * L
    box("RearWing", (1.40, 0.22, 0.03), (0, yw + 0.06, deck + 0.15), black, rot=(math.radians(-8), 0, 0))
    for x in (-0.42, 0.42):
        box("WingPylon", (0.03, 0.12, 0.15), (x, yw + 0.04, deck + 0.075), black)

    # Mirrors.
    t_m = 0.40
    zb, belt, top, w = body_at(t_m)[1:5]
    for side in (1, -1):
        box("Mirror", (0.16, 0.08, 0.08), (side * (w + 0.05), -L / 2 + t_m * L, belt + 0.06), paint)

    # Livery: a red stripe along each flank, "SAFETY CAR" on the doors and the tail (all laid onto the paint).
    for side in (1, -1):
        inward = (-side, 0, 0)
        y0, y1 = -L / 2 + 0.12 * L, -L / 2 + 0.92 * L
        quad("Stripe", stick([(side, y0, 0.70), (side, y1, 0.80), (side, y1, 0.765), (side, y0, 0.665)], inward), red)
        yd = -L / 2 + 0.50 * L
        hw, zc, hh = 0.60, 0.56, 0.11
        corners = stick([(side, yd - hw, zc + hh), (side, yd + hw, zc + hh), (side, yd + hw, zc - hh), (side, yd - hw, zc - hh)], inward)
        uv = [(1, 1), (0, 1), (0, 0), (1, 0)] if side == -1 else [(0, 1), (1, 1), (1, 0), (0, 0)]
        quad("SafetyCarDoor", corners, text, uv)
    quad("SafetyCarTail", stick([(-0.42, 0, 0.74), (0.42, 0, 0.74), (0.42, 0, 0.60), (-0.42, 0, 0.60)], (0, -1, 0)),
         text, [(1, 1), (0, 1), (0, 0), (1, 0)])

    # One object, in game units.
    for o in parts:
        o.select_set(True)
    bpy.context.view_layer.objects.active = obj
    bpy.ops.object.convert(target="MESH")
    bpy.ops.object.join()
    car = bpy.context.active_object
    car.name = "SafetyCar"
    car.scale = (SCALE, SCALE, SCALE)
    bpy.ops.object.transform_apply(location=False, rotation=True, scale=True)
    return car


if __name__ == "__main__":
    car = build()
    os.makedirs(os.path.dirname(OUT), exist_ok=True)
    bpy.ops.export_scene.gltf(filepath=OUT, export_format="GLB", use_selection=False, export_yup=True, export_apply=True)
    d = car.dimensions
    print(f"[safety_car] {OUT}: {d.x:.2f} x {d.y:.2f} x {d.z:.2f} game units, {len(car.data.polygons)} faces")
