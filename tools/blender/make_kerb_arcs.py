"""
Curved kerbs for the tight corners: ready-made arcs of kerb for the inside of hairpins and slow bends,
where a straight kerb bent along the corner looks stretched or pinched. TrackBuilder.AddF1Kerbs fits a
circle to the inside of each tight corner and lays these pieces round it, rigid, one after another.

Each piece is one red + one white stripe along the road side of the kerb (1 game unit of arc, like
kerb_f1), curving round a centre at the origin:
  kerb_arc_<style>_r<R>.glb   R = radius of the kerb's road side, in game units (tenths: r13 = 1.3)
  - road side at radius R (flush with the white edge line), the grass side at R - width, towards the centre
  - in the game's ground plane (X, Z): the arc starts on +X (angle 0) and turns towards +Z, by 1/R radians
  - heights absolute in game units, as kerb_f1 (road 0.05, edge line top 0.10)
Styles: f1 (raised, with rumble ribs, as kerb_f1) and monaco (flat painted kerb, as kerb_monaco).
The width shrinks on the tightest arcs (at most 0.72 R) so the grass side never folds into a point.

Run:  python3 make_kerb_arcs.py -- <output folder>     (bpy module, Blender 4.x / 5.x)
"""
import bpy, bmesh, math, os, sys

OUT = sys.argv[sys.argv.index("--") + 1] if "--" in sys.argv else "/tmp/kerb_arcs"
os.makedirs(OUT, exist_ok=True)

RADII = [1.0, 1.3, 1.7, 2.2, 2.8, 3.6, 4.6, 5.8, 7.4]

STYLES = {
    # profile across (fraction of the width from the road side, height), rib height, ribs per stripe, max width
    "f1": ([(0.0, 0.10), (0.11, 0.135), (0.82, 0.135), (1.0, 0.06)], 0.014, 3, 0.80,
           (0.80, 0.06, 0.05), (0.92, 0.92, 0.90)),
    "monaco": ([(0.0, 0.10), (0.08, 0.118), (0.9, 0.118), (1.0, 0.07)], 0.0, 0, 0.57,
               (0.78, 0.07, 0.06), (0.93, 0.93, 0.91)),
}


def material(name, color, rough=0.75):
    m = bpy.data.materials.get(name) or bpy.data.materials.new(name)
    m.use_nodes = True
    b = m.node_tree.nodes["Principled BSDF"]
    b.inputs["Base Color"].default_value = (*color, 1)
    b.inputs["Roughness"].default_value = rough
    return m


def arc_piece(style, R):
    bpy.ops.wm.read_factory_settings(use_empty=True)
    profile, rib_h, ribs, max_w, red_c, white_c = STYLES[style]
    red = material("kerb_red", red_c)
    white = material("kerb_white", white_c)
    name = f"kerb_arc_{style}_r{int(round(R * 10))}"
    mesh = bpy.data.meshes.new(name)
    obj = bpy.data.objects.new(name, mesh)
    bpy.context.scene.collection.objects.link(obj)
    obj.data.materials.append(red)
    obj.data.materials.append(white)
    bm = bmesh.new()
    width = min(max_w, 0.72 * R)
    theta = 1.0 / R                       # one red + one white stripe of 0.5 each along the road side

    def at(frac, phi, h):
        """Point at a fraction of the width (0 road side .. 1 grass side), angle phi (game XZ), height h.
        Game (x, z) = (r cos phi, r sin phi); Blender y = -game z."""
        r = R - frac * width
        return (r * math.cos(phi), -r * math.sin(phi), h)

    def quad(a, b, c, d, mat, want=(0.0, 0.0, 1.0)):
        """A face turned so its normal points along `want` (faces are drawn one-sided in the game)."""
        ux, uy, uz = b[0] - a[0], b[1] - a[1], b[2] - a[2]
        vx, vy, vz = c[0] - a[0], c[1] - a[1], c[2] - a[2]
        n = (uy * vz - uz * vy, uz * vx - ux * vz, ux * vy - uy * vx)
        pts = (a, b, c, d) if n[0] * want[0] + n[1] * want[1] + n[2] * want[2] >= 0 else (d, c, b, a)
        f = bm.faces.new([bm.verts.new(v) for v in pts])
        f.material_index = mat

    def tangent(phi):
        # Direction of increasing angle, in Blender coordinates (y = -game z).
        return (-math.sin(phi), -math.cos(phi), 0.0)

    def stripe(p0, p1, mat):
        steps = 4
        for s in range(steps):
            a0 = p0 + (p1 - p0) * s / steps
            a1 = p0 + (p1 - p0) * (s + 1) / steps
            for (fa, ha), (fb, hb) in zip(profile, profile[1:]):
                flat = ribs > 0 and abs(ha - hb) < 1e-6
                if not flat:
                    quad(at(fa, a0, ha), at(fa, a1, ha), at(fb, a1, hb), at(fb, a0, hb), mat)
                    continue
                # Rumble ribs across the flat top (radial), as on kerb_f1.
                n = max(1, round(ribs * 2 / steps)) * 1
                for k in range(n):
                    ra = a0 + (a1 - a0) * k / n
                    rb = a0 + (a1 - a0) * (k + 1) / n
                    raised = ((s * n + k) % 2) == 0
                    h = ha + (rib_h if raised else 0.0)
                    quad(at(fa, ra, h), at(fa, rb, h), at(fb, rb, h), at(fb, ra, h), mat)
                    if raised:
                        ta, tb = tangent(ra), tangent(rb)
                        quad(at(fa, ra, ha), at(fa, ra, h), at(fb, ra, h), at(fb, ra, ha), mat, (-ta[0], -ta[1], 0.0))
                        quad(at(fa, rb, h), at(fa, rb, ha), at(fb, rb, ha), at(fb, rb, h), mat, tb)
            # Grass-side wall down to the ground.
            fo, ho = profile[-1]
            mid = (a0 + a1) / 2
            quad(at(fo, a0, ho), at(fo, a1, ho), at(fo, a1, 0.0), at(fo, a0, 0.0), mat, (-math.cos(mid), math.sin(mid), 0.0))

    stripe(0.0, theta / 2, 0)
    stripe(theta / 2, theta, 1)
    bmesh.ops.remove_doubles(bm, verts=bm.verts, dist=1e-5)
    bm.to_mesh(mesh)
    bm.free()
    for p in mesh.polygons:
        p.use_smooth = False
    bpy.ops.object.select_all(action="DESELECT")
    obj.select_set(True)
    path = os.path.join(OUT, name + ".glb")
    bpy.ops.export_scene.gltf(filepath=path, export_format="GLB", use_selection=True, export_yup=True, export_apply=True)
    print("EXPORT", name, f"width {width:.2f}, {math.degrees(theta):.1f} deg")


for style in STYLES:
    for R in RADII:
        arc_piece(style, R)
