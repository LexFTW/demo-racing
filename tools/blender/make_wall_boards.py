"""
Braking-distance boards mounted on the barriers, as on the street circuits of the championship
(Monaco, Baku, Singapore, Jeddah): wall_brake_150 / wall_brake_100 / wall_brake_50.

A white board with a big black number and a black border, hung on the barrier above the tyres (or the
guardrail) on two steel brackets: hinged at its near end on the fence line and turned 28 degrees out towards
the oncoming cars, so its far end stays above the tyre stack and never reaches into the run-off.

Frame: the same as the barrier pieces (tyre_wall_*.glb, armco_*.glb): +X is the direction the cars travel,
-Y (glTF +Z) faces the track, origin at the foot of the barrier. The game places a board on the barrier bay
it belongs to, with that bay's transform and scale.
Units: metres. Run:  python make_wall_boards.py -- <output folder>     (bpy module)
"""
import math, os, sys

HERE = os.path.dirname(os.path.abspath(__file__))
src = open(os.path.join(HERE, "make_trackside_signs.py")).read()
exec(src[:src.index("# ---------------------------------------------------------------- braking boards")])

import bpy
from mathutils import Matrix, Vector

ANGLE = math.radians(28)     # out from the barrier line, towards the oncoming cars
W, H, T = 1.4, 0.95, 0.05    # board
FENCE_Y = 0.45               # hinge line, behind the front of the tyres (-0.35)
BOTTOM = 1.05                # just above the tyre stack / guardrail

for n in (150, 100, 50):
    reset()
    white = material("WallBoardWhite", (0.93, 0.93, 0.92), 0.5)
    steel = material("WallBoardSteel", (0.18, 0.19, 0.21), 0.5, 0.6)
    img = face_image(f"wall_brake_{n}", str(n), 600, 408, (238, 238, 236), (14, 14, 16), border=(14, 14, 16), size=300)
    pic = material("WallBoardFace", (1, 1, 1), 0.5, image=img)
    zc = BOTTOM + H / 2
    parts = [box("Back", (W, T, H), (0, T / 2, zc), white)]
    parts.append(face("Face", W * 0.98, H * 0.97, (0, -0.004, zc), pic))
    # Brackets from the back of the board to the fence line (rotated with it, then trimmed to reach the hinge).
    for x in (-W * 0.3, W * 0.3):
        parts.append(box("Bracket", (0.08, 0.06, H * 0.8), (x, T + 0.03, zc), steel))
    for o in parts:
        o.select_set(False)
    # Turn about the near end (-X), then move that end onto the hinge line.
    rot = Matrix.Rotation(-ANGLE, 4, "Z")
    hinge = Vector((-W / 2, T, 0))
    for o in parts:
        o.matrix_world = Matrix.Translation(hinge) @ rot @ Matrix.Translation(-hinge) @ o.matrix_world
        o.matrix_world = Matrix.Translation(Vector((0, FENCE_Y - T, 0))) @ o.matrix_world
    # Struts from the board's far end back to the fence, and a clamp bar on the fence.
    far = Vector((-W / 2 + W * math.cos(ANGLE), FENCE_Y - W * math.sin(ANGLE), 0))
    for z in (BOTTOM + 0.15, BOTTOM + H - 0.15):
        mid = Vector(((far.x + W / 2) / 2 + -W / 2 / 2 + W / 4, (far.y + FENCE_Y) / 2 + 0.05, z))
        length = (Vector((far.x, far.y, 0)) - Vector((far.x, FENCE_Y, 0))).length
        parts.append(box("Strut", (0.05, length, 0.05), (far.x - 0.05, (far.y + FENCE_Y) / 2 + 0.05, z), steel))
    parts.append(box("Clamp", (W * 1.05, 0.06, 0.08), (-W / 2 + W * 0.5, FENCE_Y + 0.05, BOTTOM + 0.1), steel))
    bpy.ops.object.select_all(action="SELECT")
    bpy.context.view_layer.objects.active = parts[0]
    for o in bpy.context.selected_objects:
        bpy.context.view_layer.objects.active = o
        bpy.ops.object.transform_apply(location=False, rotation=True, scale=True)
    export(f"wall_brake_{n}")
