"""
Upgrade kits for the F1 car (assets/others/car/f1.glb): what each part looks like as the team develops it, in
three steps as in Motorsport Manager (parts Mk1-2 = the car as it comes, Mk3-4 = tier 2, Mk5+ = tier 3).

Each kit is built on the car itself (the original meshes are loaded to measure against and to raycast onto,
so fins sit on the bodywork) and exported alone, in the car's own frame, to assets/others/car/kits:

  FrontWing_2/3  replace the front wing, on the original's footprint: swept main plane and 3 (tier 3: 4)
                 thin flaps curling up outboard; tier 3 adds small endplate canards and a team-colour top flap.
  RearWing_2/3   replace the rear wing: main plane and flap with louvred endplates and a beam wing below;
                 tier 3 a spoon-shaped main plane on a swan-neck pylon, rounded team-colour endplates, the
                 DRS actuator pod.
  Engine_2/3     added to the sidepods / engine cover: cooling gills; tier 3 a shark fin along the engine
                 cover and vanes in the sidepod inlets.
  Gearbox_2/3    added under the rear: diffuser strakes and floor-edge fins; tier 3 a deeper diffuser with
                 fences and a floor-edge wing.
  Suspension_2/3 aerofoil fairings over the front wishbones; tier 3 the rear ones too and upright winglets.
  Brakes_2/3     brake-duct inlets on the front corners; tier 3 bigger ducts with winglet stacks, rear ducts.

Materials reuse the car's own (Dark_Black for carbon, BaseColor for paint), so the game paints the kits in
the team livery like the rest of the car.

Run:  python3 tools/blender/make_car_kits.py [out_dir]     (bpy module)
Blender frame here: X across (car's left +X), Y along (nose at -Y), Z up.
"""
import math
import os
import sys

import bpy  # noqa: I001
import bmesh
from mathutils import Matrix, Vector
from mathutils.bvhtree import BVHTree

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
CAR = os.path.join(ROOT, "assets", "others", "car", "f1.glb")
OUT = sys.argv[1] if len(sys.argv) > 1 and not sys.argv[1].startswith("-") else os.path.join(ROOT, "assets", "others", "car", "kits")


def load_car():
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.gltf(filepath=CAR)
    meshes = [o for o in bpy.context.scene.objects if o.type == "MESH"]
    verts, polys = [], []
    for o in meshes:
        base = len(verts)
        verts += [o.matrix_world @ v.co for v in o.data.vertices]
        polys += [[base + i for i in p.vertices] for p in o.data.polygons]
    return meshes, BVHTree.FromPolygons(verts, polys)


MESHES, BVH = load_car()
MAT = {m.name: m for m in bpy.data.materials}
CARBON = MAT.get("Dark_Black")
PAINT = MAT.get("BaseColor")


def surface_z(x, y, start=6.0):
    """Height of the bodywork's top surface at (x, y), or None."""
    hit = BVH.ray_cast(Vector((x, y, start)), Vector((0, 0, -1)), 20)
    return hit[0].z if hit[0] is not None else None


def underside_z(x, y):
    """Height of the bodywork's underside at (x, y) (seen from the ground), or None."""
    hit = BVH.ray_cast(Vector((x, y, -0.5)), Vector((0, 0, 1)), 6)
    return hit[0].z if hit[0] is not None else None


class Kit:
    """One object per kit, faces by material (the game paints BaseColor faces in the livery)."""
    def __init__(self, name):
        self.name = name
        self.bm = bmesh.new()
        self.mats = []

    def _mat(self, m):
        if m not in self.mats: self.mats.append(m)
        return self.mats.index(m)

    def face(self, pts, m):
        f = self.bm.faces.new([self.bm.verts.new(Vector(p)) for p in pts])
        f.material_index = self._mat(m)
        return f

    def box(self, c, size, m, rot=None):
        c = Vector(c); s = Vector(size) / 2
        corners = [Vector((x * s.x, y * s.y, z * s.z)) for z in (-1, 1) for y in (-1, 1) for x in (-1, 1)]
        if rot: corners = [rot @ p for p in corners]
        v = [c + p for p in corners]
        for f in ((0, 1, 3, 2), (4, 6, 7, 5), (0, 4, 5, 1), (2, 3, 7, 6), (0, 2, 6, 4), (1, 5, 7, 3)):
            self.face([v[i] for i in f], m)

    def plate(self, x, profile, thick, m):
        """A plate in the YZ plane at x, outlined by (y, z) points, thick along X."""
        a = [(x - thick / 2, y, z) for y, z in profile]
        b = [(x + thick / 2, y, z) for y, z in profile]
        self.face(list(reversed(a)), m)
        self.face(b, m)
        n = len(profile)
        for k in range(n):
            j = (k + 1) % n
            self.face([a[k], a[j], b[j], b[k]], m)

    def element(self, x0, x1, y, z, chord, angle, m, thick=0.07, steps=14):
        """A wing element along X: y(x), z(x) its leading edge (flow towards +Y), chord(x), angle(x) in
        radians (positive lifts the trailing edge), cambered for downforce."""
        n = 6
        up, lo = [], []
        for i in range(n + 1):
            u = i / n
            t = 5 * thick * (0.2969 * math.sqrt(u) - 0.126 * u - 0.3516 * u * u + 0.2843 * u ** 3 - 0.1015 * u ** 4)
            camber = -0.05 * math.sin(math.pi * u)
            up.append((u, camber + t)); lo.append((u, camber - t))
        ring = up + list(reversed(lo))[1:-1]
        rows = []
        for k in range(steps + 1):
            x = x0 + (x1 - x0) * k / steps
            c, a = chord(x), angle(x)
            rot = Matrix.Rotation(a, 3, "X")
            row = []
            for (cu, cz) in ring:
                v = rot @ Vector((0, cu * c, cz * c))
                row.append(self.bm.verts.new((x, y(x) + v.y, z(x) + v.z)))
            rows.append(row)
        mi = self._mat(m)
        for k in range(steps):
            for i in range(len(ring)):
                j = (i + 1) % len(ring)
                f = self.bm.faces.new((rows[k][i], rows[k][j], rows[k + 1][j], rows[k + 1][i]))
                f.material_index = mi
        for cap in (list(reversed(rows[0])), rows[-1]):
            f = self.bm.faces.new(cap); f.material_index = mi

    def export(self):
        me = bpy.data.meshes.new(self.name)
        bmesh.ops.recalc_face_normals(self.bm, faces=self.bm.faces[:])
        self.bm.to_mesh(me)
        self.bm.free()
        for m in self.mats: me.materials.append(m)
        for p in me.polygons: p.use_smooth = False
        o = bpy.data.objects.new(self.name, me)
        bpy.context.scene.collection.objects.link(o)
        bpy.ops.object.select_all(action="DESELECT")
        o.select_set(True)
        bpy.context.view_layer.objects.active = o
        os.makedirs(OUT, exist_ok=True)
        path = os.path.join(OUT, self.name + ".glb")
        bpy.ops.export_scene.gltf(filepath=path, export_format="GLB", use_selection=True, export_yup=True, export_apply=True)
        print("EXPORT", self.name, len(me.polygons), "faces")
        bpy.data.objects.remove(o)


def smooth(a, b, x):
    t = max(0.0, min(1.0, (x - a) / (b - a)))
    return t * t * (3 - 2 * t)


def mirror(fn):
    for s in (-1, 1): fn(s)


# ---------------------------------------------------------------- front wing (replaces "Front Wing Base")

def front_wing(tier):
    """Same footprint as the car's own wing (it must not look bigger): swept back outboard, thin elements
    nested close, the flaps curling up towards the endplates as on the 2026 cars."""
    k = Kit(f"FrontWing_{tier}")
    half = 2.5
    out = lambda x: smooth(0.9, 2.45, abs(x))
    sweep = lambda x: -7.0 + 0.62 * smooth(0.25, 2.45, abs(x))   # leading edge of the main plane
    k.element(-half, half, y=sweep, z=lambda x: 0.42 + 0.05 * out(x), chord=lambda x: 0.6 - 0.12 * out(x),
              angle=lambda x: math.radians(4), m=CARBON, thick=0.05, steps=20)
    flaps = 3 if tier == 2 else 4
    for f in range(flaps):
        last = f == flaps - 1
        m = PAINT if (tier == 3 and last) else CARBON
        lead = 0.46 + 0.2 * f
        k.element(-half, half, y=lambda x, lead=lead: sweep(x) + lead - 0.08 * out(x),
                  z=lambda x, f=f: 0.46 + 0.05 * f + (0.05 + 0.055 * f) * out(x),
                  chord=lambda x, f=f: (0.3 - 0.025 * f) * (1 - 0.15 * out(x)),
                  angle=lambda x, f=f: math.radians(12 + 7 * f + 10 * out(x)), m=m, thick=0.045, steps=20)
    top = 1.1 if tier == 2 else 1.18
    def endplate(s):
        x = s * (half + 0.02)
        k.plate(x, [(-6.42, 0.38), (-5.62, 0.38), (-5.58, 0.62), (-5.66, top - 0.08), (-5.85, top), (-6.2, top - 0.06), (-6.42, 0.7)], 0.04, CARBON)
        k.box((s * (half - 0.14), -6.0, 0.385), (0.28, 0.8, 0.02), CARBON)                       # footplate
        if tier == 3:
            for c in range(2):   # small canards on the outer face of the endplate
                k.box((s * (half + 0.1), -6.25 + 0.22 * c, 0.7 + 0.14 * c), (0.16, 0.2, 0.018), PAINT, rot=Matrix.Rotation(math.radians(-12), 3, "X"))
    mirror(endplate)
    k.export()


# ---------------------------------------------------------------- rear wing (replaces "Rear Wing")

def rear_wing(tier):
    k = Kit(f"RearWing_{tier}")
    half = 0.96
    edge = lambda x: (abs(x) / half) ** 2
    spoon = 0.08 if tier == 3 else 0.0
    k.element(-half, half, y=lambda x: 3.45, z=lambda x: 2.12 + spoon * edge(x), chord=lambda x: 0.75 - (0.15 * edge(x) if tier == 3 else 0),
              angle=lambda x: math.radians(8), m=CARBON, thick=0.09)
    k.element(-half, half, y=lambda x: 4.18, z=lambda x: 2.3 + spoon * edge(x), chord=lambda x: 0.48, angle=lambda x: math.radians(34),
              m=PAINT if tier == 3 else CARBON, thick=0.08)
    # beam wing, low behind the diffuser
    k.element(-0.62, 0.62, y=lambda x: 4.35, z=lambda x: 1.38, chord=lambda x: 0.36, angle=lambda x: math.radians(14), m=CARBON, thick=0.08)
    def endplate(s):
        x = s * (half + 0.03)
        if tier == 2:
            prof = [(3.38, 1.3), (5.05, 1.3), (5.05, 2.62), (3.38, 2.62)]
        else:
            prof = [(3.35, 1.3), (4.95, 1.3), (5.1, 1.6), (5.1, 2.5), (4.85, 2.7), (3.75, 2.72), (3.4, 2.55)]
        k.plate(x, prof, 0.05, PAINT if tier == 3 else CARBON)
        for l in range(4):   # louvres cut in the endplate (dark slats on its outer face)
            k.box((x + s * 0.03, 4.55 + 0.11 * l, 2.42), (0.012, 0.05, 0.28), CARBON)
        if tier == 3:
            k.box((x + s * 0.12, 3.8, 1.65), (0.24, 0.5, 0.025), CARBON)    # dive plane
    mirror(endplate)
    if tier == 2:
        for s in (-1, 1):   # twin pylons down to the crash structure
            k.box((s * 0.22, 4.15, 1.72), (0.05, 0.25, 0.85), CARBON)
    else:
        # swan neck: up behind the main plane, over its leading edge, onto its top
        k.box((0, 4.3, 1.68), (0.06, 0.22, 0.8), CARBON)
        k.box((0, 3.9, 2.22), (0.06, 0.7, 0.07), CARBON, rot=Matrix.Rotation(math.radians(-14), 3, "X"))
        k.box((0, 4.42, 2.5), (0.18, 0.28, 0.12), PAINT)   # DRS actuator pod
    k.export()


# ---------------------------------------------------------------- engine: sidepod and engine cover add-ons

def engine(tier):
    k = Kit(f"Engine_{tier}")
    def gills(s):
        rows = 4 if tier == 2 else 7
        for r in range(rows):
            y = 0.1 + 0.2 * r
            x = s * 0.95
            z = surface_z(x, y)
            if z is None: continue
            k.box((x, y, z + 0.025), (0.42, 0.06, 0.05), CARBON)
    mirror(gills)
    if tier == 3:
        # shark fin along the engine cover, following its top
        prof = []
        for t in range(9):
            y = 1.2 + 2.4 * t / 8
            z = surface_z(0, y) or 2.0
            prof.append((y, z - 0.05))
        top = [(prof[-1][0] + 0.15, prof[-1][1] + 0.55)] + [(y, z + 0.55 - 0.35 * (1 - (y - 1.2) / 2.4)) for y, z in reversed(prof[:-1])]
        k.plate(0, prof + top, 0.035, PAINT)
        def vanes(s):   # horizontal vanes across the sidepod inlet
            for v in range(3):
                k.box((s * 1.18, -2.3, 0.85 + 0.2 * v), (0.32, 0.12, 0.025), CARBON)
        mirror(vanes)
    k.export()


# ---------------------------------------------------------------- gearbox: diffuser and floor

def gearbox(tier):
    k = Kit(f"Gearbox_{tier}")
    strakes = 3 if tier == 2 else 5
    # Diffuser strakes: hanging from the underside of the diffuser down to the floor's level.
    for i in range(strakes):
        x = -0.6 + 1.2 * i / (strakes - 1)
        prof = []
        for y in (3.2, 3.6, 4.0):
            u = underside_z(x, y)
            prof.append((y, (u if u is not None else 0.5) + 0.04))
        bottom = lambda y, top: max(0.15, top - (0.5 if tier == 3 else 0.35))
        k.plate(x, [(y, bottom(y, z)) for y, z in prof] + list(reversed(prof)), 0.03, CARBON)
    def floor(s):
        for f in range(3 if tier == 2 else 5):   # floor-edge fins ahead of the rear tyre, standing on the floor
            y = 1.0 + 0.16 * f
            x = s * (1.35 - 0.05 * f)
            base = surface_z(x, y) or 0.2
            k.plate(x, [(y, base - 0.02), (y + 0.12, base - 0.02), (y + 0.12, base + 0.28), (y, base + 0.14)], 0.025, CARBON)
        if tier == 3:
            base = surface_z(s * 1.45, 0.2) or 0.2
            k.box((s * 1.45, 0.0, base + 0.12), (0.1, 1.8, 0.025), CARBON)        # floor-edge wing
            prof = [(3.3, (underside_z(s * 0.75, 3.3) or 0.5) + 0.04), (4.0, (underside_z(s * 0.75, 4.0) or 0.7) + 0.04)]
            k.plate(s * 0.75, [(3.3, 0.15), (4.05, 0.15), (4.05, prof[1][1] + 0.15), prof[0]], 0.03, CARBON)   # diffuser fence
    mirror(floor)
    k.export()


# ---------------------------------------------------------------- suspension fairings

def suspension(tier):
    k = Kit(f"Suspension_{tier}")
    def fairings(s):
        for z in (1.28, 0.86):
            k.element(s * 0.45, s * 1.45, y=lambda x: -4.5, z=lambda x, z=z: z, chord=lambda x: 0.34, angle=lambda x: math.radians(-3), m=CARBON, thick=0.1, steps=4)
        if tier == 3:
            for z in (1.12, 0.74):
                k.element(s * 0.55, s * 1.62, y=lambda x: 2.8, z=lambda x, z=z: z, chord=lambda x: 0.32, angle=lambda x: math.radians(-3), m=CARBON, thick=0.1, steps=4)
            k.box((s * 1.42, -4.35, 1.5), (0.18, 0.4, 0.025), PAINT)       # upright winglet
    mirror(fairings)
    k.export()


# ---------------------------------------------------------------- brake ducts

def brakes(tier):
    k = Kit(f"Brakes_{tier}")
    def ducts(s):
        x = s * 1.6
        if tier == 2:
            k.box((x, -4.92, 0.92), (0.22, 0.28, 0.26), CARBON)
        else:
            k.box((x, -4.95, 0.95), (0.3, 0.34, 0.36), CARBON)
            for w in range(3):   # winglet stack on top of the duct
                k.box((s * 1.58, -4.75 + 0.06 * w, 1.24 + 0.1 * w), (0.32, 0.5 - 0.08 * w, 0.025), PAINT if w == 2 else CARBON)
            k.box((s * 1.42, 2.75, 1.42), (0.12, 0.5, 0.18), CARBON)       # rear duct
    mirror(ducts)
    k.export()


for t in (2, 3):
    front_wing(t)
    rear_wing(t)
    engine(t)
    gearbox(t)
    suspension(t)
    brakes(t)
