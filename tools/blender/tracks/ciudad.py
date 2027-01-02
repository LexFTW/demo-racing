"""Neighbourhoods for the circuits: streets first, then the buildings along them.

A district is a turned grid of blocks. A block only exists where all of it fits (off the circuit, the stands, the
paddock, the water, the landmarks), a street only where it has a block beside it, so the edge of a district follows
what it meets. Each block has a use (towers on a plaza, perimeter flats round a courtyard, houses with gardens, a
park, a car park) and its buildings stand in line on the pavement, facing their street. Roads between districts (and
out of the map) find their own way over the free ground. Trees standing where the city goes are taken away; the rest
of the wood stays, so there is a clean edge between one and the other.

Used by decorar.py (dress_city); the plan of each circuit is in PLANS.
"""
import heapq
import math
import os
import random
import re

import bpy
from mathutils import Vector
from mathutils.bvhtree import BVHTree

import decorar as d
import track_blend

VEGETATION = re.compile(r"^(tree|plant_|grass|flower|mushroom|cactus|rock_|stone_|log|stump|hedge|sakura|sugi|kusunoki|cedar|live_oak|gum_tree|park_(lime|oak|hornbeam)|canary|cedar|leafs|trunk|wild_|crops?)", re.I)
LANE = 2.6           # one lane, in world units (a car is 1.8 long)
PAVEMENT = 1.5       # width of the pavement round a block
CELL = 2.0           # occupancy raster

CARS = ["coche_rojo", "coche_blanco", "coche_blanco", "coche_gris", "coche_gris", "coche_azul", "coche_amarillo"]
TREES = [("nature", "tree_default", 4.6), ("nature", "tree_oak", 4.2), ("nature", "tree_detailed", 4.4)]
LEAFY = ("tree_default", "tree_oak", "tree_detailed", "gum_tree", "tree_default_dark")  # with a light model (make_casas.py)
PALMS = [("nature", "tree_palmTall", 6.0)]  # (the game redraws it with its own palm: see Greenery.Kinds)


# ---------- Materials and flat meshes ----------

COLOURS = {"calle_asfalto": (0.155, 0.158, 0.168), "calle_acera": (0.42, 0.40, 0.37), "calle_pintura": (0.80, 0.80, 0.77),
           "calle_cesped": (0.20, 0.36, 0.10), "calle_plaza": (0.50, 0.45, 0.39), "calle_arena": (0.52, 0.38, 0.22),
           "calle_camino": (0.36, 0.30, 0.22)}


def material(name):
    mat = bpy.data.materials.get(name)
    if mat is None:
        mat = bpy.data.materials.new(name)
        mat.use_nodes = True
        bsdf = mat.node_tree.nodes.get("Principled BSDF")
        bsdf.inputs["Base Color"].default_value = (*COLOURS[name], 1)
        bsdf.inputs["Roughness"].default_value = 0.95
    return mat


class Sheet:
    """Flat faces laid on the ground, gathered by material into one mesh."""

    def __init__(self, plan):
        self.plan, self.verts, self.faces, self.mats, self.names, self.index = plan, [], [], [], [], {}

    def vert(self, x, y, lift):
        key = (round(x, 3), round(y, 3), lift)
        if key not in self.index:
            self.index[key] = len(self.verts)
            self.verts.append((x, y, max(self.plan.height(x + i, y + j) for i, j in ((0, 0), (0.9, 0), (-0.9, 0), (0, 0.9), (0, -0.9))) + lift))
        return self.index[key]

    def quad(self, a, b, c, e, mat, lift, step=2.0):
        """The quad a b c e (XY corners, counter-clockwise), cut up so that it follows the ground."""
        if mat not in self.names:
            self.names.append(mat)
        k = self.names.index(mat)
        nu = max(1, math.ceil(max(math.dist(a, b), math.dist(e, c)) / step))
        nv = max(1, math.ceil(max(math.dist(b, c), math.dist(a, e)) / step))

        def at(i, j):
            u, v = i / nu, j / nv
            return tuple((a[q] * (1 - u) + b[q] * u) * (1 - v) + (e[q] * (1 - u) + c[q] * u) * v for q in (0, 1))
        if nu * nv > 1:  # on level ground one face does
            z = [self.plan.height(*at(i, j)) for j in range(nv + 1) for i in range(nu + 1)]
            if max(z) - min(z) < 0.02:
                nu = nv = 1
        grid = [[self.vert(*at(i, j), lift) for i in range(nu + 1)] for j in range(nv + 1)]
        for j in range(nv):
            for i in range(nu):
                self.faces.append((grid[j][i], grid[j][i + 1], grid[j + 1][i + 1], grid[j + 1][i]))
                self.mats.append(k)

    def build(self, name, col):
        if not self.faces:
            return None
        old = bpy.data.meshes.get(name)
        if old and not old.users:
            bpy.data.meshes.remove(old)
        mesh = bpy.data.meshes.new(name)
        mesh.from_pydata(self.verts, [], self.faces)
        for n in self.names:
            mesh.materials.append(material(n))
        mesh.polygons.foreach_set("material_index", self.mats)
        mesh.update()
        obj = bpy.data.objects.new(name, mesh)
        col.objects.link(obj)
        return obj


# ---------- The plan of a circuit ----------

class Plan:
    def __init__(self, c, root, rng, drop):
        """`drop`: the generated buildings that the plan replaces (regular expression on their names)."""
        self.c, self.rng = c, rng
        self.root = d.sub(root, "Ciudad")
        self.taken, self.city, self.water, self.roads = {}, set(), set(), set()
        self.counts = {}
        gone = 0
        gen = bpy.data.collections.get(track_blend.GENERADO)
        if drop:
            for o in list(gen.all_objects):
                if o.type == "MESH" and re.match(drop, o.name):
                    bpy.data.objects.remove(o, do_unlink=True)
                    gone += 1
        self.counts["fuera"] = gone
        unclash()
        self.ground = []
        for o in bpy.data.objects:
            if o.type == "MESH" and o.name.split(".")[0] in ("Ground", "Embankments", "Fields") and o.users_collection:
                mw = o.matrix_world
                self.ground.append(BVHTree.FromPolygons([mw @ v.co for v in o.data.vertices], [tuple(p.vertices) for p in o.data.polygons]))
        ground = bpy.data.objects["Ground"]
        corners = [ground.matrix_world @ Vector(q) for q in ground.bound_box]
        self.box = (min(q.x for q in corners), min(q.y for q in corners), max(q.x for q in corners), max(q.y for q in corners))
        self.survey()

    # What is already there.

    def key(self, x, y):
        return int(x // CELL), int(y // CELL)

    def height(self, x, y):
        best = None
        for tree in self.ground:
            hit = tree.ray_cast(Vector((x, y, 900)), Vector((0, 0, -1)))[0]
            if hit is not None and (best is None or hit.z > best):
                best = hit.z
        return best if best is not None else 0.0

    def survey(self):
        lib = bpy.data.collections.get("Biblioteca")
        hidden = {o.name for o in lib.all_objects} if lib else set()
        for o in bpy.data.objects:
            if o.type != "MESH" or o.name in hidden or not o.users_collection or VEGETATION.match(o.name):
                continue
            base = o.name.split(".")[0]
            if base in ("Ground", "Embankments", "Fields"):
                continue
            mw = o.matrix_world
            if base == "Agua":
                for p in o.data.polygons:
                    q = mw @ p.center
                    if self.height(q.x, q.y) < q.z:
                        self.water.add(self.key(q.x, q.y))
                continue
            dims = o.dimensions
            if max(dims.x, dims.y) < 45:
                xs = [mw @ Vector(q) for q in o.bound_box]
                a, b, e = xs[0], xs[4], xs[3]
                nu, nv = (max(1, math.ceil((q - a).length / CELL)) for q in (b, e))
                for i in range(nu + 1):
                    for j in range(nv + 1):
                        q = a + (b - a) * (i / nu) + (e - a) * (j / nv)
                        self.taken[self.key(q.x, q.y)] = o.name
            else:
                for v in o.data.vertices:
                    q = mw @ v.co
                    self.taken[self.key(q.x, q.y)] = o.name

    def free(self, x, y, margin, track, roads=False):
        """Nothing within `margin` of (x, y), and the circuit's centre line at least `track` away."""
        if not (self.box[0] + 4 < x < self.box[2] - 4 and self.box[1] + 4 < y < self.box[3] - 4):
            return False
        if self.c.track_distance(x, y) < track:
            return False
        r = math.ceil(margin / CELL)
        kx, ky = self.key(x, y)
        for i in range(-r, r + 1):
            for j in range(-r, r + 1):
                k = (kx + i, ky + j)
                if k in self.taken or k in self.water or k in self.city and not (roads and k in self.roads):
                    return False
        return True

    def put(self, col, kit, name, x, y, yaw, scale=None, height=None, length=None, reach=1.0, sink=0.25):
        z = min(self.height(x + i * reach, y + j * reach) for i in (-1, 0, 1) for j in (-1, 0, 1))
        return d.put(col, kit, name, Vector((x, y, z)), yaw, height=height, length=length, scale=scale, sink=sink)[0]


FAR_AWAY = 62  # from here on, the light models


def lighter(models):
    """The same kind of buildings with fewer faces, for the blocks that are only background."""
    out = []
    for kit, name, s in models:
        if name == "madrid_block":
            out.append(("casas", "bloque_ladrillo", s))
        elif kit == "city" and name in d.MIDRISE:
            out.append(("city", "low-detail-building-" + "abcdefghijklm"[(ord(name[-1]) - 97) % 13], s * 1.55))
        elif kit == "city" and name == "building-m":
            out.append(("city", "building-skyscraper-a", s))
        else:
            out.append((kit, name, s))
    return out


class District:
    """A turned grid of blocks. `uses(u, v, r)` gives the use of the block at (u, v) blocks from the middle."""

    def __init__(self, plan, name, at, angle, size, block, uses, street=2 * LANE, avenue=2 * LANE + 3.2, every=3, track=26, soil="calle_cesped", trees=TREES, slope=0.2):
        self.plan, self.name, self.at, self.uses, self.trees = plan, name, at, uses, trees
        a = math.radians(angle)
        self.ax, self.ay = (math.cos(a), math.sin(a)), (-math.sin(a), math.cos(a))
        self.angle, self.soil = a, soil
        self.rng = random.Random(name)
        nu, nv = max(1, round(size[0] / (block[0] + street))), max(1, round(size[1] / (block[1] + street)))
        # Block edges along each axis, with an avenue every few streets.
        self.us, self.vs = self.axis(nu, block[0], street, avenue, every), self.axis(nv, block[1], street, avenue, every)
        self.blocks = {}
        for i, (u0, u1) in enumerate(self.us):
            for j, (v0, v1) in enumerate(self.vs):
                if self.fits(u0, v0, u1, v1, track, street, slope):
                    use = uses((i - (nu - 1) / 2), (j - (nv - 1) / 2), self.rng)
                    if use:
                        self.blocks[i, j] = use
        # Nothing on its own: a block with no neighbour is not a neighbourhood.
        for i, j in [k for k in self.blocks if not any((k[0] + x, k[1] + y) in self.blocks for x, y in ((1, 0), (-1, 0), (0, 1), (0, -1)))]:
            del self.blocks[i, j]
        plan.counts[name] = len(self.blocks)
        # Its ground is taken from now on, streets included: the next district keeps off it.
        for i, j in self.blocks:
            (u0, u1), (v0, v1) = self.us[i], self.vs[j]
            self.mark([self.xy(u0 - street, v0 - street), self.xy(u1 + street, v0 - street), self.xy(u1 + street, v1 + street), self.xy(u0 - street, v1 + street)])

    @staticmethod
    def axis(n, block, street, avenue, every):
        edges, at = [], 0.0
        for k in range(n):
            edges.append((at, at + block))
            at += block + (avenue if every and (k + 1) % every == 0 else street)
        mid = (edges[0][0] + edges[-1][1]) / 2
        return [(a - mid, b - mid) for a, b in edges]

    def xy(self, u, v):
        return self.at[0] + self.ax[0] * u + self.ay[0] * v, self.at[1] + self.ax[1] * u + self.ay[1] * v

    def fits(self, u0, v0, u1, v1, track, street, slope=0.2):
        nu, nv = math.ceil((u1 - u0) / 4), math.ceil((v1 - v0) / 4)
        zs = []
        for i in range(nu + 1):
            for j in range(nv + 1):
                x, y = self.xy(u0 + (u1 - u0) * i / nu, v0 + (v1 - v0) * j / nv)
                if not self.plan.free(x, y, street * 0.7, track):
                    return False
                zs.append(self.plan.height(x, y))
        return max(zs) - min(zs) < slope * max(u1 - u0, v1 - v0) + 0.5

    # ---- Streets

    def street_gap(self, edges, k):
        """The street before edge k (k = 0 and len(edges) are the outer ones)."""
        w = 2 * LANE
        if k == 0:
            return edges[0][0] - w, edges[0][0]
        if k == len(edges):
            return edges[-1][1], edges[-1][1] + w
        return edges[k - 1][1], edges[k][0]

    def lay(self, sheet):
        """The asphalt: a street piece beside every block, a crossing where pieces meet, and the paint on them."""
        plan, b = self.plan, self.blocks
        R = lambda u0, v0, u1, v1: [self.xy(u0, v0), self.xy(u1, v0), self.xy(u1, v1), self.xy(u0, v1)]
        nodes, self.nodes = set(), []
        for (i, j) in b:
            for di in (0, 1):
                for dj in (0, 1):
                    nodes.add((i + di, j + dj))
        pieces = {("v", i + q, j) for (i, j) in b for q in (0, 1)} | {("h", i, j + q) for (i, j) in b for q in (0, 1)}
        for kind, i, j in sorted(pieces):
            if kind == "v":                                                      # runs along v, between blocks i-1 and i
                (u0, u1), (v0, v1) = self.street_gap(self.us, i), self.vs[j]
            else:
                (u0, u1), (v0, v1) = self.us[i], self.street_gap(self.vs, j)
            sheet.quad(*R(u0, v0, u1, v1), "calle_asfalto", 0.05)
            self.mark(R(u0, v0, u1, v1))
            wide = (u1 - u0 if kind == "v" else v1 - v0)
            length = (v1 - v0) if kind == "v" else (u1 - u0)
            mid = ((u0 + u1) / 2, (v0 + v1) / 2)

            def bar(s0, s1, w0, w1, mat="calle_pintura", lift=0.075):
                # s: along the street from its start; w: across from its middle.
                if kind == "v":
                    sheet.quad(*R(mid[0] + w0, v0 + s0, mid[0] + w1, v0 + s1), mat, lift, 3)
                else:
                    sheet.quad(*R(u0 + s0, mid[1] + w0, u0 + s1, mid[1] + w1), mat, lift, 3)
            if wide > 2 * LANE + 1:                                              # an avenue: a planted median
                bar(2.2, length - 2.2, -0.8, 0.8, "calle_cesped", 0.11)
                for k in range(1, int(length // 6)):
                    s = k * 6
                    u, v = (mid[0], v0 + s) if kind == "v" else (u0 + s, mid[1])
                    self.tree(u, v, 0.85)
            else:
                s = 2.6
                while s + 1.1 < length - 2.2:
                    bar(s, s + 1.1, -0.06, 0.06)
                    s += 2.6
            # Zebra crossings at both ends.
            n = int((wide - 0.6) / 0.62)
            for s in (0.35, length - 1.35):
                for k in range(n):
                    w = -wide / 2 + 0.45 + k * 0.62
                    if wide > 2 * LANE + 1 and abs(w + 0.16) < 0.9:
                        continue
                    bar(s, s + 1.0, w, w + 0.32)
        for i, j in sorted(nodes):
            (u0, u1), (v0, v1) = self.street_gap(self.us, i), self.street_gap(self.vs, j)
            sheet.quad(*R(u0, v0, u1, v1), "calle_asfalto", 0.05)
            self.mark(R(u0, v0, u1, v1))
            self.nodes.append(self.xy((u0 + u1) / 2, (v0 + v1) / 2))

    def corner(self, i, j):
        """The crossing at the corner before block (i, j)."""
        (u0, u1), (v0, v1) = self.street_gap(self.us, i), self.street_gap(self.vs, j)
        return self.xy((u0 + u1) / 2, (v0 + v1) / 2)

    def mark(self, quad):
        a, b, c, e = quad
        nu, nv = max(1, math.ceil(math.dist(a, b) / 1.2)), max(1, math.ceil(math.dist(b, c) / 1.2))
        for i in range(nu + 1):
            for j in range(nv + 1):
                x = a[0] + (b[0] - a[0]) * i / nu + (e[0] - a[0]) * j / nv
                y = a[1] + (b[1] - a[1]) * i / nu + (e[1] - a[1]) * j / nv
                self.plan.city.add(self.plan.key(x, y))

    # ---- Blocks

    def tree(self, u, v, scale=1.0):
        kit, name, h = self.rng.choice(self.trees)
        x, y = self.xy(u, v)
        if name in LEAFY and self.plan.c.track_distance(x, y) > FAR_AWAY:
            kit, name = "casas", self.rng.choice(("arbol_a", "arbol_b"))
        self.plan.put(self.col_trees, kit, name, x, y, self.rng.uniform(0, 6.28), height=h * scale * self.rng.uniform(0.85, 1.1), reach=0.3, sink=0.05)

    def build(self, sheet):
        plan, rng = self.plan, self.rng
        col = d.sub(plan.root, self.name)
        self.col_trees = d.sub(plan.root, self.name + " arboles")
        self.col_cars = d.sub(plan.root, self.name + " coches")
        self.lay(sheet)
        R = lambda u0, v0, u1, v1: [self.xy(u0, v0), self.xy(u1, v0), self.xy(u1, v1), self.xy(u0, v1)]
        for (i, j), use in sorted(self.blocks.items()):
            x, y = self.xy(sum(self.us[i]) / 2, sum(self.vs[j]) / 2)
            if "models" in use and plan.c.track_distance(x, y) > FAR_AWAY:
                use = dict(use, models=lighter(use["models"]))
            (u0, u1), (v0, v1) = self.us[i], self.vs[j]
            self.mark(R(u0, v0, u1, v1))
            kind = use["kind"]
            inner = {"park": "calle_cesped", "parking": use.get("soil", "calle_asfalto"), "plaza": "calle_plaza", "fans": "calle_plaza", "industry": "calle_asfalto"}.get(kind, self.soil)
            p = PAVEMENT if kind != "houses" else 1.1
            for q in ((u0, v0, u1, v0 + p), (u0, v1 - p, u1, v1), (u0, v0 + p, u0 + p, v1 - p), (u1 - p, v0 + p, u1, v1 - p)):
                sheet.quad(*R(*q), "calle_acera", 0.12)
            sheet.quad(*R(u0 + p, v0 + p, u1 - p, v1 - p), inner, 0.10)
            if kind == "park":
                self.park(sheet, u0 + p, v0 + p, u1 - p, v1 - p)
            elif kind == "parking":
                self.parking(sheet, u0 + p, v0 + p, u1 - p, v1 - p)
            elif kind == "fans":
                self.fans(col, u0 + p, v0 + p, u1 - p, v1 - p)
            elif kind == "plaza":
                self.plaza(col, use, u0 + p, v0 + p, u1 - p, v1 - p)
            else:
                self.perimeter(col, use, u0 + p * 0.9, v0 + p * 0.9, u1 - p * 0.9, v1 - p * 0.9)
            self.kerbside(u0, v0, u1, v1, use)

    def perimeter(self, col, use, u0, v0, u1, v1):
        """Buildings shoulder to shoulder round the block, each facing the street in front of it."""
        models = [(k, n, s, *self.size(k, n, s)) for k, n, s in use["models"]]
        gap, setback = use.get("gap", 0.25), use.get("setback", 0.0)
        u0, v0, u1, v1 = u0 + setback, v0 + setback, u1 - setback, v1 - setback
        deep = max(m[4] for m in models)
        long_u = (u1 - u0) >= (v1 - v0)
        # The long fronts run from corner to corner; the short ones fill what is left between them.
        fronts = []
        for along_u in ((True, False) if long_u else (False, True)):
            first = along_u == long_u
            cut = 0 if first else deep + gap
            if along_u:
                fronts += [(u0 + cut, u1 - cut, v0, "s"), (u0 + cut, u1 - cut, v1, "n")]
            else:
                fronts += [(v0 + cut, v1 - cut, u0, "w"), (v0 + cut, v1 - cut, u1, "e")]
        skip = use.get("sides", 1.0)
        for a, b, edge, side in fronts:
            if b - a < min(m[3] for m in models):
                continue
            row, left = [], b - a
            if (v1 - v0 if side in "ns" else u1 - u0) < 2 * deep + 1 and side in "ne":
                continue                                                         # too thin a block for two rows
            while True:
                fit = [m for m in models if m[3] <= left]
                if not fit:
                    break
                m = self.rng.choice(fit)
                row.append(m)
                left -= m[3] + gap
            spare = (left + gap) / max(1, len(row)) if len(row) else 0
            at = a + spare / 2
            for kit, name, s, w, dep in row:
                mid = at + w / 2
                at += w + gap + spare
                if self.rng.random() > skip:
                    continue
                if side == "s":
                    u, v, face = mid, edge + dep / 2, (0, -1)
                elif side == "n":
                    u, v, face = mid, edge - dep / 2, (0, 1)
                elif side == "w":
                    u, v, face = edge + dep / 2, mid, (-1, 0)
                else:
                    u, v, face = edge - dep / 2, mid, (1, 0)
                self.building(col, kit, name, s, u, v, face, dep)
        if use["kind"] == "industry":
            return
        # The courtyard.
        iu0, iu1, iv0, iv1 = u0 + deep + 1.6, u1 - deep - 1.6, v0 + deep + 1.6, v1 - deep - 1.6
        if iu1 > iu0 and iv1 > iv0:
            for _ in range(int((iu1 - iu0 + 2) * (iv1 - iv0 + 2) / 16) + 1):
                self.tree(self.rng.uniform(iu0, iu1), self.rng.uniform(iv0, iv1), 0.85)

    def size(self, kit, name, s):
        dims = d.size_of(d.model(kit, name)) * s
        return dims.x, dims.y

    def building(self, col, kit, name, s, u, v, face, reach):
        x, y = self.xy(u, v)
        dx, dy = self.ax[0] * face[0] + self.ay[0] * face[1], self.ax[1] * face[0] + self.ay[1] * face[1]
        # The game's own models have walls 2 m below the ground.
        deep = s * 2 - 0.08 if kit not in d.KITS or kit in OWN or kit == "casas" else 0.25
        self.plan.put(col, kit, name, x, y, d.face_yaw(dx, dy), scale=s, reach=reach / 2, sink=deep)
        self.plan.counts["edificios"] = self.plan.counts.get("edificios", 0) + 1

    def plaza(self, col, use, u0, v0, u1, v1):
        """Towers standing free on a paved square, with a row of trees round them."""
        models = [(k, n, s, *self.size(k, n, s)) for k, n, s in use["models"]]
        w, h = u1 - u0, v1 - v0
        n = max(1, int(max(w, h) // 11))
        fit = []
        while not fit:                                                           # as many as stand apart
            fit = [m for m in models if m[3] < max(w, h) / n - 1.5 and m[4] < min(w, h)] or (models if n == 1 else [])
            n -= 0 if fit else 1
        for k in range(n):
            kit, name, s, mw, md = self.rng.choice(fit)
            t = (k + 0.5) / n
            u, v = (u0 + w * t, (v0 + v1) / 2) if w >= h else ((u0 + u1) / 2, v0 + h * t)
            self.building(col, kit, name, s, u, v, self.rng.choice(((0, 1), (0, -1)) if w >= h else ((1, 0), (-1, 0))), md)
        for k in range(1, int(w // 4)):
            for v in (v0 + 0.8, v1 - 0.8):
                self.tree(u0 + k * 4, v, 0.75)

    def fans(self, col, u0, v0, u1, v1):
        """The fan zone: hospitality tents in two rows facing each other across a paved walk, flags along it."""
        tents = [("racing", "tentClosedLong", 2.4), ("racing", "tentLong", 2.4), ("racing", "tentRoofDouble", 3.0), ("racing", "tentClosed", 2.4)]
        for edge, face in ((v0, 1), (v1, -1)):
            u = u0 + 0.5
            while True:
                kit, name, h = self.rng.choice(tents)
                dims = d.size_of(d.model(kit, name))
                w, dep = dims.x * h / dims.z, dims.y * h / dims.z
                if u + w > u1 - 0.5:
                    break
                self.building(col, kit, name, h / dims.z, u + w / 2, edge + face * (dep / 2 + 0.3), (0, face), 0.5)
                u += w + 1.4
        for k in range(1, int((u1 - u0) // 5)):
            x, y = self.xy(u0 + k * 5, (v0 + v1) / 2)
            self.plan.put(col, "racing", self.rng.choice(("flagRed", "flagGreen", "flagTankco")), x, y, self.angle, height=3.0, reach=0.3)

    def park(self, sheet, u0, v0, u1, v1):
        R = lambda a, b, c, e: [self.xy(a, b), self.xy(c, b), self.xy(c, e), self.xy(a, e)]
        mu, mv = (u0 + u1) / 2, (v0 + v1) / 2
        sheet.quad(*R(u0, mv - 0.6, u1, mv + 0.6), "calle_plaza", 0.13)
        sheet.quad(*R(mu - 0.6, v0, mu + 0.6, v1), "calle_plaza", 0.13)
        for _ in range(int((u1 - u0) * (v1 - v0) / 17)):
            u, v = self.rng.uniform(u0 + 1, u1 - 1), self.rng.uniform(v0 + 1, v1 - 1)
            if abs(u - mu) > 1.6 and abs(v - mv) > 1.6:
                self.tree(u, v, 1.05)

    def parking(self, sheet, u0, v0, u1, v1):
        """Rows of bays, two cars deep, with a lane between."""
        R = lambda a, b, c, e: [self.xy(a, b), self.xy(c, b), self.xy(c, e), self.xy(a, e)]
        v = v0 + 0.5
        while v + 4.4 < v1:
            u = u0 + 1.0
            while u < u1 - 1.0:
                sheet.quad(*R(u - 0.05, v, u + 0.05, v + 4.2), "calle_pintura", 0.13, 5)
                if u + 1.4 < u1 - 1:
                    for dv, turn in ((1.05, 0), (3.15, math.pi)):
                        if self.rng.random() < 0.6:
                            self.car(u + 0.7, v + dv, self.angle + math.pi / 2 + turn)
                u += 1.4
            v += 4.2 + 3.4

    def car(self, u, v, heading):
        x, y = self.xy(u, v)
        self.plan.put(self.col_cars, "casas", self.rng.choice(CARS), x, y, heading + math.pi / 2, length=1.75, reach=0.3, sink=-0.08)
        self.plan.counts["coches"] = self.plan.counts.get("coches", 0) + 1

    def kerbside(self, u0, v0, u1, v1, use):
        """Street trees along the pavement and cars parked at the kerb."""
        trees, cars = use.get("trees", 0.8), use.get("cars", 0.16)
        for a, b, f in ((u0, u1, lambda s, o: (s, v0 - o)), (u0, u1, lambda s, o: (s, v1 + o)), (v0, v1, lambda s, o: (u0 - o, s)), (v0, v1, lambda s, o: (u1 + o, s))):
            s = a + 2.6
            horizontal = a == u0 and b == u1 and f(0, 0)[0] == 0
            while s < b - 2.2:
                if self.rng.random() < trees * 0.6:
                    self.tree(*f(s, -0.55), 0.62)
                if self.rng.random() < cars:
                    self.car(*f(s + 2.2, 0.65), self.angle + (0 if horizontal else math.pi / 2) + self.rng.choice((0, math.pi)))
                s += 4.4


# ---------- Roads ----------

def route(plan, a, b, track=15.0, cell=4.0, margin=3.0):
    """The cheapest way from a to b over free ground (A* on a coarse grid), rounded."""
    K = lambda p: (round(p[0] / cell), round(p[1] / cell))
    start, goal = K(a), K(b)
    cache = {}

    def cost(k):
        if k not in cache:
            x, y = k[0] * cell, k[1] * cell
            if not (plan.box[0] < x < plan.box[2] and plan.box[1] < y < plan.box[3]):
                cache[k] = None
            elif min(math.dist((x, y), a), math.dist((x, y), b)) < 9:
                cache[k] = 1.0
            elif plan.key(x, y) in plan.roads:
                cache[k] = 0.25
            elif not plan.free(x, y, margin, track, True) and not (plan.box[0] + 4 > x or plan.box[2] - 4 < x or plan.box[1] + 4 > y or plan.box[3] - 4 < y):
                cache[k] = None
            else:
                cache[k] = 1.0 + max(0, 30 - plan.c.track_distance(x, y)) * 0.04
        return cache[k]
    best, came, heap = {(start, (0, 0)): 0}, {}, [(0, start, (0, 0))]
    end = None
    while heap:
        _, k, way = heapq.heappop(heap)
        if k == goal:
            end = (k, way)
            break
        for dx, dy in ((1, 0), (-1, 0), (0, 1), (0, -1), (1, 1), (1, -1), (-1, 1), (-1, -1)):
            n = (k[0] + dx, k[1] + dy)
            w = cost(n)
            if w is None:
                continue
            slope = abs(plan.height(n[0] * cell, n[1] * cell) - plan.height(k[0] * cell, k[1] * cell)) / cell
            g = best[k, way] + math.hypot(dx, dy) * (w + slope * 6) + (0 if way in ((dx, dy), (0, 0)) else 0.9)
            if g < best.get((n, (dx, dy)), 1e9):
                best[n, (dx, dy)] = g
                came[n, (dx, dy)] = (k, way)
                heapq.heappush(heap, (g + math.dist(n, goal), n, (dx, dy)))
    if end is None:
        print(f"[ciudad] sin camino de {a} a {b}")
        return None
    path = []
    while end in came:
        path.append((end[0][0] * cell, end[0][1] * cell))
        end = came[end]
    path = [a] + path[::-1][1:-1] + [b]
    # Where it comes to a road that is already there it joins it.
    on = [plan.key(*p) in plan.roads for p in path]
    first = next((i for i in range(1, len(path)) if on[i]), None)
    if first is not None and not on[0]:
        path = path[:first + 1]
    elif first is not None and not on[-1]:
        path = path[max(i for i in range(len(path)) if on[i]):]
    elif first is not None:
        return None
    if len(path) < 3:
        return path
    path = [path[0]] + [p for p in path[1:-1]][::2] + [path[-1]]
    for _ in range(3):
        path = [path[0]] + [q for p, n in zip(path, path[1:]) for q in ((p[0] * .75 + n[0] * .25, p[1] * .75 + n[1] * .25), (p[0] * .25 + n[0] * .75, p[1] * .25 + n[1] * .75))] + [path[-1]]
    return path


def road(plan, sheet, path, width=2 * LANE, mat="calle_asfalto", paint=True):
    if not path:
        return
    pts, run = [path[0]], 0
    for p, n in zip(path, path[1:]):                                             # every 1.5 units
        L = math.dist(p, n)
        while run + 1.5 <= L:
            run += 1.5
            pts.append((p[0] + (n[0] - p[0]) * run / L, p[1] + (n[1] - p[1]) * run / L))
        run -= L
    side = []
    for i in range(len(pts)):
        a, b = pts[max(0, i - 1)], pts[min(len(pts) - 1, i + 1)]
        L = math.dist(a, b) or 1
        side.append((-(b[1] - a[1]) / L, (b[0] - a[0]) / L))
    at = lambda i, w: (pts[i][0] + side[i][0] * w, pts[i][1] + side[i][1] * w)
    h = width / 2
    for i in range(len(pts) - 1):
        for w0, w1 in ((-h, 0), (0, h)):
            sheet.quad(at(i, w1), at(i, w0), at(i + 1, w0), at(i + 1, w1), mat, 0.04, 9)
        if paint:
            if i % 2 == 0:
                sheet.quad(at(i, 0.06), at(i, -0.06), at(i + 1, -0.06), at(i + 1, 0.06), "calle_pintura", 0.065, 9)
            for w in (-h + 0.25, h - 0.25):
                sheet.quad(at(i, w + 0.05), at(i, w - 0.05), at(i + 1, w - 0.05), at(i + 1, w + 0.05), "calle_pintura", 0.065, 9)
        for w in (-h, -h / 2, 0, h / 2, h):
            plan.city.add(plan.key(*at(i, w)))
            plan.roads.add(plan.key(*at(i, w)))


def apron(plan, sheet, pattern, grow=3.2, mat="calle_asfalto"):
    """Paving under and round the buildings whose name matches (a fairground, an industrial estate)."""
    for o in list(bpy.data.objects):
        if o.type == "MESH" and o.users_collection and re.match(pattern, o.name):
            q = [o.matrix_world @ Vector(o.bound_box[k]) for k in (0, 4, 7, 3)]
            mid = sum(q, Vector()) / 4
            ex, ey = (q[1] - q[0]), (q[3] - q[0])
            gx, gy = ex.normalized() * (ex.length / 2 + grow), ey.normalized() * (ey.length / 2 + grow)
            c = [mid - gx - gy, mid + gx - gy, mid + gx + gy, mid - gx + gy]
            if (c[1] - c[0]).cross(c[2] - c[0]).z < 0:
                c.reverse()
            c = [(v.x, v.y) for v in c]
            if min(plan.c.track_distance(*v) for v in c) < 11:
                continue
            sheet.quad(*c, mat, 0.045, 3)
            for i in range(25):
                for j in range(25):
                    x = c[0][0] + (c[1][0] - c[0][0]) * i / 24 + (c[3][0] - c[0][0]) * j / 24
                    y = c[0][1] + (c[1][1] - c[0][1]) * i / 24 + (c[3][1] - c[0][1]) * j / 24
                    plan.city.add(plan.key(x, y))
                    plan.roads.add(plan.key(x, y))


def clear_trees(plan, keep=0.9):
    """Takes away the plants standing where the city now is."""
    n = 0
    gen = bpy.data.collections.get(track_blend.GENERADO)
    for o in list(gen.all_objects):
        if o.type != "MESH" or not VEGETATION.match(o.name):
            continue
        p = o.matrix_world.translation
        r = min(1.4, max(o.dimensions.x, o.dimensions.y) * 0.35)
        if any(plan.key(p.x + dx, p.y + dy) in plan.city for dx, dy in ((0, 0), (r, 0), (-r, 0), (0, r), (0, -r))):
            bpy.data.objects.remove(o, do_unlink=True)
            n += 1
    plan.counts["arboles fuera"] = n


# ---------- Uses ----------

CITY = d.CITY_SCALE
MID = [("city", n, CITY) for n in d.MIDRISE if n[-1] not in "jkn"]  # (those have too many faces to repeat)
TOWER = [("city", n, CITY) for n in d.TOWERS]
LOW = [("city", n, CITY) for n in d.FAR]
OWN = set()  # the kits that are the game's own models (assets/props)


def prop(path, name, scale):
    """A model of the game's own (assets/props) as if it were a kit piece."""
    d.KITS.setdefault(path, os.path.join(d.REPO, "assets", "props", path))
    OWN.add(path)
    return (path, name, scale)


def madring(plan, sheet):
    flats = [prop("madring", "madrid_block", 0.38)]

    def homes(u, v, r):
        if (round(u * 2) + 2 * round(v * 2)) % 7 == 0:
            return {"kind": "park"}
        return {"kind": "flats", "models": flats, "gap": 0.7}

    def business(u, v, r):
        k = math.hypot(u, v)
        if k < 1.5:
            return {"kind": "plaza", "models": TOWER, "trees": 0.3}
        if r.random() < 0.16:
            return {"kind": "parking"} if r.random() < 0.5 else {"kind": "park"}
        return {"kind": "offices", "models": MID + TOWER[:1]}
    districts = [
        District(plan, "Zona de aficionados", (112, -273), 9.5, (110, 9), (20, 9), lambda u, v, r: {"kind": "parking" if abs(u) > 1.6 else "fans", "trees": 0.3, "cars": 0},
                 track=14, every=0, street=4.2),
        District(plan, "Hortaleza", (-36, -184), 92, (150, 150), (30, 30.5), homes),
        District(plan, "Valdebebas", (70, 62), 38, (150, 130), (30, 30.5), homes),
        District(plan, "Canillas", (-40, -335), 80, (110, 110), (30, 30.5), homes),
        District(plan, "Campo de las Naciones", (200, 14), 84, (170, 140), (25, 22), business, track=30),
        District(plan, "Aparcamiento IFEMA", (205, -232), 80, (60, 50), (20, 18), lambda u, v, r: {"kind": "parking", "cars": 0}, every=0),
    ]
    apron(plan, sheet, "ifema_hall")
    return districts, [("Hortaleza", "Zona de aficionados"), ("Zona de aficionados", "Aparcamiento IFEMA"), ("Aparcamiento IFEMA", "Campo de las Naciones"),
        ("Hortaleza", "Valdebebas"), ("Valdebebas", "Campo de las Naciones"), ("Canillas", "Hortaleza"), ("Canillas", "Zona de aficionados"),
        ("Hortaleza", "W"), ("Valdebebas", "N"), ("Campo de las Naciones", "E"), ("Canillas", "S"), ("Aparcamiento IFEMA", "E")]


d.KITS["casas"] = os.path.join(d.HERE, "modelos")
HOUSES = [("casas", "casa_" + k, 0.38) for k in ("cream", "narrow", "ochre", "peach", "pink", "salmon", "stone", "white", "yellow")]
PARKING = {"kind": "parking", "trees": 0.3, "cars": 0}


def parks(every, use, park=None):
    """`use` everywhere, with a park (or `park`) every few blocks, never two in a row."""
    return lambda u, v, r: (park or {"kind": "park"}) if (round(u * 2) + 2 * round(v * 2)) % every == 0 else use


def downtown(towers, middle, core=1.5, rest=0.1):
    """Towers on squares in the middle, the rest lower round them, a park or a car park here and there."""
    def uses(u, v, r):
        k, x = math.hypot(u, v), r.random()
        if k < core:
            return {"kind": "plaza", "models": towers, "trees": 0.3}
        return {"kind": "parking"} if x < rest * 0.5 else {"kind": "park"} if x < rest else {"kind": "offices", "models": middle}
    return uses


def melbourne(plan, sheet):
    terraces = {"kind": "terraces", "models": [prop("melbourne", "terrace_row", 0.38)], "gap": 0.15, "trees": 0.9}
    cbd = [prop("melbourne", "cbd_tower_" + k, 0.38) for k in "abcd"]
    gums = TREES + [("melbourne", "gum_tree", 4.8)]
    prop("melbourne", "gum_tree", 0.38)
    suburb, strip = parks(7, terraces), {"kind": "offices", "models": MID + [cbd[1]], "trees": 0.7}

    def city(u, v, r):
        if abs(u) < 0.6 and abs(v) < 0.6:
            return {"kind": "plaza", "models": [prop("melbourne", "eureka_tower", 0.38)], "trees": 0.4}
        return downtown(cbd, MID + TOWER[:1], 2.1)(u, v, r)
    return [
        District(plan, "Middle Park", (10, -232), -47, (230, 100), (29, 15), suburb, track=30, trees=gums),
        District(plan, "Albert Park", (-22, -78), 62, (150, 110), (29, 15), suburb, track=30, trees=gums),
        District(plan, "South Melbourne", (48, 38), 20, (150, 70), (29, 15), suburb, track=32, trees=gums),
        District(plan, "CBD", (168, 86), 8, (190, 110), (27, 25), city, track=45, trees=gums),
        District(plan, "St Kilda Road", (212, -112), -66, (270, 70), (27, 25), parks(9, strip), track=32, trees=gums),
    ], [("Middle Park", "Albert Park"), ("Albert Park", "South Melbourne"), ("South Melbourne", "CBD"), ("CBD", "St Kilda Road"), ("St Kilda Road", "Middle Park"),
        ("Albert Park", "W"), ("CBD", "E"), ("Middle Park", "S"), ("St Kilda Road", "E")]


def yasmarina(plan, sheet):
    hotels = {"kind": "offices", "models": MID + TOWER[:1], "trees": 0.9}
    arid = dict(soil="calle_arena", trees=PALMS)
    return [
        District(plan, "Yas Bay", (-22, -118), 72, (210, 78), (26, 22), parks(6, hotels, {"kind": "plaza", "models": TOWER}), track=28, **arid),
        District(plan, "Downtown", (-8, -285), 0, (150, 110), (26, 24), downtown(TOWER, MID, 1.8), track=30, **arid),
        District(plan, "Yas Mall", (152, -62), 80, (150, 90), (26, 22), parks(5, hotels, {"kind": "parking"}), track=28, **arid),
        District(plan, "Ferrari World", (165, 70), 67, (90, 60), (22, 18), lambda u, v, r: PARKING, track=28, every=0, **arid),
    ], [("Yas Bay", "Downtown"), ("Yas Bay", "Ferrari World"), ("Ferrari World", "Yas Mall"), ("Yas Bay", "W"), ("Downtown", "S"), ("Ferrari World", "E"), ("Downtown", "W")]


def qiddiya(plan, sheet):
    # Nothing under the rollercoaster: its rail keeps its place on the ground.
    rail = bpy.data.objects.get("MontanaRusa")
    for v in (list(rail.data.vertices)[::20] if rail else ()):
        w = rail.matrix_world @ v.co
        plan.taken[plan.key(w.x, w.y)] = rail.name
    strip = {"kind": "offices", "models": MID + TOWER[:3], "trees": 0.9}
    arid = dict(soil="calle_arena", trees=PALMS)
    return [
        District(plan, "Distrito de ocio", (122, -38), 0, (54, 20), (22, 18), lambda u, v, r: strip, track=18, slope=0.35, **arid),
        District(plan, "Bulevar norte", (212, 12), 0, (190, 48), (22, 20), parks(5, strip, {"kind": "plaza", "models": TOWER}), track=18, slope=0.35, **arid),
        District(plan, "Bulevar este", (288, -52), 90, (150, 42), (22, 20), parks(5, strip, {"kind": "plaza", "models": TOWER}), track=18, slope=0.35, **arid),
        District(plan, "Aparcamiento sur", (120, -214), 6, (130, 44), (24, 17), lambda u, v, r: PARKING, track=22, every=0, **arid),
        District(plan, "Aparcamiento oeste", (20, -185), -60, (80, 40), (24, 17), lambda u, v, r: PARKING, track=22, every=0, **arid),
    ], [("Distrito de ocio", "Bulevar norte"), ("Bulevar norte", "Bulevar este"), ("Aparcamiento oeste", "Aparcamiento sur"), ("Aparcamiento sur", "Bulevar este"), ("Aparcamiento oeste", "Distrito de ocio"),
        ("Aparcamiento oeste", "W"), ("Aparcamiento sur", "S")]


def brasil(plan, sheet):
    row = {"kind": "flats", "models": HOUSES, "gap": 0.2, "trees": 0.45, "cars": 0.12}
    towers = {"kind": "offices", "models": HOUSES + MID + TOWER[:1], "trees": 0.5}
    return [
        District(plan, "Interlagos", (-62, -105), 82, (260, 90), (25, 21), parks(9, row), track=32),
        District(plan, "Cidade Dutra", (70, -292), -4, (230, 84), (25, 21), parks(8, row), track=32),
        District(plan, "Jardim Satelite", (212, -125), 76, (250, 100), (25, 21), parks(9, row), track=32),
        District(plan, "Santo Amaro", (72, 46), 3, (230, 90), (25, 24), downtown(TOWER, [m for m in towers["models"]], 1.2), track=32),
    ], [("Interlagos", "Cidade Dutra"), ("Cidade Dutra", "Jardim Satelite"), ("Jardim Satelite", "Santo Amaro"), ("Santo Amaro", "Interlagos"),
        ("Interlagos", "W"), ("Cidade Dutra", "S"), ("Jardim Satelite", "E"), ("Santo Amaro", "N")]


def barcelona(plan, sheet):
    town = {"kind": "flats", "models": HOUSES, "gap": 0.15, "trees": 0.6}
    works = {"kind": "industry", "models": [prop("barcelona", "nave", 0.38)], "gap": 2.5, "trees": 0.3, "cars": 0.1}

    def old_town(u, v, r):
        return {"kind": "plaza", "models": HOUSES[:3], "trees": 0.8} if abs(u) < 0.6 and abs(v) < 0.6 else parks(9, town)(u, v, r)
    return [
        District(plan, "Aparcamiento", (160, -92), 61, (150, 20), (26, 18), lambda u, v, r: PARKING, track=24, every=0),
        District(plan, "Montmelo", (236, -140), -6, (140, 150), (25, 21), old_town, track=30),
        District(plan, "Parets", (40, -262), 5, (170, 84), (25, 21), old_town, track=34),
        District(plan, "Poligono industrial", (-84, -66), 8, (130, 120), (42, 29), lambda u, v, r: works, every=0, track=34),
    ], [("Aparcamiento", "Montmelo"), ("Montmelo", "Parets"), ("Parets", "Poligono industrial"), ("Poligono industrial", "W"), ("Montmelo", "E"), ("Aparcamiento", "N"),
        ("Poligono industrial", (28, 8)), ((28, 8), (143, 60), 1), ((143, 60), (244, 86), 1)]


def austria(plan, sheet):
    village = {"kind": "houses", "models": [prop("austria", "styrian_house", 0.38)], "gap": 2.4, "setback": 1.0, "trees": 0.5, "cars": 0.08}
    farm = {"kind": "houses", "models": [prop("austria", "styrian_barn", 0.38), prop("austria", "styrian_house", 0.38)], "gap": 3.0, "setback": 0.8, "trees": 0.4, "cars": 0}
    firs = [("nature", "tree_pineDefaultA", 5.0), ("nature", "tree_default_dark", 4.4)]

    def uses(u, v, r):
        return farm if abs(u) > 1.6 else parks(8, village)(u, v, r)
    k = dict(street=4.4, avenue=5.6, every=0, trees=firs)
    return [
        District(plan, "Spielberg", (92, -196), 12, (150, 76), (24, 19), uses, track=32, **k),
        District(plan, "Zeltweg", (236, -28), 62, (110, 62), (24, 19), uses, track=34, **k),
        District(plan, "Aparcamiento", (0, -130), 75, (60, 40), (24, 17), lambda u, v, r: PARKING, track=26, **k),
    ], [("Spielberg", "Zeltweg"), ("Spielberg", "Aparcamiento"), ("Zeltweg", "E"), ("Spielberg", "S"), ("Aparcamiento", "W"), ("Zeltweg", (172, -40))]


def spa(plan, sheet):
    village = {"kind": "houses", "models": [prop("spa", "ardennes_house", 0.38)], "gap": 1.6, "setback": 0.8, "trees": 0.5, "cars": 0.08}
    farm = {"kind": "houses", "models": [prop("spa", "ardennes_barn", 0.38), prop("spa", "ardennes_house", 0.38)], "gap": 3.0, "setback": 0.8, "trees": 0.4, "cars": 0}
    firs = [("nature", "tree_pineDefaultA", 5.0), ("nature", "tree_default_dark", 4.4)]

    def uses(u, v, r):
        return farm if abs(u) > 1.6 else parks(8, village)(u, v, r)
    k = dict(street=4.4, avenue=5.6, every=0, trees=firs)
    return [
        District(plan, "Francorchamps", (20, 22), 10, (130, 70), (24, 19), uses, track=32, **k),
        District(plan, "Stavelot", (-50, -282), 82, (120, 84), (24, 19), uses, track=34, **k),
        District(plan, "Aparcamiento", (30, -84), 116, (80, 40), (24, 17), lambda u, v, r: PARKING, track=26, **k),
        District(plan, "Malmedy", (238, -218), 78, (110, 62), (24, 19), uses, track=34, **k),
    ], [("Francorchamps", "Aparcamiento"), ("Aparcamiento", "Stavelot"), ("Francorchamps", "Malmedy"), ("Francorchamps", "N"), ("Stavelot", "S"), ("Malmedy", "E"), ("Stavelot", "Malmedy")]


def suzuka(plan, sheet):
    prop("suzuka", "sakura", 0.38)
    homes = [("casas", "casa_jp_" + k, 0.38) for k in "abc"]
    village = {"kind": "houses", "models": homes, "gap": 1.3, "setback": 0.7, "trees": 0.5, "cars": 0.1}
    k = dict(street=4.4, avenue=5.6, every=0, trees=[("suzuka", "sakura", 3.6), ("nature", "tree_default", 4.2)])
    return [
        District(plan, "Parque de atracciones", (292, -42), 51, (90, 56), (24, 19), lambda u, v, r: {"kind": "fans"} if abs(v) < 0.6 and abs(u) < 1.1 else PARKING, track=26, **k),
        District(plan, "Ino", (192, -190), 4, (170, 62), (24, 18), parks(8, village), track=32, **k),
        District(plan, "Shiroko", (128, 20), 4, (170, 62), (24, 18), parks(8, village), track=34, **k),
    ], [("Parque de atracciones", "Ino"), ("Parque de atracciones", "Shiroko"), ("Ino", "S"), ("Shiroko", "N"), ("Parque de atracciones", "E"), ("Ino", "W")]


def monza(plan, sheet):
    town = {"kind": "flats", "models": HOUSES, "gap": 0.15, "trees": 0.6}
    return [
        District(plan, "Aparcamiento", (-26, -140), 86, (170, 40), (26, 17), lambda u, v, r: PARKING, track=26, every=0),
        District(plan, "Vedano", (-92, -205), 88, (210, 84), (25, 21), parks(8, town), track=40),
        District(plan, "Villasanta", (262, -120), 84, (230, 60), (25, 21), parks(8, town), track=40),
    ], [("Aparcamiento", "Vedano"), ("Vedano", "W"), ("Villasanta", "E"), ("Vedano", "N"), ("Villasanta", "N"), ((-2, -262), "Vedano", 1), ((84, 10), "Villasanta", 1), ((12, -338), "Vedano", 1)]


def austin(plan, sheet):
    return [
        District(plan, "Aparcamiento general", (18, -182), -38, (150, 44), (27, 18), lambda u, v, r: PARKING, track=26, every=0),
        District(plan, "Aparcamiento norte", (70, 12), 24, (100, 42), (27, 18), lambda u, v, r: PARKING, track=26, every=0),
    ], [("Aparcamiento general", "S"), ("Aparcamiento general", "W"), ("Aparcamiento norte", "N"), ("Aparcamiento general", "E"),
        ((208, -120), (236, -136), 1), ((236, -136), (240, -172), 1), ((178, -178), "E", 1), ((266, -132), "E", 1), ((12, 24), "W", 1)]


def silverstone(plan, sheet):
    village = {"kind": "houses", "models": [prop("spa", "ardennes_house", 0.38)], "gap": 1.2, "setback": 0.8, "trees": 0.5, "cars": 0.1}
    k = dict(street=4.4, avenue=5.6, every=0)
    districts = [
        District(plan, "Aparcamiento", (-18, -178), 52, (90, 40), (26, 17), lambda u, v, r: PARKING, track=26, **k),
        District(plan, "Silverstone", (-92, -250), 12, (110, 100), (24, 19), parks(8, village), track=34, **k),
    ]
    apron(plan, sheet, "hangar", 2.4)
    return districts, [("Aparcamiento", "Silverstone"), ("Silverstone", "W"), ("Silverstone", "S")]


def bahrain(plan, sheet):
    k = dict(every=0, soil="calle_arena", trees=PALMS)
    return [
        District(plan, "Aparcamiento oeste", (-52, -92), 90, (150, 44), (27, 18), lambda u, v, r: PARKING, track=26, **k),
        District(plan, "Aparcamiento este", (156, -128), 64, (80, 40), (27, 18), lambda u, v, r: PARKING, track=26, slope=0.35, **k),
    ], [("Aparcamiento oeste", "W"), ("Aparcamiento oeste", "N"), ("Aparcamiento oeste", "Aparcamiento este"), ("Aparcamiento este", "E")]


# What makes each circuit's surroundings, and the buildings of before that it takes the place of.
PLANS = {
    "madring-circuit": (madring, r"(building-|low-detail-|madrid_block)"),
    "melbourne-circuit": (melbourne, r"(building-|low-detail-|terrace_row|cbd_|eureka)"),
    "yasmarina-circuit": (yasmarina, r"(building-|low-detail-)"),
    "qiddiya-circuit": (qiddiya, r"(building-|low-detail-)"),
    "brasil-circuit": (brasil, None),
    "barcelona-circuit": (barcelona, r"(building_|nave|masia_Masia6$)"),
    "austria-circuit": (austria, r"styrian_"),
    "spa-circuit": (spa, r"ardennes_"),
    "suzuka-circuit": (suzuka, None),
    "monza-circuit": (monza, None),
    "austin-circuit": (austin, None),
    "silverstone-circuit": (silverstone, None),
    "bahrain-circuit": (bahrain, None),
}


def unclash():
    """Of two generated buildings that run into each other, one goes."""
    import choques
    while True:
        bad = choques.check(drop_only=True)
        if not bad:
            return
        bpy.data.objects.remove(bpy.data.objects[bad[0][1]], do_unlink=True)


def shadeless(plan):
    """What stands far from the track gets a mesh of its own, "..._lejos", that the game draws without a shadow: nobody
    sees it from there, and each shadow cascade would draw the whole neighbourhood again."""
    far = {}
    for o in plan.root.all_objects:
        if o.type == "MESH" and plan.c.track_distance(o.matrix_world.translation.x, o.matrix_world.translation.y) > FAR_AWAY:
            if o.data.name not in far:
                mesh = far[o.data.name] = o.data.copy()
                mesh.name = o.data.name + "_lejos"
            o.data = far[o.data.name]


def build(c, root, rng, track_id):
    make, drop = PLANS[track_id]
    plan = Plan(c, root, rng, drop)
    sheet = Sheet(plan)
    districts, roads = make(plan, sheet)
    names = {q.name: q for q in districts if q.blocks}
    roads = [w for w in roads if all(not isinstance(e, str) or e in names or len(e) == 1 for e in w[:2])]
    for q in districts:
        q.build(sheet)
    def spot(end, towards):
        if isinstance(end, str) and end in names:
            return min(names[end].nodes or [names[end].at], key=lambda p: math.dist(p, towards))
        if isinstance(end, str):
            x0, y0, x1, y1 = plan.box
            return {"W": (x0 + 1, towards[1]), "E": (x1 - 1, towards[1]), "N": (towards[0], y1 - 1), "S": (towards[0], y0 + 1)}[end]
        return end
    # A district cut in two by something stays joined by a road.
    for q in districts:
        left, parts = set(q.blocks), []
        while left:
            part, todo = set(), [left.pop()]
            while todo:
                i, j = todo.pop()
                part.add((i, j))
                for n in ((i + 1, j), (i - 1, j), (i, j + 1), (i, j - 1)):
                    if n in left:
                        left.discard(n)
                        todo.append(n)
            parts.append([q.corner(i + x, j + y) for i, j in part for x in (0, 1) for y in (0, 1)])
        for a, b in zip(parts, parts[1:]):
            pa, pb = min(((x, y) for x in a for y in b), key=lambda w: math.dist(*w))
            road(plan, sheet, route(plan, pa, pb))
    mid = lambda e: names[e].at if isinstance(e, str) and e in names else None if isinstance(e, str) else e
    for a, b, *kind in roads:
        pa = spot(a, mid(b) or spot(b, mid(a)))
        pb = spot(b, pa)
        if kind:                                                                 # a farm track
            road(plan, sheet, route(plan, pa, pb, margin=2.0), LANE * 1.1, "calle_camino", False)
        else:
            road(plan, sheet, route(plan, pa, pb))
    clear_trees(plan)
    bpy.context.view_layer.update()
    shadeless(plan)
    # "Fields...": the game takes it for ground (no shadow under it, things can stand on it).
    sheet.build("FieldsCalles", plan.root)
    print("[ciudad]", track_id, plan.counts, "caras", len(sheet.faces))
    return plan.counts
