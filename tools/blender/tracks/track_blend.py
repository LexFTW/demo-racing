"""Circuits as Blender files: what the game shows is what is in tools/blender/tracks/<id>.blend.

Each .blend has three collections:
  Trazado   the curve "Trazado": the centre line the race runs on (point 0 on the start line, in driving
            order, heights included). Edit it and export: the simulator, the AI and the cameras follow it.
  Generado  what the game generated from the trazado (ground, asphalt, kerbs, walls, stands...), one
            sub-collection per kind. Retouch it freely; it is only rebuilt when you ask (regenerar).
  Decorado  everything placed by hand (decorar.py adds the Kenney dressing here). Never rebuilt.
  Referencia  what the game keeps generating, shown for reference only (the water: the game draws it at
            this level wherever the ground is lower; the ground of the paddock, where the game puts the teams'
            trucks and motorhomes: leave it free). Not exported.
  Biblioteca  hidden: one copy of each Kenney model, which the Decorado pieces share. Not exported.

Run with Blender in the background (python3 with the bpy module works too):
  blender -b -P track_blend.py -- crear <id> <baked.glb> <trazado.json>   new .blend from a game bake
  blender -b <id>.blend -P track_blend.py -- exportar <id>               scenery glb + trazado json
  blender -b <id>.blend -P track_blend.py -- regenerar <id> <baked.glb>  swap Generado for a new bake
  blender -b <id>.blend -P track_blend.py -- sustituir <id> <baked.glb> Gradas Cimientos
                                                                         swap only those sub-collections of Generado
  blender -b <id>.blend -P track_blend.py -- despejar <id>               take what Decorado has on the paddock away
The shell wrappers next to this file (exportar.sh, regenerar.sh) chain these with the game's tools.
"""
import json
import os
import re
import sys

import bpy
from mathutils import Vector

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.abspath(os.path.join(HERE, "..", "..", ".."))
TRAZADO, GENERADO, DECORADO, REFERENCIA = "Trazado", "Generado", "Decorado", "Referencia"
# Collections that stay in Blender: never exported to the game.
NOT_EXPORTED = (TRAZADO, REFERENCIA, "Biblioteca")


def blend_path(track_id):
    return os.path.join(HERE, f"{track_id}.blend")


def baked_path(track_id):
    return os.path.join(REPO, "assets", "tracks", "baked", f"{track_id}.glb")


def trazado_path(track_id):
    return os.path.join(HERE, f"{track_id}.trazado.json")


def collection(name, parent=None):
    col = bpy.data.collections.get(name)
    if col is None:
        col = bpy.data.collections.new(name)
        (parent or bpy.context.scene.collection).children.link(col)
    return col


# ---------- Trazado ----------

def build_trazado(track_id, json_path):
    """The centre line as a closed poly curve. Game (x, z, height) -> Blender (x, -z, height)."""
    data = json.load(open(json_path))
    col = collection(TRAZADO)
    old = bpy.data.objects.get(TRAZADO)
    if old:
        bpy.data.objects.remove(old, do_unlink=True)
    curve = bpy.data.curves.new(TRAZADO, "CURVE")
    curve.dimensions = "3D"
    spline = curve.splines.new("POLY")
    pts = data["points"]
    spline.points.add(len(pts) - 1)
    for sp, (x, z, h) in zip(spline.points, pts):
        sp.co = (x, -z, h, 1)
    spline.use_cyclic_u = True
    curve.bevel_depth = 0.15
    obj = bpy.data.objects.new(TRAZADO, curve)
    obj.show_in_front = True
    obj["samples"] = data.get("samples", len(pts))
    obj["track_id"] = track_id
    mat = bpy.data.materials.get("Trazado") or bpy.data.materials.new("Trazado")
    mat.diffuse_color = (1.0, 0.85, 0.0, 1)
    curve.materials.append(mat)
    col.objects.link(obj)
    # A flag over the start line, so point 0 is easy to find.
    flag = bpy.data.objects.get("Salida") or bpy.data.objects.new("Salida", None)
    flag.empty_display_type = "SINGLE_ARROW"
    flag.empty_display_size = 6
    flag.location = (pts[0][0], -pts[0][1], pts[0][2])
    if flag.name not in col.objects:
        col.objects.link(flag)
    return obj


def trazado_points(obj):
    """Points of the curve in driving order, back in game coordinates (x, z, height)."""
    deps = bpy.context.evaluated_depsgraph_get()
    spline = obj.data.splines[0]
    mw = obj.matrix_world
    if spline.type == "BEZIER":
        # Evaluated segment by segment, as the curve is drawn (the start is the first control point).
        from mathutils.geometry import interpolate_bezier
        bp = spline.bezier_points
        n = len(bp)
        res = max(int(obj.data.resolution_u), 12)
        verts = []
        starts = []
        for i in range(n if spline.use_cyclic_u else n - 1):
            a, b = bp[i], bp[(i + 1) % n]
            seg = interpolate_bezier(a.co, a.handle_right, b.handle_left, b.co, res + 1)
            starts.append(len(verts))
            verts += [mw @ v for v in seg[:-1]]
        # Heights follow the distance driven, not the curve's parameter (which slows down in tight bends and
        # would put kinks in the slope there): a smooth monotone spline through the control points' heights.
        if spline.use_cyclic_u and n >= 3:
            arc = [0.0]
            for u, v in zip(verts, verts[1:] + verts[:1]):
                arc.append(arc[-1] + ((v.x - u.x) ** 2 + (v.y - u.y) ** 2) ** 0.5)
            total = arc[-1]
            ka = [arc[k] for k in starts]
            kz = [verts[k].z for k in starts]
            m = len(ka)
            seg_len = [((ka[(j + 1) % m] - ka[j]) % total) or 1e-6 for j in range(m)]
            slope = [(kz[(j + 1) % m] - kz[j]) / seg_len[j] for j in range(m)]
            tang = []
            for j in range(m):
                d0, d1 = slope[j - 1], slope[j]
                tang.append(0.0 if d0 * d1 <= 0 else 2 * d0 * d1 / (d0 + d1))   # harmonic mean: no overshoot
            for j in range(m):
                k0, k1 = starts[j], (starts[j + 1] if j + 1 < m else len(verts))
                h = seg_len[j]
                for k in range(k0, k1):
                    t = (arc[k] - ka[j]) / h
                    h00, h10, h01, h11 = 2 * t**3 - 3 * t**2 + 1, t**3 - 2 * t**2 + t, -2 * t**3 + 3 * t**2, t**3 - t**2
                    verts[k].z = h00 * kz[j] + h10 * h * tang[j] + h01 * kz[(j + 1) % m] + h11 * h * tang[(j + 1) % m]
    else:
        verts = [mw @ Vector(p.co[:3]) for p in spline.points]
    return [[round(v.x, 5), round(-v.y, 5), round(v.z, 5)] for v in verts]


# ---------- Generado ----------

def tidy_name(o):
    # Kit pieces arrive as "noExport" or numbered nodes: name them after their mesh.
    # Godot names instanced copies "<mesh>_Mesh <piece><n>": keep the piece.
    if " " in o.name:
        o.name = re.sub(r"\d+$", "", o.name.split(" ")[-1]) or o.name
    o.name = o.name.replace("(Clone)", "")
    if o.type == "MESH" and (o.name.startswith("noExport") or re.match(r"^\d+(\.\d+)?$", o.name) or o.name.startswith("_")):
        o.name = re.sub(r"_Mesh$", "", o.data.name.split(" ")[0])


def import_generated(glb_path):
    """Imports a game bake into Generado/<group>: one sub-collection per group node of the bake."""
    gen = collection(GENERADO)
    before = set(bpy.data.objects)
    bpy.ops.import_scene.gltf(filepath=glb_path)
    new = [o for o in bpy.data.objects if o not in before]
    roots = [o for o in new if o.parent is None]
    for root in roots:
        for group in list(root.children):
            name = group.name.split(".")[0]
            sub = collection(name) if name == REFERENCIA else collection(name, gen)
            for o in [group] + list(group.children_recursive):
                for c in list(o.users_collection):
                    c.objects.unlink(o)
                sub.objects.link(o)
    # The bake root and group nodes are identity transforms: drop them, keeping their children in place.
    for root in roots:
        for group in list(root.children):
            for child in list(group.children):
                mw = child.matrix_world.copy()
                child.parent = None
                child.matrix_world = mw
            bpy.data.objects.remove(group, do_unlink=True)
        bpy.data.objects.remove(root, do_unlink=True)
    for o in bpy.data.objects:
        if o not in before:
            tidy_name(o)
    return gen


def remove_generated():
    gen = bpy.data.collections.get(GENERADO)
    if gen is None:
        return
    ref = bpy.data.collections.get(REFERENCIA)
    for col in [gen] + list(gen.children_recursive) + ([ref] if ref else []):
        for o in list(col.objects):
            bpy.data.objects.remove(o, do_unlink=True)
    for col in list(gen.children_recursive):
        bpy.data.collections.remove(col)
    for block in (bpy.data.meshes, bpy.data.materials, bpy.data.images):
        for item in list(block):
            if item.users == 0:
                block.remove(item)


def look(material):
    """What a material looks like: the Kenney kits repeat names (road, grey, grass) with different colours."""
    node = next((n for n in material.node_tree.nodes if n.type == "BSDF_PRINCIPLED"), None) if material.node_tree else None
    if node is None:
        return None
    values = [tuple(round(v, 3) for v in node.inputs[k].default_value) for k in ("Base Color",)]
    values += [round(node.inputs[k].default_value, 3) for k in ("Roughness", "Metallic", "Alpha")]
    return values, any(n.type == "TEX_IMAGE" for n in material.node_tree.nodes), material.use_backface_culling


def replace_groups(glb_path, names):
    """Swaps some sub-collections of Generado (Gradas, Cimientos...) for those of a new game bake. Everything else,
    hand changes included, is left as it is. Materials the file already has are kept and shared by name."""
    for name in names:
        col = bpy.data.collections.get(name)
        for o in list(col.objects) if col else []:
            mesh = o.data
            bpy.data.objects.remove(o, do_unlink=True)
            if mesh is not None and mesh.users == 0:
                bpy.data.meshes.remove(mesh)
    blocks = (bpy.data.meshes, bpy.data.materials, bpy.data.images)
    before = [set(b) for b in blocks]
    objects = set(bpy.data.objects)
    bpy.ops.import_scene.gltf(filepath=glb_path)
    new = [o for o in bpy.data.objects if o not in objects]
    keep = []
    for group in [o for o in new if o.parent is not None and o.parent.parent is None and o.name.split(".")[0] in names]:
        name = group.name.split(".")[0]
        sub = collection(name, collection(GENERADO))
        for o in list(group.children_recursive):
            for c in list(o.users_collection):
                c.objects.unlink(o)
            sub.objects.link(o)
            keep.append(o)
        for child in list(group.children):
            mw = child.matrix_world.copy()
            child.parent = None
            child.matrix_world = mw
        for o in sub.objects:
            o.name = re.sub(r"\.\d+$", "", o.name)
            tidy_name(o)
        print(f"[track_blend] {name}: {len(sub.objects)} objects")
    if not keep:
        raise SystemExit(f"none of {names} in {glb_path}")
    for o in new:
        if o not in keep:
            bpy.data.objects.remove(o, do_unlink=True)
    old = {m.name: m for m in before[1]}
    for o in keep:
        for slot in o.material_slots:
            base = re.sub(r"\.\d+$", "", slot.material.name) if slot.material else None
            if slot.material and slot.material not in before[1]:
                same = [m for m in old if re.sub(r"\.\d+$", "", m) == base and look(old[m]) == look(slot.material)]
                if same:
                    slot.material = old[min(same, key=len)]
    # Only what this import brought and nobody uses (the hidden library keeps its own).
    for block, known in zip(blocks, before):
        for item in list(block):
            if item not in known and item.users == 0:
                block.remove(item)


def drop_kerbs():
    """Bahrain's kerbs are made by hand (Decorado/Pianos, see bahrain/pianos_barreras.py): the generated ones go."""
    import bmesh
    for o in bpy.data.collections["Pista"].all_objects:
        if o.type != "MESH":
            continue
        kerbs = [i for i, m in enumerate(o.data.materials) if m and m.name.startswith(("kerb_red", "kerb_white"))]
        bm = bmesh.new()
        bm.from_mesh(o.data)
        dead = [f for f in bm.faces if f.material_index in kerbs]
        bmesh.ops.delete(bm, geom=dead, context="FACES")
        bm.to_mesh(o.data)
        bm.free()
        print(f"[track_blend] {o.name}: {len(dead)} generated kerb faces taken out")


def clear_paddock():
    """Removes the Decorado objects standing on the paddock's ground (or right at its fence)."""
    grounds = [o for o in bpy.data.objects if o.type == "MESH" and o.name.startswith("SueloPaddock")]      # and its harbour
    dressing = bpy.data.collections.get(DECORADO)
    if not grounds or dressing is None:
        return
    size = 1.5

    def over(ground, q):
        down = ground.matrix_world.inverted()
        return ground.ray_cast(down @ Vector((q.x, q.y, 500)), down.to_3x3() @ Vector((0, 0, -1)))[0]

    n = 0
    for o in list(dressing.all_objects):
        p = o.matrix_world.translation
        near = [p] + [p + Vector((dx, dy, 0)) for dx, dy in ((size, 0), (-size, 0), (0, size), (0, -size))]
        if any(over(g, q) for g in grounds for q in near):
            print(f"[track_blend] paddock: removed {o.name}")
            bpy.data.objects.remove(o, do_unlink=True)
            n += 1
    print(f"[track_blend] paddock: {n} objects removed from {DECORADO}")


# ---------- Export ----------

def export_scenery(track_id, out_path=None):
    """Every collection except Trazado, Referencia and Biblioteca, hidden or not, to the glb the game loads.
    An object with the custom property no_exportar stays out. The file is not saved afterwards."""
    out_path = out_path or baked_path(track_id)

    def walk(layer):
        layer.exclude = layer.name in NOT_EXPORTED
        layer.hide_viewport = False
        layer.collection.hide_viewport = False
        for child in layer.children:
            if not layer.exclude:
                walk(child)
    for child in bpy.context.view_layer.layer_collection.children:
        walk(child)
    for o in bpy.context.view_layer.objects:
        o.hide_set(bool(o.get("no_exportar")))
        o.hide_viewport = bool(o.get("no_exportar"))
    bpy.ops.export_scene.gltf(
        filepath=out_path, export_format="GLB", use_visible=True, export_yup=True,
        export_apply=True, export_extras=False, export_cameras=False, export_lights=False,
        export_animations=False)
    print(f"[track_blend] {track_id}: scenery -> {out_path}")


def export_trazado(track_id, out_path=None):
    obj = bpy.data.objects.get(TRAZADO)
    if obj is None:
        raise SystemExit("no Trazado curve in this file")
    pts = trazado_points(obj)
    out_path = out_path or trazado_path(track_id)
    samples = int(obj.get("samples", 720))
    # Unchanged curve: the file keeps the exact line it carries (tools/trackdata uses it to full precision).
    if os.path.exists(out_path):
        old = json.load(open(out_path))
        if len(old.get("points", [])) == len(pts) and all(
                abs(a - b) < 1e-3 for p, q in zip(pts, old["points"]) for a, b in zip(p, q)):
            print(f"[track_blend] {track_id}: trazado unchanged")
            return
    json.dump({"id": track_id, "units": "world metres: x, z, height", "samples": samples, "points": pts},
              open(out_path, "w"))
    print(f"[track_blend] {track_id}: trazado ({len(pts)} points) -> {out_path}")


def save(track_id):
    # The glTF importer leaves empty "Orphan Nodes" collections behind.
    for col in list(bpy.data.collections):
        if col.name.startswith("Orphan Nodes") and not col.all_objects:
            bpy.data.collections.remove(col)
    bpy.ops.wm.save_as_mainfile(filepath=blend_path(track_id), compress=True)
    print(f"[track_blend] {track_id}: saved {blend_path(track_id)}")


def main(argv):
    cmd, track_id = argv[0], argv[1]
    if cmd != "crear" and os.path.abspath(bpy.data.filepath or "") != blend_path(track_id):
        bpy.ops.wm.open_mainfile(filepath=blend_path(track_id))
    if cmd == "crear":
        bpy.ops.wm.read_factory_settings(use_empty=True)
        bpy.context.scene.name = track_id
        build_trazado(track_id, argv[3])
        import_generated(argv[2])
        collection(DECORADO)
        save(track_id)
    elif cmd == "exportar":
        export_trazado(track_id)
        export_scenery(track_id)
    elif cmd == "regenerar":
        remove_generated()
        import_generated(argv[2])
        save(track_id)
    elif cmd == "sustituir":
        replace_groups(argv[2], argv[3:])
        if track_id == "bahrain-circuit" and "Pista" in argv[3:]:
            drop_kerbs()
        save(track_id)
    elif cmd == "despejar":
        clear_paddock()
        save(track_id)
    else:
        raise SystemExit(f"unknown command {cmd}")


if __name__ == "__main__":
    args = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    main(args)
