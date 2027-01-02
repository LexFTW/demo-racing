"""Counts the buildings of a circuit that run into each other, into a street or into the circuit.

  blender -b tools/blender/tracks/<id>.blend -P tools/blender/tracks/choques.py -- <id>        (or python3 with bpy)
"""
import math
import os
import re
import sys

import bpy
from mathutils import Vector

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import track_blend  # noqa: E402

BUILDING = re.compile(r"^(building|casa_|bloque_|low-detail-|madrid_block|ifema_hall|bcn_|masia|nave|styrian_|ardennes_|terrace_row|boathouse|cbd_|eureka|barn|cascina|hay_hut|mall_|w_hotel)", re.I)
SLACK = 0.12  # touching walls are fine


def footprint(o):
    q = [(o.matrix_world @ Vector(o.bound_box[k])).xy for k in (0, 4, 7, 3)]
    mid = (q[0] + q[2]) / 2
    a, b = (q[1] - q[0]), (q[3] - q[0])
    return mid, a.normalized(), b.normalized(), a.length / 2 - SLACK, b.length / 2 - SLACK


def overlap(p, q):
    d = q[0] - p[0]
    for axis in (p[1], p[2], q[1], q[2]):
        reach = sum(abs(r[1].dot(axis)) * r[3] + abs(r[2].dot(axis)) * r[4] for r in (p, q))
        if abs(d.dot(axis)) >= reach:
            return False
    return True


def check(drop_only=False):
    lib = bpy.data.collections.get("Biblioteca")
    hidden = {o.name for o in lib.all_objects} if lib else set()
    items = [(o, footprint(o)) for o in bpy.data.objects
             if o.type == "MESH" and o.users_collection and o.name not in hidden and BUILDING.match(o.name)]
    bad = []
    for i, (a, p) in enumerate(items):
        for b, q in items[i + 1:]:
            if (q[0] - p[0]).length < math.hypot(p[3], p[4]) + math.hypot(q[3], q[4]) and overlap(p, q):
                bad.append((a.name, b.name, tuple(round(v) for v in p[0])))
    if drop_only:
        return bad
    # Streets: no asphalt under a building's footprint.
    streets = bpy.data.objects.get("FieldsCalles")
    on_road = []
    if streets:
        mesh = streets.data
        lanes = [f.center.xy for f in mesh.polygons if mesh.materials[f.material_index].name.startswith("calle_asfalto")]
        grid = {}
        for c in lanes:
            grid.setdefault((int(c.x // 12), int(c.y // 12)), []).append(c)
        for o, (mid, ax, ay, hx, hy) in items:
            if o.name.startswith(("ifema_hall", "nave")):
                continue  # they stand on their own esplanade
            for gx in range(int(mid.x // 12) - 1, int(mid.x // 12) + 2):
                for gy in range(int(mid.y // 12) - 1, int(mid.y // 12) + 2):
                    if any(abs((c - mid).dot(ax)) < hx and abs((c - mid).dot(ay)) < hy for c in grid.get((gx, gy), ())):
                        on_road.append(o.name)
                        break
                else:
                    continue
                break
    line = [Vector((x, -z)) for x, z, _ in track_blend.trazado_points(bpy.data.objects[track_blend.TRAZADO])]
    on_track = [o.name for o, (mid, ax, ay, hx, hy) in items
                if any(abs((c - mid).dot(ax)) < hx + 5 and abs((c - mid).dot(ay)) < hy + 5 for c in line)]
    return len(items), bad, on_road, on_track


if __name__ == "__main__":
    track_id = sys.argv[-1]
    if not bpy.data.filepath:
        bpy.ops.wm.open_mainfile(filepath=track_blend.blend_path(track_id))
    n, bad, road, track = check()
    print(f"[choques] {track_id}: {n} edificios, {len(bad)} choques, {len(road)} en la calzada, {len(track)} en la pista")
    for b in bad[:6]:
        print("   ", *b)
