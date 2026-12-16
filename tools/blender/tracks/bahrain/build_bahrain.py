"""Bahrain International Circuit v2, built from scratch in Blender with the Kenney kits.

  python3 build_bahrain.py <guides.json>        (bpy module; or blender -b -P build_bahrain.py -- <guides.json>)

Opens tools/blender/tracks/bahrain-circuit.blend (made by sakhir.py: the Trazado curve) and rebuilds everything
else in it, collection by collection, from the guides the game writes for the drawn trazado
(godot --headless --path . -- --dump-guides=bahrain-circuit --out=<guides.json>): the race line, the road width,
the pit lane, the run-offs, the grid slots and the ground the race uses. Then the Kenney dressing of decorar.py.

  Suelo      the desert ground (the game's height field, so everything it places at runtime stands on it)
  Circuito   Pista (asphalt, lines, start line, grid), Pianos, Escapatorias, Pit lane, Muro de boxes,
             Barreras, Vallas, Boxes, Gradas, Paddock, Vallas publicitarias, Paisaje: modelled here (the ribbons)
             or Kenney pieces
  Decorado   decorar.py (cameras, flags, tents, detail...), and whatever you add by hand
An empty named EscenaManual tells the game the circuit was built by hand: it skips its generators and takes
the crowd (Kenney grandstands), the mechanics (pitsGarage) and the buildings the cameras avoid from this file.
"""
import json
import math
import os
import random
import sys

import bpy
from mathutils import Vector

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.dirname(HERE))
import track_blend  # noqa: E402
import decorar  # noqa: E402

TRACK = "bahrain-circuit"
args = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else sys.argv[1:]
G = json.load(open(args[0]))
N = len(G["samples"])
HW = G["halfWidth"]
KERB = G["kerbWidth"]
PIT_W = G["pitLaneWidth"]
PIT_OFF = G["pitLaneOffset"]
PIT_SIGN = G["pitSign"]
ROAD_REACH = 4.6       # barrier line, as the game's SurfaceReach (road, kerb, margin) for marshals and signs
ESCAPE_REACH = 7.4     # at the run-offs (the game's SandOuter + margin)


def B(v):
    """Game (x, height, z) -> Blender (x, -z, height)."""
    return Vector((v[0], -v[2], v[1]))


C = [B(s["c"]) for s in G["samples"]]
S = [Vector((s["s"][0], -s["s"][2], 0)).normalized() for s in G["samples"]]
K = [s["k"] for s in G["samples"]]
PIT = [s["pit"] for s in G["samples"]]
CLR = [s["clr"] for s in G["samples"]]
ARC = [0.0]
for i in range(N):
    ARC.append(ARC[-1] + (C[(i + 1) % N] - C[i]).length)
LAP = ARC[-1]
from mathutils import kdtree as _kdtree
KD = _kdtree.KDTree(N)
for _i, _p in enumerate(C):
    KD.insert(Vector((_p.x, _p.y, 0)), _i)
KD.balance()


def track_distance(p):
    return KD.find(Vector((p.x, p.y, 0)))[2]


def wrap(i):
    return i % N


def smooth_k(i, span=4):
    return sum(K[wrap(i + d)] for d in range(-span, span + 1)) / (2 * span + 1)


def lateral_point(i, lat, lift=0.0):
    """Point at lateral offset `lat` from sample i, kept short of the centre of a tight bend (no folding)."""
    k = smooth_k(i)
    inner = 1 if k >= 0 else -1
    if abs(k) > 1e-4 and (lat > 0) == (inner > 0):
        lat = math.copysign(min(abs(lat), 0.92 / abs(k)), lat)
    p = C[i] + S[i] * lat
    return Vector((p.x, p.y, C[i].z + lift))


def at_arc(s):
    """(index, t) for arc length s."""
    s %= LAP
    lo, hi = 0, N
    while lo < hi - 1:
        mid = (lo + hi) // 2
        if ARC[mid] <= s:
            lo = mid
        else:
            hi = mid
    t = (s - ARC[lo]) / max(ARC[lo + 1] - ARC[lo], 1e-9)
    return lo, t


def progress_in(p, a, b):
    return (p - a) % 1.0 <= (b - a) % 1.0


ESC = [(a, b, sign) for a, b, sign in G["escapes"]]


def escape_side(i):
    """+1 / -1 if sample i is in a run-off on that side, else 0."""
    p = i / N
    for a, b, sign in ESC:
        if progress_in(p, a - 0.004, b + 0.004):
            return sign
    return 0


def in_pits(i, side):
    return side == PIT_SIGN and abs(PIT[i]) > 0.02


# ---------- Materials ----------

def mat(name, color, rough=0.8, emission=None):
    m = bpy.data.materials.get(name) or bpy.data.materials.new(name)
    m.use_nodes = True
    b = m.node_tree.nodes["Principled BSDF"]
    b.inputs["Base Color"].default_value = (*color, 1)
    b.inputs["Roughness"].default_value = rough
    m.diffuse_color = (*color, 1)
    return m


def srgb(h):
    h = h.lstrip("#")
    c = [int(h[i:i + 2], 16) / 255 for i in (0, 2, 4)]
    return tuple(((x + 0.055) / 1.055) ** 2.4 if x > 0.04045 else x / 12.92 for x in c)


M = {}


def make_materials():
    M.update({
    "sand": mat("Arena", srgb("#d8a967"), 0.95),
    "sand_dark": mat("ArenaOscura", srgb("#c49f6c"), 0.95),
    "asphalt": mat("Asfalto", srgb("#2f3135"), 0.9),
    "runoff": mat("Escapatoria", srgb("#505257"), 0.9),
    "verge": mat("Arcen", srgb("#bf9c6c"), 0.95),
    "line": mat("Linea", srgb("#f2f2f2"), 0.6),
    "red": mat("PianoRojo", srgb("#c8262c"), 0.6),
    "white": mat("PianoBlanco", srgb("#f0f0f0"), 0.6),
    "pit": mat("PitLane", srgb("#3a3c40"), 0.9),
    "check": mat("Cuadros", srgb("#1b1b1b"), 0.6),
    "stripe_runoff": mat("EscapatoriaRoja", srgb("#9e2a2f"), 0.9),
    })


# ---------- Mesh helpers ----------

class Builder:
    """Quads collected per material into one object."""

    def __init__(self, name, col):
        self.name, self.col = name, col
        self.verts, self.faces, self.mats, self.faces_m = [], [], [], []
        self.slots = {}

    def quad(self, a, b, c, d, material):
        k = len(self.verts)
        self.verts += [tuple(a), tuple(b), tuple(c), tuple(d)]
        # Face up: order so the normal points +Z.
        n = (Vector(b) - Vector(a)).cross(Vector(d) - Vector(a))
        self.faces.append((k, k + 1, k + 2, k + 3) if n.z >= 0 else (k, k + 3, k + 2, k + 1))
        if material.name not in self.slots:
            self.slots[material.name] = len(self.slots)
            self.mats.append(material)
        self.faces_m.append(self.slots[material.name])

    def strip(self, i0, i1, lat0, lat1, material, lift, stripes=None):
        """A ribbon from sample i0 to i1 (forward, wrapping) between two lateral offsets (floats or functions)."""
        count = i1 - i0 if i1 > i0 else i1 - i0 + N
        for j in range(count):
            a, b = wrap(i0 + j), wrap(i0 + j + 1)
            la0 = lat0(a) if callable(lat0) else lat0
            la1 = lat1(a) if callable(lat1) else lat1
            lb0 = lat0(b) if callable(lat0) else lat0
            lb1 = lat1(b) if callable(lat1) else lat1
            m = material
            if stripes:
                m = stripes[int(ARC[a] / 0.8) % len(stripes)]
            self.quad(lateral_point(a, la0, lift), lateral_point(b, lb0, lift), lateral_point(b, lb1, lift),
                      lateral_point(a, la1, lift), m)

    def commit(self):
        me = bpy.data.meshes.new(self.name)
        me.from_pydata(self.verts, [], self.faces)
        for m in self.mats:
            me.materials.append(m)
        for poly, mi in zip(me.polygons, self.faces_m):
            poly.material_index = mi
        me.update()
        o = bpy.data.objects.new(self.name, me)
        self.col.objects.link(o)
        return o


# ---------- Building ----------

def clear_scene():
    """Everything but the Trazado and Decorado (with its sub-collections) is rebuilt."""
    keep = {track_blend.TRAZADO}
    deco = bpy.data.collections.get(track_blend.DECORADO)
    if deco:
        keep |= {deco.name} | {c.name for c in deco.children_recursive}
    lib = bpy.data.collections.get("Biblioteca")
    if lib and deco:
        keep.add(lib.name)   # its meshes are the ones Decorado's Kenney pieces share
    for col in list(bpy.data.collections):
        if col.name in keep:
            continue
        for o in list(col.objects):
            bpy.data.objects.remove(o, do_unlink=True)
        bpy.data.collections.remove(col)
    for block in (bpy.data.meshes, bpy.data.materials, bpy.data.images):
        for item in list(block):
            if item.users == 0:
                block.remove(item)


def terrain_height(x, z):
    """The game's height field, bilinear (game coordinates)."""
    t = G["terrain"]
    w, h, cell = t["w"], t["h"], t["cell"]
    gx = min(max((x - t["origin"][0]) / cell, 0), w - 1.001)
    gz = min(max((z - t["origin"][2]) / cell, 0), h - 1.001)
    x0, z0 = int(gx), int(gz)
    tx, tz = gx - x0, gz - z0
    hs = t["heights"]
    a = hs[z0 * w + x0] * (1 - tx) + hs[z0 * w + x0 + 1] * tx
    b = hs[(z0 + 1) * w + x0] * (1 - tx) + hs[(z0 + 1) * w + x0 + 1] * tx
    return a * (1 - tz) + b * tz


def smoothstep(a, b, x):
    t = min(max((x - a) / (b - a), 0.0), 1.0)
    return t * t * (3 - 2 * t)


def build_ground(col, step=2.0):
    """The desert: the game's height field, cut down under the circuit (road, run-offs, pit lane and paddock
    sit on it, a few centimetres below the asphalt) and with low dunes away from it."""
    from mathutils import kdtree
    kd = kdtree.KDTree(N)
    for i, p in enumerate(C):
        kd.insert(Vector((p.x, p.y, 0)), i)
    kd.balance()
    t = G["terrain"]
    x0, z0 = t["origin"][0], t["origin"][2]
    x1, z1 = x0 + (t["w"] - 1) * t["cell"], z0 + (t["h"] - 1) * t["cell"]
    nx, nz = int((x1 - x0) / step) + 1, int((z1 - z0) / step) + 1
    verts = []
    for gz in range(nz):
        for gx in range(nx):
            x, z = x0 + gx * step, z0 + gz * step
            bx, by = x, -z
            _, i, d = kd.find(Vector((bx, by, 0)))
            side = 1 if (Vector((bx, by, 0)) - Vector((C[i].x, C[i].y, 0))).dot(S[i]) >= 0 else -1
            reach = 19.0 if (side == PIT_SIGN and abs(PIT[i]) > 0.02) else barrier_offset(i, side) + 2.5
            road = C[i].z - 0.05
            dune = 0.9 * math.sin(x * 0.045 + math.sin(z * 0.03) * 2) * math.cos(z * 0.038) + 0.4 * math.sin(x * 0.11 + z * 0.07)
            far = terrain_height(x, z) + dune * smoothstep(reach + 10, reach + 60, d)
            h = road + (far - road) * smoothstep(reach, reach + 10, d)
            verts.append((bx, by, h))
    faces = [(gz * nx + gx, (gz + 1) * nx + gx, (gz + 1) * nx + gx + 1, gz * nx + gx + 1)
             for gz in range(nz - 1) for gx in range(nx - 1)]
    me = bpy.data.meshes.new("Ground")
    me.from_pydata(verts, [], faces)
    me.materials.append(M["sand"])
    me.update()
    o = bpy.data.objects.new("Ground", me)
    col.objects.link(o)


def kerb_runs():
    """(from, to, side) sample runs that get a kerb: the inside of every bend tighter than ~16 units of radius,
    the outside of the tighter ones, a few samples beyond."""
    runs = []
    for side in (1, -1):
        flags = []
        for i in range(N):
            k = smooth_k(i)
            inside = (k >= 0) == (side > 0)
            r = 1 / abs(k) if abs(k) > 1e-6 else 1e9
            flags.append((inside and r < 16) or (not inside and r < 10))
        grown = [any(flags[wrap(i + d)] for d in range(-4, 5)) for i in range(N)]
        i = 0
        start = None
        seq = grown + grown[:1]
        while i < N:
            if grown[i] and start is None:
                start = i
            if not grown[i] and start is not None:
                if i - start >= 6:
                    runs.append((start, i, side))
                start = None
            i += 1
        if start is not None:
            runs.append((start, N, side))
    # Not across the pit entry / exit on the pit side.
    return [(a, b, s) for a, b, s in runs if not (s == PIT_SIGN and any(abs(PIT[wrap(j)]) > 0.5 for j in range(a, b)))]


def barrier_offset(i, side):
    """Lateral distance of the barrier line at sample i: the run-off's edge in a run-off, else the road's reach,
    ramped over a few samples and never past half the way to another part of the circuit."""
    best = ROAD_REACH
    for d in range(-8, 9):
        if escape_side(wrap(i + d)) == side:
            best = max(best, ESCAPE_REACH - (ESCAPE_REACH - ROAD_REACH) * abs(d) / 9)
    return min(best, CLR[i] - 0.4)


def build_track(col):
    pista = Builder("Pista", track_blend.collection("Pista", col))
    full = (0, N)
    pista.strip(0, N, -HW, HW, M["asphalt"], 0.03)
    # Edge lines.
    pista.strip(0, N, HW - 0.12, HW - 0.04, M["line"], 0.035)
    pista.strip(0, N, -HW + 0.04, -HW + 0.12, M["line"], 0.035)
    # Start line: a chequered band across, and the grid boxes (from the game's own slots).
    for j in range(8):
        lat0 = -HW + 2 * HW * j / 8
        lat1 = -HW + 2 * HW * (j + 1) / 8
        for r in range(2):
            m = M["check"] if (j + r) % 2 == 0 else M["white"]
            a, b = wrap(-1 + r), wrap(r)
            pista.quad(lateral_point(a, lat0, 0.04), lateral_point(b, lat0, 0.04), lateral_point(b, lat1, 0.04),
                       lateral_point(a, lat1, 0.04), m)
    for slot in G["grid"]:
        p = B(slot["p"]); f = Vector((slot["f"][0], -slot["f"][2], 0)).normalized(); r = Vector((-f.y, f.x, 0))
        z = Vector((0, 0, 0.042))
        w, ln, bar = 1.25, 1.9, 0.09
        front = p + f * (ln * 0.5)
        def q(c, dx, dy):
            return c + r * dx + f * dy + z
        pista.quad(q(front, -w / 2, -bar), q(front, w / 2, -bar), q(front, w / 2, 0), q(front, -w / 2, 0), M["line"])
        for sx in (-w / 2, w / 2 - bar):
            pista.quad(q(front, sx, -ln), q(front, sx + bar, -ln), q(front, sx + bar, -bar), q(front, sx, -bar), M["line"])
    pista.commit()

    # Kerbs, run-offs, verges.
    pianos = Builder("Pianos", track_blend.collection("Pianos", col))
    for a, b, side in kerb_runs():
        lo, hi = (HW, HW + KERB) if side > 0 else (-HW - KERB, -HW)
        pianos.strip(a, b, lo, hi, M["red"], 0.045, stripes=[M["red"], M["white"]])
    pianos.commit()
    esc = Builder("Escapatorias", track_blend.collection("Escapatorias", col))
    for side in (1, -1):
        def inner(i, side=side):
            return side * (HW + 0.02)
        def outer(i, side=side):
            return side * barrier_offset(i, side)
        # Verge / run-off between the road and the barrier, except where the pit lane takes the side.
        i = 0
        while i < N:
            if in_pits(i, side):
                i += 1
                continue
            j = i
            while j < N and not in_pits(j, side) and (escape_side(j) == side) == (escape_side(i) == side):
                j += 1
            m = M["runoff"] if escape_side(i) == side else M["verge"]
            esc.strip(i, min(j, N), inner, outer, m, 0.025)
            i = j
    esc.commit()

    # Pit lane: its asphalt where the game's pit line leaves the track, and the apron up to the garages.
    pit = Builder("PitLane", track_blend.collection("Pit lane", col))
    idx = [i for i in range(N) if abs(PIT[i]) > 0.02]
    if idx:
        first = min(idx, key=lambda i: (i - idx[0]) % N)
        runs = sorted(idx, key=lambda i: (i - G["pit"][0] * N) % N)
        a, b = runs[0], wrap(runs[-1] + 1)
        pit.strip(a, b, lambda i: PIT[i] - PIT_W / 2, lambda i: PIT[i] + PIT_W / 2, M["pit"], 0.028)
        # The gap between the track and the pit lane (the pit wall stands on it), then the garage apron.
        def gap0(i):
            return PIT_SIGN * (HW + 0.02)
        def gap1(i):
            return PIT[i] - PIT_SIGN * PIT_W / 2
        def apron0(i):
            return PIT[i] + PIT_SIGN * PIT_W / 2
        def apron1(i):
            return PIT[i] + PIT_SIGN * (PIT_W / 2 + 1.4)
        pit.strip(a, b, gap0, gap1, M["verge"], 0.026)
        pit.strip(a, b, apron0, apron1, M["runoff"], 0.027)
        pit.strip(a, b, lambda i: PIT[i] - PIT_SIGN * (PIT_W / 2 - 0.04), lambda i: PIT[i] - PIT_SIGN * (PIT_W / 2 - 0.12), M["line"], 0.032)
        pit.strip(a, b, lambda i: PIT[i] + PIT_SIGN * (PIT_W / 2 - 0.12), lambda i: PIT[i] + PIT_SIGN * (PIT_W / 2 - 0.04), M["line"], 0.032)
    pit.commit()


def along(i, lat):
    """Point, tangent at sample i (tangent from the neighbouring samples at the same offset)."""
    p = lateral_point(i, lat)
    q = lateral_point(wrap(i + 1), lat)
    o = lateral_point(wrap(i - 1), lat)
    t = (q - o)
    t.z = 0
    return p, t.normalized()


def line_pieces(col, kit, names, scale, piece_len, offset_fn, side, skip_fn, z_lift=0.0, yaw_extra=0.0):
    """Kit pieces end to end along a line at a lateral offset, every piece_len of the line's own length."""
    placed = 0
    s = 0.0
    k = 0
    last = None
    step = 0.25
    acc = 0.0
    prev = None
    while s < LAP:
        i, t = at_arc(s)
        s += step
        if skip_fn(i):
            prev = None
            acc = 0.0
            continue
        lat = side * offset_fn(i)
        p = lateral_point(i, lat)
        # Another part of the circuit is closer than this line's own offset: the lines would cross.
        if track_distance(p) < abs(lat) - 0.35:
            prev = None
            continue
        if prev is not None:
            acc += (p - prev).length
        prev = p
        if last is not None and acc < piece_len:
            continue
        acc = 0.0
        last = p
        _, tan = along(i, lat)
        name = names[k % len(names)]
        k += 1
        o, _ = decorar.put(col, kit, name, Vector((p.x, p.y, p.z + z_lift)), math.atan2(tan.y, tan.x) + yaw_extra, scale=scale)
        placed += 1
    return placed


def build_barriers(col):
    bar = track_blend.collection("Barreras", col)
    fence = track_blend.collection("Vallas", col)
    counts = {}
    for side in (1, -1):
        def off(i, side=side):
            return barrier_offset(i, side)
        def skip(i, side=side):
            return in_pits(i, side) or CLR[i] < 3.4
        # Concrete walls on the straights, red and white blocks in the bends.
        def straight_skip(i, side=side):
            return skip(i) or abs(smooth_k(i, 8)) > 0.03
        def bend_skip(i, side=side):
            return skip(i) or abs(smooth_k(i, 8)) <= 0.03
        counts[f"muro{side}"] = line_pieces(bar, "racing", ["barrierWall"], 4.0, 4.0, off, side, straight_skip, 0.0)
        counts[f"bloques{side}"] = line_pieces(bar, "racing", ["barrierRed", "barrierWhite"], 5.0, 1.25, off, side, bend_skip, 0.0)
        def fence_off(i, side=side):
            return barrier_offset(i, side) + 0.45
        counts[f"valla{side}"] = line_pieces(fence, "racing", ["fenceStraight"], 3.0, 3.0, fence_off, side, skip, 0.0)
    # Pit wall: concrete between the track and the pit lane.
    wall = track_blend.collection("Muro de boxes", col)
    def pit_off(i):
        return HW + 1.1
    def pit_skip(i):
        return abs(PIT[i]) < PIT_OFF * 0.9
    counts["muro_boxes"] = line_pieces(wall, "racing", ["barrierWall"], 4.0, 4.0, pit_off, PIT_SIGN, pit_skip, 0.0)
    return counts


def build_pits(col):
    """Garages along the pit lane (doors to it), offices and the hospitality behind, the tower at the end."""
    boxes = track_blend.collection("Boxes", col)
    paddock = track_blend.collection("Paddock", col)
    size = 3.2
    idx = [i for i in range(N) if abs(PIT[i]) >= PIT_OFF * 0.99]
    idx.sort(key=lambda i: (i - G["pit"][0] * N) % N)
    last = None
    garages = 0
    for i in idx:
        lat = PIT[i] + PIT_SIGN * (PIT_W / 2 + 1.4 + size / 2 + 0.05)
        p, tan = along(i, lat)
        if last is not None and (p - last).length < size:
            continue
        last = p
        toward = -S[i] * PIT_SIGN
        decorar.put(boxes, "racing", "pitsGarage", p, decorar.face_yaw(toward.x, toward.y), scale=size)
        # The team building behind: offices with a roof deck.
        back = p - toward * (size * 0.5 + size * 0.55)
        decorar.put(paddock, "racing", "pitsOfficeRoof" if garages % 2 else "pitsOffice", back,
                    decorar.face_yaw(toward.x, toward.y), scale=size)
        garages += 1
    return garages, idx


def build_stands(col, c):
    """Grandstands: the long covered main stand opposite the pits, and stands on the outside of Turns 1, 4, 10, 11
    and 14 (where the crowd sits at Sakhir). Each module 4 units wide, set back behind the fence."""
    stands = track_blend.collection("Gradas", col)
    size = 4.0
    blocks = [
        (G["pit"][1] - 0.035, G["pit"][1] + 0.012, -PIT_SIGN, "grandStandCovered"),   # main straight
        (0.95, 0.995, -PIT_SIGN, "grandStandCovered"),
    ]
    lm = landmarks()
    for name, kind in (("T1", "grandStandAwning"), ("T4", "grandStand"), ("T10", "grandStand"), ("T11", "grandStandAwning"), ("T14", "grandStand")):
        p = lm[name]
        i = int(p * N) % N
        out = -1 if smooth_k(i, 6) >= 0 else 1
        blocks.append((p - 0.018, p + 0.012, out, kind))
    placed = 0
    for a, b, side, kind in blocks:
        s0, s1 = ARC[int((a % 1) * N)], ARC[int((b % 1) * N)]
        if s1 < s0:
            s1 += LAP
        s = s0 + size / 2
        while s <= s1:
            i, _ = at_arc(s)
            s += size
            if in_pits(i, side):
                continue
            dist = barrier_offset(i, side) + 1.2 + size / 2
            if dist > CLR[i] - size / 2:
                continue
            p = lateral_point(i, side * dist)
            ok = True
            for cx, cy in ((-0.5, -0.5), (0.5, -0.5), (-0.5, 0.5), (0.5, 0.5)):
                q = p + S[i] * (cx * size) + Vector((-S[i].y, S[i].x, 0)) * (cy * size)
                if c.track_distance(q.x, q.y) < barrier_offset(i, side) + 0.8:
                    ok = False
            if not ok:
                continue
            toward = -S[i] * side
            decorar.put(stands, "racing", kind, p, decorar.face_yaw(toward.x, toward.y), scale=size)
            c.remember(p.x, p.y, size * 0.7)
            placed += 1
    return placed


def landmarks():
    path = os.path.join(track_blend.REPO, "src", "Domain", "Track", "BahrainLandmarks.cs")
    out = {}
    for line in open(path):
        line = line.strip()
        if line.startswith("public const double") and "LapMetres" not in line:
            name, val = line[len("public const double "):].rstrip(";").split(" = ")
            out[name] = float(val)
    return out


def build_billboards(col, c):
    """Billboards behind the fences on the straights, facing the track."""
    bb = track_blend.collection("Vallas publicitarias", col)
    placed = 0
    s = 2.0
    k = 0
    while s < LAP:
        i, _ = at_arc(s)
        s += 9.0
        if abs(smooth_k(i, 8)) > 0.02:
            continue
        side = 1 if k % 2 == 0 else -1
        k += 1
        if in_pits(i, side):
            continue
        dist = barrier_offset(i, side) + 1.7
        if dist > CLR[i] - 1.0:
            continue
        p, tan = along(i, side * dist)
        # (Not c.spot: the long fence panels' footprints would rule out the strip right behind them.)
        if c.track_distance(p.x, p.y) < dist - 0.5 or not c.is_ground(c.drop(p.x, p.y)[0]):
            continue
        toward = -S[i] * side
        decorar.put(bb, "racing", "billboard" if k % 3 else "billboardLow", p, decorar.face_yaw(toward.x, toward.y), scale=3.2)
        c.remember(p.x, p.y, 1.8)
        placed += 1
    return placed


def build_landscape(col, c, pit_idx):
    """Behind the paddock: the Sakhir tower (a Kenney tower block), car parks, palms; the desert around."""
    land = track_blend.collection("Paisaje", col)
    rng = random.Random("sakhir")
    counts = {}
    # The tower behind the paddock, towards the pit exit: the first free spot going back from the offices.
    if pit_idx:
        done = False
        for frac, sgn in ((0.75, 1), (0.6, 1), (0.85, 1), (0.5, 1), (0.5, -1), (0.3, -1), (0.7, -1)):
            i = pit_idx[int(len(pit_idx) * frac)]
            toward = -S[i] * PIT_SIGN * sgn
            for back in range(14, 50, 2):
                p = lateral_point(i, (PIT[i] + PIT_SIGN * back) if sgn > 0 else -PIT_SIGN * (back + 6))
                z = c.spot(p.x, p.y, 3.2, 12, slope=2)
                if z is not None:
                    decorar.put(land, "city", "building-skyscraper-c", Vector((p.x, p.y, z)), decorar.face_yaw(toward.x, toward.y), scale=4.0)
                    c.remember(p.x, p.y, 3.6)
                    done = True
                    break
            if done:
                break
    # Car parks: rows of road cars on the desert behind the paddock, where there is room.
    cars = ["sedan", "suv", "hatchback-sports", "van", "sedan-sports", "suv-luxury", "taxi"]
    n_cars = 0
    for lot in range(4):
        if not pit_idx:
            break
        i = pit_idx[(lot + 1) * len(pit_idx) // 5]
        tan = along(i, 0)[1]
        # Behind the paddock if there is room, else behind the main grandstand.
        for back in list(range(16, 44, 4)) + [-b for b in range(20, 60, 4)]:
            sgn = 1 if back > 0 else -1
            side = -S[i] * PIT_SIGN * sgn
            base = lateral_point(i, (PIT[i] + PIT_SIGN * back) if sgn > 0 else PIT_SIGN * back)
            if c.spot(base.x, base.y, 6.0, 12, slope=2) is None:
                continue
            for row in range(3):
                for col_ in range(9):
                    q = base + tan * (col_ * 1.3 - 5.2) - side * (row * 3.0)
                    z = c.spot(q.x, q.y, 0.6, 12, slope=2)
                    if z is None:
                        continue
                    name = rng.choice(cars)
                    decorar.put(land, "car", name, Vector((q.x, q.y, z)), decorar.face_yaw(side.x, side.y) + (math.pi if row % 2 else 0), length=2.0)
                    c.remember(q.x, q.y, 0.8)
                    n_cars += 1
            break
    counts["coches"] = n_cars
    # Palms around the paddock and the stands, in groups.
    palms = [("nature", "tree_palmTall", 4.2, None), ("nature", "tree_palmDetailedTall", 4.0, None),
             ("nature", "tree_palm", 3.4, None), ("nature", "tree_palmBend", 3.6, None),
             ("nature", "tree_palmDetailedShort", 3.0, None)]
    counts["palmeras"] = decorar.scatter(c, land, rng, palms, 140, 10, 45)
    rocks = [("nature", "rock_largeA", 1.6, None), ("nature", "rock_largeC", 1.3, None), ("nature", "rock_tallA", 2.2, None),
             ("nature", "stone_largeB", 1.0, None), ("nature", "cliff_blockHalf_rock", 1.2, None)]
    counts["rocas"] = decorar.scatter(c, land, rng, rocks, 90, 30, 110)
    # Far off: Sakhir's low buildings on the horizon.
    counts["edificios"] = decorar.blocks(c, land, rng, decorar.FAR + ["building-a", "building-e", "building-k"], 40, 80, 140, face_track=False)
    return counts


def main():
    blend = track_blend.blend_path(TRACK)
    bpy.ops.wm.open_mainfile(filepath=blend)
    clear_scene()
    make_materials()
    suelo = track_blend.collection("Suelo")
    build_ground(suelo)
    circuito = track_blend.collection("Circuito")
    build_track(circuito)
    marker = bpy.data.objects.new("EscenaManual", None)
    circuito.objects.link(marker)
    track_blend.collection(track_blend.DECORADO)
    bpy.context.view_layer.update()
    c = decorar.Circuit(TRACK)
    counts = build_barriers(circuito)
    n_garages, pit_idx = build_pits(circuito)
    counts["boxes"] = n_garages
    bpy.context.view_layer.update()
    c = decorar.Circuit(TRACK)   # again: rays now see the pits and barriers
    counts["gradas"] = build_stands(circuito, c)
    counts["vallas_publicitarias"] = build_billboards(circuito, c)
    counts.update(build_landscape(circuito, c, pit_idx))
    print("[bahrain] " + ", ".join(f"{k} {v}" for k, v in counts.items()))
    track_blend.save(TRACK)


if __name__ == "__main__":
    main()
