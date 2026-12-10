"""
Team headquarters (Sede) for the game, built procedurally in Blender (bpy): one glb per facility, each
holding five objects L1..L5 (the building at each level, growing as it is upgraded: more floors, wings,
glass, equipment), plus campus props.

- hq_offices        Oficinas: office block, then wing, glass atrium and a glass tower.
- hq_factory        Fábrica: sawtooth-roof hall, chimneys, tanks, loading dock, second hall.
- hq_windtunnel     Túnel de viento: long building with the tunnel tube, fan housing, control room.
- hq_engine         Centro de motores: dyno cells with exhaust stacks, cooling towers.
- hq_chassis        Taller de chasis: arched hangars, glass front, annex.
- hq_simulator      Simulador: geodesic-style dome on a base ring, annex, second dome.
- hq_academy        Academia: karting track with clubhouse and stand.
- hq_scouting       Ojeadores: pavilion with satellite dishes and a mast.
- hq_medical        Centro médico y de rendimiento: clinic, pool, running track, gym.
- hq_datacentre     Centro de datos: server halls, roof chillers, solar panels, dishes.
- hq_testtrack      Pista de pruebas: test circuit, pit garage, stand, light towers.
- hq_hospitality    Hospitality: glass pavilion, terraces, flags, parasols, helipad.
- hq_tree_a/b, hq_crane, hq_cone: campus props.

Every building fits a 34 x 28 m plot centred on the origin (X across, Y deep; the front faces -Y).
Run:  python make_hq.py -- <output folder>     (bpy module, Blender 4.x / 5.x). Metres, Z up.
"""
import bpy, bmesh, math, os, sys
from mathutils import Vector, Matrix

OUT = sys.argv[sys.argv.index("--") + 1] if "--" in sys.argv else "/tmp/hq"
os.makedirs(OUT, exist_ok=True)


def reset():
    bpy.ops.wm.read_factory_settings(use_empty=True)


MATS = {}


def mat(name, color, rough=0.6, metal=0.0, emit=None, strength=0.0):
    if name in MATS:
        return MATS[name]
    m = bpy.data.materials.new(name)
    m.use_nodes = True
    b = m.node_tree.nodes["Principled BSDF"]
    b.inputs["Base Color"].default_value = (*color, 1)
    b.inputs["Roughness"].default_value = rough
    b.inputs["Metallic"].default_value = metal
    if emit:
        b.inputs["Emission Color"].default_value = (*emit, 1)
        b.inputs["Emission Strength"].default_value = strength
    MATS[name] = m
    return m


def palette():
    MATS.clear()
    return dict(
        white=mat("White", (0.88, 0.89, 0.9), 0.55),
        concrete=mat("Concrete", (0.56, 0.57, 0.58), 0.85),
        dark=mat("DarkPanel", (0.17, 0.18, 0.21), 0.5, 0.2),
        roof=mat("Roof", (0.36, 0.37, 0.4), 0.8),
        glass=mat("Glass", (0.16, 0.27, 0.38), 0.08, 0.6),
        lit=mat("GlassLit", (0.55, 0.65, 0.75), 0.1, 0.3, (1.0, 0.92, 0.75), 0.6),
        red=mat("Accent", (0.78, 0.08, 0.1), 0.45),
        steel=mat("Steel", (0.7, 0.72, 0.75), 0.35, 0.7),
        brick=mat("Brick", (0.62, 0.38, 0.28), 0.85),
        asphalt=mat("Asphalt", (0.16, 0.16, 0.18), 0.9),
        kerb_w=mat("KerbWhite", (0.92, 0.92, 0.92), 0.6),
        green=mat("Green", (0.28, 0.5, 0.24), 0.9),
        water=mat("Water", (0.15, 0.55, 0.75), 0.05, 0.1),
        track_red=mat("TrackRed", (0.65, 0.22, 0.18), 0.9),
        solar=mat("Solar", (0.08, 0.12, 0.3), 0.15, 0.5),
        wood=mat("Wood", (0.45, 0.3, 0.18), 0.8),
        leaf=mat("Leaf", (0.2, 0.42, 0.16), 0.9),
        leaf2=mat("Leaf2", (0.32, 0.5, 0.2), 0.9),
        yellow=mat("Yellow", (0.95, 0.75, 0.1), 0.6),
    )


class B:
    """One object; faces grouped by material."""
    def __init__(self, name):
        self.mesh = bpy.data.meshes.new(name)
        self.obj = bpy.data.objects.new(name, self.mesh)
        bpy.context.scene.collection.objects.link(self.obj)
        self.bm = bmesh.new()
        self.mats = []

    def mi(self, m):
        if m not in self.mats:
            self.mats.append(m)
            self.obj.data.materials.append(m)
        return self.mats.index(m)

    def _paint(self, faces, m):
        idx = self.mi(m)
        for f in faces:
            f.material_index = idx

    def box(self, c, s, m, rz=0.0):
        r = bmesh.ops.create_cube(self.bm, size=1.0, matrix=Matrix.Translation(Vector(c)) @ Matrix.Rotation(rz, 4, 'Z') @ Matrix.Diagonal((*s, 1)))
        self._paint({f for v in r["verts"] for f in v.link_faces}, m)

    def cyl(self, c, r, h, m, seg=20, axis='Z', r2=None):
        rot = {'Z': Matrix.Identity(4), 'X': Matrix.Rotation(math.pi / 2, 4, 'Y'), 'Y': Matrix.Rotation(math.pi / 2, 4, 'X')}[axis]
        res = bmesh.ops.create_cone(self.bm, cap_ends=True, segments=seg, radius1=r, radius2=r if r2 is None else r2, depth=h,
                                    matrix=Matrix.Translation(Vector(c)) @ rot)
        self._paint({f for v in res["verts"] for f in v.link_faces}, m)

    def dome(self, c, r, m, seg=12, rings=6):
        res = bmesh.ops.create_uvsphere(self.bm, u_segments=seg, v_segments=rings * 2, radius=r, matrix=Matrix.Translation(Vector(c)))
        verts = res["verts"]
        below = [v for v in verts if v.co.z < c[2] - 1e-4]
        bmesh.ops.delete(self.bm, geom=below, context='VERTS')
        faces = {f for v in verts if v.is_valid for f in v.link_faces}
        self._paint(faces, m)

    def ring(self, c, r_out, r_in, h, m, seg=32):
        """A flat annulus of height h (track ribbons, rings)."""
        for i in range(seg):
            a0, a1 = 2 * math.pi * i / seg, 2 * math.pi * (i + 1) / seg
            pts = [(c[0] + r * math.cos(a), c[1] + r * math.sin(a)) for r, a in ((r_in, a0), (r_out, a0), (r_out, a1), (r_in, a1))]
            vs = [self.bm.verts.new((x, y, c[2] + h)) for x, y in pts]
            self._paint([self.bm.faces.new(vs)], m)

    def ribbon(self, pts, width, z, m, closed=True):
        """A flat strip along a polyline (track surfaces)."""
        n = len(pts)
        rng = range(n if closed else n - 1)
        for i in rng:
            p0, p1 = Vector((*pts[i], 0)), Vector((*pts[(i + 1) % n], 0))
            d = (p1 - p0).normalized()
            nrm = Vector((-d.y, d.x, 0)) * width / 2
            vs = [self.bm.verts.new((p.x, p.y, z)) for p in (p0 - nrm, p1 - nrm, p1 + nrm, p0 + nrm)]
            self._paint([self.bm.faces.new(vs)], m)

    def done(self):
        self.bm.to_mesh(self.mesh)
        self.bm.free()
        return self.obj


def floors_block(b, P, c, w, d, floors, wall, fh=3.6, glass=None, roof=None, glass_all=False):
    """An office-style block: walls, a glass band on every floor, a roof slab."""
    glass = glass or P["glass"]
    h = floors * fh
    b.box((c[0], c[1], h / 2), (w, d, h), P["glass"] if glass_all else wall)
    if not glass_all:
        for f in range(floors):
            z = f * fh + fh * 0.55
            b.box((c[0], c[1] - d / 2 - 0.02, z), (w * 0.9, 0.08, fh * 0.45), glass)
            b.box((c[0], c[1] + d / 2 + 0.02, z), (w * 0.9, 0.08, fh * 0.45), glass)
            b.box((c[0] - w / 2 - 0.02, c[1], z), (0.08, d * 0.85, fh * 0.45), glass)
            b.box((c[0] + w / 2 + 0.02, c[1], z), (0.08, d * 0.85, fh * 0.45), glass)
    b.box((c[0], c[1], h + 0.15), (w + 0.3, d + 0.3, 0.3), roof or P["roof"])
    return h


def ac_units(b, P, c, w, d, z, n):
    for i in range(n):
        x = c[0] - w / 3 + (i % 3) * w / 3
        y = c[1] - d / 4 + (i // 3) * d / 2
        b.box((x, y, z + 0.6), (1.6, 1.2, 1.2), P["steel"])


def stars(level):
    return level


# ---------- Buildings ----------

def offices(P, L):
    b = B(f"L{L}")
    floors = [1, 2, 2, 3, 4][L - 1]
    h = floors_block(b, P, (-3, 2), 20, 12, floors, P["brick"] if L < 4 else P["white"])
    ac_units(b, P, (-3, 2), 20, 12, h + 0.3, min(6, L + 1))
    if L >= 3:
        floors_block(b, P, (11, -1), 9, 16, floors - 1 if L < 5 else floors, P["brick"] if L < 4 else P["white"])
    if L >= 4:
        b.box((-3, -6.5, 2.2), (8, 4, 4.4), P["glass"])          # glass atrium entrance
        b.box((-3, -6.5, 4.5), (8.6, 4.6, 0.2), P["white"])
    if L >= 5:
        floors_block(b, P, (-13, 6), 7, 7, 7, P["white"], glass_all=True)
        b.box((-13, 6, 7 * 3.6 + 0.8), (2, 2, 1.6), P["red"])
    b.box((-3, -10, 0.05), (14, 5, 0.1), P["concrete"])          # forecourt
    for i in range(2 + L):                                       # flag poles
        x = -9 + i * 3
        b.cyl((x, -12, 4), 0.08, 8, P["steel"], 6)
        b.box((x + 0.6, -12, 7.4), (1.2, 0.05, 0.8), P["red"])
    return b.done()


def factory(P, L):
    b = B(f"L{L}")
    length = 16 + (L - 1) * 3.5
    b.box((0, 0, 3.5), (length, 14, 7), P["concrete"])
    teeth = int(length // 4)
    for i in range(teeth):                                      # sawtooth roof
        x = -length / 2 + 2 + i * 4
        b.box((x, 0, 7.6), (0.3, 13.6, 1.4), P["glass"])
        b.box((x + 1.6, 0, 7.4), (3.2, 13.6, 0.3), P["roof"], 0)
    b.box((0, -7.05, 1.8), (length * 0.9, 0.1, 1.2), P["glass"])
    b.box((0, -7.1, 0.3), (length, 0.2, 0.6), P["red"])
    for i in range(min(4, L - 1)):                              # chimneys
        b.cyl((length / 2 - 3 - i * 3, 4.5, 10), 0.5, 7, P["steel"], 12)
    if L >= 3:
        for i in range(2):                                      # tanks
            b.cyl((-length / 2 - 2.5, -3 + i * 5, 2.5), 1.8, 5, P["white"], 16)
    if L >= 4:                                                  # loading dock and lorry
        b.box((length / 2 + 2.5, -3, 0.6), (5, 6, 1.2), P["concrete"])
        b.box((length / 2 + 6, -8, 1.6), (2.4, 9, 2.8), P["white"])
        b.box((length / 2 + 6, -13.2, 1.4), (2.4, 2, 2.2), P["red"])
    if L >= 5:                                                  # second hall
        b.box((0, 10.5, 3), (length * 0.7, 6, 6), P["dark"])
        b.box((0, 10.5, 6.2), (length * 0.7 + 0.3, 6.3, 0.3), P["roof"])
    return b.done()


def windtunnel(P, L):
    b = B(f"L{L}")
    length = 14 + L * 3
    b.box((0, 2, 4), (length, 9, 8), P["white"])
    b.box((0, 2, 8.15), (length + 0.3, 9.3, 0.3), P["roof"])
    b.cyl((0, -4.2, 3.2), 2.2 + L * 0.15, length, P["steel"], 24, 'X')     # the tunnel tube
    b.box((0, -2.4 - 0.05, 5.5), (length * 0.9, 0.1, 1.2), P["glass"])
    if L >= 2:
        b.cyl((length / 2 + 1.5, -4.2, 3.6), 3.4 + L * 0.2, 3, P["dark"], 28, 'X')   # fan housing
        b.cyl((length / 2 + 3.1, -4.2, 3.6), 2.8 + L * 0.2, 0.3, P["red"], 28, 'X')
    if L >= 3:
        b.box((-length / 2 + 3, 9, 3), (6, 5, 6), P["glass"])                     # control room
        b.box((-length / 2 + 3, 9, 6.15), (6.3, 5.3, 0.3), P["white"])
    if L >= 5:                                                                    # return loop
        b.cyl((0, 9.5, 8.5), 1.6, length - 6, P["steel"], 20, 'X')
        for s in (-1, 1):
            b.box((s * (length / 2 - 3), 3, 8.5), (3.2, 13, 3.2), P["steel"])
    return b.done()


def engine(P, L):
    b = B(f"L{L}")
    b.box((0, 3, 3.5), (16, 12, 7), P["dark"])
    b.box((0, 3, 7.15), (16.3, 12.3, 0.3), P["roof"])
    b.box((0, -3.05, 4.5), (13, 0.1, 1.4), P["glass"])
    b.box((0, -3.1, 1.2), (4, 0.15, 2.4), P["red"])
    cells = L + 1
    for i in range(cells):                                       # dyno cells with exhaust stacks
        x = -11 + i * 4.2
        b.box((x, -8, 2), (3.6, 5, 4), P["concrete"])
        b.cyl((x, -8, 5.8), 0.35, 3.6, P["steel"], 10)
    if L >= 3:
        for i in range(L - 2):                                   # cooling towers
            b.cyl((11.5, 4 - i * 4.5, 3), 1.8, 6, P["white"], 18, 'Z', 1.3)
    if L >= 4:
        ac_units(b, P, (0, 3), 16, 12, 7.3, 6)
    return b.done()


def chassis(P, L):
    b = B(f"L{L}")
    length = 14 + L * 2.5
    def hangar(y, ln, w):
        b.cyl((0, y, 0), w / 2, ln, P["steel"], 18, 'X')
        b.box((0, y, -w / 4), (ln + 0.2, w + 0.2, w / 2), P["roof"])   # hides the lower half
        b.box((0, y, 1.5), (ln, w, 3), P["white"])
    hangar(0, length, 13)
    b.box((-length / 2 - 0.05, 0, 3), (0.1, 9, 5.5), P["glass"] if L >= 3 else P["concrete"])
    b.box((length / 2 + 0.05, 0, 2.2), (0.1, 6, 4.4), P["dark"])
    if L >= 4:
        b.box((0, -9, 2.5), (length * 0.6, 4, 5), P["concrete"])
        b.box((0, -11.05, 3), (length * 0.5, 0.1, 1.2), P["glass"])
    if L >= 5:
        hangar(11, length * 0.75, 8)
    return b.done()


def simulator(P, L):
    b = B(f"L{L}")
    r = 5 + L * 0.9
    b.cyl((0, 0, 0.8), r + 1.2, 1.6, P["white"], 32)
    b.dome((0, 0, 1.6), r, P["glass"], 16, 6)
    b.ring((0, 0, 1.6), r + 0.05, r - 0.4, 0.02, P["steel"], 32)
    if L >= 2:
        b.box((0, -r - 2.2, 1.5), (5, 3, 3), P["white"])
        b.box((0, -r - 3.75, 1.8), (4, 0.1, 2), P["glass"])
    if L >= 4:
        b.box((r + 5, 2, 2.5), (6, 8, 5), P["glass"])
        b.box((r + 5, 2, 5.15), (6.3, 8.3, 0.3), P["white"])
    if L >= 5:
        b.cyl((-r - 4.5, 4, 0.5), 3.6, 1, P["white"], 24)
        b.dome((-r - 4.5, 4, 1), 3.2, P["glass"], 12, 5)
    return b.done()


def kart_loop(sx, sy, ox=0.0, oy=0.0, seg=10):
    pts = []
    for k, (cx, cy, a0) in enumerate(((sx / 2, 0, -90), (-sx / 2, 0, 90))):
        for i in range(seg + 1):
            a = math.radians(a0 + 180 * i / seg)
            pts.append((ox + cx + sy / 2 * math.cos(a), oy + cy + sy / 2 * math.sin(a)))
    return pts


def academy(P, L):
    b = B(f"L{L}")
    sx, sy = 6 + L * 2.0, 8 + L * 0.8
    b.box((0, 1, 0.02), (sx + sy + 5, sy + 5, 0.04), P["green"])
    b.ribbon(kart_loop(sx, sy, 0, 1), 3.2, 0.06, P["asphalt"])
    b.ribbon(kart_loop(sx, sy + 3.6, 0, 1), 0.5, 0.07, P["red"])
    if L >= 4:
        b.ribbon(kart_loop(sx * 0.45, sy * 0.35, -sx * 0.15, 1), 2.6, 0.08, P["asphalt"])
    floors = 1 if L < 3 else 2
    floors_block(b, P, (0, -sy / 2 - 6, ), 10, 5, floors, P["white"])
    b.box((0, -sy / 2 - 3.2, 0.5), (8, 0.6, 1), P["red"])
    if L >= 3:                                                   # little grandstand
        for i in range(3):
            b.box((sx / 2 + 2, sy / 2 + 3 - i * 0.8, 0.4 + i * 0.5), (8, 0.8, 0.8 + i), P["concrete"])
        b.box((sx / 2 + 2, sy / 2 + 1.6, 3.2), (8.4, 3.2, 0.15), P["red"])
    return b.done()


def dish(b, P, c, r):
    b.cyl((c[0], c[1], c[2] + 1), 0.25, 2, P["steel"], 8)
    b.cyl((c[0], c[1], c[2] + 2.4), r, 0.6, P["white"], 16, 'Z', r * 0.3)


def scouting(P, L):
    b = B(f"L{L}")
    floors = 1 if L < 3 else 2 if L < 5 else 3
    h = floors_block(b, P, (0, 0), 14, 9, floors, P["white"])
    b.box((0, -4.6, h - 0.6), (14.4, 0.2, 0.6), P["red"])
    for i in range(L):
        dish(b, P, (-5 + i * 2.6, 1.5, h + 0.3), 1.0 + 0.15 * L)
    if L >= 5:
        b.cyl((9, 3, 9), 0.3, 18, P["steel"], 8)
        b.cyl((9, 3, 18.2), 0.6, 0.4, P["red"], 10)
    return b.done()


def medical(P, L):
    b = B(f"L{L}")
    floors = [1, 1, 2, 2, 3][L - 1]
    h = floors_block(b, P, (-4, 4), 18, 10, floors, P["white"])
    b.box((-4, -1.06, h - 1.2), (2.4, 0.1, 0.8), P["green"])        # a green plus on the facade
    b.box((-4, -1.06, h - 1.2), (0.8, 0.1, 2.4), P["green"])
    if L >= 2:
        b.box((9, 4, 0.08), (8, 10, 0.16), P["concrete"])
        b.box((9, 4, 0.12), (6.5, 8.5, 0.12), P["water"])
    if L >= 3:
        b.ribbon(kart_loop(14, 7, -3, -8, 12), 1.4, 0.05, P["track_red"])
    if L >= 4:
        b.box((9, 12, 2.5), (8, 5, 5), P["glass"])
        b.box((9, 12, 5.15), (8.3, 5.3, 0.3), P["white"])
    return b.done()


def datacentre(P, L):
    b = B(f"L{L}")
    blocks = [1, 1, 2, 2, 3][L - 1]
    for i in range(blocks):
        x = -9 + i * 9.5
        b.box((x, 2, 3), (8.5, 12, 6), P["dark"])
        b.box((x, -4.05, 3.5), (7, 0.1, 0.6), P["lit"])
        b.box((x, 2, 6.1), (8.8, 12.3, 0.2), P["roof"])
        for k in range(3):
            b.box((x, -1 + k * 3.5, 6.8), (6, 2, 1.2), P["steel"])
    if L >= 3:
        for k in range(4):
            b.box((-10 + k * 6, -10, 1.0), (5, 3, 0.15), P["solar"], 0)
            b.cyl((-10 + k * 6, -10, 0.5), 0.1, 1, P["steel"], 6)
    if L >= 4:
        dish(b, P, (12, -6, 0), 1.6)
        dish(b, P, (12, 10, 0), 1.6)
    return b.done()


def testtrack(P, L):
    b = B(f"L{L}")
    # A small circuit filling more of the plot as it grows: a loop with an infield hairpin at level 3+.
    sx, sy = 8 + L * 2.0, 10 + L * 0.8
    b.box((0, 0, 0.02), (33, 27, 0.04), P["green"])
    pts = kart_loop(sx, sy, 0, 0, 12)
    if L >= 3:   # pinch the top straight into a chicane
        pts = [(x, y - (2.5 if abs(x) < sx * 0.2 and y > 0 else 0)) for x, y in pts]
    b.ribbon(pts, 3.6, 0.06, P["asphalt"])
    b.ribbon(kart_loop(sx, sy + 4.2, 0, 0, 12), 0.45, 0.07, P["red"])
    b.box((0, -sy / 2, 0.075), (2.5, 3.6, 0.02), P["kerb_w"])      # start line
    if L >= 2:                                                       # pit garage
        b.box((0, -sy / 2 - 4.2, 1.6), (10, 3.6, 3.2), P["white"])
        b.box((0, -sy / 2 - 2.35, 1.3), (9, 0.1, 2.2), P["dark"])
    if L >= 3:                                                       # grandstand
        for i in range(3):
            b.box((sx / 2 + 2, 0 + i * 0.8, 0.4 + i * 0.5), (0.8, 8, 0.8 + i), P["concrete"], 0)
    if L >= 4:                                                       # light towers
        for x, y in ((-sx / 2 - 2, sy / 2 + 2), (sx / 2 + 2, sy / 2 + 2), (-sx / 2 - 2, -sy / 2 - 2)):
            b.cyl((x, y, 5), 0.2, 10, P["steel"], 6)
            b.box((x, y, 10.2), (1.4, 0.4, 0.8), P["lit"])
    return b.done()


def hospitality(P, L):
    b = B(f"L{L}")
    floors = [1, 2, 2, 3, 3][L - 1]
    h = floors_block(b, P, (0, 2), 16, 10, floors, P["white"], glass_all=True)
    for f in range(1, floors + 1):                                 # terraces
        b.box((0, -3.6, f * 3.6 - 0.1), (17, 2.4, 0.2), P["white"])
        b.box((0, -4.75, f * 3.6 + 0.4), (17, 0.06, 0.9), P["glass"])
    if L >= 2:
        for i in range(5):                                          # flags
            b.cyl((-8 + i * 4, -10, 4.5), 0.08, 9, P["steel"], 6)
            b.box((-7.4 + i * 4, -10, 8.2), (1.2, 0.05, 0.8), P["red"] if i % 2 == 0 else P["yellow"])
    if L >= 3:
        for i in range(4):                                          # parasols
            x = -6 + i * 4
            b.cyl((x, -7, 1.2), 0.06, 2.4, P["steel"], 6)
            b.cyl((x, -7, 2.5), 1.4, 0.4, P["white"], 12, 'Z', 0.05)
    if L >= 5:                                                      # helipad
        b.cyl((0, 2, h + 0.5), 4, 0.3, P["dark"], 24)
        b.box((-0.8, 2, h + 0.7), (0.3, 2.4, 0.05), P["kerb_w"])
        b.box((0.8, 2, h + 0.7), (0.3, 2.4, 0.05), P["kerb_w"])
        b.box((0, 2, h + 0.7), (1.6, 0.3, 0.05), P["kerb_w"])
    return b.done()


BUILDINGS = {
    "hq_offices": offices, "hq_factory": factory, "hq_windtunnel": windtunnel, "hq_engine": engine,
    "hq_chassis": chassis, "hq_simulator": simulator, "hq_academy": academy, "hq_scouting": scouting,
    "hq_medical": medical, "hq_datacentre": datacentre, "hq_testtrack": testtrack, "hq_hospitality": hospitality,
}


def export(name):
    bpy.ops.export_scene.gltf(filepath=os.path.join(OUT, name + ".glb"), export_format='GLB', export_yup=True, export_apply=True)


for name, fn in BUILDINGS.items():
    reset()
    P = palette()
    for L in range(1, 6):
        fn(P, L)
    export(name)
    print("built", name)


def tree(name, kind):
    reset()
    P = palette()
    b = B(name)
    b.cyl((0, 0, 1.2), 0.25, 2.4, P["wood"], 8)
    if kind == "a":
        b.cyl((0, 0, 4.2), 2.2, 4.4, P["leaf"], 9, 'Z', 0.1)
        b.cyl((0, 0, 6.2), 1.6, 3.0, P["leaf"], 9, 'Z', 0.1)
    else:
        res = bmesh.ops.create_icosphere(b.bm, subdivisions=1, radius=2.4, matrix=Matrix.Translation((0, 0, 4.2)))
        b._paint({f for v in res["verts"] for f in v.link_faces}, P["leaf2"])
    b.done()
    export(name)


tree("hq_tree_a", "a")
tree("hq_tree_b", "b")

reset()
P = palette()
c = B("hq_crane")
c.box((0, 0, 9), (1.2, 1.2, 18), P["yellow"])
c.box((4, 0, 18.4), (16, 0.9, 0.9), P["yellow"])
c.box((-4.5, 0, 17.8), (2.5, 1.6, 1.6), P["concrete"])
c.box((0, 0, 19.6), (0.8, 0.8, 1.6), P["yellow"])
c.cyl((10, 0, 14), 0.05, 8, P["steel"], 4)
c.box((10, 0, 9.8), (1.5, 1.5, 0.4), P["dark"])
c.done()
export("hq_crane")
print("done")
