"""Bahrain: new kerbs laid flush on the road, and new barriers (tyre wall with a belt + catch fence) in one
continuous piece along the old barrier line.

  python3 pianos_barreras.py        (bpy module; or blender -b tools/blender/tracks/bahrain-circuit.blend -P ...)

Works on tools/blender/tracks/bahrain-circuit.blend, with the game's guides for its trazado
(bahrain-circuit.guides.json next to this file: godot --headless --path . -- --dump-guides=bahrain-circuit --out=...).
Runs again from scratch each time:
  Pianos     the kerb faces generated into the road mesh (Generado/Pista/Circuit, materials kerb_red / kerb_white)
             are taken out and the same stretches get a kerb that follows the road edge sample by sample: it
             starts a few centimetres over the asphalt, its height is measured on the road under it (so it never
             floats or sinks), red and white stripes along it and pointed ends.
  Barreras   the generated tyre walls and their fences (Generado/Barreras) give the line (their lateral distance,
             side by side, sample by sample) and are removed; along it go a concrete wall painted red and white on
             the track side and a catch fence (posts, a wire net with transparency, the top leaning in).
             Since v2 of this script the wall is a tyre wall: two rows of stacks of red and white tyres (seen
             from above with their holes, from behind as stacked tyres), a conveyor belt painted red and white
             bolted across the front, and the same catch fence.
Both go in Decorado (Decorado/Pianos, Decorado/Barreras), so they stay if Generado is rebuilt: after
regenerar.sh run this again (it takes the line from the new Generado).
"""
import json
import math
import os
import sys

import bpy
import bmesh
from mathutils import Vector, kdtree

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.dirname(HERE))
import track_blend  # noqa: E402

TRACK = "bahrain-circuit"
GUIDES = os.path.join(HERE, f"{TRACK}.guides.json")
# Where the generated kerbs and barriers were (written the first time, read when they are already gone).
LINES = os.path.join(HERE, f"{TRACK}.pianos_barreras.json")

KERB_IN = 0.06       # over the asphalt edge
KERB_OUT = 0.58      # beyond the edge (the game's kerb is 0.55)
STRIPE = 0.7         # length of a red or a white stripe
WALL_H, WALL_T = 0.45, 0.5  # painted wall in front, two rows of black tyre stacks behind it
WALL_D = 0.16               # thickness of the painted wall (the rest of WALL_T is tyres)
FENCE_GAP = 0.2             # fence this far behind WALL_T, clear of the back row of stacks
PANEL = 1.6          # length of a red or a white panel on the wall
FENCE_H, FENCE_LEAN = 1.55, 0.25
POST_EVERY = 2.6


def B(v):
    return Vector((v[0], -v[2], v[1]))


G = json.load(open(GUIDES))
N = len(G["samples"])
HW = G["halfWidth"]
C = [B(s["c"]) for s in G["samples"]]
S = [Vector((s["s"][0], -s["s"][2], 0)).normalized() for s in G["samples"]]
K = [s["k"] for s in G["samples"]]
KD = kdtree.KDTree(N)
for i, p in enumerate(C):
    KD.insert(Vector((p.x, p.y, 0)), i)
KD.balance()


def wrap(i):
    return i % N


def smooth_k(i, span=4):
    return sum(K[wrap(i + d)] for d in range(-span, span + 1)) / (2 * span + 1)


def frame(t):
    """Centre point and unit side vector at fractional sample t (interpolated, for smooth curves)."""
    i = int(math.floor(t)) % N
    f = t - math.floor(t)
    j = wrap(i + 1)
    c = C[i].lerp(C[j], f)
    s = S[i].lerp(S[j], f).normalized()
    return c, s, smooth_k(i) * (1 - f) + smooth_k(j) * f


def lateral(t, lat):
    """Point at lateral offset from fractional sample t, held short of the centre of a tight bend."""
    c, s, k = frame(t)
    inner = 1 if k >= 0 else -1
    if abs(k) > 1e-4 and (lat > 0) == (inner > 0):
        lat = math.copysign(min(abs(lat), 0.9 / abs(k)), lat)
    return c + s * lat


def nearest(p):
    co, i, d = KD.find(Vector((p.x, p.y, 0)))
    side = 1 if (Vector((p.x, p.y, 0)) - Vector((C[i].x, C[i].y, 0))).dot(S[i]) >= 0 else -1
    return i, side, d


def runs_of(flags, grow=2, gap=4, min_len=4):
    """Cyclic runs (start, end exclusive) of True samples, grown and with short gaps filled."""
    f = [any(flags[wrap(i + d)] for d in range(-grow, grow + 1)) for i in range(N)]
    for i in range(N):   # fill gaps
        if not f[i]:
            a = next((d for d in range(1, gap + 1) if f[wrap(i - d)]), None)
            b = next((d for d in range(1, gap + 1) if f[wrap(i + d)]), None)
            if a and b and a + b <= gap + 1:
                f[i] = True
    if all(f):
        return [(0, N)]
    start = next(i for i in range(N) if not f[i])
    runs, cur = [], None
    for k in range(1, N + 1):
        i = wrap(start + k)
        if f[i] and cur is None:
            cur = start + k
        if not f[i] and cur is not None:
            if start + k - cur >= min_len:
                runs.append((cur, start + k))
            cur = None
    return runs


# ---------- Ground ----------

class Ground:
    """Heights of the road and verges, by rays onto the generated surfaces (road mesh, ground, embankments)."""

    def __init__(self):
        self.deps = bpy.context.evaluated_depsgraph_get()
        names = {"Circuit", "Ground", "Embankments", "Fields", "Foundations"}
        self.objs = [o for o in bpy.data.objects if o.type == "MESH" and o.name.split(".")[0] in names]
        from mathutils.bvhtree import BVHTree
        self.trees = [(o, BVHTree.FromObject(o, self.deps)) for o in self.objs]

    def z(self, p, fallback):
        best = None
        for o, tree in self.trees:
            inv = o.matrix_world.inverted()
            origin = inv @ Vector((p.x, p.y, fallback + 30))
            d = (inv.to_3x3() @ Vector((0, 0, -1))).normalized()
            hit = tree.ray_cast(origin, d)
            if hit[0] is not None:
                z = (o.matrix_world @ hit[0]).z
                best = z if best is None else max(best, z)
        return best if best is not None else fallback


# ---------- Kerbs ----------

def take_out_kerbs():
    """Removes the kerb faces from the generated road mesh; returns per side the samples that had a kerb."""
    flags = {1: [False] * N, -1: [False] * N}
    for o in bpy.data.objects:
        if o.type != "MESH" or o.name.split(".")[0] != "Circuit":
            continue
        mats = [i for i, m in enumerate(o.data.materials) if m and m.name.startswith(("kerb_red", "kerb_white"))]
        if not mats:
            continue
        bm = bmesh.new()
        bm.from_mesh(o.data)
        mw = o.matrix_world
        dead = [f for f in bm.faces if f.material_index in mats]
        for f in dead:
            i, side, d = nearest(mw @ f.calc_center_median())
            if d < HW + 2.0:
                flags[side][i] = True
        bmesh.ops.delete(bm, geom=dead, context="FACES")
        bm.to_mesh(o.data)
        bm.free()
        print(f"[pianos] {o.name}: {len(dead)} kerb faces taken out")
    return flags


def kerb_material(name):
    m = bpy.data.materials.get(name)
    if m:
        return m
    m = bpy.data.materials.new(name)
    m.use_nodes = True
    c = (0.62, 0.03, 0.035, 1) if "red" in name else (0.86, 0.86, 0.86, 1)
    m.node_tree.nodes["Principled BSDF"].inputs["Base Color"].default_value = c
    return m


def build_kerbs(flags, ground, col):
    red, white = kerb_material("kerb_red"), kerb_material("kerb_white")
    # Profile across (offset beyond the road edge, height): on the asphalt at 0, a rounded rise, flat top,
    # a short drop at the outside.
    prof = [(-KERB_IN, 0.008), (0.06, 0.03), (0.18, 0.05), (KERB_OUT - 0.05, 0.05), (KERB_OUT, 0.012)]
    verts, faces, fmat = [], [], []
    count = 0
    for side in (1, -1):
        for a, b in runs_of(flags[side]):
            # Cross-sections every ~0.25 of arc, on fractional samples.
            sec = []
            t = float(a)
            arc = 0.0
            last = None
            while t <= b:
                p = lateral(t, side * HW)
                if last is not None:
                    arc += (p - last).length
                last = p
                sec.append((t, arc))
                c, s, k = frame(t)
                step = 0.25 / max((lateral(t + 0.1, side * HW) - p).length / 0.1, 1e-3)
                t += min(max(step, 0.05), 0.5)
            total = arc
            if total < 1.2:
                continue
            ring0 = None
            for t, arc in sec:
                # Pointed ends: the kerb narrows to nothing over the first and last stripe.
                w = min(1.0, arc / STRIPE, (total - arc) / STRIPE)
                ring = []
                for off, h in prof:
                    o = off if off <= 0 else off * w
                    p = lateral(t, side * (HW + o))
                    z = ground.z(p, p.z)
                    ring.append(len(verts))
                    verts.append((p.x, p.y, z + h * max(w, 0.3)))
                if ring0 is not None:
                    stripe = int(((ring0[1] + arc) / 2) / STRIPE) % 2
                    for j in range(len(prof) - 1):
                        q = (ring0[0][j], ring[j], ring[j + 1], ring0[0][j + 1])
                        faces.append(q if side < 0 else tuple(reversed(q)))
                        fmat.append(stripe)
                ring0 = (ring, arc)
            count += 1
    me = bpy.data.meshes.new("Pianos")
    me.from_pydata(verts, [], faces)
    me.materials.append(red)
    me.materials.append(white)
    for poly, m in zip(me.polygons, fmat):
        poly.material_index = m
    # Faces up (the winding above depends on the side; make sure).
    bm = bmesh.new(); bm.from_mesh(me)
    for f in bm.faces:
        f.normal_update()
        if f.normal.z < 0:
            f.normal_flip()
    bm.to_mesh(me); bm.free()
    for poly in me.polygons:
        poly.use_smooth = False
    obj = bpy.data.objects.new("Pianos", me)
    col.objects.link(obj)
    print(f"[pianos] {count} kerbs, {len(faces)} faces")
    return obj


# ---------- Barriers ----------

def take_out_barriers():
    """The generated tyre walls give the barrier line: lateral distance per side and sample. They and their
    fences are removed."""
    lat = {1: [[] for _ in range(N)], -1: [[] for _ in range(N)]}
    gen = bpy.data.collections.get("Barreras")
    if gen is None:
        return {1: [None] * N, -1: [None] * N}
    objs = list(gen.all_objects)
    for o in objs:
        if o.type == "MESH" and "TyreWall" in o.name:
            mw = o.matrix_world
            for v in list(o.data.vertices)[::3]:
                p = mw @ v.co
                i, side, d = nearest(p)
                lat[side][i].append(d)
    for o in objs:
        bpy.data.objects.remove(o, do_unlink=True)
    out = {}
    for side in (1, -1):
        out[side] = [sorted(v)[len(v) // 2] if v else None for v in lat[side]]
    print(f"[barreras] line from {len(objs)} generated pieces")
    return out


def net_image():
    from PIL import Image, ImageDraw
    w = h = 64
    img = Image.new("RGBA", (w, h), (0, 0, 0, 0))
    d = ImageDraw.Draw(img)
    for k in range(-h, w, 8):   # diamond wire
        d.line([(k, 0), (k + h, h)], fill=(150, 156, 162, 255), width=1)
        d.line([(k + h, 0), (k, h)], fill=(150, 156, 162, 255), width=1)
    d.line([(0, 0), (w, 0)], fill=(120, 124, 128, 255), width=2)
    path = os.path.join(bpy.app.tempdir or "/tmp", "bahrain_net.png")
    img.save(path)
    im = bpy.data.images.load(path)
    im.pack()
    im.name = "BahrainNet"
    return im


def mat(name, color, image=None, rough=0.8, metal=0.0, spec=None):
    m = bpy.data.materials.get(name) or bpy.data.materials.new(name)
    m.use_nodes = True
    b = m.node_tree.nodes["Principled BSDF"]
    b.inputs["Base Color"].default_value = (*color, 1)
    b.inputs["Roughness"].default_value = rough
    b.inputs["Metallic"].default_value = metal
    if spec is not None:   # matt rubber: no shine from the floodlights
        b.inputs["Specular IOR Level"].default_value = spec
    if image:
        t = m.node_tree.nodes.new("ShaderNodeTexImage")
        t.image = image
        m.node_tree.links.new(t.outputs["Color"], b.inputs["Base Color"])
        m.node_tree.links.new(t.outputs["Alpha"], b.inputs["Alpha"])
        try:
            m.blend_method = "CLIP"
        except (AttributeError, TypeError):
            pass
    return m


TYRE_D = 0.26         # diameter of a tyre stack (world units; a little over a real tyre, so it reads from the car)
TYRE_LAYERS = 5
SEGS = 6   # low-poly: six sides, smooth shaded


def stack_side_image(name, color):
    """Side of a stack of TYRE_LAYERS tyres: each tyre a tread band, with the sidewall grooves between them."""
    from PIL import Image
    w, h = 64, 128
    img = Image.new("RGB", (w, h))
    px = img.load()
    for y in range(h):
        lay = y * TYRE_LAYERS / h
        v = lay - int(lay)
        k = 0.28 if (v < 0.07 or v > 0.93) else 0.62 if (v < 0.17 or v > 0.83) else 1.0
        for x in range(w):
            tread = 0.9 if (x // 4 + int(lay)) % 2 == 0 and 0.3 < v < 0.7 else 1.0   # a hint of tread blocks
            px[x, h - 1 - y] = tuple(int(c * k * tread) for c in color)
    path = os.path.join(bpy.app.tempdir or "/tmp", name + ".png")
    img.save(path)
    old = bpy.data.images.get(name)
    if old:
        bpy.data.images.remove(old)
    im = bpy.data.images.load(path)
    im.pack()
    im.name = name
    return im


def stack_mesh(name, rgb):
    """One stack of tyres, origin at the bottom centre: an octagonal column (its sides textured as stacked
    tyres), the top tyre with a rounded outer edge, its flat sidewall and the hole going down into it."""
    old = bpy.data.meshes.get(name)
    if old:
        bpy.data.meshes.remove(old)
    side = mat(name + "Lado", (1, 1, 1), image=stack_side_image(name + "Lado", rgb), rough=1.0, spec=0.0)
    for l in list(side.node_tree.links):
        if l.to_socket.name == "Alpha":
            side.node_tree.links.remove(l)
    rubber = mat(name + "Goma", tuple(((c / 255 + 0.055) / 1.055) ** 2.4 for c in rgb), rough=1.0, spec=0.0)
    inner = mat("NeumaticoInterior", (0.012, 0.012, 0.013), rough=1.0, spec=0.0)
    r = TYRE_D / 2
    H = TYRE_LAYERS * 0.1
    rings = [  # (radius, height): top of the column, rounded edge onto the sidewall, hole lip, hole bottom
        (r, H - 0.035), (r * 0.84, H), (r * 0.5, H), (r * 0.42, H - 0.09)]
    verts, faces, mats, uvs = [], [], [], []

    def ring(radius, z):
        k = len(verts)
        for j in range(SEGS):
            a = 2 * math.pi * j / SEGS
            verts.append((radius * math.cos(a), radius * math.sin(a), z))
        return k
    bottom = ring(r, -0.12)
    top = ring(*rings[0])
    for j in range(SEGS):   # the column's side
        j2 = (j + 1) % SEGS
        faces.append((bottom + j, bottom + j2, top + j2, top + j))
        mats.append(0)
        u0, u1 = j / SEGS * 2, (j + 1) / SEGS * 2
        vb = -0.12 / H
        uvs.append(((u0, vb), (u1, vb), (u1, (H - 0.03) / H), (u0, (H - 0.03) / H)))
    prev = top
    for n, (radius, z) in enumerate(rings[1:], 1):
        cur = ring(radius, z)
        for j in range(SEGS):
            j2 = (j + 1) % SEGS
            faces.append((prev + j, prev + j2, cur + j2, cur + j))
            mats.append(2 if n >= 3 else 1)
            uvs.append(((0, 0), (1, 0), (1, 1), (0, 1)))
        prev = cur
    faces.append(tuple(prev + j for j in range(SEGS)))   # hole bottom
    mats.append(2)
    uvs.append(tuple((0.5, 0.5) for _ in range(SEGS)))
    me = bpy.data.meshes.new(name)
    me.from_pydata(verts, [], faces)
    for m in (side, rubber, inner):
        me.materials.append(m)
    uv = me.uv_layers.new()
    for poly, m, q in zip(me.polygons, mats, uvs):
        poly.material_index = m
        for li, c in zip(poly.loop_indices, q):
            uv.data[li].uv = c
    bm = bmesh.new(); bm.from_mesh(me)
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    bm.to_mesh(me); bm.free()
    for poly in me.polygons:
        poly.use_smooth = True
    me.update()
    return me


def place_stacks(secs, ground, col, meshes):
    """Two staggered rows of stacks behind the belt, red and white alternating, along the wall's sections."""
    if len(secs) < 2:
        return 0
    total = secs[-1][5]
    placed = 0
    w = WALL_D / WALL_T
    for row, depth, shift in ((0, w + 0.28, 0.0), (1, w + 0.72, 0.5)):
        k = 0
        s = TYRE_D * (0.5 + shift)
        seg = 0
        while s < total - TYRE_D * 0.4:
            while seg < len(secs) - 2 and secs[seg + 1][5] < s:
                seg += 1
            f0, b0, _, _, _, a0 = secs[seg]
            f1, b1, _, _, _, a1 = secs[seg + 1]
            t = (s - a0) / max(a1 - a0, 1e-6)
            p0 = f0.lerp(b0, depth)
            p1 = f1.lerp(b1, depth)
            p = p0.lerp(p1, t)
            tan = p1 - p0
            tan.z = 0
            yaw = math.atan2(tan.y, tan.x) if tan.length > 1e-6 else 0.0
            z = ground.z(p, p.z)
            o = bpy.data.objects.new("TyreStack", meshes[(k + row) % 2])
            o.location = (p.x, p.y, z)
            o.rotation_euler = (0, 0, yaw + (k % 3) * 0.4)   # stacks never quite line up
            col.objects.link(o)
            placed += 1
            k += 1
            s += TYRE_D
    return placed


def build_barriers(line, ground, col):
    red = mat("CintaRoja", (0.62, 0.03, 0.035), rough=0.6)
    white = mat("CintaBlanca", (0.86, 0.86, 0.86), rough=0.6)
    steel = mat("PosteValla", (0.33, 0.35, 0.38), rough=0.4, metal=0.7)
    net = mat("RedValla", (1, 1, 1), image=net_image())
    concrete = mat("MuroBlanco", (0.78, 0.78, 0.76), rough=0.8)
    MAT = [concrete, red, white, steel, net]
    verts, faces, fmat, uvs = [], [], [], []

    def quad(a, b, c, d, m, uv=None):
        k = len(verts)
        verts.extend([tuple(a), tuple(b), tuple(c), tuple(d)])
        faces.append((k, k + 1, k + 2, k + 3))
        fmat.append(m)
        uvs.append(uv or ((0, 0), (1, 0), (1, 1), (0, 1)))

    posts = 0
    stacks = 0
    stack_meshes = [stack_mesh("Neumatico", (30, 30, 32))] * 2
    for side in (1, -1):
        vals = line[side]
        flags = [v is not None for v in vals]
        for a, b in runs_of(flags, grow=0, gap=3, min_len=3):
            # Lateral distance per sample, gaps interpolated, lightly smoothed.
            idx = [wrap(i) for i in range(a, b)]
            known = [(k, vals[i]) for k, i in enumerate(idx) if vals[i] is not None]
            lat = []
            for k in range(len(idx)):
                before = [x for x in known if x[0] <= k]
                after = [x for x in known if x[0] >= k]
                if before and after:
                    (k0, v0), (k1, v1) = before[-1], after[0]
                    lat.append(v0 if k1 == k0 else v0 + (v1 - v0) * (k - k0) / (k1 - k0))
                else:
                    lat.append((before or after)[0][1])
            lat = [sum(lat[max(0, k - 2):k + 3]) / len(lat[max(0, k - 2):k + 3]) for k in range(len(lat))]
            # Sections every ~0.4 of arc.
            secs = []
            arc = 0.0
            last = None
            for k, i in enumerate(idx):
                for f in (0.0, 0.5):
                    if k == len(idx) - 1 and f > 0:
                        continue
                    l = lat[k] if f == 0 else (lat[k] + lat[min(k + 1, len(lat) - 1)]) / 2
                    t = a + k + f
                    front = lateral(t, side * (l - WALL_T / 2))
                    back = lateral(t, side * (l + WALL_T / 2))
                    fence = lateral(t, side * (l + WALL_T / 2 + FENCE_GAP))
                    lean = lateral(t, side * (l + WALL_T / 2 + FENCE_GAP - FENCE_LEAN))
                    mid = (front + back) / 2
                    if last is not None:
                        arc += (mid - last).length
                    last = mid
                    z = ground.z(mid, mid.z)
                    secs.append((front, back, fence, lean, z, arc))
            for s0, s1 in zip(secs, secs[1:]):
                f0, b0, n0, l0, z0, a0 = s0
                f1, b1, n1, l1, z1, a1 = s1
                lo = -0.15  # into the ground: no gap under the wall on slopes
                panel = MAT.index(red) if int(((a0 + a1) / 2) / PANEL) % 2 == 0 else MAT.index(white)
                # The painted wall: red / white panels on the track face, white concrete on top and behind;
                # the tyre stacks stand behind it (place_stacks).
                wb0 = f0.lerp(b0, WALL_D / WALL_T); wb1 = f1.lerp(b1, WALL_D / WALL_T)
                quad((f0.x, f0.y, z0 + lo), (f1.x, f1.y, z1 + lo), (f1.x, f1.y, z1 + WALL_H), (f0.x, f0.y, z0 + WALL_H), panel)
                quad((f0.x, f0.y, z0 + WALL_H), (f1.x, f1.y, z1 + WALL_H), (wb1.x, wb1.y, z1 + WALL_H), (wb0.x, wb0.y, z0 + WALL_H), MAT.index(concrete))
                quad((wb0.x, wb0.y, z0 + WALL_H), (wb1.x, wb1.y, z1 + WALL_H), (wb1.x, wb1.y, z1 + lo), (wb0.x, wb0.y, z0 + lo), MAT.index(concrete))
                # Net: straight up from the wall's back edge, then leaning in over the wall.
                u0, u1 = a0 / 0.5, a1 / 0.5
                top0, top1 = z0 + FENCE_H, z1 + FENCE_H
                quad((n0.x, n0.y, z0 + WALL_H), (n1.x, n1.y, z1 + WALL_H), (n1.x, n1.y, top1 - 0.25), (n0.x, n0.y, top0 - 0.25),
                     MAT.index(net), ((u0, 0), (u1, 0), (u1, (FENCE_H - 0.25 - WALL_H) / 0.5), (u0, (FENCE_H - 0.25 - WALL_H) / 0.5)))
                quad((n0.x, n0.y, top0 - 0.25), (n1.x, n1.y, top1 - 0.25), (l1.x, l1.y, top1), (l0.x, l0.y, top0),
                     MAT.index(net), ((u0, 0), (u1, 0), (u1, 0.7), (u0, 0.7)))
            for (f, b_, _, _, z, _) in (secs[0], secs[-1]):   # close the ends of the wall
                w_ = f.lerp(b_, WALL_D / WALL_T)
                quad((f.x, f.y, z - 0.15), (w_.x, w_.y, z - 0.15), (w_.x, w_.y, z + WALL_H), (f.x, f.y, z + WALL_H), MAT.index(concrete))
            stacks += place_stacks(secs, ground, col, stack_meshes)
            # Posts: a square tube up the back of the wall, bent in at the top.
            next_post = 0.0
            for f, b_, n, l, z, ar in secs:
                if ar < next_post:
                    continue
                next_post = ar + POST_EVERY
                out = (n - l).normalized() if (n - l).length > 1e-6 else Vector((1, 0, 0))
                along = Vector((-out.y, out.x, 0)) * 0.03
                o2 = out * 0.03
                for (p0, z0_, p1, z1_) in ((n, z, n, z + FENCE_H - 0.25), (n, z + FENCE_H - 0.25, l, z + FENCE_H)):
                    pa = Vector((p0.x, p0.y, z0_)); pb = Vector((p1.x, p1.y, z1_))
                    c0 = [pa + along * sx + o2 * sy for sx, sy in ((1, 1), (1, -1), (-1, -1), (-1, 1))]
                    c1 = [pb + along * sx + o2 * sy for sx, sy in ((1, 1), (1, -1), (-1, -1), (-1, 1))]
                    for j in range(4):
                        quad(c0[j], c0[(j + 1) % 4], c1[(j + 1) % 4], c1[j], MAT.index(steel))
                posts += 1
    me = bpy.data.meshes.new("Barreras")
    me.from_pydata(verts, [], faces)
    for m in MAT:
        me.materials.append(m)
    uv = me.uv_layers.new()
    for poly, m, q in zip(me.polygons, fmat, uvs):
        poly.material_index = m
        for li, c in zip(poly.loop_indices, q):
            uv.data[li].uv = c
    obj = bpy.data.objects.new("Barreras", me)
    col.objects.link(obj)
    print(f"[barreras] {len(faces)} faces, {posts} posts, {stacks} tyre stacks")
    return obj


def main():
    path = track_blend.blend_path(TRACK)
    if os.path.abspath(bpy.data.filepath or "") != path:
        bpy.ops.wm.open_mainfile(filepath=path)
    deco = track_blend.collection(track_blend.DECORADO)
    kerbs = track_blend.collection("Pianos", deco)
    barriers = track_blend.collection("Barreras nuevas", deco)
    for c in (kerbs, barriers):
        for o in list(c.objects):
            bpy.data.objects.remove(o, do_unlink=True)
    flags = take_out_kerbs()
    line = take_out_barriers()
    have_kerbs = any(any(f) for f in flags.values())
    have_line = any(v is not None for side in line.values() for v in side)
    saved = json.load(open(LINES)) if os.path.exists(LINES) else None
    if (not have_kerbs or not have_line) and saved:
        if not have_kerbs:
            flags = {1: saved["kerbs"]["1"], -1: saved["kerbs"]["-1"]}
        if not have_line:
            line = {1: saved["line"]["1"], -1: saved["line"]["-1"]}
    json.dump({"kerbs": {"1": flags[1], "-1": flags[-1]}, "line": {"1": line[1], "-1": line[-1]}}, open(LINES, "w"))
    ground = Ground()
    if any(any(f) for f in flags.values()):
        build_kerbs(flags, ground, kerbs)
    if any(v is not None for side in line.values() for v in side):
        build_barriers(line, ground, barriers)
    track_blend.save(TRACK)


if __name__ == "__main__":
    main()
