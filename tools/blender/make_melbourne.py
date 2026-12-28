"""
Albert Park (Melbourne) scenery for the game, built procedurally in Blender (bpy):

- melbourne_pits_bay / _end_a / _end_b : the pit building on the lake side of the start straight, after the one
                 being built since 2026: garages and walls of green precast concrete, and over them a glazed
                 hospitality floor under a thin roof on exposed timber props and beams.
- gum_tree      : a eucalyptus: a pale, forking trunk and loose clumps of grey-green leaves.
- canary_palm   : the Canary Island date palms of Lakeside Drive: a thick trunk and a round crown of fronds.
- terrace_row   : a row of four Victorian terrace houses of Middle Park and Albert Park: brick fronts, white
                 cast-iron lace verandas, corrugated roofs and parapets.
- cbd_tower_a/b/c/d : the towers of the Melbourne CBD and Southbank on the skyline (glass, banded, stepped).
- eureka_tower  : the tall Southbank tower with the gold glass crown (an original simple form, no logo).
- boathouse     : a white timber rowing boathouse on the lake shore, with a jetty.

Run:  python3 make_melbourne.py -- <output folder>     (bpy module, Blender 4.x / 5.x)
Units: metres, Z up in Blender (exported +Y up). Front (towards the track / the street) is -Y in Blender.
Walls go 2 m below ground so the building never floats on a slope (the game sinks it by that much).
"""
import bpy, bmesh, math, os, sys, random
from mathutils import Vector, Matrix

OUT = sys.argv[sys.argv.index("--") + 1] if "--" in sys.argv else "/tmp/melbourne_props"
os.makedirs(OUT, exist_ok=True)


def reset():
    bpy.ops.wm.read_factory_settings(use_empty=True)


def material(name, color, rough=0.6, metal=0.0, alpha=1.0, emit=None, strength=0.0):
    m = bpy.data.materials.get(name) or bpy.data.materials.new(name)
    m.use_nodes = True
    b = m.node_tree.nodes["Principled BSDF"]
    b.inputs["Base Color"].default_value = (*color, 1)
    b.inputs["Roughness"].default_value = rough
    b.inputs["Metallic"].default_value = metal
    if alpha < 1:
        m.blend_method = 'BLEND'
        b.inputs["Alpha"].default_value = alpha
    if emit:
        b.inputs["Emission Color"].default_value = (*emit, 1)
        b.inputs["Emission Strength"].default_value = strength
    return m


class Builder:
    """One object; faces grouped by material (one draw call per material in the game)."""
    def __init__(self, name):
        self.mesh = bpy.data.meshes.new(name)
        self.obj = bpy.data.objects.new(name, self.mesh)
        bpy.context.scene.collection.objects.link(self.obj)
        self.bm = bmesh.new()
        self.mats = []

    def mat(self, m):
        if m not in self.mats:
            self.mats.append(m)
            self.obj.data.materials.append(m)
        return self.mats.index(m)

    def face(self, pts, m):
        f = self.bm.faces.new([self.bm.verts.new(Vector(p)) for p in pts])
        f.material_index = self.mat(m)
        return f

    def quad2(self, pts, m):
        self.face(pts, m)
        self.face(list(reversed(pts)), m)

    def box(self, center, size, m, rot=None, skip_bottom=True):
        c = Vector(center); s = Vector(size) / 2
        corners = [Vector((x * s.x, y * s.y, z * s.z)) for z in (-1, 1) for y in (-1, 1) for x in (-1, 1)]
        if rot: corners = [rot @ p for p in corners]
        v = [c + p for p in corners]
        faces = [(4, 6, 7, 5), (0, 4, 5, 1), (2, 3, 7, 6), (0, 2, 6, 4), (1, 5, 7, 3)]
        if not skip_bottom: faces.append((0, 1, 3, 2))
        for f in faces:
            self.face([v[i] for i in f], m)

    def extrude(self, profile, x0, x1, m, caps=None):
        """A closed (y, z) profile swept along X from x0 to x1 (caps get material `caps`, or none)."""
        n = len(profile)
        for k in range(n):
            (ya, za), (yb, zb) = profile[k], profile[(k + 1) % n]
            self.face([(x0, ya, za), (x1, ya, za), (x1, yb, zb), (x0, yb, zb)], m)
        if caps is not None:
            self.face([(x0, y, z) for y, z in reversed(profile)], caps)
            self.face([(x1, y, z) for y, z in profile], caps)

    def loft(self, a, b, m):
        """Side faces between two closed loops of 3D points with the same count."""
        n = len(a)
        for k in range(n):
            j = (k + 1) % n
            self.face([a[k], a[j], b[j], b[k]], m)

    def ring(self, z0, z1, r0, r1, m, seg=12, cx=0, cy=0, cap_top=False):
        a = [(cx + r0 * math.cos(2 * math.pi * k / seg), cy + r0 * math.sin(2 * math.pi * k / seg), z0) for k in range(seg)]
        c = [(cx + r1 * math.cos(2 * math.pi * k / seg), cy + r1 * math.sin(2 * math.pi * k / seg), z1) for k in range(seg)]
        for k in range(seg):
            j = (k + 1) % seg
            self.face([a[k], a[j], c[j], c[k]], m)
        if cap_top and r1 > 0: self.face(c, m)

    def finish(self):
        bmesh.ops.remove_doubles(self.bm, verts=self.bm.verts, dist=1e-4)
        bmesh.ops.recalc_face_normals(self.bm, faces=[f for f in self.bm.faces])
        self.bm.to_mesh(self.mesh)
        self.bm.free()
        for p in self.mesh.polygons: p.use_smooth = False
        return self.obj


def export(name, objects):
    bpy.ops.object.select_all(action='DESELECT')
    for o in objects: o.select_set(True)
    path = os.path.join(OUT, name + ".glb")
    bpy.ops.export_scene.gltf(filepath=path, export_format='GLB', use_selection=True, export_yup=True, export_apply=True)
    tris = sum(len(p.vertices) - 2 for o in objects for p in o.data.polygons)
    print(f"EXPORT {name}: {tris} tris")


STEEL = lambda: material("Steel", (0.62, 0.64, 0.66), 0.35, 0.8)
GLASS = lambda: material("Glass", (0.10, 0.16, 0.21), 0.08, 0.5)
WHITE = lambda: material("WhiteCladding", (0.93, 0.94, 0.95), 0.35, 0.1)
CONCRETE = lambda: material("Concrete", (0.70, 0.70, 0.68), 0.9)
CHARCOAL = lambda: material("Charcoal", (0.16, 0.17, 0.19), 0.6)




# ---------------------------------------------------------------- pit building

BAY = 12.0
FRONT, BACK = -9.0, 10.0     # garage front (track side) and paddock wall



# ---------------------------------------------------------------- pit building

BAY = 12.0
FRONT, BACK = -9.0, 9.0


def pits_mats():
    return dict(
        precast=material("MelbPrecast", (0.215, 0.335, 0.225), 0.75),
        rib=material("MelbRib", (0.160, 0.255, 0.170), 0.75),
        door=material("MelbDoor", (0.095, 0.205, 0.125), 0.5, 0.1),
        frame=material("MelbFrame", (0.045, 0.052, 0.050), 0.5, 0.2),
        glass=material("MelbGlass", (0.060, 0.105, 0.120), 0.10, 0.3),
        timber=material("MelbTimber", (0.520, 0.300, 0.135), 0.6),
        beam=material("MelbBeam", (0.390, 0.210, 0.090), 0.6),
        rail=material("MelbRail", (0.72, 0.82, 0.86), 0.05, 0.2, alpha=0.35),
        concrete=material("MelbConcrete", (0.62, 0.62, 0.59), 0.9),
        roof=material("MelbRoof", (0.70, 0.71, 0.70), 0.55),
        inner=material("MelbInner", (0.62, 0.64, 0.67), 0.6),
    )


EAVE, REAR = FRONT - 6.0, BACK + 1.6                                            # the roof's edges


def roof_z(y):
    """The underside of the roof: a thin wing that lifts towards the track."""
    t = (REAR - y) / (REAR - EAVE)
    return 9.75 + 0.35 * t + 0.95 * t ** 3


def strut(b, p, q, w, m):
    """A square glulam member from p to q."""
    p, q = Vector(p), Vector(q); d = q - p
    b.box((p + q) / 2, (w, w, d.length), m, rot=d.to_track_quat("Z", "Y").to_matrix(), skip_bottom=False)


def ribs(b, x0, x1, y, z0, z1, m, step=0.42, out=-1):
    """The grooves of a precast panel, standing out from the wall at y."""
    n = max(1, round((x1 - x0) / step))
    for k in range(n):
        x = x0 + (x1 - x0) * (k + 0.5) / n
        b.box((x, y + out * 0.05, (z0 + z1) / 2), (0.16, 0.10, z1 - z0), m)


def pits_core(b, x0, x1, m, open_side=0):
    w, mid = x1 - x0, (x0 + x1) / 2
    b.face([(x0, FRONT, -2), (x1, FRONT, -2), (x1, FRONT, 0), (x0, FRONT, 0)], m["concrete"])
    # Garages: green doors between green precast piers.
    doors = max(1, round(w / 6.0)); dw = w / doors
    for k in range(doors):
        a = x0 + k * dw; l, r = a + 0.6, a + dw - 0.6
        for p, q in ((a, l), (r, a + dw)):
            b.face([(p, FRONT, 0), (q, FRONT, 0), (q, FRONT, 5.0), (p, FRONT, 5.0)], m["precast"])
            ribs(b, p + 0.06, q - 0.06, FRONT, 0.1, 4.95, m["rib"], 0.27)
        yd = FRONT + 0.35
        b.face([(l, yd, 0), (r, yd, 0), (r, yd, 4.1), (l, yd, 4.1)], m["door"])
        for z in (0.82, 1.64, 2.46, 3.28): b.box(((l + r) / 2, yd - 0.015, z), (r - l, 0.03, 0.05), m["frame"])
        b.face([(l, FRONT, 4.1), (r, FRONT, 4.1), (r, FRONT, 5.0), (l, FRONT, 5.0)], m["precast"])
        for x in (l, r): b.quad2([(x, FRONT, 0), (x, yd, 0), (x, yd, 4.1), (x, FRONT, 4.1)], m["frame"])
        b.quad2([(l, FRONT, 4.1), (r, FRONT, 4.1), (r, yd, 4.1), (l, yd, 4.1)], m["frame"])
    # The floor above: a balcony with a glass rail, and glass from floor to roof between timber posts.
    b.box((mid, FRONT - 0.15, 5.2), (w, 2.3, 0.4), m["concrete"], skip_bottom=False)
    b.face([(x0, FRONT - 1.22, 5.4), (x1, FRONT - 1.22, 5.4), (x1, FRONT - 1.22, 6.45), (x0, FRONT - 1.22, 6.45)], m["rail"])
    b.box((mid, FRONT - 1.22, 6.48), (w, 0.07, 0.07), m["beam"])
    yg = FRONT + 1.0
    b.face([(x0, yg, 5.4), (x1, yg, 5.4), (x1, yg, roof_z(yg)), (x0, yg, roof_z(yg))], m["glass"])
    b.box((mid, yg - 0.06, 8.25), (w, 0.12, 0.16), m["beam"])
    n = round(w / 2.0)
    for k in range(n): b.box((x0 + w * (k + 0.5) / n, yg - 0.14, (5.4 + roof_z(yg)) / 2), (0.16, 0.34, roof_z(yg) - 5.4), m["timber"])
    # Pairs of timber props from the balcony up to the edge of the roof.
    for k in range(doors):
        x = x0 + (k + 0.5) * dw
        for s in (-1, 1): strut(b, (x + s * 0.25, FRONT - 0.85, 5.35), (x + s * 2.3, FRONT - 3.9, roof_z(FRONT - 3.9) - 0.25), 0.30, m["timber"])
    # The roof: a thin pale wing, timber underneath, on beams that show.
    ys = [REAR, BACK, 3.0, FRONT + 1.0, FRONT - 2.0, FRONT - 4.2, EAVE]
    over = [x0 - (1.0 if open_side < 0 else 0), x1 + (1.0 if open_side > 0 else 0)]
    for ya, yb in zip(ys, ys[1:]):
        za, zb = roof_z(ya), roof_z(yb)
        b.face([(over[0], ya, za), (over[1], ya, za), (over[1], yb, zb), (over[0], yb, zb)], m["timber"])
        b.face([(over[0], yb, zb + 0.34), (over[1], yb, zb + 0.34), (over[1], ya, za + 0.34), (over[0], ya, za + 0.34)], m["roof"])
        for x, flip in ((over[0], open_side < 0), (over[1], open_side > 0)):
            if flip: b.quad2([(x, ya, za), (x, yb, zb), (x, yb, zb + 0.34), (x, ya, za + 0.34)], m["roof"])
    for y in (EAVE, REAR):
        b.quad2([(over[0], y, roof_z(y)), (over[1], y, roof_z(y)), (over[1], y, roof_z(y) + 0.34), (over[0], y, roof_z(y) + 0.34)], m["roof"])
    beams = round(w / 2.4)
    for k in range(beams):
        x = x0 + w * (k + 0.5) / beams
        for ya, yb in ((yg - 0.3, FRONT - 2.0), (FRONT - 2.0, FRONT - 4.2), (FRONT - 4.2, EAVE + 0.35), (REAR - 0.3, BACK)):
            pa, pb = Vector((x, ya, roof_z(ya) - 0.20)), Vector((x, yb, roof_z(yb) - 0.20)); d = pb - pa
            b.box((pa + pb) / 2, (0.22, d.length + 0.08, 0.42), m["beam"], rot=Matrix.Rotation(math.atan2(d.z, d.y) if d.y > 0 else math.atan2(-d.z, -d.y), 3, "X"), skip_bottom=False)
    b.box((mid, FRONT - 3.9, roof_z(FRONT - 3.9) - 0.32), (w, 0.30, 0.34), m["beam"], skip_bottom=False)
    for y in (-3.5, 3.0): b.box((mid, y, roof_z(y) + 0.42), (w * 0.72, 1.5, 0.16), m["glass"])            # rooflights
    # The paddock side: precast below, timber posts and glass above.
    b.face([(x1, BACK, -2), (x0, BACK, -2), (x0, BACK, 5.2), (x1, BACK, 5.2)], m["precast"])
    b.face([(x1, BACK, 5.2), (x0, BACK, 5.2), (x0, BACK, roof_z(BACK)), (x1, BACK, roof_z(BACK))], m["glass"])
    b.box((mid, BACK + 0.12, 5.2), (w, 0.35, 0.40), m["concrete"], skip_bottom=False)
    for k in range(doors):
        a = x0 + k * dw
        b.face([(a + dw - 1.3, BACK + 0.03, 0.9), (a + 1.3, BACK + 0.03, 0.9), (a + 1.3, BACK + 0.03, 3.6), (a + dw - 1.3, BACK + 0.03, 3.6)], m["glass"])
        for p, q in ((a, a + 1.2), (a + dw - 1.2, a + dw)): ribs(b, p, q, BACK, 0.0, 4.95, m["rib"], 0.40, out=1)
    for k in range(n): b.box((x0 + w * (k + 0.5) / n, BACK + 0.14, (5.4 + roof_z(BACK)) / 2), (0.16, 0.28, roof_z(BACK) - 5.4), m["timber"])


def pits_bay():
    reset()
    b = Builder("MelbournePits")
    pits_core(b, -BAY / 2, BAY / 2, pits_mats())
    export("melbourne_pits_bay", [b.finish()])


def pits_end(name, side):
    """End of the building: a gable of precast with the stairs behind glass, and a core behind timber slats over the roof."""
    reset()
    m = pits_mats()
    b = Builder("MelbournePitsEnd")
    pits_core(b, -BAY / 2, BAY / 2, m, side)
    x = side * BAY / 2
    def wall(y0, y1, z0, z1, mat, off=0.0):
        b.quad2([(x + side * off, y0, z0), (x + side * off, y1, z0), (x + side * off, y1, z1), (x + side * off, y0, z1)], mat)
    wall(FRONT, BACK, -2, 5.2, m["precast"])
    for k in range(14):
        y = FRONT + (BACK - FRONT) * (k + 0.5) / 14
        if not 1.5 < y < 6.0: b.box((x + side * 0.05, y, 2.5), (0.10, 0.22, 4.9), m["rib"])
    wall(FRONT + 1.0, BACK, 5.2, 9.9, m["glass"])
    wall(1.8, 5.7, 0.3, 5.2, m["glass"], 0.05)
    for k in range(8):
        y = FRONT + 1.2 + (BACK - FRONT - 1.4) * k / 7
        b.box((x + side * 0.10, y, (5.4 + roof_z(y)) / 2), (0.26, 0.18, roof_z(y) - 5.4), m["timber"])
    b.box((x + side * 0.10, 0, 5.2), (0.34, BACK - FRONT, 0.40), m["concrete"], skip_bottom=False)
    # Lift and plant core on the roof, behind slats.
    cx = side * (BAY / 2 - 3.2)
    b.box((cx, 3.6, 11.4), (4.6, 5.4, 2.6), m["frame"])
    for k in range(12):
        t = (k + 0.5) / 12
        for y in (0.82, 6.38): b.box((cx - 2.3 + 4.6 * t, y, 11.45), (0.16, 0.14, 2.9), m["timber"])
        for s in (-1, 1): b.box((cx + s * 2.38, 0.9 + 5.4 * t, 11.45), (0.14, 0.16, 2.9), m["timber"])
    export(name, [b.finish()])


# ---------------------------------------------------------------- park

def gum_tree():
    """Eucalyptus: a pale trunk forking into a few limbs, loose grey-green clumps at the limb ends."""
    reset()
    random.seed(7)
    b = Builder("GumTree")
    bark = material("GumBark", (0.86, 0.82, 0.74), 0.85)
    leaf = material("GumLeaf", (0.42, 0.52, 0.38), 0.85)
    leaf2 = material("GumLeafDark", (0.33, 0.43, 0.31), 0.85)
    b.ring(-0.5, 5.5, 0.45, 0.32, bark, seg=7)
    ends = []
    for k, (ang, lean, length) in enumerate([(0.3, 0.55, 6.5), (2.4, 0.5, 6.0), (4.3, 0.45, 5.5), (1.4, 0.2, 5.0)]):
        d = Vector((math.cos(ang) * lean, math.sin(ang) * lean, 1.0)).normalized()
        a = Vector((0, 0, 5.3)); e = a + d * length
        # limb as a tapered box along d
        mid = (a + e) / 2
        rot = d.to_track_quat('Z', 'Y').to_matrix()
        b.box(mid, (0.38, 0.38, length), bark, rot=rot)
        ends.append(e)
    for k, e in enumerate(ends):
        for j in range(3):
            c = e + Vector((random.uniform(-1.6, 1.6), random.uniform(-1.6, 1.6), random.uniform(-0.6, 1.0)))
            r = random.uniform(1.6, 2.4)
            b.ring(c.z - r * 0.55, c.z + r * 0.55, r, r * 0.75, leaf if (k + j) % 2 else leaf2, seg=7, cx=c.x, cy=c.y, cap_top=True)
            b.ring(c.z - r * 0.9, c.z - r * 0.55, r * 0.55, r, leaf if (k + j) % 2 else leaf2, seg=7, cx=c.x, cy=c.y)
    export("gum_tree", [b.finish()])


def canary_palm():
    reset()
    b = Builder("CanaryPalm")
    trunk = material("PalmTrunk", (0.45, 0.36, 0.26), 0.9)
    frond = material("PalmFrond", (0.30, 0.48, 0.24), 0.8)
    b.ring(-0.5, 7.5, 0.55, 0.5, trunk, seg=8)
    b.ring(7.5, 8.3, 0.5, 0.75, trunk, seg=8, cap_top=True)
    for k in range(16):
        ang = 2 * math.pi * k / 16
        droop = 0.25 + 0.5 * (k % 2)
        d = Vector((math.cos(ang), math.sin(ang), 0))
        side = Vector((-d.y, d.x, 0)) * 0.55
        base = Vector((0, 0, 8.1))
        mid = base + d * 2.6 + Vector((0, 0, 1.0 - droop))
        tip = base + d * 4.8 + Vector((0, 0, -0.6 - droop * 2))
        b.quad2([base - side * 0.3, base + side * 0.3, mid + side, mid - side], frond)
        b.quad2([mid - side, mid + side, tip + side * 0.2, tip - side * 0.2], frond)
    export("canary_palm", [b.finish()])


def terrace_row():
    """Four Victorian terraces: brick fronts, white cast-iron lace verandas, parapets over corrugated roofs."""
    reset()
    b = Builder("TerraceRow")
    bricks = [material("TerraceBrickA", (0.62, 0.36, 0.28), 0.9), material("TerraceRender", (0.88, 0.84, 0.74), 0.85),
              material("TerraceBrickB", (0.55, 0.40, 0.33), 0.9), material("TerraceCream", (0.92, 0.88, 0.80), 0.85)]
    roof = material("TerraceRoof", (0.58, 0.60, 0.62), 0.5, 0.6)
    lace = material("TerraceLace", (0.95, 0.95, 0.93), 0.6)
    door = material("TerraceDoor", (0.18, 0.28, 0.22), 0.6)
    glass = material("TerraceGlass", (0.12, 0.16, 0.20), 0.1, 0.5)
    W, D, H = 6.0, 12.0, 6.0
    for k in range(4):
        x0 = -12 + k * W
        wall = bricks[k % 4]
        b.box((x0 + W / 2, 0, (H - 2) / 2), (W - 0.05, D, H + 2), wall)
        # parapet with a little pediment
        b.box((x0 + W / 2, -D / 2 + 0.15, H + 0.6), (W, 0.3, 1.2), wall)
        b.box((x0 + W / 2, -D / 2 + 0.15, H + 1.35), (1.6, 0.3, 0.4), wall)
        # skillion corrugated roof behind the parapet
        b.quad2([(x0, -D / 2 + 0.3, H + 0.9), (x0 + W, -D / 2 + 0.3, H + 0.9), (x0 + W, D / 2, H - 0.2), (x0, D / 2, H - 0.2)], roof)
        # front: door and a tall window, upstairs two windows
        b.face([(x0 + 0.8, -D / 2 - 0.02, 0), (x0 + 1.9, -D / 2 - 0.02, 0), (x0 + 1.9, -D / 2 - 0.02, 2.4), (x0 + 0.8, -D / 2 - 0.02, 2.4)], door)
        b.face([(x0 + 2.8, -D / 2 - 0.02, 0.8), (x0 + 5.0, -D / 2 - 0.02, 0.8), (x0 + 5.0, -D / 2 - 0.02, 2.6), (x0 + 2.8, -D / 2 - 0.02, 2.6)], glass)
        for wx in (x0 + 1.0, x0 + 3.6):
            b.face([(wx, -D / 2 - 0.02, 3.6), (wx + 1.4, -D / 2 - 0.02, 3.6), (wx + 1.4, -D / 2 - 0.02, 5.3), (wx, -D / 2 - 0.02, 5.3)], glass)
        # veranda: roof, posts, lace frieze and balcony rail
        b.box((x0 + W / 2, -D / 2 - 1.1, 3.05), (W, 2.2, 0.15), roof)
        for px in (x0 + 0.15, x0 + W - 0.15):
            b.box((px, -D / 2 - 2.1, 1.5), (0.12, 0.12, 3.0), lace)
        b.face([(x0, -D / 2 - 2.18, 2.55), (x0 + W, -D / 2 - 2.18, 2.55), (x0 + W, -D / 2 - 2.18, 2.95), (x0, -D / 2 - 2.18, 2.95)], lace)
        b.face([(x0, -D / 2 - 2.18, 3.15), (x0 + W, -D / 2 - 2.18, 3.15), (x0 + W, -D / 2 - 2.18, 4.0), (x0, -D / 2 - 2.18, 4.0)], lace)
    export("terrace_row", [b.finish()])


def boathouse():
    reset()
    b = Builder("Boathouse")
    white = material("BoatWhite", (0.94, 0.94, 0.92), 0.7)
    roof = material("BoatRoof", (0.20, 0.32, 0.42), 0.5, 0.4)
    timber = material("BoatJetty", (0.52, 0.42, 0.30), 0.9)
    door = material("BoatDoor", (0.30, 0.36, 0.40), 0.6)
    b.box((0, 0, 2.0), (16, 9, 8), white)
    b.quad2([(-8.4, -5.0, 6.0), (8.4, -5.0, 6.0), (8.4, 0, 8.2), (-8.4, 0, 8.2)], roof)
    b.quad2([(-8.4, 0, 8.2), (8.4, 0, 8.2), (8.4, 5.0, 6.0), (-8.4, 5.0, 6.0)], roof)
    for x in (-5, 0, 5):
        b.face([(x - 1.8, 4.52, 0), (x + 1.8, 4.52, 0), (x + 1.8, 4.52, 3.4), (x - 1.8, 4.52, 3.4)], door)
    b.box((0, 9.0, 0.2), (3.0, 9.0, 0.3), timber)
    export("boathouse", [b.finish()])


# ---------------------------------------------------------------- skyline

def tower(name, w, d, h, glass_c, band_c=None, steps=0, crown=None):
    reset()
    b = Builder(name)
    glass = material(name + "Glass", glass_c, 0.15, 0.6)
    band = material(name + "Band", band_c or (0.85, 0.86, 0.88), 0.5, 0.2)
    z = -2.0; cw, cd = w, d
    levels = [h] if steps == 0 else [h * f for f in (0.55, 0.8, 1.0)]
    for top in levels:
        b.box((0, 0, (z + top) / 2), (cw, cd, top - z), glass)
        if band_c:
            for zz in range(int(z) + 6, int(top), 8):
                b.box((0, 0, zz), (cw + 0.2, cd + 0.2, 0.6), band)
        z = top; cw *= 0.78; cd *= 0.78
    if crown:
        cm = material(name + "Crown", crown, 0.25, 0.8)
        b.box((0, 0, z + 6), (cw * 1.1, cd * 1.1, 12), cm)
        z += 12
    b.box((0, 0, z + 0.5), (cw * 0.5, cd * 0.5, 1.0), band)
    export(name, [b.finish()])


pits_bay()
pits_end("melbourne_pits_end_a", -1)
pits_end("melbourne_pits_end_b", +1)
gum_tree()
canary_palm()
terrace_row()
boathouse()
tower("cbd_tower_a", 32, 32, 160, (0.30, 0.42, 0.52), (0.80, 0.82, 0.85))
tower("cbd_tower_b", 26, 40, 120, (0.20, 0.30, 0.38))
tower("cbd_tower_c", 30, 30, 200, (0.42, 0.52, 0.60), None, steps=1)
tower("cbd_tower_d", 40, 24, 90, (0.55, 0.55, 0.52), (0.92, 0.90, 0.85))
tower("eureka_tower", 30, 30, 285, (0.16, 0.22, 0.30), None, crown=(0.85, 0.66, 0.22))
