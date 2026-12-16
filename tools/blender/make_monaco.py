"""
Monaco scenery for the game, built procedurally in Blender (bpy), from photos and onboard footage of the
Circuit de Monaco:

- armco_*      : 4 m bay of the street-circuit barrier: double steel guardrail on a low concrete kerb,
                 painted advertising band (plain colours, no brands) and the tall debris fence behind it.
- building_*   : Monegasque blocks: belle-epoque apartments in cream / salmon / ochre with green shutters
                 and wrought-iron balconies, modern towers with glass balconies, a mansard-roof hotel.
- casino       : Monte-Carlo Casino (two square towers, central copper cupola, arcaded front) on its terrace.
- hotel_tunnel : the long seafront hotel the tunnel runs under (Fairmont), stepped, white balconies.
- yacht_*      : superyachts (white hull, tiered decks, tinted windows) and small motor boats.
- pool_deck    : the swimming-pool complex on the harbour (Stade nautique Rainier III).
- harbour_quay : 8 m bay of quay edge (stone face, bollards).
- monaco_pits_bay / _end_a / _end_b : the permanent pit building on the harbour (2004): stone-clad garages,
                 a glazed hospitality floor behind a glass balcony, a roof terrace under white sails, stair
                 towers with the flag of Monaco at the ends. ONLY=pits builds just these.

Run:  python make_monaco.py -- <output folder>     (bpy module, Blender 4.x / 5.x)
Units: metres, Z up in Blender (exported +Y up). Track side / front is -Y in Blender (= +Z in glTF).
"""
import bpy, bmesh, math, os, sys
from mathutils import Vector, Matrix

OUT = sys.argv[sys.argv.index("--") + 1] if "--" in sys.argv else "/tmp/monaco_props"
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
    """One object; faces grouped by material (one draw call per material in the game)."""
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

    def face(self, pts, m, uv=None):
        f = self.bm.faces.new([self.bm.verts.new(Vector(p)) for p in pts])
        f.material_index = self.mat(m)
        if uv is not None:
            layer = self.bm.loops.layers.uv.verify()
            for loop, t in zip(f.loops, uv):
                loop[layer].uv = t
        return f

    def quad2(self, pts, m, uv=None):
        """Double-sided quad (fences, railings, awnings)."""
        self.face(pts, m, uv)
        self.face(list(reversed(pts)), m, list(reversed(uv)) if uv else None)

    def box(self, center, size, m, rot=None, skip_bottom=True):
        c = Vector(center); s = Vector(size) / 2
        corners = [Vector((x * s.x, y * s.y, z * s.z)) for z in (-1, 1) for y in (-1, 1) for x in (-1, 1)]
        if rot: corners = [rot @ p for p in corners]
        v = [c + p for p in corners]
        faces = [(4, 6, 7, 5), (0, 4, 5, 1), (2, 3, 7, 6), (0, 2, 6, 4), (1, 5, 7, 3)]
        if not skip_bottom: faces.append((0, 1, 3, 2))
        for f in faces:
            self.face([v[i] for i in f], m)

    def prism_roof(self, x0, x1, y0, y1, z, h, m):
        """Hip-less gable along X."""
        ym = (y0 + y1) / 2
        self.face([(x0, y0, z), (x1, y0, z), (x1, ym, z + h), (x0, ym, z + h)], m)
        self.face([(x1, y1, z), (x0, y1, z), (x0, ym, z + h), (x1, ym, z + h)], m)
        self.face([(x0, y1, z), (x0, y0, z), (x0, ym, z + h)], m)
        self.face([(x1, y0, z), (x1, y1, z), (x1, ym, z + h)], m)

    def ring(self, z0, z1, r0, r1, m, seg=16, cap_top=False, cx=0, cy=0):
        a = [(cx + r0 * math.cos(2 * math.pi * k / seg), cy + r0 * math.sin(2 * math.pi * k / seg), z0) for k in range(seg)]
        b = [(cx + r1 * math.cos(2 * math.pi * k / seg), cy + r1 * math.sin(2 * math.pi * k / seg), z1) for k in range(seg)]
        for k in range(seg):
            j = (k + 1) % seg
            self.face([a[k], a[j], b[j], b[k]], m)
        if cap_top and r1 > 0: self.face(b, m)

    def dome(self, z, r, h, m, seg=16, rings=4, cx=0, cy=0):
        prev_r, prev_z = r, z
        for k in range(1, rings + 1):
            t = k / rings
            nr = r * math.cos(t * math.pi / 2)
            nz = z + h * math.sin(t * math.pi / 2)
            self.ring(prev_z, nz, prev_r, max(nr, 0.001), m, seg, cx=cx, cy=cy)
            prev_r, prev_z = nr, nz

    def finish(self):
        bmesh.ops.recalc_face_normals(self.bm, faces=[f for f in self.bm.faces])
        self.bm.to_mesh(self.mesh)
        self.bm.free()
        for p in self.mesh.polygons: p.use_smooth = False
        return self.obj


def export(name, objects):
    bpy.ops.object.select_all(action='DESELECT')
    for o in objects: o.select_set(True)
    path = os.path.join(OUT, name + ".glb")
    bpy.ops.export_scene.gltf(filepath=path, export_format='GLB', use_selection=True, export_yup=True, export_apply=True)
    tris = sum(len(p.vertices) - 2 for o in objects for p in o.data.polygons)
    print(f"EXPORT {name}: {tris} tris")


STEEL = lambda: material("Steel", (0.62, 0.64, 0.66), 0.35, 0.8)
DARK_GLASS = lambda: material("WindowGlass", (0.07, 0.10, 0.13), 0.12, 0.4)
IRON = lambda: material("Wrought", (0.08, 0.08, 0.08), 0.6, 0.3)


# ---------------------------------------------------------------- barrier

def wire_fence_material():
    """Debris-fence mesh: a small tiling texture of steel wires on transparent, so the fence reads as mesh
    instead of a tinted sheet (same two faces)."""
    m = bpy.data.materials.get("FenceWire")
    if m: return m
    n = 64
    img = bpy.data.images.new("fence_wire", n, n, alpha=True)
    px = []
    for yy in range(n):
        for xx in range(n):
            # thin diagonal wires, soft-edged so the mesh stays fine when seen up close through it
            d = min((xx + yy) % 32, (xx - yy) % 32, 32 - (xx + yy) % 32, 32 - (xx - yy) % 32)
            a = max(0.0, 1.0 - d / 1.4) * 0.8
            px += [0.60, 0.63, 0.67, a]
    img.pixels = px
    img.pack()
    m = bpy.data.materials.new("FenceWire")
    m.use_nodes = True
    nodes = m.node_tree.nodes
    bsdf = nodes["Principled BSDF"]
    tex = nodes.new("ShaderNodeTexImage")
    tex.image = img
    tex.interpolation = 'Linear'
    m.node_tree.links.new(tex.outputs["Color"], bsdf.inputs["Base Color"])
    m.node_tree.links.new(tex.outputs["Alpha"], bsdf.inputs["Alpha"])
    bsdf.inputs["Metallic"].default_value = 0.6
    bsdf.inputs["Roughness"].default_value = 0.5
    m.blend_method = 'CLIP'
    return m


def armco(name, band_color, band2=None):
    """
    4 m bay of Monaco's barrier: concrete footing, posts, two-wave steel guardrail (two rails), a painted
    advertising band on the rails, and the debris fence behind leaning over the track. Along X, track -Y.
    """
    reset()
    concrete = material("Footing", (0.72, 0.72, 0.70), 0.9)
    steel = STEEL()
    band = material("Band_" + name, band_color, 0.55)
    band_b = material("Band2_" + name, band2, 0.55) if band2 else band
    fence = wire_fence_material()
    L = 4.0
    b = Builder("Armco")
    b.box((0, 0.05, 0.12), (L, 0.45, 0.24), concrete)
    for x in (-L / 2 + 0.1, -L / 4 + 0.05, 0.0, L / 4 - 0.05):
        b.box((x, 0.12, 0.62), (0.1, 0.1, 0.9), steel, skip_bottom=True)
    # sponsor panels on the band (plain shapes, no brands): a light plate on each half
    plate = material("Plate_" + name, (0.97, 0.97, 0.95) if band_color[0] + band_color[1] + band_color[2] < 2.4 else (0.12, 0.14, 0.18), 0.5)
    for cx in (-L / 4, L / 4):
        b.face([(cx - 0.55, -0.28, 0.83), (cx + 0.55, -0.28, 0.83), (cx + 0.55, -0.28, 0.91), (cx - 0.55, -0.28, 0.91)], plate)
    # two rails, slight W profile: three facets each
    for zc in (0.48, 0.86):
        for dz, dy in ((-0.11, -0.10), (0.0, -0.14), (0.11, -0.10)):
            b.face([(-L / 2, -0.12 + dy, zc + dz - 0.06), (L / 2, -0.12 + dy, zc + dz - 0.06),
                    (L / 2, -0.12 + dy, zc + dz + 0.06), (-L / 2, -0.12 + dy, zc + dz + 0.06)], steel)
    # advertising band on the upper rail (front faces), alternating halves
    b.face([(-L / 2, -0.275, 0.80), (0, -0.275, 0.80), (0, -0.275, 0.94), (-L / 2, -0.275, 0.94)], band)
    b.face([(0, -0.275, 0.80), (L / 2, -0.275, 0.80), (L / 2, -0.275, 0.94), (0, -0.275, 0.94)], band_b)
    b.face([(-L / 2, -0.235, 0.38), (L / 2, -0.235, 0.38), (L / 2, -0.235, 0.52), (-L / 2, -0.235, 0.52)], band)
    # debris fence: post, cables, mesh, leaning top
    top = 3.8
    b.box((-L / 2 + 0.06, 0.28, top / 2 + 0.2), (0.1, 0.1, top), steel)
    tilt = Matrix.Rotation(math.radians(-38), 3, 'X')
    b.box(Vector((-L / 2 + 0.06, 0.28, top + 0.2)) + tilt @ Vector((0, 0, 0.45)), (0.09, 0.09, 0.9), steel, rot=tilt)
    for z in (1.5, 2.6, top + 0.1):
        b.box((0, 0.26, z), (L, 0.03, 0.03), steel)
    f = Builder("ArmcoFence")
    t = 0.35   # metres per texture tile (two diamonds of mesh)
    f.quad2([(-L / 2, 0.26, 1.0), (L / 2, 0.26, 1.0), (L / 2, 0.26, top + 0.2), (-L / 2, 0.26, top + 0.2)], fence,
            [(0, 0), (L / t, 0), (L / t, (top - 0.8) / t), (0, (top - 0.8) / t)])
    f.quad2([(-L / 2, 0.26, top + 0.2), (L / 2, 0.26, top + 0.2), (L / 2, -0.3, top + 0.85), (-L / 2, -0.3, top + 0.85)], fence,
            [(0, 0), (L / t, 0), (L / t, 0.86 / t), (0, 0.86 / t)])
    export(name, [b.finish(), f.finish()])


# ---------------------------------------------------------------- buildings

def facade_windows(b, x0, x1, y, z0, floors, floor_h, bays, glass, frame, shutter=None, balcony=None, rail=None, ground_shop=None, front=True):
    """Window grid on a facade plane y (front faces -Y if front else +Y)."""
    sgn = -1 if front else 1
    bay_w = (x1 - x0) / bays
    eps = 0.03 * sgn
    for f in range(floors):
        zf = z0 + f * floor_h
        if f == 0 and ground_shop is not None:
            # shop fronts: dark glass with an awning
            for k in range(bays):
                cx = x0 + bay_w * (k + 0.5)
                w = bay_w * 0.8
                pts = [(cx - w / 2, y + eps, zf + 0.3), (cx + w / 2, y + eps, zf + 0.3), (cx + w / 2, y + eps, zf + floor_h * 0.8), (cx - w / 2, y + eps, zf + floor_h * 0.8)]
                b.face(pts if front else list(reversed(pts)), glass)
                aw = [(cx - w / 2, y + eps, zf + floor_h * 0.9), (cx + w / 2, y + eps, zf + floor_h * 0.9),
                      (cx + w / 2, y + sgn * 1.2, zf + floor_h * 0.72), (cx - w / 2, y + sgn * 1.2, zf + floor_h * 0.72)]
                b.quad2(aw, ground_shop)
            continue
        for k in range(bays):
            cx = x0 + bay_w * (k + 0.5)
            w, h = bay_w * 0.42, floor_h * 0.6
            zc = zf + floor_h * 0.5
            if frame is not None:
                # Stone surround with a sill: a lighter frame just behind the glass, a little bigger.
                fw, fh_ = w * 1.22, h * 1.16
                fr = [(cx - fw / 2, y + eps * 0.6, zc - fh_ / 2 - 0.08), (cx + fw / 2, y + eps * 0.6, zc - fh_ / 2 - 0.08), (cx + fw / 2, y + eps * 0.6, zc + fh_ / 2), (cx - fw / 2, y + eps * 0.6, zc + fh_ / 2)]
                b.face(fr if front else list(reversed(fr)), frame)
            win = [(cx - w / 2, y + eps, zc - h / 2), (cx + w / 2, y + eps, zc - h / 2), (cx + w / 2, y + eps, zc + h / 2), (cx - w / 2, y + eps, zc + h / 2)]
            b.face(win if front else list(reversed(win)), glass)
            if shutter is not None:
                for side in (-1, 1):
                    sx = cx + side * (w / 2 + w * 0.27)
                    sh = [(sx - w * 0.25, y + eps * 1.5, zc - h / 2), (sx + w * 0.25, y + eps * 1.5, zc - h / 2), (sx + w * 0.25, y + eps * 1.5, zc + h / 2), (sx - w * 0.25, y + eps * 1.5, zc + h / 2)]
                    b.face(sh if front else list(reversed(sh)), shutter)
            if balcony is not None and f % (2 if rail is None else 1) == 0:
                d = 0.9
                zb = zf + 0.05
                bw = w * 1.9 if shutter is not None else bay_w * 0.92
                b.box((cx, y + sgn * d / 2, zb), (bw, d, 0.14), balcony)
                if rail is not None:
                    b.quad2([(cx - bw / 2, y + sgn * d, zb + 0.07), (cx + bw / 2, y + sgn * d, zb + 0.07), (cx + bw / 2, y + sgn * d, zb + 1.0), (cx - bw / 2, y + sgn * d, zb + 1.0)], rail)


def block(b, x0, x1, y0, y1, z0, z1, wall):
    """Four walls and a flat top (no bottom)."""
    b.face([(x0, y0, z0), (x1, y0, z0), (x1, y0, z1), (x0, y0, z1)], wall)
    b.face([(x1, y1, z0), (x0, y1, z0), (x0, y1, z1), (x1, y1, z1)], wall)
    b.face([(x0, y1, z0), (x0, y0, z0), (x0, y0, z1), (x0, y1, z1)], wall)
    b.face([(x1, y0, z0), (x1, y1, z0), (x1, y1, z1), (x1, y0, z1)], wall)
    b.face([(x0, y0, z1), (x1, y0, z1), (x1, y1, z1), (x0, y1, z1)], wall)


def building_classic(name, wall_color, shutter_color, floors=6, width=16, depth=12, roof="tiles", balconies=1, awning_color=None, far=False):
    """Belle-epoque apartment block: rendered walls, shuttered windows in stone surrounds, iron balconies
    (every floor or every other), a rusticated ground floor with shops and awnings, corner pilasters, a
    string course at every floor, cornice, and a terracotta roof with chimneys or a roof terrace.
    far=True is the same block for the rows behind the street (and the far hillside): walls, roof and
    plain windows only, about a fifth of the triangles, exported as <name>_far."""
    reset()
    wall = material("Wall_" + name, wall_color, 0.85)
    base = material("Base_" + name, tuple(c * 0.86 for c in wall_color), 0.9)
    trim = material("Trim", (0.93, 0.91, 0.86), 0.7)
    glass = DARK_GLASS()
    shutter = material("Shutter_" + name, shutter_color, 0.7)
    iron = IRON()
    awning = material("Awning_" + name, awning_color or ((0.78, 0.18, 0.15) if shutter_color[1] < 0.4 else (0.10, 0.35, 0.22)), 0.8)
    tiles = material("RoofTiles", (0.66, 0.30, 0.20), 0.85)
    b = Builder("Building")
    fh = 3.2
    H = floors * fh
    x0, x1, y0, y1 = -width / 2, width / 2, -depth / 2, depth / 2
    block(b, x0, x1, y0, y1, -3.0, H, wall)            # goes 3 m into the ground for slopes
    bays = max(3, int(width / 3.2))
    if far:
        facade_windows(b, x0, x1, y0, 0, floors, fh, bays, glass, None, front=True)
        facade_windows(b, x0, x1, y1, 0, floors, fh, bays, glass, None, front=False)
    else:
        b.box((0, y0 - 0.15, H - 0.2), (width + 0.4, 0.3, 0.4), trim)          # cornice
        b.box((0, y0 - 0.06, fh / 2 - 1.5), (width + 0.12, 0.12, fh + 3.0), base)  # rusticated ground floor
        b.box((0, y0 - 0.1, fh), (width + 0.2, 0.2, 0.25), trim)               # string course over the shops
        for f in range(2, floors):                                             # and at every floor above
            b.box((0, y0 - 0.06, f * fh), (width + 0.1, 0.12, 0.12), trim)
        for px in (x0 + 0.25, x1 - 0.25):                                      # corner pilasters
            b.box((px, y0 - 0.08, (fh + H) / 2), (0.5, 0.16, H - fh), trim)
        facade_windows(b, x0, x1, y0, 0, floors, fh, bays, glass, trim, shutter, trim if balconies else None, iron if balconies == 1 else None, awning, front=True)
        facade_windows(b, x0, x1, y1, 0, floors, fh, bays, glass, None, shutter, None, None, None, front=False)
        side_bays = max(2, int(depth / 3.5))
        for f in range(1, floors):
            zc = f * fh + fh * 0.5
            for k in range(side_bays):
                cy = y0 + (y1 - y0) * (k + 0.5) / side_bays
                for x, s in ((x0 - 0.03, -1), (x1 + 0.03, 1)):
                    pts = [(x, cy + 0.6 * s, zc - 0.9), (x, cy - 0.6 * s, zc - 0.9), (x, cy - 0.6 * s, zc + 0.9), (x, cy + 0.6 * s, zc + 0.9)]
                    b.face(pts, glass)
    if roof == "tiles":
        b.prism_roof(x0 - 0.3, x1 + 0.3, y0 - 0.3, y1 + 0.3, H, 2.6, tiles)
        if not far:
            chim = material("Chimney", tuple(c * 0.92 for c in wall_color), 0.9)
            for cx in (x0 + width * 0.22, x1 - width * 0.3):
                b.box((cx, y1 * 0.35, H + 2.4), (0.8, 0.6, 1.8), chim)
    else:
        # roof terrace: parapet, pergola, plants and a water tank
        b.box((0, y0 + 0.1, H + 0.5), (width, 0.2, 1.0), wall)
        b.box((0, y1 - 0.1, H + 0.5), (width, 0.2, 1.0), wall)
        if not far:
            b.box((x0 + 3, 0, H + 1.4), (5, 4, 0.15), trim)
            green = material("Plants", (0.18, 0.38, 0.16), 0.9)
            for px in (-width / 2 + 1.5, width / 2 - 1.5):
                b.box((px, y0 + 1.2, H + 0.5), (1.0, 1.0, 1.0), green)
            b.ring(H, H + 1.6, 0.8, 0.8, material("Tank", (0.80, 0.80, 0.78), 0.6), 8, cap_top=True, cx=x1 - 2.5, cy=y1 - 2.0)
    export(name + ("_far" if far else ""), [b.finish()])


def building_modern(name, wall_color, floors=14, width=20, depth=16, glass_tint=(0.12, 0.2, 0.26)):
    """Modern Monaco residential tower: white slabs with continuous glass balconies on every floor."""
    reset()
    wall = material("Wall_" + name, wall_color, 0.6)
    glass = material("Glass_" + name, glass_tint, 0.1, 0.5)
    rail = material("Railing", (0.55, 0.65, 0.70), 0.15, 0.3, alpha=0.55)
    b = Builder("Tower")
    fh = 3.1
    H = floors * fh
    x0, x1, y0, y1 = -width / 2, width / 2, -depth / 2, depth / 2
    block(b, x0 + 0.6, x1 - 0.6, y0 + 0.6, y1 - 0.6, -3.0, H, glass)      # glazed core
    for f in range(floors + 1):
        z = f * fh
        # floor slabs (balconies all round)
        b.box((0, 0, z), (width, depth, 0.3), wall)
        if 0 < f <= floors:
            for y, s in ((y0, -1), (y1, 1)):
                b.quad2([(x0, y, z + 0.15), (x1, y, z + 0.15), (x1, y, z + 1.1), (x0, y, z + 1.1)], rail)
    # end walls (solid) and crown
    b.box((x0 + 0.3, 0, H / 2 - 1.5), (0.6, depth, H + 3), wall)
    b.box((x1 - 0.3, 0, H / 2 - 1.5), (0.6, depth, H + 3), wall)
    b.box((0, 0, H + 1.2), (width * 0.5, depth * 0.5, 2.4), wall)
    export(name, [b.finish()])


def building_mansard(name, wall_color, floors=7, width=24, depth=14):
    """Grand hotel block (Hotel de Paris / Hermitage style): stone facade, tall windows, iron balconies,
    slate mansard roof with dormers and a corner dome."""
    reset()
    wall = material("Wall_" + name, wall_color, 0.8)
    trim = material("Trim", (0.93, 0.91, 0.86), 0.7)
    glass = DARK_GLASS()
    iron = IRON()
    slate = material("Slate", (0.24, 0.27, 0.31), 0.7)
    copper = material("Copper", (0.38, 0.62, 0.52), 0.6, 0.2)
    awning = material("Awning_" + name, (0.85, 0.82, 0.70), 0.8)
    b = Builder("Hotel")
    fh = 3.6
    H = floors * fh
    x0, x1, y0, y1 = -width / 2, width / 2, -depth / 2, depth / 2
    block(b, x0, x1, y0, y1, -3.0, H, wall)
    for z in (fh, H - 0.3):
        b.box((0, y0 - 0.15, z), (width + 0.4, 0.3, 0.35), trim)
    bays = int(width / 3.0)
    facade_windows(b, x0, x1, y0, 0, floors, fh, bays, glass, trim, None, trim, iron, awning, front=True)
    facade_windows(b, x0, x1, y1, 0, floors, fh, bays, glass, trim, None, None, None, None, front=False)
    # mansard: steep lower slope + flat top
    m = 1.6
    b.face([(x0, y0, H), (x1, y0, H), (x1 - m, y0 + m, H + 3.2), (x0 + m, y0 + m, H + 3.2)], slate)
    b.face([(x1, y1, H), (x0, y1, H), (x0 + m, y1 - m, H + 3.2), (x1 - m, y1 - m, H + 3.2)], slate)
    b.face([(x0, y1, H), (x0, y0, H), (x0 + m, y0 + m, H + 3.2), (x0 + m, y1 - m, H + 3.2)], slate)
    b.face([(x1, y0, H), (x1, y1, H), (x1 - m, y1 - m, H + 3.2), (x1 - m, y0 + m, H + 3.2)], slate)
    b.face([(x0 + m, y0 + m, H + 3.2), (x1 - m, y0 + m, H + 3.2), (x1 - m, y1 - m, H + 3.2), (x0 + m, y1 - m, H + 3.2)], slate)
    for k in range(bays):
        cx = x0 + (k + 0.5) * width / bays
        b.box((cx, y0 + 0.9, H + 1.5), (1.2, 0.8, 1.6), trim)
        b.face([(cx - 0.4, y0 + 0.48, H + 1.0), (cx + 0.4, y0 + 0.48, H + 1.0), (cx + 0.4, y0 + 0.48, H + 2.0), (cx - 0.4, y0 + 0.48, H + 2.0)], glass)
    # corner dome
    b.ring(H, H + 2.5, 2.6, 2.6, slate, 12, cx=x1 - 2.6, cy=y0 + 2.6)
    b.dome(H + 2.5, 2.6, 3.0, copper, 12, 3, cx=x1 - 2.6, cy=y0 + 2.6)
    export(name, [b.finish()])


# ---------------------------------------------------------------- casino

def casino():
    """
    Monte-Carlo Casino seen from Casino Square: a two-storey Beaux-Arts front with arcades, two square
    towers topped by small copper roofs, a central copper cupola with a lantern, cream stone and green
    copper. Front (-Y) faces the square. ~60 m wide.
    """
    reset()
    stone = material("CasinoStone", (0.90, 0.84, 0.70), 0.75)
    trim = material("CasinoTrim", (0.96, 0.93, 0.85), 0.7)
    copper = material("CasinoCopper", (0.36, 0.60, 0.50), 0.55, 0.25)
    gold = material("CasinoGold", (0.85, 0.66, 0.28), 0.35, 0.8)
    glass = DARK_GLASS()
    warm = material("CasinoLight", (0.95, 0.82, 0.55), 0.4, emit=(1.0, 0.82, 0.5), strength=1.5)
    b = Builder("Casino")
    W, D, H = 60.0, 30.0, 16.0
    block(b, -W / 2, W / 2, -D / 2, D / 2, -3, H, stone)
    # arcade along the front: arches as dark recesses with warm light
    n = 13
    for k in range(n):
        cx = -W / 2 + 4 + k * (W - 8) / (n - 1)
        b.face([(cx - 1.3, -D / 2 - 0.05, 0.5), (cx + 1.3, -D / 2 - 0.05, 0.5), (cx + 1.3, -D / 2 - 0.05, 5.0), (cx - 1.3, -D / 2 - 0.05, 5.0)], warm)
        b.box((cx, -D / 2 - 0.4, 2.8), (0.5, 0.6, 5.6), trim)        # columns
        b.face([(cx - 1.0, -D / 2 - 0.05, 8.0), (cx + 1.0, -D / 2 - 0.05, 8.0), (cx + 1.0, -D / 2 - 0.05, 12.0), (cx - 1.0, -D / 2 - 0.05, 12.0)], glass)
    b.box((0, -D / 2 - 0.3, 6.0), (W + 0.6, 0.8, 0.6), trim)
    b.box((0, -D / 2 - 0.3, H - 0.5), (W + 0.8, 0.9, 1.0), trim)
    # balustrade figures on the roof line
    for k in range(-6, 7):
        b.box((k * 4.4, -D / 2 + 0.2, H + 0.7), (0.5, 0.5, 1.4), trim)
    # two towers
    for tx in (-W / 2 + 5, W / 2 - 5):
        block(b, tx - 4.5, tx + 4.5, -D / 2 - 1, -D / 2 + 8, H, H + 12, stone)
        for z in (H + 4, H + 8.5):
            for sx in (-1.5, 1.5):
                b.face([(tx + sx - 0.8, -D / 2 - 1.05, z), (tx + sx + 0.8, -D / 2 - 1.05, z), (tx + sx + 0.8, -D / 2 - 1.05, z + 2.5), (tx + sx - 0.8, -D / 2 - 1.05, z + 2.5)], glass)
        b.box((tx, -D / 2 + 3.5, H + 12.3), (9.6, 9.6, 0.6), trim)
        # pavilion roof: pyramid in copper with a gold finial
        zt = H + 12.6
        c = (tx, -D / 2 + 3.5)
        corners = [(c[0] - 4.5, c[1] - 4.5), (c[0] + 4.5, c[1] - 4.5), (c[0] + 4.5, c[1] + 4.5), (c[0] - 4.5, c[1] + 4.5)]
        for i in range(4):
            a, d = corners[i], corners[(i + 1) % 4]
            b.face([(a[0], a[1], zt), (d[0], d[1], zt), (c[0], c[1], zt + 6.0)], copper)
        b.box((c[0], c[1], zt + 6.6), (0.4, 0.4, 1.4), gold)
    # central cupola
    b.ring(H, H + 4, 8, 8, stone, 16, cx=0, cy=2)
    b.dome(H + 4, 8, 7, copper, 16, 4, cx=0, cy=2)
    b.ring(H + 11, H + 13, 1.4, 1.4, trim, 8, cx=0, cy=2)
    b.dome(H + 13, 1.4, 1.5, copper, 8, 2, cx=0, cy=2)
    b.box((0, 2, H + 15), (0.3, 0.3, 1.5), gold)
    # forecourt: steps and the round lawn of Casino Square
    b.box((0, -D / 2 - 3, 0.3), (24, 4, 0.6), trim)
    export("casino", [b.finish()])


def hotel_tunnel():
    """Long seafront hotel over the tunnel: stepped terraces, white continuous balconies, dark glazing,
    supported on columns on the sea side (the tunnel runs under it). 80 m long along X; the road side -Y."""
    reset()
    white = material("HotelWhite", (0.93, 0.93, 0.90), 0.6)
    glass = material("HotelGlass", (0.10, 0.16, 0.20), 0.12, 0.4)
    concrete = material("HotelConcrete", (0.62, 0.62, 0.60), 0.9)
    b = Builder("HotelTunnel")
    L, D = 80.0, 28.0
    # podium that forms the tunnel roof (open towards the road, the game builds the tunnel itself)
    b.box((0, 0, 8.0), (L, D, 2.0), concrete)
    for x in range(-38, 39, 8):
        b.box((x, D / 2 - 1, 3.5), (1.2, 1.2, 7.0), concrete)
    floors = 8
    for f in range(floors):
        z = 9.0 + f * 3.2
        inset = f * 0.9
        b.box((0, inset / 2, z + 1.6), (L - 2, D - inset, 3.2), glass)
        b.box((0, inset / 2, z + 0.1), (L, D - inset + 1.6, 0.25), white)     # slab
        b.box((0, -(D - inset) / 2 + inset / 2 - 0.6, z + 0.6), (L, 0.12, 1.0), white)   # balcony front
    b.box((0, floors * 0.45, 9.0 + floors * 3.2 + 0.4), (L, D - floors * 0.9, 0.8), white)
    export("hotel_tunnel", [b.finish()])


# ---------------------------------------------------------------- boats

def yacht(name, length=60.0, decks=4, hull_color=(0.96, 0.96, 0.95), stripe=(0.08, 0.12, 0.22)):
    """Superyacht moored stern-to: sleek hull with a raked bow, tiered white decks with dark glass bands,
    mast and radar arch. Along X (bow +X), waterline at z=0."""
    reset()
    hull = material("Hull_" + name, hull_color, 0.35, 0.1)
    band = material("Stripe_" + name, stripe, 0.4)
    glass = material("YachtGlass", (0.05, 0.07, 0.10), 0.08, 0.5)
    teak = material("Teak", (0.55, 0.38, 0.22), 0.7)
    white = material("YachtWhite", (0.97, 0.97, 0.97), 0.4)
    b = Builder("Yacht")
    L, B = length, length * 0.18
    fb = length * 0.07               # freeboard
    # hull: stern box, tapering to a pointed bow (cross section: flat bottom)
    stern, bow0 = -L / 2, L * 0.22
    sec = lambda x, w, z0, z1: [(x, -w / 2, z0), (x, w / 2, z0), (x, w / 2, z1), (x, -w / 2, z1)]
    pts = [(stern, B, -1.2, fb), (bow0, B, -1.2, fb), (L / 2, 0.2, fb * 0.4, fb * 1.25)]
    for (xa, wa, za0, za1), (xb, wb, zb0, zb1) in zip(pts, pts[1:]):
        a, c = sec(xa, wa, za0, za1), sec(xb, wb, zb0, zb1)
        b.face([a[0], c[0], c[3], a[3]], hull)
        b.face([c[1], a[1], a[2], c[2]], hull)
        b.face([a[0], a[1], c[1], c[0]], hull)
        b.face([a[3], c[3], c[2], a[2]], teak)
    s = sec(stern, B, -1.2, fb)
    b.face([s[1], s[0], s[3], s[2]], hull)
    # stripe along the hull sides
    b.face([(stern, -B / 2 - 0.02, fb * 0.55), (bow0, -B / 2 - 0.02, fb * 0.55), (bow0, -B / 2 - 0.02, fb * 0.8), (stern, -B / 2 - 0.02, fb * 0.8)], band)
    b.face([(bow0, B / 2 + 0.02, fb * 0.55), (stern, B / 2 + 0.02, fb * 0.55), (stern, B / 2 + 0.02, fb * 0.8), (bow0, B / 2 + 0.02, fb * 0.8)], band)
    # decks
    dh = 2.8
    for d in range(decks):
        x0 = stern + L * (0.10 + 0.06 * d)
        x1 = bow0 - L * (0.02 + 0.07 * d)
        w = B * (0.86 - 0.08 * d)
        z0 = fb + d * dh
        b.box(((x0 + x1) / 2, 0, z0 + dh / 2), (x1 - x0, w, dh), white)
        b.face([(x0, -w / 2 - 0.03, z0 + 0.8), (x1, -w / 2 - 0.03, z0 + 0.8), (x1, -w / 2 - 0.03, z0 + dh - 0.4), (x0, -w / 2 - 0.03, z0 + dh - 0.4)], glass)
        b.face([(x1, w / 2 + 0.03, z0 + 0.8), (x0, w / 2 + 0.03, z0 + 0.8), (x0, w / 2 + 0.03, z0 + dh - 0.4), (x1, w / 2 + 0.03, z0 + dh - 0.4)], glass)
        b.face([(x1 + 0.03, -w / 2, z0 + 0.8), (x1 + 0.03, w / 2, z0 + 0.8), (x1 + 0.03, w / 2, z0 + dh - 0.4), (x1 + 0.03, -w / 2, z0 + dh - 0.4)], glass)
    # radar arch / mast
    top = fb + decks * dh
    xm = stern + L * 0.42
    b.box((xm, 0, top + 2.5), (1.0, B * 0.5, 0.6), white)
    b.box((xm, 0, top + 1.2), (0.6, 0.6, 2.4), white)
    b.box((xm, 0, top + 5.0), (0.25, 0.25, 4.5), white)
    export(name, [b.finish()])


def motorboat(name, color):
    reset()
    hull = material("BoatHull_" + name, color, 0.4)
    white = material("BoatWhite", (0.96, 0.96, 0.96), 0.4)
    glass = material("YachtGlass", (0.05, 0.07, 0.10), 0.08, 0.5)
    b = Builder("Boat")
    L, B = 14.0, 4.0
    b.face([(-L / 2, -B / 2, -0.5), (L / 3, -B / 2, -0.5), (L / 3, -B / 2, 1.2), (-L / 2, -B / 2, 1.2)], hull)
    b.face([(L / 3, B / 2, -0.5), (-L / 2, B / 2, -0.5), (-L / 2, B / 2, 1.2), (L / 3, B / 2, 1.2)], hull)
    b.face([(L / 3, -B / 2, -0.5), (L / 2, 0, 0.5), (L / 2, 0, 1.4), (L / 3, -B / 2, 1.2)], hull)
    b.face([(L / 2, 0, 0.5), (L / 3, B / 2, -0.5), (L / 3, B / 2, 1.2), (L / 2, 0, 1.4)], hull)
    b.face([(-L / 2, B / 2, -0.5), (-L / 2, -B / 2, -0.5), (-L / 2, -B / 2, 1.2), (-L / 2, B / 2, 1.2)], hull)
    b.face([(-L / 2, -B / 2, 1.2), (L / 3, -B / 2, 1.2), (L / 2, 0, 1.4), (L / 3, B / 2, 1.2), (-L / 2, B / 2, 1.2)], white)
    b.box((-0.5, 0, 2.0), (5, 3.2, 1.6), white)
    b.face([(2.0, -1.62, 1.5), (2.0, 1.62, 1.5), (2.0, 1.62, 2.6), (2.0, -1.62, 2.6)], glass)
    export(name, [b.finish()])


# ---------------------------------------------------------------- harbourside

def pool_deck():
    """Stade nautique Rainier III: 50 m pool with lane ropes in a white deck, low pavilion, sun beds.
    Along X, the circuit runs past the -Y side."""
    reset()
    deck = material("PoolDeck", (0.92, 0.91, 0.88), 0.8)
    water = material("PoolWater", (0.10, 0.55, 0.72), 0.05, 0.1)
    lane = material("PoolLane", (0.95, 0.85, 0.20), 0.6)
    roof = material("PoolRoof", (0.85, 0.86, 0.88), 0.5)
    glass = DARK_GLASS()
    bed = material("SunBed", (0.95, 0.95, 0.95), 0.6)
    b = Builder("Pool")
    b.box((0, 0, -0.5), (70, 30, 1.6), deck)
    b.face([(-25, -10, 0.32), (25, -10, 0.32), (25, 6, 0.32), (-25, 6, 0.32)], water)
    for k in range(1, 8):
        y = -10 + k * 2.0
        b.box((0, y, 0.34), (50, 0.12, 0.04), lane)
    # small diving pool
    b.face([(28, -8, 0.32), (33, -8, 0.32), (33, 4, 0.32), (28, 4, 0.32)], water)
    # pavilion along the back
    b.box((0, 12, 2.5), (60, 5, 5), glass)
    b.box((0, 12, 5.2), (62, 6, 0.4), roof)
    for x in range(-24, 25, 4):
        b.box((x, 8.0, 0.55), (1.8, 0.7, 0.3), bed)
    export("pool_deck", [b.finish()])


def harbour_quay():
    """8 m bay of quay: dressed-stone face down to the water, paving on top, iron bollards. Along X,
    water side +Y (away from the circuit), the face drops from z=0 to z=-3."""
    reset()
    stone = material("QuayStone", (0.78, 0.74, 0.66), 0.9)
    pave = material("QuayPaving", (0.70, 0.68, 0.64), 0.85)
    iron = IRON()
    b = Builder("Quay")
    L = 8.0
    b.face([(-L / 2, 0, 0), (L / 2, 0, 0), (L / 2, 4, 0), (-L / 2, 4, 0)], pave)
    b.face([(-L / 2, 4, 0), (L / 2, 4, 0), (L / 2, 4, -3), (-L / 2, 4, -3)], stone)
    b.box((0, 3.75, 0.08), (L, 0.5, 0.16), stone)
    for x in (-2.0, 2.0):
        b.ring(0, 0.6, 0.18, 0.15, iron, 8, cap_top=True, cx=x, cy=3.3)
    export("harbour_quay", [b.finish()])


# ---------------------------------------------------------------- kerb

def kerb_monaco():
    """
    Monaco's kerbs: flat, painted red and white blocks barely above the asphalt (no rumble ribs), narrower
    than a permanent circuit's. Same normalised strip as make_kerb.py so TrackBuilder.AddF1Kerbs bends it:
    X across 0..0.9 (0 = road side), -Y along 0..1 (one red + one white stripe), Z = absolute height in
    game units (road 0.05, edge line top 0.10).
    """
    reset()
    red = material("kerb_red", (0.78, 0.07, 0.06), 0.7)
    white = material("kerb_white", (0.93, 0.93, 0.91), 0.7)
    base = 0.10
    prof = [(0.0, base), (0.05, base + 0.018), (0.58, base + 0.018), (0.64, 0.07)]
    b = Builder("kerb_monaco")
    for (y0, y1, m) in ((0.0, 0.5, red), (0.5, 1.0, white)):
        for (xa, ha), (xb, hb) in zip(prof, prof[1:]):
            b.face([(xa, -y0, ha), (xa, -y1, ha), (xb, -y1, hb), (xb, -y0, hb)], m)
        xo, ho = prof[-1]
        b.face([(xo, -y0, ho), (xo, -y1, ho), (xo, -y1, 0.0), (xo, -y0, 0.0)], m)
    export("kerb_monaco", [b.finish()])


# ---------------------------------------------------------------- pit building

PIT_BAY = 12.0
PIT_FRONT, PIT_BACK = -6.0, 6.0   # garage doors (pit lane side) and harbour wall: the strip is narrow


def pit_mats():
    return dict(
        stone=material("MonacoPitStone", (0.90, 0.86, 0.76), 0.75),
        white=material("MonacoPitWhite", (0.95, 0.95, 0.93), 0.4, 0.05),
        door=material("MonacoPitDoor", (0.34, 0.36, 0.40), 0.5, 0.3),
        inner=material("MonacoPitInner", (0.62, 0.64, 0.67), 0.6),
        frame=material("MonacoPitFrame", (0.20, 0.22, 0.25), 0.4, 0.5),
        glass=material("MonacoPitGlass", (0.12, 0.20, 0.26), 0.08, 0.5),
        rail=material("MonacoPitRail", (0.70, 0.80, 0.84), 0.05, 0.2, alpha=0.35),
        sail=material("MonacoPitSail", (0.97, 0.97, 0.95), 0.8),
        board=material("MonacoPitBoard", (0.10, 0.12, 0.15), 0.5),
        concrete=material("MonacoPitConcrete", (0.68, 0.67, 0.64), 0.9),
    )


def pit_core(b, x0, x1, m):
    """One length of the pit building (as the permanent one on the harbour, 2004): stone-clad garages at
    pit-lane level, a glazed hospitality floor behind a balcony with glass railing, and a roof terrace
    under white sail awnings looking over the track."""
    w = x1 - x0
    F, B = PIT_FRONT, PIT_BACK
    # plinth (buried) and ground floor: garages two per bay, between stone piers
    b.face([(x0, F, -2), (x1, F, -2), (x1, F, 0), (x0, F, 0)], m["concrete"])
    doors = max(1, round(w / 6.0)); dw = w / doors
    for k in range(doors):
        a = x0 + k * dw
        pier = 0.6
        b.box((a + pier / 2, F + 0.3, 2.3), (pier, 0.6, 4.6), m["stone"])
        b.box((a + dw - pier / 2, F + 0.3, 2.3), (pier, 0.6, 4.6), m["stone"])
        # recessed roller door with a lit interior strip on top, and the garage's name board
        b.face([(a + pier, F + 0.6, 0), (a + dw - pier, F + 0.6, 0), (a + dw - pier, F + 0.6, 3.6), (a + pier, F + 0.6, 3.6)], m["door"])
        b.face([(a + pier, F + 0.6, 3.6), (a + dw - pier, F + 0.6, 3.6), (a + dw - pier, F + 0.6, 4.0), (a + pier, F + 0.6, 4.0)], m["inner"])
        b.face([(a + pier, F, 4.0), (a + dw - pier, F, 4.0), (a + dw - pier, F, 4.6), (a + pier, F, 4.6)], m["board"])
        for xx in (a + pier, a + dw - pier):
            b.face([(xx, F, 0), (xx, F + 0.6, 0), (xx, F + 0.6, 4.0), (xx, F, 4.0)], m["stone"])
        b.face([(a + pier, F, 4.0), (a + dw - pier, F, 4.0), (a + dw - pier, F + 0.6, 4.0), (a + pier, F + 0.6, 4.0)], m["stone"])
    # cornice and balcony slab projecting over the doors
    b.box(((x0 + x1) / 2, F - 0.4, 4.75), (w, 1.4, 0.3), m["white"])
    # first floor: glazing between slim white mullions, set back behind the balcony
    b.face([(x0, F + 0.8, 4.9), (x1, F + 0.8, 4.9), (x1, F + 0.8, 7.7), (x0, F + 0.8, 7.7)], m["glass"])
    n = max(2, round(w / 2.0))
    for k in range(n + 1):
        x = x0 + w * k / n
        b.box((x, F + 0.75, 6.3), (0.14, 0.14, 2.8), m["white"])
    b.face([(x0, F - 1.1, 4.9), (x1, F - 1.1, 4.9), (x1, F - 1.1, 5.95), (x0, F - 1.1, 5.95)], m["rail"])
    b.box(((x0 + x1) / 2, F - 1.1, 5.98), (w, 0.08, 0.06), m["frame"])
    # roof slab with a white fascia, terrace railing and sail awnings
    b.box(((x0 + x1) / 2, (F - 0.6 + B) / 2, 7.9), (w, B - F + 0.6, 0.4), m["white"])
    b.face([(x0, F - 0.55, 8.1), (x1, F - 0.55, 8.1), (x1, F - 0.55, 9.1), (x0, F - 0.55, 9.1)], m["rail"])
    b.box(((x0 + x1) / 2, F - 0.55, 9.12), (w, 0.07, 0.05), m["frame"])
    sails = max(1, round(w / 6.0)); sw = w / sails
    for k in range(sails):
        cx = x0 + sw * (k + 0.5)
        hx = sw / 2 - 0.4
        # a stretched sail rising towards the track, on two masts at the back
        b.quad2([(cx - hx, F + 0.2, 10.6), (cx + hx, F + 0.2, 10.6), (cx + hx * 0.8, F + 4.2, 11.4), (cx - hx * 0.8, F + 4.2, 11.4)], m["sail"])
        for sx in (-1, 1):
            b.box((cx + sx * hx * 0.8, F + 4.2, 9.75), (0.1, 0.1, 3.3), m["frame"])
            b.box((cx + sx * hx, F + 0.2, 9.35), (0.07, 0.07, 2.5), m["frame"])
    # harbour side: stone wall with two rows of windows
    b.face([(x1, B, -2), (x0, B, -2), (x0, B, 7.8), (x1, B, 7.8)], m["stone"])
    for z in (1.4, 5.3):
        for k in range(doors):
            a = x0 + k * dw
            b.face([(a + dw - 1.0, B + 0.02, z), (a + 1.0, B + 0.02, z), (a + 1.0, B + 0.02, z + 1.8), (a + dw - 1.0, B + 0.02, z + 1.8)], m["glass"])


def pits_bay_monaco():
    reset()
    b = Builder("MonacoPits")
    pit_core(b, -PIT_BAY / 2, PIT_BAY / 2, pit_mats())
    export("monaco_pits_bay", [b.finish()])


def pits_end_monaco(name, side):
    """End of the building: a stone-clad stair tower with a tall window strip, the red-and-white flag of
    Monaco on a mast. `side` = +1: the tower on the piece's +X half; -1: on its -X half."""
    reset()
    m = pit_mats()
    b = Builder("MonacoPitsEnd")
    pit_core(b, -PIT_BAY / 2, PIT_BAY / 2, m)
    cx = side * (PIT_BAY / 2 - 2.6)
    b.box((cx, 0, 4.5), (5.2, PIT_BACK - PIT_FRONT, 13.0), m["stone"])
    b.box((cx, 0, 11.1), (5.6, PIT_BACK - PIT_FRONT + 0.4, 0.3), m["white"])
    b.face([(cx - 1.4, PIT_FRONT - 0.02, 1.0), (cx + 1.4, PIT_FRONT - 0.02, 1.0), (cx + 1.4, PIT_FRONT - 0.02, 10.4), (cx - 1.4, PIT_FRONT - 0.02, 10.4)], m["glass"])
    for z in range(2, 11, 2):
        b.box((cx, PIT_FRONT - 0.05, z), (2.9, 0.08, 0.1), m["white"])
    red = material("MonacoFlagRed", (0.82, 0.06, 0.10), 0.7)
    mx = cx + side * 1.8
    b.box((mx, PIT_FRONT + 1.0, 14.5), (0.12, 0.12, 6.6), m["frame"])
    b.quad2([(mx, PIT_FRONT + 1.0, 16.9), (mx - side * 2.6, PIT_FRONT + 1.0, 16.9), (mx - side * 2.6, PIT_FRONT + 1.0, 17.7), (mx, PIT_FRONT + 1.0, 17.7)], red)
    b.quad2([(mx, PIT_FRONT + 1.0, 16.1), (mx - side * 2.6, PIT_FRONT + 1.0, 16.1), (mx - side * 2.6, PIT_FRONT + 1.0, 16.9), (mx, PIT_FRONT + 1.0, 16.9)], m["white"])
    export(name, [b.finish()])


def pits_monaco():
    pits_bay_monaco()
    pits_end_monaco("monaco_pits_end_a", -1)
    pits_end_monaco("monaco_pits_end_b", +1)


if os.environ.get("ONLY") == "pits":
    pits_monaco()
    sys.exit(0)

# ---------------------------------------------------------------- build all

kerb_monaco()

armco("armco_white", (0.94, 0.94, 0.92))
armco("armco_green", (0.05, 0.36, 0.22), (0.94, 0.94, 0.92))
armco("armco_blue", (0.08, 0.16, 0.42), (0.94, 0.94, 0.92))
armco("armco_red", (0.75, 0.08, 0.07), (0.94, 0.94, 0.92))
# (name, wall, shutters, floors, width, depth, roof, balconies 1 = every floor / 2 = every other / 0 none, awning)
CLASSIC = [
    ("building_cream", (0.91, 0.85, 0.70), (0.16, 0.36, 0.22), 6, 16, 12, "tiles", 2, None),
    ("building_salmon", (0.88, 0.66, 0.55), (0.92, 0.90, 0.85), 7, 14, 12, "tiles", 1, None),
    ("building_ochre", (0.86, 0.70, 0.42), (0.18, 0.30, 0.20), 5, 18, 12, "terrace", 2, None),
    ("building_white", (0.94, 0.93, 0.90), (0.20, 0.40, 0.48), 8, 15, 13, "terrace", 1, None),
    ("building_pink", (0.90, 0.72, 0.68), (0.94, 0.94, 0.90), 6, 12, 11, "tiles", 2, None),
    ("building_yellow", (0.95, 0.84, 0.55), (0.30, 0.42, 0.55), 5, 13, 11, "tiles", 1, (0.20, 0.30, 0.55)),
    ("building_peach", (0.94, 0.76, 0.62), (0.18, 0.34, 0.24), 7, 17, 13, "terrace", 2, (0.85, 0.80, 0.68)),
    ("building_narrow", (0.84, 0.62, 0.50), (0.94, 0.92, 0.86), 8, 9, 11, "tiles", 1, None),
    ("building_stone", (0.86, 0.82, 0.74), (0.36, 0.40, 0.44), 6, 20, 13, "terrace", 0, (0.60, 0.12, 0.12)),
]
for spec in CLASSIC:
    n, wallc, shut, fl, w, d, roof, balc, awn = spec
    building_classic(n, wallc, shut, floors=fl, width=w, depth=d, roof=roof, balconies=balc, awning_color=awn)
    building_classic(n, wallc, shut, floors=fl, width=w, depth=d, roof=roof, balconies=balc, awning_color=awn, far=True)
building_modern("tower_white", (0.95, 0.95, 0.93), floors=16, width=22, depth=16)
building_modern("tower_cream", (0.90, 0.86, 0.78), floors=11, width=26, depth=15, glass_tint=(0.15, 0.24, 0.28))
building_mansard("hotel_paris", (0.92, 0.88, 0.78))
casino()
hotel_tunnel()
yacht("yacht_large", 70.0, 4)
yacht("yacht_medium", 48.0, 3, stripe=(0.55, 0.06, 0.08))
yacht("yacht_dark", 56.0, 3, hull_color=(0.10, 0.12, 0.16), stripe=(0.85, 0.85, 0.85))
motorboat("boat_white", (0.95, 0.95, 0.95))
motorboat("boat_navy", (0.08, 0.12, 0.25))
pool_deck()
harbour_quay()
pits_monaco()
