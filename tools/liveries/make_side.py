"""
The car from the side for the paint shop's little pictures (assets/liveries/side.png, 1024 x 248): red = light and shade,
green = what the livery paints, alpha = the car. Same scale and place as the masks of make_liveries.py.

Run:  python3 tools/liveries/make_side.py       (needs bpy)
"""
import os

import bpy
import numpy as np
from PIL import Image, ImageFilter

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
W, H, SS = 1024, 248, 3
U = W / 12.4 * SS
bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.ops.import_scene.gltf(filepath=os.path.join(ROOT, "assets", "others", "car", "f1_hd.glb"))
depth = np.full((H * SS, W * SS), -9e9); light = np.zeros_like(depth); paint = np.zeros_like(depth)
for o in bpy.data.objects:
    if o.type != "MESH": continue
    me = o.data; me.calc_loop_triangles(); rot = o.matrix_world.to_3x3().inverted().transposed()
    P = [o.matrix_world @ v.co for v in me.vertices]; N = [(rot @ v.normal).normalized() for v in me.vertices]
    for t in me.loop_triangles:
        m = me.materials[t.material_index]; is_paint = m.name.startswith("BaseColor"); base = 1 if is_paint else max(0.10, min(0.55, sum(m.node_tree.nodes["Principled BSDF"].inputs[0].default_value[:3]) / 3 * 2.2))
        q = np.array([((P[i].y * -1 + 5.2) * U, (2.9 - P[i].z) * U, P[i].x) for i in t.vertices]); n = np.array([(N[i].x, N[i].z) for i in t.vertices])
        x0, x1 = max(0, int(q[:, 0].min())), min(W * SS - 1, int(q[:, 0].max()) + 1); y0, y1 = max(0, int(q[:, 1].min())), min(H * SS - 1, int(q[:, 1].max()) + 1)
        if x1 < x0 or y1 < y0: continue
        X, Y = np.meshgrid(np.arange(x0, x1 + 1) + .5, np.arange(y0, y1 + 1) + .5); (ax, ay, az), (bx, by, bz), (cx, cy, cz) = q
        d = (by - cy) * (ax - cx) + (cx - bx) * (ay - cy)
        if abs(d) < 1e-9: continue
        u = ((by - cy) * (X - cx) + (cx - bx) * (Y - cy)) / d; v = ((cy - ay) * (X - cx) + (ax - cx) * (Y - cy)) / d; w = 1 - u - v
        z = u * az + v * bz + w * cz; sl = np.s_[y0:y1 + 1, x0:x1 + 1]; ok = (u >= -1e-6) & (v >= -1e-6) & (w >= -1e-6) & (z > depth[sl])
        up = u * n[0, 1] + v * n[1, 1] + w * n[2, 1]; s = np.clip(0.62 + 0.42 * np.clip(up, -1, 1) + 0.5 * np.exp(-((up - 0.72) / 0.10) ** 2), 0.18, 1.25) / 1.25
        depth[sl] = np.where(ok, z, depth[sl]); light[sl] = np.where(ok, s if is_paint else base * (0.6 + 0.5 * np.clip(up, 0, 1)), light[sl]); paint[sl] = np.where(ok, float(is_paint), paint[sl])
a = depth > -1e9
im = Image.merge("RGBA", [Image.fromarray((np.clip(c, 0, 1) * 255).astype("uint8")) for c in (light, paint, light * 0, a.astype(float))]).resize((W, H), Image.BOX)
im.save(os.path.join(ROOT, "assets", "liveries", "side.png"), optimize=True)
