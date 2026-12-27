"""
The TV cameras by the track (src/Game/TvCrews.cs): a scaffold platform, the tripod standing on it and the camera, which
turns and tilts on its own. The operator is one of the people of make_people.py (cameraman_*).
Units: metres, Z up in Blender (+Y up exported), facing -Y (= +Z in Godot), origin on the ground under the tripod.
  python3 make_tv_camera.py -- <out dir>        (or: blender -b -P make_tv_camera.py -- <out dir>)
"""
import bpy, bmesh, math, os, sys
from mathutils import Vector

OUT = sys.argv[sys.argv.index("--") + 1] if "--" in sys.argv else "/tmp/props"
os.makedirs(OUT, exist_ok=True)
DECK = 1.1              # height of the platform's floor (TvCrews.Deck)
PIVOT = 1.30            # the tripod's head above it (TvCrews.Pivot); the camera's origin

LOOKS = {"TvSteel": (0.42, 0.44, 0.47), "TvDeck": (0.12, 0.12, 0.13), "TvBlack": (0.025, 0.025, 0.03),
         "TvGrey": (0.30, 0.31, 0.33), "TvBanner": (0.02, 0.09, 0.32), "TvGlass": (0.05, 0.12, 0.20), "TvScreen": (0.25, 0.55, 0.75)}


class Model:
    def __init__(self, name):
        bpy.ops.wm.read_factory_settings(use_empty=True)
        self.name, self.bm, self.mats = name, bmesh.new(), []

    def mat(self, name):
        if name not in self.mats:
            self.mats.append(name)
        return self.mats.index(name)

    def hexa(self, pts, mat):
        v = [self.bm.verts.new(p) for p in pts]
        for f in ((3, 2, 1, 0), (4, 5, 6, 7), (0, 1, 5, 4), (1, 2, 6, 5), (2, 3, 7, 6), (3, 0, 4, 7)):
            self.bm.faces.new([v[i] for i in f]).material_index = self.mat(mat)

    def box(self, c, s, mat, front=1.0):
        """front: scale of the -Y end (a lens hood opens, a body narrows)."""
        cx, cy, cz = c
        x, y, z = (k / 2 for k in s)
        self.hexa([Vector((cx + a * x * (front if b < 0 else 1), cy + b * y, cz + d * z * (front if b < 0 else 1)))
                   for d in (-1, 1) for a, b in ((-1, -1), (1, -1), (1, 1), (-1, 1))], mat)

    def bar(self, p, q, w, mat):
        p, q = Vector(p), Vector(q)
        z = (q - p).normalized()
        x = (Vector((0, 1, 0)) if abs(z.y) < 0.9 else Vector((1, 0, 0))).cross(z).normalized() * w / 2
        y = z.cross(x).normalized() * w / 2
        self.hexa([o + a * x + b * y for o in (p, q) for a, b in ((-1, -1), (1, -1), (1, 1), (-1, 1))], mat)

    def export(self):
        bmesh.ops.recalc_face_normals(self.bm, faces=self.bm.faces[:])
        mesh = bpy.data.meshes.new(self.name)
        self.bm.to_mesh(mesh)
        self.bm.free()
        for n in self.mats:
            m = bpy.data.materials.new(n)
            m.use_nodes = True
            b = m.node_tree.nodes["Principled BSDF"]
            b.inputs["Base Color"].default_value = (*LOOKS[n], 1)
            b.inputs["Roughness"].default_value = 0.3 if n in ("TvGlass", "TvScreen") else 0.8
            m.use_backface_culling = True
            mesh.materials.append(m)
        o = bpy.data.objects.new(self.name, mesh)
        bpy.context.scene.collection.objects.link(o)
        bpy.ops.export_scene.gltf(filepath=os.path.join(OUT, self.name + ".glb"), export_format="GLB", export_yup=True)
        print("EXPORT", self.name, sum(len(p.vertices) - 2 for p in mesh.polygons), "tris")


def platform():
    m = Model("tv_platform")
    w, f, b = 1.35, -1.05, 1.45                       # half width, front and back (the operator walks behind the camera)
    m.box((0, (f + b) / 2, DECK - 0.04), (2 * w, b - f, 0.08), "TvDeck")
    for y in (f, b):
        m.box((0, y, DECK - 0.13), (2 * w, 0.07, 0.10), "TvSteel")
    for x in (-w, w):
        m.box((x, (f + b) / 2, DECK - 0.13), (0.07, b - f, 0.10), "TvSteel")
        for y in (f, b):                              # legs go on into the ground, for slopes
            m.box((x, y, (DECK - 2.6) / 2 + 0.0), (0.07, 0.07, DECK + 2.6), "TvSteel")
            m.box((x, y, DECK + 0.5), (0.05, 0.05, 1.0), "TvSteel")
        m.bar((x, f, 0.1), (x, b, DECK - 0.2), 0.045, "TvSteel")
        for z in (0.52, 1.0):                         # rails at the sides and the back: open to the front
            m.box((x, (f + b) / 2, DECK + z), (0.045, b - f, 0.045), "TvSteel")
    for z in (0.52, 1.0):
        m.box((0.35, b, DECK + z), (2 * w - 0.7, 0.045, 0.045), "TvSteel")
    m.box((0, f, DECK + 0.45), (2 * w, 0.045, 0.045), "TvSteel")
    m.box((0, f - 0.05, DECK / 2 - 0.02), (2 * w - 0.1, 0.03, DECK - 0.22), "TvBanner")
    # ladder in the gap of the back rail
    for x in (-1.25, -0.75):
        m.bar((x, b + 0.45, -0.3), (x, b + 0.04, DECK + 0.9), 0.045, "TvSteel")
    for k in range(4):
        z = 0.15 + k * 0.28
        m.box((-1.0, b + 0.45 - 0.41 * (z + 0.3) / (DECK + 1.2), z), (0.5, 0.04, 0.04), "TvSteel")
    # tripod
    top = DECK + PIVOT - 0.10
    for a in (90, 210, 330):
        x, y = math.cos(math.radians(a)), -math.sin(math.radians(a))
        m.bar((x * 0.07, y * 0.07, top - 0.05), (x * 0.42, y * 0.42, DECK), 0.055, "TvBlack")
    m.box((0, 0, top), (0.20, 0.20, 0.14), "TvBlack")
    m.export()


def camera():
    m = Model("tv_camera")
    m.box((0, 0.02, 0.04), (0.16, 0.42, 0.08), "TvBlack")          # head plate
    m.box((0, 0.16, 0.25), (0.24, 0.44, 0.32), "TvGrey")           # body
    m.box((0, -0.36, 0.25), (0.30, 0.62, 0.32), "TvBlack")         # the box lens
    m.box((0, -0.74, 0.25), (0.28, 0.16, 0.28), "TvBlack", front=1.25)
    m.box((0, -0.822, 0.25), (0.26, 0.01, 0.26), "TvGlass")
    m.box((0, 0.20, 0.47), (0.05, 0.05, 0.12), "TvBlack")          # viewfinder on its arm
    m.box((0, 0.26, 0.56), (0.26, 0.10, 0.19), "TvBlack")
    m.box((0, 0.312, 0.56), (0.21, 0.01, 0.14), "TvScreen")
    m.box((0, -0.05, 0.45), (0.05, 0.36, 0.05), "TvBlack")         # carrying handle
    for x in (-1, 1):                                              # pan bars, to the operator's hands
        m.bar((x * 0.10, 0.10, 0.03), (x * 0.20, 0.52, -0.08), 0.035, "TvBlack")
    m.export()


platform()
camera()
