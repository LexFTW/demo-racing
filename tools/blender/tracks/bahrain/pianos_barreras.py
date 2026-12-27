"""Bahrain's own barriers: a painted wall with stacks of black tyres and a catch fence behind it, in one continuous
piece along the barrier line the game generates.

  python3 pianos_barreras.py        (bpy module; or blender -b tools/blender/tracks/bahrain-circuit.blend -P ...)

Works on tools/blender/tracks/bahrain-circuit.blend. The generated tyre walls (Generado/Barreras) give the line, bay by
bay, and are removed; the new ones go in Decorado/Barreras nuevas, so they stay if Generado is rebuilt: after
"track_blend.py regenerar" run this again (it takes the line from the new Generado). The line is kept in
bahrain-circuit.barreras.json for when the generated ones are already gone.
(Up to December 2026 it also made the kerbs; the game's own now go round every corner properly.)
"""
import json
import math
import os
import sys

import bpy
import bmesh
from mathutils import Vector

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.dirname(HERE))
import track_blend  # noqa: E402

TRACK = "bahrain-circuit"
LINES = os.path.join(HERE, f"{TRACK}.barreras.json")

WALL_H, WALL_T = 0.45, 0.5  # painted wall in front, two rows of black tyre stacks behind it
WALL_D = 0.16               # thickness of the painted wall (the rest of WALL_T is tyres)
FENCE_GAP = 0.2             # fence this far behind WALL_T, clear of the back row of stacks
PANEL = 1.6          # length of a red or a white panel on the wall
FENCE_H, FENCE_LEAN = 1.55, 0.25
POST_EVERY = 2.6


# ---------- Barriers ----------

def take_out_barriers():
    """The runs of the generated tyre walls: for each, its points in order (height included) and the direction of the
    track at each. They and their fences are removed."""
    gen = bpy.data.collections.get("Barreras")
    objs = list(gen.all_objects) if gen else []
    bays = []
    for o in objs:
        if o.type != "MESH" or "TyreWall" not in o.name:
            continue
        xs = [v.co.x for v in o.data.vertices]
        ys = [v.co.y for v in o.data.vertices]
        if max(xs) - min(xs) < 1e-3:
            continue
        mw = o.matrix_world
        front = (mw.to_3x3() @ Vector((0, -1, 0))).normalized()
        bays.append((mw @ Vector((min(xs), min(ys) + 0.4, 0)), mw @ Vector((max(xs), min(ys) + 0.4, 0)), front, mw))
    for o in objs:
        bpy.data.objects.remove(o, do_unlink=True)
    # Bays laid end to end share their ends.
    left = list(range(len(bays)))
    runs = []

    def end(k, e):
        return bays[k][e]

    while left:
        chain = [(left.pop(), False)]
        for forward in (True, False):
            while True:
                k, turned = chain[-1] if forward else chain[0]
                tip = end(k, 0 if turned == forward else 1)
                best = min(((min((end(q, e) - tip).length, 9), q, e) for q in left for e in (0, 1)), default=None)
                if best is None or best[0] > 0.6 or bays[best[1]][2].dot(bays[k][2]) < 0:
                    break
                left.remove(best[1])
                if forward:
                    chain.append((best[1], best[2] == 1))
                else:
                    chain.insert(0, (best[1], best[2] == 0))
        pts = []
        for n, (k, turned) in enumerate(chain):
            a, b = (end(k, 1), end(k, 0)) if turned else (end(k, 0), end(k, 1))
            if n == 0:
                pts.append([a, bays[k][2]])
            else:
                pts[-1] = [(pts[-1][0] + a) / 2, (pts[-1][1] + bays[k][2]).normalized()]
            pts.append([b, bays[k][2]])
        if len(pts) > 2:
            runs.append([[list(p), list(f)] for p, f in pts])
    print(f"[barreras] {len(runs)} runs from {len(objs)} generated pieces")
    return runs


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


def place_stacks(secs, col, meshes):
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
            z = secs[seg][4] + (secs[seg + 1][4] - secs[seg][4]) * t
            o = bpy.data.objects.new("TyreStack", meshes[(k + row) % 2])
            o.location = (p.x, p.y, z)
            o.rotation_euler = (0, 0, yaw + (k % 3) * 0.4)   # stacks never quite line up
            col.objects.link(o)
            placed += 1
            k += 1
            s += TYRE_D
    return placed


def build_barriers(runs, col):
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
    for run in runs:
        pts = [Vector(p) for p, _ in run]
        fronts = [Vector((f[0], f[1], 0)).normalized() for _, f in run]
        # Sections four to a bay, on a curve through the bays' ends.
        secs = []
        arc = 0.0
        last = None
        for k in range(len(pts) - 1):
            p0, p1, p2, p3 = pts[max(0, k - 1)], pts[k], pts[k + 1], pts[min(len(pts) - 1, k + 2)]
            for n in range(5 if k == len(pts) - 2 else 4):
                t = n / 4
                mid = 0.5 * (2 * p1 + (p2 - p0) * t + (2 * p0 - 5 * p1 + 4 * p2 - p3) * t * t + (3 * p1 - p0 - 3 * p2 + p3) * t ** 3)
                out = -fronts[k].lerp(fronts[k + 1], t).normalized()
                z = mid.z
                mid = Vector((mid.x, mid.y, 0))
                if last is not None:
                    arc += (mid - last).length
                last = mid
                secs.append((mid, mid + out * WALL_T, mid + out * (WALL_T + FENCE_GAP), mid + out * (WALL_T + FENCE_GAP - FENCE_LEAN), z, arc))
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
        stacks += place_stacks(secs, col, stack_meshes)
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
    barriers = track_blend.collection("Barreras nuevas", track_blend.collection(track_blend.DECORADO))
    for o in list(barriers.objects):
        bpy.data.objects.remove(o, do_unlink=True)
    runs = take_out_barriers()
    if runs:
        json.dump(runs, open(LINES, "w"))
    elif os.path.exists(LINES):
        runs = json.load(open(LINES))
    build_barriers(runs, barriers)
    track_blend.save(TRACK)


if __name__ == "__main__":
    main()
