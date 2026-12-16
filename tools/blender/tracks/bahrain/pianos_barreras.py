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
WALL_H, WALL_T = 0.5, 0.5   # tyre wall: two rows of tyre stacks (a real tyre ~0.6 m), five tyres high
TYRE_TILE = 0.5             # arc length covered by one tile of the tyre textures (two stacks)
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


def tyre_images():
    """Textures of a tile of tyre wall (TYRE_TILE of arc = two stacks): the top (two rows of tyres, holes
    showing) and a side (five tyres stacked, rounded by shading). Red and white alternate stack by stack."""
    from PIL import Image, ImageDraw
    red, white, dark, hole = (170, 18, 24), (225, 225, 222), (22, 22, 24), (8, 8, 9)
    n = 128
    top = Image.new("RGB", (n, n), dark)
    d = ImageDraw.Draw(top)
    cell = n // 2
    for col in range(2):
        for row in range(2):
            c = red if (col + row) % 2 == 0 else white
            cx, cy = col * cell + cell / 2, row * cell + cell / 2
            r = cell * 0.48
            d.ellipse((cx - r, cy - r, cx + r, cy + r), fill=tuple(int(v * 0.8) for v in c))
            r2 = cell * 0.42
            d.ellipse((cx - r2, cy - r2, cx + r2, cy + r2), fill=c)
            r3 = cell * 0.22
            d.ellipse((cx - r3, cy - r3, cx + r3, cy + r3), fill=hole)
    side = Image.new("RGB", (n, n), dark)
    px = side.load()
    layers = 5
    for x in range(n):
        col = x // cell
        u = (x % cell) / cell                      # across the stack: darker at its edges (round)
        shade = 0.55 + 0.45 * math.sin(math.pi * u)
        for y in range(n):
            lay = y * layers // n
            v = (y * layers / n) - lay              # within a tyre: tread band with a groove each side
            c = red if (col + lay) % 2 == 0 else white
            k = shade * (0.35 if v < 0.08 or v > 0.92 else (0.8 if v < 0.2 or v > 0.8 else 1.0))
            px[x, y] = tuple(int(ch * k) for ch in c)
    out = []
    for name, im in (("NeumaticosArriba", top), ("NeumaticosLado", side)):
        path = os.path.join(bpy.app.tempdir or "/tmp", name + ".png")
        im.save(path)
        img = bpy.data.images.get(name)
        if img:
            bpy.data.images.remove(img)
        img = bpy.data.images.load(path)
        img.pack()
        img.name = name
        out.append(img)
    return out


def mat(name, color, image=None, rough=0.8, metal=0.0):
    m = bpy.data.materials.get(name) or bpy.data.materials.new(name)
    m.use_nodes = True
    b = m.node_tree.nodes["Principled BSDF"]
    b.inputs["Base Color"].default_value = (*color, 1)
    b.inputs["Roughness"].default_value = rough
    b.inputs["Metallic"].default_value = metal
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


def build_barriers(line, ground, col):
    top_img, side_img = tyre_images()
    tyres_top = mat("NeumaticosArriba", (1, 1, 1), image=top_img, rough=0.9)
    tyres_side = mat("NeumaticosLado", (1, 1, 1), image=side_img, rough=0.9)
    for m in (tyres_top, tyres_side):   # whole texture, no transparency
        try:
            m.blend_method = "OPAQUE"
        except (AttributeError, TypeError):
            pass
        links = m.node_tree.links
        for l in list(links):
            if l.to_socket.name == "Alpha":
                links.remove(l)
    concrete = tyres_side
    red = mat("CintaRoja", (0.62, 0.03, 0.035), rough=0.6)
    white = mat("CintaBlanca", (0.86, 0.86, 0.86), rough=0.6)
    steel = mat("PosteValla", (0.33, 0.35, 0.38), rough=0.4, metal=0.7)
    net = mat("RedValla", (1, 1, 1), image=net_image())
    MAT = [tyres_side, red, white, steel, net, tyres_top]
    verts, faces, fmat, uvs = [], [], [], []

    def quad(a, b, c, d, m, uv=None):
        k = len(verts)
        verts.extend([tuple(a), tuple(b), tuple(c), tuple(d)])
        faces.append((k, k + 1, k + 2, k + 3))
        fmat.append(m)
        uvs.append(uv or ((0, 0), (1, 0), (1, 1), (0, 1)))

    posts = 0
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
                    fence = lateral(t, side * (l + WALL_T / 2 + 0.05))
                    lean = lateral(t, side * (l + WALL_T / 2 + 0.05 - FENCE_LEAN))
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
                # Track face: the conveyor belt (painted red / white, a little short of the top so the tyres
                # show over it); then the tyres: top (holes) and back (stacked).
                t0, t1 = a0 / TYRE_TILE, a1 / TYRE_TILE
                quad((f0.x, f0.y, z0 + lo), (f1.x, f1.y, z1 + lo), (f1.x, f1.y, z1 + WALL_H - 0.04), (f0.x, f0.y, z0 + WALL_H - 0.04), panel)
                quad((f0.x, f0.y, z0 + WALL_H - 0.04), (f1.x, f1.y, z1 + WALL_H - 0.04), (f1.x, f1.y, z1 + WALL_H), (f0.x, f0.y, z0 + WALL_H),
                     MAT.index(tyres_side), ((t0, 0.92), (t1, 0.92), (t1, 1.0), (t0, 1.0)))
                quad((f0.x, f0.y, z0 + WALL_H), (f1.x, f1.y, z1 + WALL_H), (b1.x, b1.y, z1 + WALL_H), (b0.x, b0.y, z0 + WALL_H),
                     MAT.index(tyres_top), ((t0, 1), (t1, 1), (t1, 0), (t0, 0)))
                quad((b0.x, b0.y, z0 + WALL_H), (b1.x, b1.y, z1 + WALL_H), (b1.x, b1.y, z1 + lo), (b0.x, b0.y, z0 + lo),
                     MAT.index(tyres_side), ((t0, 1), (t1, 1), (t1, lo / WALL_H), (t0, lo / WALL_H)))
                # Net: straight up from the wall's back edge, then leaning in over the wall.
                u0, u1 = a0 / 0.5, a1 / 0.5
                top0, top1 = z0 + FENCE_H, z1 + FENCE_H
                quad((n0.x, n0.y, z0 + WALL_H), (n1.x, n1.y, z1 + WALL_H), (n1.x, n1.y, top1 - 0.25), (n0.x, n0.y, top0 - 0.25),
                     MAT.index(net), ((u0, 0), (u1, 0), (u1, (FENCE_H - 0.25 - WALL_H) / 0.5), (u0, (FENCE_H - 0.25 - WALL_H) / 0.5)))
                quad((n0.x, n0.y, top0 - 0.25), (n1.x, n1.y, top1 - 0.25), (l1.x, l1.y, top1), (l0.x, l0.y, top0),
                     MAT.index(net), ((u0, 0), (u1, 0), (u1, 0.7), (u0, 0.7)))
            # Ends of the wall.
            for (f, b_, n, l, z, ar) in (secs[0], secs[-1]):
                quad((f.x, f.y, z - 0.15), (b_.x, b_.y, z - 0.15), (b_.x, b_.y, z + WALL_H), (f.x, f.y, z + WALL_H),
                     MAT.index(tyres_side), ((0, -0.3), (1, -0.3), (1, 1), (0, 1)))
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
    print(f"[barreras] {len(faces)} faces, {posts} posts")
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
