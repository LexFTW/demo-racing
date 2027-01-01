"""Dresses a circuit's .blend with Kenney models in the Decorado collection.

  blender -b tools/blender/tracks/<id>.blend -P tools/blender/tracks/decorar.py -- <id>

Runs again from scratch each time: it empties Decorado/Kenney (only that sub-collection, so anything you place
by hand elsewhere in Decorado stays) and places everything again with the same seed. Each Kenney model is
imported once into the hidden Biblioteca collection and every piece shares its mesh, so the game draws them
as multimeshes. A spot is only used when every ray dropped on the piece's footprint lands on open ground (or
on the water, for boats) and it is far enough from the trazado.
"""
import math
import os
import random
import re
import sys

import bpy
from mathutils import Vector, kdtree

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.abspath(os.path.join(HERE, "..", "..", ".."))
sys.path.insert(0, HERE)
import track_blend  # noqa: E402

KENNEY = os.path.join(REPO, "assets", "kenney")
KITS = {
    "racing": os.path.join(KENNEY, "racing", "Models", "GLTF format"),
    "nature": os.path.join(KENNEY, "nature", "Models", "GLTF format"),
    "city": os.path.join(KENNEY, "city", "Models", "GLB format"),
    "watercraft": os.path.join(KENNEY, "watercraft", "Models", "GLB format"),
    "car": os.path.join(KENNEY, "car", "Models", "GLB format"),
}
GROUND_COLLECTIONS = {"Suelo", "Terraplenes"}
GROUND_OBJECTS = {"Fields", "Ground", "Embankments"}
DESERT = {"bahrain-circuit", "yasmarina-circuit", "qiddiya-circuit"}
STREET = {"monaco-circuit"}

# ---------- Library ----------

def library():
    lib = bpy.data.collections.get("Biblioteca")
    if lib is None:
        lib = bpy.data.collections.new("Biblioteca")
        bpy.context.scene.collection.children.link(lib)
    for layer in bpy.context.view_layer.layer_collection.children:
        if layer.name == "Biblioteca":
            layer.exclude = True
    return lib


def kit_file(kit, name):
    folder = KITS[kit]
    for ext in (".glb", ".gltf"):
        path = os.path.join(folder, name + ext)
        if os.path.exists(path):
            return path
    raise FileNotFoundError(f"{kit}/{name}")


def model(kit, name):
    """One mesh per Kenney model: the import joined into one object, origin at the bottom centre."""
    key = f"kenney_{name}"
    if key in bpy.data.meshes:
        return bpy.data.meshes[key]
    lib = library()
    before = set(bpy.data.objects)
    bpy.ops.import_scene.gltf(filepath=kit_file(kit, name))
    new = [o for o in bpy.data.objects if o not in before]
    meshes = [o for o in new if o.type == "MESH"]
    # Bake every transform into the vertices and join.
    for o in meshes:
        o.data = o.data.copy()
        o.data.transform(o.matrix_world)
        o.parent = None
        o.matrix_world.identity()
    for o in new:
        if o not in meshes:
            bpy.data.objects.remove(o, do_unlink=True)
    bpy.ops.object.select_all(action="DESELECT")
    for o in meshes:
        for c in list(o.users_collection):
            c.objects.unlink(o)
        bpy.context.scene.collection.objects.link(o)
        o.select_set(True)
    bpy.context.view_layer.objects.active = meshes[0]
    if len(meshes) > 1:
        bpy.ops.object.join()
    obj = bpy.context.view_layer.objects.active
    mesh = obj.data
    xs = [v.co.x for v in mesh.vertices]; ys = [v.co.y for v in mesh.vertices]; zs = [v.co.z for v in mesh.vertices]
    mesh.transform(__import__("mathutils").Matrix.Translation((-(min(xs) + max(xs)) / 2, -(min(ys) + max(ys)) / 2, -min(zs))))
    mesh.name = key
    obj.name = key
    bpy.context.scene.collection.objects.unlink(obj)
    lib.objects.link(obj)
    return mesh


def size_of(mesh):
    xs = [v.co.x for v in mesh.vertices]; ys = [v.co.y for v in mesh.vertices]; zs = [v.co.z for v in mesh.vertices]
    return Vector((max(xs) - min(xs), max(ys) - min(ys), max(zs) - min(zs)))


# ---------- The circuit ----------

class Circuit:
    def __init__(self, track_id):
        self.id = track_id
        curve = bpy.data.objects[track_blend.TRAZADO]
        self.pts = [Vector((x, -z, h)) for x, z, h in track_blend.trazado_points(curve)]
        self.n = len(self.pts)
        self.kd = kdtree.KDTree(self.n)
        for i, p in enumerate(self.pts):
            self.kd.insert(Vector((p.x, p.y, 0)), i)
        self.kd.balance()
        self.deps = bpy.context.evaluated_depsgraph_get()
        self.grid = {}  # spatial hash of what stands there: cell -> [(x, y, radius)]
        top = max(p.z for p in self.pts) + 200
        self.top = top
        # What already stands there (trees, buildings, barriers...) keeps its footprint: big merged meshes
        # (ground, asphalt, stands) are found by the rays instead.
        # (Circuito: the pieces of a circuit built by hand, tools/blender/tracks/bahrain.)
        objs = []
        for name in (track_blend.GENERADO, "Circuito"):
            col = bpy.data.collections.get(name)
            objs += list(col.all_objects) if col else []
        for o in objs:
            if o.type != "MESH" or self.is_ground(o):
                continue
            d = o.dimensions
            half = max(d.x, d.y) / 2
            if half > 25:
                continue
            w = o.matrix_world @ (sum((Vector(cn) for cn in o.bound_box), Vector()) / 8)
            self.remember(w.x, w.y, half * 0.7)

    def frame(self, i):
        """Point, unit tangent and unit left normal (Blender XY) at sample i."""
        a, b = self.pts[(i - 2) % self.n], self.pts[(i + 2) % self.n]
        t = Vector((b.x - a.x, b.y - a.y, 0)).normalized()
        return self.pts[i % self.n], t, Vector((-t.y, t.x, 0))

    def curvature(self, i, span=6):
        _, t0, _ = self.frame(i - span)
        _, t1, _ = self.frame(i + span)
        ang = math.atan2(t0.x * t1.y - t0.y * t1.x, t0.dot(t1))
        return ang  # >0: turning left

    def track_distance(self, x, y):
        _, _, d = self.kd.find(Vector((x, y, 0)))
        return d

    def drop(self, x, y):
        """First thing a ray from the sky hits at (x, y): (object, z)."""
        hit, loc, _, _, obj, _ = bpy.context.scene.ray_cast(self.deps, Vector((x, y, self.top)), Vector((0, 0, -1)))
        return (obj, loc.z) if hit else (None, None)

    @staticmethod
    def is_ground(obj):
        if obj is None:
            return False
        if obj.name.split(".")[0] in GROUND_OBJECTS:
            return True
        return any(c.name in GROUND_COLLECTIONS for c in obj.users_collection)

    @staticmethod
    def is_water(obj):
        return obj is not None and obj.name.split(".")[0] == "Agua"

    def spot(self, x, y, radius, min_track, water=False, slope=0.6):
        """Ground (or water) height at (x, y) if a piece of this radius fits there, else None."""
        if self.track_distance(x, y) < min_track:
            return None
        gx, gy = int(x // 8), int(y // 8)
        for cx in range(gx - 3, gx + 4):
            for cy in range(gy - 3, gy + 4):
                for (px, py, pr) in self.grid.get((cx, cy), ()):
                    if math.hypot(px - x, py - y) < radius + pr + 0.3:
                        return None
        zs = []
        for dx, dy in ((0, 0), (radius, 0), (-radius, 0), (0, radius), (0, -radius)):
            obj, z = self.drop(x + dx, y + dy)
            ok = self.is_water(obj) if water else self.is_ground(obj)
            if not ok:
                return None
            zs.append(z)
        if max(zs) - min(zs) > slope * max(radius, 0.5) * 2:
            return None
        return min(zs) if not water else zs[0]

    def remember(self, x, y, radius):
        self.grid.setdefault((int(x // 8), int(y // 8)), []).append((x, y, radius))


# ---------- Placing ----------

def dressing_collection():
    deco = track_blend.collection(track_blend.DECORADO)
    kenney = bpy.data.collections.get("Kenney")
    if kenney is None:
        kenney = bpy.data.collections.new("Kenney")
        deco.children.link(kenney)
    for col in [kenney] + list(kenney.children_recursive):
        for o in list(col.objects):
            bpy.data.objects.remove(o, do_unlink=True)
    for col in list(kenney.children_recursive):
        bpy.data.collections.remove(col)
    return kenney


def sub(parent, name):
    col = bpy.data.collections.get(name)
    if col is None:
        col = bpy.data.collections.new(name)
        parent.children.link(col)
    return col


def put(col, kit, name, pos, yaw, height=None, length=None, scale=None, sink=0.0):
    mesh = model(kit, name)
    dims = size_of(mesh)
    if scale is None:
        scale = height / dims.z if height else length / max(dims.x, dims.y)
    obj = bpy.data.objects.new(name, mesh)
    obj.location = (pos.x, pos.y, pos.z - sink)
    obj.rotation_euler = (0, 0, yaw)
    obj.scale = (scale, scale, scale)
    obj["kenney"] = f"{kit}/{name}"
    col.objects.link(obj)
    return obj, max(dims.x, dims.y) * scale / 2


def footprint(kit, name, height=None, length=None):
    dims = size_of(model(kit, name))
    s = height / dims.z if height else length / max(dims.x, dims.y)
    return max(dims.x, dims.y) * s / 2, s


def scatter(c, col, rng, choices, count, near, far, water=False, tries=40, min_track=None, around=None, face=False,
            yaw_jitter=math.pi):
    """`count` pieces from `choices` [(kit, name, height or None, length or None)], beside the track between `near`
    and `far` from the centre line (or within `far` of the point `around`)."""
    done = 0
    for _ in range(count * tries):
        if done >= count:
            break
        kit, name, h, ln = rng.choice(choices)
        radius, _ = footprint(kit, name, h, ln)
        if around is not None:
            ang = rng.uniform(0, 2 * math.pi); r = far * math.sqrt(rng.random())
            x, y = around.x + r * math.cos(ang), around.y + r * math.sin(ang)
            i = None
        else:
            i = rng.randrange(c.n)
            p, t, nrm = c.frame(i)
            side = rng.choice((-1, 1))
            off = rng.uniform(near, far) * side
            x, y = p.x + nrm.x * off, p.y + nrm.y * off
        z = c.spot(x, y, radius, min_track if min_track is not None else near, water=water)
        if z is None:
            continue
        if face and i is not None:
            # Facing the track.
            yaw = math.atan2(-nrm.y * side, -nrm.x * side) - math.pi / 2
        else:
            yaw = rng.uniform(-yaw_jitter, yaw_jitter)
        put(col, kit, name, Vector((x, y, z)), yaw, h, ln, sink=0.02)
        c.remember(x, y, radius)
        done += 1
    return done


def corners(c, count, min_gap=30):
    """Sample indices of the tightest bends, at least min_gap samples apart."""
    order = sorted(range(c.n), key=lambda i: -abs(c.curvature(i)))
    picked = []
    for i in order:
        if all(min(abs(i - j), c.n - abs(i - j)) >= min_gap for j in picked):
            picked.append(i)
        if len(picked) >= count:
            break
    return picked


def outside_spot(c, i, near, far, radius, steps=8):
    """A free spot on the outside of the bend at sample i (the run-off side, where cameras look into the bend)."""
    p, t, nrm = c.frame(i)
    side = -1 if c.curvature(i) > 0 else 1
    for k in range(steps):
        for di in (0, -3, 3, -6, 6):
            q, _, n2 = c.frame(i + di)
            off = near + (far - near) * k / max(steps - 1, 1)
            x, y = q.x + n2.x * off * side, q.y + n2.y * off * side
            z = c.spot(x, y, radius, near)
            if z is not None:
                return Vector((x, y, z)), n2 * side
    return None, None


# ---------- City (Kenney City kit) ----------

CITY_SCALE = 5.0  # one uniform scale for the kit, so every block has the same storey height (~2.1 units)
MIDRISE = ["building-a", "building-b", "building-c", "building-d", "building-e", "building-f", "building-g",
           "building-h", "building-i", "building-j", "building-k", "building-l", "building-n"]
TOWERS = ["building-m", "building-skyscraper-a", "building-skyscraper-b", "building-skyscraper-c",
          "building-skyscraper-d", "building-skyscraper-e"]
FAR = ["low-detail-building-%s" % k for k in "abcdefghijklm"] + ["low-detail-building-wide-a", "low-detail-building-wide-b"]


def face_yaw(dx, dy):
    """Yaw that turns a Kenney model (front towards -Y here) to face the direction (dx, dy)."""
    return math.atan2(dx, -dy)


def blocks(c, col, rng, names, count, near, far, around=None, spread=None, scale=CITY_SCALE, face_track=True, tries=60):
    """Buildings on free ground between `near` and `far` from the track (or around a point), turned to face it."""
    done = 0
    for _ in range(count * tries):
        if done >= count:
            break
        name = rng.choice(names)
        s = scale * rng.uniform(0.95, 1.08)
        dims = size_of(model("city", name)) * s
        radius = max(dims.x, dims.y) * 0.55
        if around is not None:
            ang = rng.uniform(0, 2 * math.pi); r = spread * math.sqrt(rng.random())
            x, y = around.x + r * math.cos(ang), around.y + r * math.sin(ang)
        else:
            i = rng.randrange(c.n)
            p, t, nrm = c.frame(i)
            side = rng.choice((-1, 1))
            off = rng.uniform(near, far) * side
            x, y = p.x + nrm.x * off, p.y + nrm.y * off
        z = c.spot(x, y, radius, near, slope=1.2)
        if z is None:
            continue
        _, idx, _ = c.kd.find(Vector((x, y, 0)))
        q = c.pts[idx]
        yaw = face_yaw(q.x - x, q.y - y) if face_track else rng.uniform(-math.pi, math.pi)
        # Square to the street: the nearest quarter turn of the track's own direction.
        _, t, _ = c.frame(idx)
        base = math.atan2(t.y, t.x)
        yaw = base + round((yaw - base) / (math.pi / 2)) * (math.pi / 2)
        put(col, "city", name, Vector((x, y, z)), yaw, scale=s, sink=0.3)
        c.remember(x, y, radius)
        done += 1
    return done


def facade_canopies(c, col, rng, every=4, reach=9.0, prefix="building_", skip="_far"):
    """Shop canopies on the street fronts: a ray from the kerb, at shoulder height, finds a facade facing the
    track; a canopy goes on it, turned to the street."""
    done = 0
    names = ["detail-overhang", "detail-overhang-wide", "detail-awning", "detail-awning-wide"]
    for i in range(0, c.n, every):
        p, t, nrm = c.frame(i)
        for side in (-1, 1):
            if rng.random() < 0.45:
                continue
            d = Vector((nrm.x * side, nrm.y * side, 0))
            origin = Vector((p.x, p.y, p.z + 1.2)) + d * 2.5
            hit, loc, normal, _, obj, _ = bpy.context.scene.ray_cast(c.deps, origin, d, distance=reach)
            if not hit or not obj.name.startswith(prefix) or skip in obj.name:
                continue
            if abs(normal.z) > 0.3:
                continue
            name = rng.choice(names)
            s = CITY_SCALE * 0.9
            ground = loc.z - 1.2
            depth = size_of(model("city", name)).y * s
            pos = Vector((loc.x, loc.y, ground + 1.15)) - d * (depth / 2 + 0.02)
            put(col, "city", name, pos, face_yaw(-normal.x, -normal.y) if normal.length else face_yaw(-d.x, -d.y), scale=s)
            done += 1
    return done


def dress_city(c, root, rng, track_id, counts):
    city = sub(root, "Ciudad")
    if track_id == "monaco-circuit":
        # Behind the Belle Epoque front row: the white apartment towers that climb the hill.
        counts["edificios"] = blocks(c, city, rng, MIDRISE, 55, 22, 75)
        counts["rascacielos"] = blocks(c, city, rng, TOWERS, 22, 45, 120)
        counts["toldos"] = facade_canopies(c, sub(root, "Toldos"), rng)
    elif track_id == "melbourne-circuit":
        towers = [o for o in bpy.data.objects if o.name.startswith(("cbd_tower", "eureka_tower")) and o.type == "MESH"]
        if towers:
            cbd = sum((o.matrix_world.translation for o in towers), Vector()) / len(towers)
            counts["cbd"] = blocks(c, city, rng, TOWERS, 30, 45, 0, around=cbd, spread=70, face_track=False)
        counts["edificios"] = blocks(c, city, rng, MIDRISE, 40, 26, 70)
        counts["fondo"] = blocks(c, city, rng, FAR, 40, 90, 160, face_track=False)
    elif track_id == "madring-circuit":
        counts["edificios"] = blocks(c, city, rng, MIDRISE, 60, 24, 80)
        counts["rascacielos"] = blocks(c, city, rng, TOWERS, 16, 60, 130)
        counts["fondo"] = blocks(c, city, rng, FAR, 50, 100, 170, face_track=False)
    elif track_id == "yasmarina-circuit":
        counts["rascacielos"] = blocks(c, city, rng, TOWERS, 24, 70, 150)
        counts["edificios"] = blocks(c, city, rng, MIDRISE, 30, 30, 90)
        counts["fondo"] = blocks(c, city, rng, FAR, 40, 110, 180, face_track=False)
    elif track_id == "qiddiya-circuit":
        # Nothing under the rollercoaster: its rail keeps its place on the ground.
        rail = bpy.data.objects.get("MontanaRusa")
        for v in (list(rail.data.vertices)[::60] if rail else ()):
            w = rail.matrix_world @ v.co
            c.remember(w.x, w.y, 2.5)
        # The street stretch, from Turn 10 round to Turn 18: hotels and towers right up to the barriers.
        a, b = round(0.51 * c.n), round(0.74 * c.n)
        for name, names, count, spread in (("rascacielos", TOWERS, 14, 26), ("edificios", MIDRISE, 34, 30)):
            counts[name] = sum(blocks(c, city, rng, names, 2, 15, 0, around=c.pts[i], spread=spread, tries=40)
                               for i in range(a, b, max(1, 2 * (b - a) // count)))
        counts["edificios"] += blocks(c, city, rng, MIDRISE, 26, 24, 55)


# ---------- What each circuit gets ----------

def dress(track_id):
    c = Circuit(track_id)
    rng = random.Random(track_id)
    root = dressing_collection()
    street = track_id in STREET
    desert = track_id in DESERT
    counts = {}

    # TV camera platforms on the outside of the tightest bends, looking into them.
    cams = sub(root, "Camaras TV")
    n = 0
    for i in corners(c, 4 if street else 8):
        radius, _ = footprint("racing", "camera_exclusive", 1.2)
        pos, out = outside_spot(c, i, 9 if not street else 5, 20 if not street else 9, radius)
        if pos is None:
            continue
        yaw = math.atan2(-out.y, -out.x) - math.pi / 2
        put(cams, "racing", "camera_exclusive", pos, yaw, 1.2)
        c.remember(pos.x, pos.y, radius)
        n += 1
    counts["camaras"] = n

    # Banner towers and flags around the start: the circuit's welcome.
    start = sub(root, "Salida")
    counts["torres"] = 0
    for k in range(40):
        if counts["torres"] >= 4:
            break
        i = rng.randrange(-25, 25) % c.n
        p, t, nrm = c.frame(i)
        side = rng.choice((-1, 1))
        off = rng.uniform(10, 22) * side
        x, y = p.x + nrm.x * off, p.y + nrm.y * off
        name = rng.choice(("bannerTowerRed", "bannerTowerGreen"))
        radius, _ = footprint("racing", name, 5.0)
        z = c.spot(x, y, radius, 9)
        if z is None:
            continue
        put(start, "racing", name, Vector((x, y, z)), math.atan2(t.y, t.x) - math.pi / 2, 5.0)
        c.remember(x, y, radius)
        counts["torres"] += 1
    flags = [("racing", "flagRed", 3.0, None), ("racing", "flagGreen", 3.0, None), ("racing", "flagTankco", 3.0, None)]
    counts["banderas"] = scatter(c, sub(root, "Banderas"), rng, flags, 6 if street else 18, 8 if not street else 4.5, 18, yaw_jitter=0.4)

    if not street:
        # Hospitality tents near the paddock end of the straight.
        tents = [("racing", "tentClosedLong", 2.4, None), ("racing", "tentLong", 2.4, None),
                 ("racing", "tentRoofDouble", 3.0, None), ("racing", "tentClosed", 2.4, None)]
        p0 = c.pts[0]
        counts["carpas"] = scatter(c, sub(root, "Hospitality"), rng, tents, 8, 0, 60, around=p0, min_track=26, yaw_jitter=0.2)
        # Light posts along the back of the run-offs.
        posts = [("racing", "lightPostModern", 5.0, None)]
        counts["farolas"] = scatter(c, sub(root, "Farolas"), rng, posts, 14, 14, 24, yaw_jitter=0.0)

    # Kenney City blocks where the real surroundings are a modern city (before the small detail takes the spots).
    if track_id in ("monaco-circuit", "melbourne-circuit", "madring-circuit", "yasmarina-circuit", "qiddiya-circuit"):
        dress_city(c, root, rng, track_id, counts)

    # Ground detail: flowers, bushes, rocks (desert: rocks, cacti, dry plants).
    if desert:
        detail = [("nature", "rock_smallA", 0.5, None), ("nature", "rock_smallC", 0.45, None), ("nature", "rock_smallFlatA", 0.25, None),
                  ("nature", "rock_largeA", 1.4, None), ("nature", "cactus_short", 1.3, None), ("nature", "plant_flatShort", 0.4, None),
                  ("nature", "stone_smallB", 0.4, None)]
    else:
        detail = [("nature", "flower_redA", 0.45, None), ("nature", "flower_yellowB", 0.45, None), ("nature", "flower_purpleA", 0.45, None),
                  ("nature", "plant_bushSmall", 0.7, None), ("nature", "plant_bush", 0.9, None), ("nature", "rock_smallB", 0.45, None),
                  ("nature", "grass_leafs", 0.5, None), ("nature", "mushroom_redGroup", 0.3, None)]
    counts["detalle"] = scatter(c, sub(root, "Detalle"), rng, detail, 60 if street else 260, 7 if not street else 4, 40)

    if track_id in ("spa-circuit", "austria-circuit", "brasil-circuit", "monza-circuit", "suzuka-circuit"):
        wood = [("nature", "log", None, 2.2), ("nature", "log_stack", 1.0, None), ("nature", "stump_old", 0.7, None),
                ("nature", "stump_round", 0.5, None), ("nature", "rock_tallA", 2.2, None), ("nature", "rock_largeB", 1.6, None)]
        counts["bosque"] = scatter(c, sub(root, "Bosque"), rng, wood, 70, 16, 70)
    if track_id in ("silverstone-circuit", "austria-circuit", "spa-circuit", "austin-circuit"):
        farm = [("nature", "fence_simple", 0.9, None), ("nature", "fence_planks", 0.9, None)]
        counts["vallas"] = scatter(c, sub(root, "Vallas rurales"), rng, farm, 40, 30, 90, yaw_jitter=0.3)

    # On the water: rowing boats and sails on Albert Park Lake, speedboats and buoys in the harbours.
    if bpy.data.objects.get("Agua"):
        water = sub(root, "Barcos")
        if track_id == "melbourne-circuit":
            boats = [("watercraft", "boat-row-small", None, 2.2), ("watercraft", "boat-row-large", None, 3.0),
                     ("watercraft", "boat-sail-a", None, 3.2), ("watercraft", "boat-sail-b", None, 3.2)]
            counts["barcos"] = scatter(c, water, rng, boats, 22, 10, 120, water=True, min_track=12)
        else:
            boats = [("watercraft", "boat-speed-a", None, 3.4), ("watercraft", "boat-speed-c", None, 3.6),
                     ("watercraft", "boat-speed-g", None, 3.0), ("watercraft", "boat-sail-a", None, 4.5)]
            counts["barcos"] = scatter(c, water, rng, boats, 14, 12, 120, water=True, min_track=14)
        buoys = [("watercraft", "buoy", 0.7, None), ("watercraft", "buoy-flag", 1.0, None)]
        counts["boyas"] = scatter(c, water, rng, buoys, 16, 8, 60, water=True, min_track=8)
    if track_id in ("melbourne-circuit", "yasmarina-circuit", "monaco-circuit"):
        parasols = [("city", "detail-parasol-a", 1.3, None), ("city", "detail-parasol-b", 1.3, None)]
        counts["sombrillas"] = scatter(c, sub(root, "Sombrillas"), rng, parasols, 10 if street else 16, 6 if street else 14, 40)

    print(f"[decorar] {track_id}: " + ", ".join(f"{k} {v}" for k, v in counts.items()))


if __name__ == "__main__":
    args = sys.argv[sys.argv.index("--") + 1:]
    track_id = args[0]
    if os.path.abspath(bpy.data.filepath or "") != track_blend.blend_path(track_id):
        bpy.ops.wm.open_mainfile(filepath=track_blend.blend_path(track_id))
    dress(track_id)
    track_blend.save(track_id)
