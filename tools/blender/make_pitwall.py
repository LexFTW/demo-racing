"""
Pit wall for the game, built procedurally in Blender (bpy), after the F1 pit walls seen on TV:

- pitwall_segment : 4 m of pit wall: white concrete wall with a painted band and coping on the track
                    side, the tall debris fence on top (posts, cables, mesh, top leaning over the track).
- pitwall_stand   : a team's pit wall stand (the "prat perch") behind the wall: raised steel deck with
                    steps from the pit lane, a long desk with a row of monitors, four engineers on high
                    stools with headsets, side screens, a back panel and a roof with a fascia in the team
                    colour (material "TeamColor", recoloured per team in the game) and a GPS mast.

Run:  python make_pitwall.py -- <output folder>     (bpy module, Blender 4.x / 5.x)
Units: metres, Z up in Blender (exported +Y up). The track is on -Y (= +Z in glTF). The wall's back face
(pit lane side) is the plane y = 0.2; the stand stands on y >= 0.2, its roof reaching back over the wall.
"""
import bpy, bmesh, math, os, sys
from mathutils import Vector, Matrix

OUT = sys.argv[sys.argv.index("--") + 1] if "--" in sys.argv else "/tmp/pitwall_props"
os.makedirs(OUT, exist_ok=True)


def reset():
    bpy.ops.wm.read_factory_settings(use_empty=True)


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
        b.inputs["Emission Color"].default_value = (*emit, 1)
        b.inputs["Emission Strength"].default_value = strength
    return m


class Builder:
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

    def finish(self, smooth=None):
        if smooth: bmesh.ops.remove_doubles(self.bm, verts=self.bm.verts[:], dist=0.0004)
        bmesh.ops.recalc_face_normals(self.bm, faces=[f for f in self.bm.faces])
        self.bm.to_mesh(self.mesh)
        self.bm.free()
        for p in self.mesh.polygons: p.use_smooth = False
        if smooth:      # rounded shapes: edges flatter than this (degrees) shade smoothly
            bpy.ops.object.select_all(action='DESELECT'); self.obj.select_set(True); bpy.context.view_layer.objects.active = self.obj
            bpy.ops.object.shade_smooth_by_angle(angle=math.radians(smooth))
            for md in list(self.obj.modifiers): bpy.ops.object.modifier_apply(modifier=md.name)
        return self.obj


def export(name, objects):
    bpy.ops.object.select_all(action='DESELECT')
    for o in objects: o.select_set(True)
    path = os.path.join(OUT, name + ".glb")
    bpy.ops.export_scene.gltf(filepath=path, export_format='GLB', use_selection=True, export_yup=True, export_apply=True)
    tris = sum(len(p.vertices) - 2 for o in objects for p in o.data.polygons)
    print(f"EXPORT {name}: {tris} tris")


WALL_T = 0.4      # wall thickness (m), centred on y = 0
WALL_H = 1.15
FENCE_TOP = 3.3


def pitwall_segment():
    reset()
    concrete = material("PitWallConcrete", (0.92, 0.92, 0.90), 0.85)
    coping = material("PitWallCoping", (0.70, 0.71, 0.72), 0.8)
    band = material("PitWallBand", (0.10, 0.16, 0.32), 0.6)
    steel = material("FenceSteel", (0.55, 0.57, 0.60), 0.4, 0.7)
    mesh = material("FenceMesh", (0.30, 0.32, 0.35), 0.5, 0.6, alpha=0.28)
    L = 4.0
    b = Builder("PitWall")
    h = WALL_T / 2
    # wall block (slightly battered track face) and coping
    b.face([(-L / 2, -h, 0), (L / 2, -h, 0), (L / 2, -h + 0.04, WALL_H), (-L / 2, -h + 0.04, WALL_H)], concrete)
    b.face([(L / 2, h, 0), (-L / 2, h, 0), (-L / 2, h, WALL_H), (L / 2, h, WALL_H)], concrete)
    b.box((0, 0.02, WALL_H + 0.05), (L, WALL_T + 0.06, 0.1), coping)
    # painted band on the track face
    b.face([(-L / 2, -h - 0.005, 0.35), (L / 2, -h - 0.005, 0.35), (L / 2, -h + 0.02, 0.85), (-L / 2, -h + 0.02, 0.85)], band)
    # debris fence: one post per segment, three cables, mesh panel, top leaning towards the track
    post_x = -L / 2 + 0.06
    b.box((post_x, 0.05, (WALL_H + FENCE_TOP) / 2), (0.1, 0.1, FENCE_TOP - WALL_H), steel)
    tilt = Matrix.Rotation(math.radians(-35), 3, 'X')
    b.box(Vector((post_x, 0.05, FENCE_TOP)) + tilt @ Vector((0, 0, 0.35)), (0.08, 0.08, 0.7), steel, rot=tilt)
    for z in (1.8, 2.6):
        b.box((0, 0.03, z), (L, 0.025, 0.025), steel)
    f = Builder("PitWallFence")
    f.quad2([(-L / 2, 0.03, WALL_H + 0.1), (L / 2, 0.03, WALL_H + 0.1), (L / 2, 0.03, FENCE_TOP), (-L / 2, 0.03, FENCE_TOP)], mesh)
    f.quad2([(-L / 2, 0.03, FENCE_TOP), (L / 2, 0.03, FENCE_TOP), (L / 2, -0.37, FENCE_TOP + 0.57), (-L / 2, -0.37, FENCE_TOP + 0.57)], mesh)
    export("pitwall_segment", [b.finish(), f.finish()])


sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import figure as fig  # noqa: E402


def engineer(b, x, y, deck, team, skin, dark, headset, hair):
    """Seated engineer facing the track (-Y): stool, legs, torso in team kit, head with headset."""
    b.box((x, y + 0.05, deck + 0.38), (0.36, 0.36, 0.06), dark)                # stool seat
    b.box((x, y + 0.05, deck + 0.18), (0.06, 0.06, 0.36), dark)                # stool post
    hip = deck + 0.44
    y += 0.05
    fig.column(b.face, [(y, hip - 0.03, 0.15, 0.13), (y, hip + 0.07, 0.162, 0.115)], dark, 10, x, 2.3)
    fig.torso(b.face, hip, team, 10, 1.0, x, y)
    for s in (-1, 1):
        fig.tube(b.face, [((x + s * 0.085, y, hip + 0.035), 0.082), ((x + s * 0.095, y - 0.22, hip + 0.04), 0.076), ((x + s * 0.10, y - 0.36, hip + 0.03), 0.064), ((x + s * 0.10, y - 0.41, hip - 0.03), 0.057), ((x + s * 0.10, y - 0.385, hip - 0.16), 0.058), ((x + s * 0.10, y - 0.36, deck + 0.05), 0.046)], dark, 7)
        fig.shoe(b.face, x + s * 0.10, dark, 7, y - 0.38, deck)
        fig.arm(b.face, (x + s * fig.SHOULDER_X, y, hip + fig.SHOULDER), (x + s * 0.255, y - 0.12, hip + 0.31), (x + s * 0.13, y - 0.33, hip + 0.35), team, team, skin, 7)
    fig.head(b.face, hip + fig.HEAD_Z, skin, hair, 11, 8, y - 0.012, x)
    fig.headset(b.face, hip + fig.HEAD_Z, headset, y - 0.012, x)


def pitwall_stand():
    reset()
    team = material("TeamColor", (0.85, 0.10, 0.12), 0.5)
    white = material("StandWhite", (0.93, 0.93, 0.93), 0.5)
    steel = material("StandSteel", (0.35, 0.37, 0.40), 0.45, 0.6)
    deckm = material("StandDeck", (0.22, 0.23, 0.25), 0.8, 0.2)
    desk = material("StandDesk", (0.12, 0.12, 0.13), 0.5)
    screen = material("Screen", (0.05, 0.12, 0.22), 0.2, emit=(0.30, 0.55, 0.95), strength=1.6)
    under = material("StandUnderRoof", (0.18, 0.18, 0.20), 0.7)
    glass = material("StandGlass", (0.55, 0.68, 0.75), 0.1, 0.1, alpha=0.35)
    skin = material("Skin", (0.80, 0.62, 0.50), 0.7)
    headset = material("Headset", (0.05, 0.05, 0.06), 0.4)
    b = Builder("PitWallStand")
    W = 6.0
    y0, y1 = WALL_T / 2, 1.95          # deck from the wall's back face to the pit lane side
    deck = 0.95                         # deck height: the engineers look over the wall
    # legs and deck
    for x in (-W / 2 + 0.1, W / 2 - 0.1):
        for y in (y0 + 0.1, y1 - 0.1):
            b.box((x, y, deck / 2), (0.1, 0.1, deck), steel)
    b.box((0, (y0 + y1) / 2, deck - 0.05), (W, y1 - y0, 0.1), deckm)
    # skirt on the pit lane side, team colour with a white stripe
    b.face([(W / 2, y1, 0.05), (-W / 2, y1, 0.05), (-W / 2, y1, deck - 0.1), (W / 2, y1, deck - 0.1)], team)
    # steps up from the pit lane at one end
    for k in range(3):
        b.box((W / 2 - 0.45, y1 + 0.15 + 0.22 * (2 - k), deck * (k + 1) / 4), (0.7, 0.24, 0.06), steel)
    # desk along the wall with monitors facing the engineers (+Y)
    b.box((0, y0 + 0.28, deck + 0.38), (W - 0.3, 0.5, 0.76), desk)
    for k in range(8):
        x = -W / 2 + 0.55 + k * (W - 1.1) / 7
        b.box((x, y0 + 0.2, deck + 1.02), (0.6, 0.06, 0.44), desk)
        b.face([(x + 0.27, y0 + 0.235, deck + 0.83), (x - 0.27, y0 + 0.235, deck + 0.83),
                (x - 0.27, y0 + 0.235, deck + 1.21), (x + 0.27, y0 + 0.235, deck + 1.21)], screen)
    hairs = [material("Hair%d" % k, c, 0.9) for k, c in enumerate(((0.03, 0.02, 0.015), (0.16, 0.08, 0.035), (0.02, 0.018, 0.016), (0.34, 0.22, 0.10)))]
    # engineers (four seats, two empty desks)
    for k, x in enumerate((-2.1, -0.7, 0.7, 2.1)):
        engineer(b, x, 1.15, deck, team, skin, desk, headset, hairs[k])
    # back rail (pit lane side) and side screens
    b.box((0, y1 - 0.03, deck + 0.55), (W, 0.05, 0.05), steel)
    b.box((0, y1 - 0.03, deck + 1.05), (W, 0.05, 0.05), steel)
    for sx in (-1, 1):
        x = sx * (W / 2 - 0.02)
        b.quad2([(x, y0, deck), (x, y1, deck), (x, y1, deck + 2.2), (x, y0, deck + 2.2)], glass)
        b.face([(x, y0, deck), (x, y1, deck), (x, y1, deck + 0.6), (x, y0, deck + 0.6)][::sx], team)
    # roof: four posts, slab reaching back over the wall, team fascia front and back
    roof = deck + 2.45
    for x in (-W / 2 + 0.08, W / 2 - 0.08):
        for y in (y0 + 0.08, y1 - 0.08):
            b.box((x, y, (deck + roof) / 2), (0.08, 0.08, roof - deck), steel)
    ry0, ry1 = y0 - 0.15, y1 + 0.15
    b.face([(-W / 2 - 0.1, ry0, roof + 0.25), (W / 2 + 0.1, ry0, roof + 0.25), (W / 2 + 0.1, ry1, roof + 0.25), (-W / 2 - 0.1, ry1, roof + 0.25)], white)
    b.face([(-W / 2 - 0.1, ry1, roof), (W / 2 + 0.1, ry1, roof), (W / 2 + 0.1, ry0, roof), (-W / 2 - 0.1, ry0, roof)], under)
    b.face([(-W / 2 - 0.1, ry0, roof), (W / 2 + 0.1, ry0, roof), (W / 2 + 0.1, ry0, roof + 0.25), (-W / 2 - 0.1, ry0, roof + 0.25)], team)
    b.face([(W / 2 + 0.1, ry1, roof), (-W / 2 - 0.1, ry1, roof), (-W / 2 - 0.1, ry1, roof + 0.25), (W / 2 + 0.1, ry1, roof + 0.25)], team)
    for sx in (-1, 1):
        x = sx * (W / 2 + 0.1)
        b.face([(x, ry0, roof), (x, ry1, roof), (x, ry1, roof + 0.25), (x, ry0, roof + 0.25)][::sx], team)
    # back panel under the roof (team colour board seen from the pit lane)
    b.face([(W / 2, y1 + 0.01, roof - 0.55), (-W / 2, y1 + 0.01, roof - 0.55), (-W / 2, y1 + 0.01, roof - 0.05), (W / 2, y1 + 0.01, roof - 0.05)], team)
    # GPS / radio mast with a dome
    b.box((-W / 2 + 0.4, y1 - 0.3, roof + 0.85), (0.05, 0.05, 1.2), steel)
    b.box((-W / 2 + 0.4, y1 - 0.3, roof + 1.5), (0.18, 0.18, 0.12), white)
    export("pitwall_stand", [b.finish(48)])


pitwall_segment()
pitwall_stand()
