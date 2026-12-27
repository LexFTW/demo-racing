"""
Qiddiya Speed Park Track scenery, built procedurally in Blender (bpy):

- qiddiya_pits_bay / _end_a / _end_b : the pit building: dark garages under a glazed hospitality floor screened by
                 slanted bronze fins, and a white roof whose front edge folds down like a wing, lit along it.
- blade_plaza   : the square at the foot of the Blade: lines of light, six-sided neon canopies, a crowd and a stage.
- mall_a / mall_b : the halls round it, long and curved, with golden lights in their walls and a sweeping bronze roof.
- terrace_crowd : spectators for the terrace round the top of the Blade.
- sky_pool     : the swimming pool over the track: a glass-bottomed tank on two white piers, with its sun deck.

Run:  python3 make_qiddiya.py -- <output folder>     (bpy module, Blender 4.x / 5.x)
Units: metres, Z up in Blender (exported +Y up). Front (towards the track) is -Y in Blender.
Walls go 2 m below ground so the buildings never float on a slope (the game sinks them by that much).
The circuit is still being built: these are our own designs of what has been announced, not copies of the renders.
"""
import bpy, bmesh, math, os, sys, random
from mathutils import Vector, Matrix

OUT = sys.argv[sys.argv.index("--") + 1] if "--" in sys.argv else "/tmp/qiddiya_props"
os.makedirs(OUT, exist_ok=True)


def reset():
    bpy.ops.wm.read_factory_settings(use_empty=True)


def for_bake(v):
    """Godot's bake (TrackBaker) brightens emission: it goes through linear -> sRGB twice. Undone here."""
    for _ in range(2): v = v / 12.92 if v <= 0.04045 else ((v + 0.055) / 1.055) ** 2.4
    return v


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
        b.inputs["Emission Color"].default_value = (*(for_bake(v * strength) for v in emit), 1)
        b.inputs["Emission Strength"].default_value = 1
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



BAY = 12.0
FRONT, BACK = -9.0, 9.0
ROOF = 11.4


def mats():
    glow = lambda name, c, s=0.9: material(name, tuple(v * 0.35 for v in c), 0.4, emit=c, strength=s)
    return dict(
        wall=material("QdSand", (0.70, 0.60, 0.47), 0.85), dark=material("QdDark", (0.07, 0.07, 0.10), 0.5, 0.3),
        door=material("QdDoor", (0.12, 0.12, 0.15), 0.5, 0.3), slat=material("QdSlat", (0.18, 0.18, 0.22), 0.5, 0.3),
        glass=material("QdGlass", (0.10, 0.14, 0.24), 0.08, 0.5), warm=glow("QdWarm", (1.0, 0.42, 0.10), 0.7),
        white=material("QdWhite", (0.90, 0.90, 0.92), 0.35, 0.1), fin=material("QdBronze", (0.55, 0.36, 0.18), 0.35, 0.7),
        concrete=material("QdConcrete", (0.62, 0.60, 0.57), 0.9), cyan=glow("QdCyan", (0.01, 0.26, 0.80)),
        violet=glow("QdViolet", (0.17, 0.02, 0.85)), pink=glow("QdPink", (0.85, 0.02, 0.20)),
        rail=material("QdRail", (0.72, 0.82, 0.90), 0.05, 0.2, alpha=0.35),
        water=material("QdWater", (0.05, 0.62, 0.85), 0.05, 0.1, alpha=0.72, emit=(0.0, 0.22, 0.45), strength=0.8),
        steel=material("QdSteel", (0.62, 0.64, 0.68), 0.35, 0.8), deck=material("QdTimber", (0.52, 0.36, 0.22), 0.8),
    )


def beam(b, p, q, r, m):
    d = Vector(q) - Vector(p)
    b.box((Vector(p) + Vector(q)) / 2, (r, r, d.length), m, rot=d.normalized().to_track_quat('Z', 'Y').to_matrix(), skip_bottom=False)


def pits_core(b, x0, x1, m):
    w, cx = x1 - x0, (x0 + x1) / 2
    b.face([(x0, FRONT, -2), (x1, FRONT, -2), (x1, FRONT, 0), (x0, FRONT, 0)], m["concrete"])
    doors = max(1, round(w / 6.0)); dw = w / doors
    for k in range(doors):
        a = x0 + k * dw
        l, r, y = a + 0.55, a + dw - 0.55, FRONT + 0.45
        for xa, xb in ((a, l), (r, a + dw)):
            b.face([(xa, FRONT, 0), (xb, FRONT, 0), (xb, FRONT, 5.3), (xa, FRONT, 5.3)], m["dark"])
        b.face([(l, y, 0), (r, y, 0), (r, y, 4.3), (l, y, 4.3)], m["door"])
        for z in (0.9, 1.8, 2.7, 3.6): b.face([(l, y - 0.02, z), (r, y - 0.02, z), (r, y - 0.02, z + 0.1), (l, y - 0.02, z + 0.1)], m["slat"])
        b.face([(l, FRONT, 4.3), (r, FRONT, 4.3), (r, FRONT, 5.3), (l, FRONT, 5.3)], m["dark"])
        b.face([(l, FRONT, 4.3), (l, y, 4.3), (r, y, 4.3), (r, FRONT, 4.3)], m["dark"])
        for xx in (l, r): b.quad2([(xx, FRONT, 0), (xx, y, 0), (xx, y, 4.3), (xx, FRONT, 4.3)], m["dark"])
    # the first floor: glass, lit from inside along the ceiling, behind slanted bronze fins
    b.box((cx, FRONT + 0.6, 5.55), (w, 2.4, 0.5), m["white"], skip_bottom=False)
    b.face([(x0, FRONT - 0.62, 5.42), (x1, FRONT - 0.62, 5.42), (x1, FRONT - 0.62, 5.62), (x0, FRONT - 0.62, 5.62)], m["cyan"])
    gy = FRONT + 0.9
    b.face([(x0, gy, 5.8), (x1, gy, 5.8), (x1, gy, 9.4), (x0, gy, 9.4)], m["glass"])
    b.face([(x0, gy, 9.4), (x1, gy, 9.4), (x1, gy, 9.9), (x0, gy, 9.9)], m["warm"])
    n = max(2, round(w / 1.5))
    for k in range(n):
        x = x0 + w * (k + 0.5) / n
        beam(b, (x - 0.35, FRONT - 0.35, 5.8), (x + 0.35, FRONT - 0.35, 10.1), 0.16, m["fin"])
    # the roof: a wing, its nose folded down over the terrace, lit along the edge
    tip = FRONT - 3.4
    wing = [(tip, ROOF - 1.2), (tip + 0.4, ROOF - 0.75), (FRONT - 0.4, ROOF), (2.0, ROOF + 0.9), (BACK + 0.8, ROOF + 0.2),
            (BACK + 0.8, ROOF - 0.15), (2.0, ROOF + 0.4), (FRONT - 0.4, ROOF - 0.45), (tip + 0.5, ROOF - 1.2)]
    b.extrude(wing, x0, x1, m["white"], caps=m["white"])
    b.face([(x0, tip - 0.03, ROOF - 1.12), (x1, tip - 0.03, ROOF - 1.12), (x1, tip + 0.3, ROOF - 0.82), (x0, tip + 0.3, ROOF - 0.82)], m["violet"])
    b.quad2([(x0, gy, 9.9), (x1, gy, 9.9), (x1, gy, ROOF), (x0, gy, ROOF)], m["white"])
    # paddock side: sand render, a band of windows on each floor
    b.face([(x1, BACK, -2), (x0, BACK, -2), (x0, BACK, ROOF), (x1, BACK, ROOF)], m["wall"])
    for z, h in ((1.0, 2.8), (6.0, 3.2)):
        b.box((cx, BACK + 0.02, z + h / 2), (w - 1.4, 0.12, h), m["glass"])
        for k in range(5): b.box((x0 + 0.7 + (w - 1.4) * k / 4, BACK + 0.12, z + h / 2), (0.16, 0.2, h + 0.2), m["fin"])


def pits_bay():
    reset()
    b = Builder("QiddiyaPits")
    pits_core(b, -BAY / 2, BAY / 2, mats())
    export("qiddiya_pits_bay", [b.finish()])


def pits_end(name, side):
    reset()
    m = mats()
    b = Builder("QiddiyaPitsEnd")
    pits_core(b, -BAY / 2, BAY / 2, m)
    x = side * BAY / 2
    b.quad2([(x, FRONT, -2), (x, BACK, -2), (x, BACK, ROOF), (x, FRONT, ROOF)], m["wall"])
    # a leaning tower of dark glass with a line of light up each edge
    lean = 1.6 * side
    low = [(x + side * 0.1, -4.0, -2), (x + side * 4.0, -4.0, -2), (x + side * 4.0, 4.0, -2), (x + side * 0.1, 4.0, -2)]
    top = [(px + (lean if k in (1, 2) else 0), py, 16.0) for k, (px, py, _) in enumerate(low)]
    b.loft(low, top, m["glass"]); b.face(top, m["white"])
    for k in (1, 2): beam(b, low[k], top[k], 0.3, m["violet"])
    export(name, [b.finish()])


def person(b, m, rng, x, y, z=0.0):
    b.box((x, y, z + 0.85), (0.55, 0.45, 1.7), m[rng.choice(("dark", "wall", "white", "concrete", "slat"))])
    if rng.random() < 0.35: b.box((x + 0.2, y, z + 1.95), (0.2, 0.2, 0.28), m[rng.choice(("warm", "cyan", "pink"))])


def plaza():
    """The square at the foot of the Blade: 38 m radius, lines of light, six-sided neon canopies and a stage with a
    column of light at its middle; the front is open."""
    reset()
    m = mats()
    b = Builder("BladePlaza")
    rng = random.Random(7)
    b.ring(-2, 0.12, 38, 38, m["concrete"], seg=40, cap_top=True)
    for k in range(20):                                                  # lines of light out to the edge
        a = 2 * math.pi * k / 20
        u, v = (math.cos(a), math.sin(a)), (-math.sin(a) * 0.14, math.cos(a) * 0.14)
        r0, r1 = (9.0, 37.0) if k % 2 == 0 else (22.0, 37.0)
        b.face([(u[0] * r0 - v[0], u[1] * r0 - v[1], 0.16), (u[0] * r1 - v[0], u[1] * r1 - v[1], 0.16),
                (u[0] * r1 + v[0], u[1] * r1 + v[1], 0.16), (u[0] * r0 + v[0], u[1] * r0 + v[1], 0.16)], m["cyan" if k % 4 else "violet"])
    b.ring(0.1, 1.3, 7.0, 6.6, m["dark"], seg=20, cap_top=True)
    b.ring(1.25, 1.55, 6.75, 6.75, m["pink"], seg=20)
    column = material("QdBeam", (0.45, 0.10, 0.75), 0.4, alpha=0.30, emit=(0.30, 0.02, 0.75), strength=0.6)
    b.ring(1.3, 21.0, 2.6, 4.2, column, seg=16)
    for q in (1, 2, 3): b.ring(1.3 + 5.0 * q, 1.6 + 5.0 * q, 2.75 + 0.4 * q, 2.78 + 0.4 * q, m["violet" if q % 2 else "cyan"], seg=16)
    canopies = []
    for r, n, off in ((16.0, 7, 0.2), (28.0, 11, 0.0)):                  # the canopies
        for k in range(n):
            a = off + 2 * math.pi * k / n
            x, y, h, c = r * math.cos(a), r * math.sin(a), rng.uniform(4.2, 5.6), m[("cyan", "pink", "violet")[(k + n) % 3]]
            canopies.append((x, y))
            beam(b, (x, y, 0), (x, y, h), 0.28, m["white"])
            hexa = lambda rr, zz: [(x + rr * math.cos(math.pi * j / 3), y + rr * math.sin(math.pi * j / 3), zz) for j in range(6)]
            b.loft(hexa(2.9, h), hexa(2.9, h + 0.32), c)
            b.loft(hexa(2.35, h + 0.32), hexa(2.9, h + 0.32), c); b.face(hexa(2.35, h + 0.2), m["white"]); b.face(list(reversed(hexa(2.9, h))), m["white"])
    left = 230
    while left:                                                          # the crowd, thicker towards the stage
        a, q = rng.uniform(0, 2 * math.pi), 8.0 + 28.5 * rng.random() ** 1.5
        x, y = q * math.cos(a), q * math.sin(a)
        if any(math.hypot(x - cx, y - cy) < 0.8 for cx, cy in canopies): continue
        person(b, m, rng, x, y, 0.12)
        left -= 1
    for _ in range(4): person(b, m, rng, rng.uniform(-4, 4), rng.uniform(-6, -3.5), 1.3)
    export("blade_plaza", [b.finish()])


def mall(name, seed, length, width, low, high):
    """A shopping and leisure hall round the square: a long curved plan coming to a rounded point at -Y (the square),
    walls that lean out under a sweeping bronze roof which rises to the point, and a skin of small golden lights."""
    reset()
    m = mats()
    b = Builder("Mall")
    rng = random.Random(seed)
    roof = material("QdRoof", (0.20, 0.145, 0.10), 0.35, 0.55)
    skin = material("QdSkin", (0.17, 0.11, 0.07), 0.6, 0.3)
    gold = material("QdGold", (0.35, 0.18, 0.05), 0.4, emit=(1.0, 0.32, 0.05), strength=0.75)
    amber = material("QdAmber", (0.25, 0.10, 0.02), 0.4, emit=(0.62, 0.17, 0.02), strength=0.6)
    seg = 44

    def plan(k, grow):
        t = 2 * math.pi * k / seg
        y = -math.cos(t)                                                 # -1 at the point
        w = abs(math.sin(t)) ** 0.8 * (0.62 + 0.38 * min(1.0, (y + 1) / 1.1))
        return (math.copysign(w, math.sin(t)) * width / 2 * grow + 0.10 * width * (1 - y * y), y * length / 2 * (0.97 + 0.03 * grow))

    def eave(y):
        u = max(0.0, 0.5 - y / length)                                   # 1 at the point
        return low + (high - low) * u ** 1.8

    foot = [(*plan(k, 0.86), -2.0) for k in range(seg)]
    shop = [(*plan(k, 0.88), 3.6) for k in range(seg)]
    top = [(lambda p: (*p, eave(p[1])))(plan(k, 1.0)) for k in range(seg)]
    b.loft(foot, shop, m["glass"])
    for k in range(seg):                                                 # shop fronts, lit, between piers
        j = (k + 1) % seg
        if k % 4 == 3: continue
        p, q = Vector(shop[k]) * 1.004, Vector(shop[j]) * 1.004
        b.face([(p.x, p.y, 0.4), (q.x, q.y, 0.4), (q.x, q.y, 3.0), (p.x, p.y, 3.0)], m["warm"])
    b.loft(shop, top, skin)
    for k in range(seg):                                                 # the skin: small lit panels, denser at the foot
        j = (k + 1) % seg
        a0, a1, c0, c1 = Vector(shop[k]), Vector(shop[j]), Vector(top[k]), Vector(top[j])
        out = Vector(((a0.x + a1.x) / 2, (a0.y + a1.y) / 2, 0)).normalized() * 0.07
        rows = max(4, round((c0 - a0).length / 0.95)); cols = max(1, round((a1 - a0).length / 1.15))
        at = lambda u, v: a0.lerp(a1, u).lerp(c0.lerp(c1, u), v) + out
        for r in range(rows):
            for c in range(cols):
                if rng.random() < 0.22 + 0.5 * r / rows: continue
                u0, u1, v0, v1 = (c + 0.17) / cols, (c + 0.83) / cols, (r + 0.2) / rows, (r + 0.72) / rows
                b.face([at(u0, v0), at(u1, v0), at(u1, v1), at(u0, v1)], gold if rng.random() < 0.6 else amber)
    # the roof: overhanging, a fine line of light under its edge, rising a little to a ridge
    lip = [(lambda p: (*p, eave(p[1]) + 0.1))(plan(k, 1.09)) for k in range(seg)]
    crest = [(p[0], p[1], p[2] + 0.55) for p in lip]
    b.loft(top, lip, gold)
    b.loft(lip, crest, roof)
    last = crest
    for g, up in ((0.75, 1.5), (0.45, 2.4), (0.15, 2.8)):
        ring = [(lambda p: (p[0], p[1] * (0.25 + 0.75 * g), eave(p[1] * (0.25 + 0.75 * g)) + 0.65 + up))(plan(k, g)) for k in range(seg)]
        b.loft(last, ring, roof)
        last = ring
    b.face(last, roof)
    export(name, [b.finish()])


def terrace_crowd():
    """Spectators on the Blade's terrace, 8 x 4 m, looking towards -Y."""
    reset()
    m = mats()
    b = Builder("TerraceCrowd")
    rng = random.Random(11)
    for k in range(13): person(b, m, rng, -3.7 + 0.62 * k, rng.uniform(-1.8, 1.8))
    export("terrace_crowd", [b.finish()])


POOL_CLEAR, POOL_HALF, POOL_GAP = 13.0, 7.0, 16.5     # headroom, half width along the track, half the gap between the piers


def pool():
    """Spans the track: across it is X, along it Y. The tank's floor and sides are glass."""
    reset()
    m = mats()
    b = Builder("SkyPool")
    z, end = POOL_CLEAR, POOL_GAP + 7.0
    for s in (-1, 1):
        for y in (-4.6, 4.6):
            beam(b, (s * (POOL_GAP + 1.6), y, -2), (s * (POOL_GAP + 3.4), y, z), 1.3, m["white"])
        b.box((s * (POOL_GAP + 5.0), 0, z / 2 - 1), (3.4, 5.0, z + 2), m["glass"])                       # lifts and stairs
        b.box((s * (POOL_GAP + 5.0), -2.56, z / 2), (0.35, 0.1, z), m["violet"])
        b.box((s * (POOL_GAP + 5.0), 2.56, z / 2), (0.35, 0.1, z), m["violet"])
        b.box((s * (POOL_GAP + 3.2), 0, z + 0.9), (8.0, POOL_HALF * 2 + 3, 1.8), m["white"], skip_bottom=False)
        b.box((s * (POOL_GAP + 3.2), 0, z + 1.86), (7.8, POOL_HALF * 2 + 2.6, 0.14), m["deck"])
        for k in range(4):                                                                             # loungers and parasols
            y = -5.4 + 3.6 * k
            b.box((s * (POOL_GAP + 4.4), y, z + 2.2), (1.9, 0.8, 0.3), m["white"])
            beam(b, (s * (POOL_GAP + 6.0), y, z + 1.9), (s * (POOL_GAP + 6.0), y, z + 4.4), 0.1, m["steel"])
            b.ring(z + 4.2, z + 4.9, 1.3, 0.05, m["pink" if k % 2 else "cyan"], seg=8, cx=s * (POOL_GAP + 6.0), cy=y)
        b.quad2([(s * end, -POOL_HALF - 1.3, z + 1.9), (s * end, POOL_HALF + 1.3, z + 1.9), (s * end, POOL_HALF + 1.3, z + 3.0), (s * end, -POOL_HALF - 1.3, z + 3.0)], m["rail"])
    # the tank: water seen through the glass, between two white beams with a line of light
    b.box((0, 0, z + 1.0), (POOL_GAP * 2 - 1.6, POOL_HALF * 2 - 1.2, 1.5), m["water"], skip_bottom=False)
    for s in (-1, 1):
        b.box((0, s * (POOL_HALF - 0.2), z + 0.95), (POOL_GAP * 2, 0.7, 2.1), m["white"], skip_bottom=False)
        b.box((0, s * (POOL_HALF + 0.17), z + 0.95), (POOL_GAP * 2, 0.06, 0.35), m["cyan"])
    for k in range(5): b.box((-POOL_GAP + 0.8 + (POOL_GAP * 2 - 1.6) * k / 4, 0, z + 0.1), (0.3, POOL_HALF * 2 - 1, 0.25), m["steel"], skip_bottom=False)
    rng = random.Random(3)
    for _ in range(9): b.box((rng.uniform(-13, 13), rng.uniform(-5, 5), z + 1.95), (0.5, 0.5, 0.5), m[rng.choice(("deck", "pink", "warm"))])
    export("sky_pool", [b.finish()])


pits_bay()
pits_end("qiddiya_pits_end_a", -1)
pits_end("qiddiya_pits_end_b", 1)
plaza()
mall("mall_a", 5, 62, 27, 9.0, 19.0)
mall("mall_b", 9, 52, 30, 8.0, 15.5)
terrace_crowd()
pool()
