"""Light buildings and cars for the neighbourhoods round the circuits (tools/blender/tracks/ciudad.py places them):
three Japanese houses, nine Mediterranean town houses, a brick block of flats, five parked cars and two street trees. A hundred faces
each at most: there are hundreds of them and they are seen from afar.

Run:  python3 make_casas.py -- tracks/modelos        (bpy module, Blender 4.x / 5.x)
Units: metres, Z up. The street front is -Y. Walls go 2 m below the ground, as in the other circuits' houses.
"""
import math
import os
import sys

import bpy

OUT = sys.argv[sys.argv.index("--") + 1]
C = {"muro_crema": (.78, .72, .60), "muro_blanco": (.84, .83, .79), "madera": (.20, .12, .07), "teja_gris": (.105, .115, .135),
     "teja_azul": (.10, .15, .22), "shoji": (.90, .88, .80), "piedra": (.42, .42, .40), "cristal": (.16, .24, .30),
     "teja": (.52, .22, .12), "terrado": (.50, .44, .38), "ladrillo": (.47, .235, .155), "bajo": (.60, .55, .44), "balcon": (.40, .44, .48),
     "cream": (.80, .68, .46), "narrow": (.72, .38, .26), "ochre": (.74, .50, .22), "peach": (.82, .55, .38), "pink": (.78, .48, .44),
     "salmon": (.76, .40, .30), "stone": (.60, .55, .47), "white": (.84, .81, .74), "yellow": (.82, .66, .32),
     "coche_rojo": (.55, .05, .04), "coche_blanco": (.78, .78, .76), "coche_gris": (.22, .23, .25), "coche_azul": (.07, .17, .42), "coche_amarillo": (.75, .48, .05),
     "hoja": (.125, .235, .045), "hoja_oscura": (.075, .16, .035), "tronco": (.13, .075, .045),
     "luna": (.05, .07, .09), "rueda": (.03, .03, .03)}


def mat(name):
    m = bpy.data.materials.get(name) or bpy.data.materials.new(name)
    m.use_nodes = True
    b = m.node_tree.nodes["Principled BSDF"]
    b.inputs["Base Color"].default_value = (*C[name], 1)
    b.inputs["Roughness"].default_value = .8
    return m


class House:
    def __init__(self):
        self.v, self.f, self.m, self.names = [], [], [], []

    def face(self, pts, name):
        if name not in self.names:
            self.names.append(name)
        k = len(self.v)
        self.v += pts
        self.f.append(tuple(range(k, k + len(pts))))
        self.m.append(self.names.index(name))

    def box(self, x0, y0, z0, x1, y1, z1, name):
        a, b, c, d = (x0, y0), (x1, y0), (x1, y1), (x0, y1)
        for p, q in ((a, b), (b, c), (c, d), (d, a)):
            self.face([(*p, z0), (*q, z0), (*q, z1), (*p, z1)], name)
        self.face([(*p, z1) for p in (a, b, c, d)], name)

    def roof(self, x0, y0, x1, y1, z, rise, name, ridge=.5, t=.22):
        """Hipped roof: eaves at z, the ridge along x taking `ridge` of the length; a dark edge and the soffit."""
        w = (x1 - x0) * (1 - ridge) / 2
        ym, zt = (y0 + y1) / 2, z + rise
        a, b, c, d = (x0, y0), (x1, y0), (x1, y1), (x0, y1)
        for p, q in ((a, b), (b, c), (c, d), (d, a)):
            self.face([(*p, z - t), (*q, z - t), (*q, z), (*p, z)], name)
        self.face([(*p, z - t) for p in (d, c, b, a)], "madera")
        r0, r1 = (x0 + w, ym, zt), (x1 - w, ym, zt)
        self.face([(*a, z), (*b, z), r1, r0], name)
        self.face([(*c, z), (*d, z), r0, r1], name)
        self.face([(*b, z), (*c, z), r1], name)
        self.face([(*d, z), (*a, z), r0], name)
        self.box(x0 + w - .2, ym - .2, zt - .1, x1 - w + .2, ym + .2, zt + .25, name)

    def windows(self, x0, x1, y, z0, z1, n, out, name="shoji"):
        """n sliding panels in a timber frame on the wall at y."""
        self.box(x0 - .12, min(y, y + out * .6), z0 - .12, x1 + .12, max(y, y + out * .6), z1 + .12, "madera")
        w = (x1 - x0) / n
        for k in range(n):
            a, b, yy = x0 + w * k + .07, x0 + w * (k + 1) - .07, y + out
            q = [(a, yy, z0), (b, yy, z0), (b, yy, z1), (a, yy, z1)]
            self.face(q if out < 0 else q[::-1], name)

    def save(self, name):
        bpy.ops.wm.read_factory_settings(use_empty=True)
        me = bpy.data.meshes.new(name)
        me.from_pydata(self.v, [], self.f)
        for n in self.names:
            me.materials.append(mat(n))
        me.polygons.foreach_set("material_index", self.m)
        o = bpy.data.objects.new(name, me)
        bpy.context.scene.collection.objects.link(o)
        bpy.ops.export_scene.gltf(filepath=os.path.join(OUT, name + ".glb"), export_format="GLB")
        print(name, len(self.f), "caras")


def two_storeys(wall, tile, w, dep, top):
    h = House()
    h.box(-w / 2, -dep / 2, -2, w / 2, dep / 2, .4, "piedra")
    h.box(-w / 2 + .1, -dep / 2 + .1, .4, w / 2 - .1, dep / 2 - .1, 3.0, wall)
    h.roof(-w / 2 - .9, -dep / 2 - .9, w / 2 + .9, dep / 2 + .9, 3.1, 1.0, tile, .72)
    tx, ty = w * top / 2, dep * .74 / 2
    h.box(-tx, -ty, 3.0, tx, ty, 6.0, wall)
    h.roof(-tx - .9, -ty - .9, tx + .9, ty + .9, 6.0, 1.9, tile, .55)
    for s in (-1, 1):
        h.windows(-w * .38, -w * .04, s * (dep / 2 - .1), .6, 2.5, 3, s * .1)
        h.windows(w * .2, w * .38, s * (dep / 2 - .1), 1.2, 2.3, 2, s * .1, "cristal")
        h.windows(-tx * .7, tx * .7, s * ty, 4.3, 5.4, 4, s * .1, "cristal" if s > 0 else "shoji")
    return h


two_storeys("muro_crema", "teja_gris", 11, 8.4, .74).save("casa_jp_a")
two_storeys("muro_blanco", "teja_azul", 9.4, 8, .86).save("casa_jp_b")
h = House()                                                                       # a low minka with a veranda
h.box(-6.2, -3.9, -2, 6.2, 3.9, .5, "piedra")
h.box(-5.9, -3.2, .5, 5.9, 3.6, 3.1, "muro_crema")
h.roof(-7.1, -5, 7.1, 4.8, 3.1, 3.0, "teja_gris", .45)
h.box(-6.1, -4.3, .5, 6.1, -3.2, .7, "madera")
h.windows(-4.8, 4.8, -3.2, .8, 2.7, 8, -.1)
h.windows(-3, 3, 3.6, 1.2, 2.5, 4, .1, "cristal")
for k in range(5):
    h.box(-6 + k * 2.95, -4.25, .5, -5.8 + k * 2.95, -4.05, 3.0, "madera")
h.save("casa_jp_c")


def town_house(name, w, dep, floors, tiled):
    """Street houses of a Mediterranean town: a plain base, shutters on both fronts, a tiled or a flat roof."""
    h = House()
    top = .9 + floors * 2.9
    h.box(-w / 2, -dep / 2, -2, w / 2, dep / 2, 2.9, "bajo")
    h.box(-w / 2, -dep / 2, 2.9, w / 2, dep / 2, top, name)
    n = max(2, round(w / 3.4))
    for s in (-1, 1):
        y = s * (dep / 2 + .06)
        for f in range(floors):
            for k in range(n):
                x = -w / 2 + w * (k + .5) / n
                a, b, z0, z1 = x - .62, x + .62, 1.1 + f * 2.9 - (.9 if f == 0 else 0), 2.7 + f * 2.9
                q = [(a, y, z0), (b, y, z0), (b, y, z1), (a, y, z1)]
                h.face(q if s < 0 else q[::-1], "cristal")
    if tiled:
        h.roof(-w / 2 - .5, -dep / 2 - .5, w / 2 + .5, dep / 2 + .5, top + .2, 1.9, "teja", .6)
    else:
        h.box(-w / 2 + .3, -dep / 2 + .3, top, w / 2 - .3, dep / 2 - .3, top + .5, "terrado")
        h.box(-w / 4, -1.4, top + .4, w / 4 - 1, 1.4, top + 2.6, name)
    h.save("casa_" + name)


for name, w, dep, floors, tiled in (("cream", 14.5, 12, 7, 1), ("narrow", 8.6, 11, 9, 1), ("ochre", 16.4, 12, 6, 0), ("peach", 15.4, 12.4, 8, 0), ("pink", 11.2, 11, 7, 1),
                                    ("salmon", 13, 12, 8, 1), ("stone", 18, 12.4, 7, 0), ("white", 13.6, 12.4, 9, 0), ("yellow", 12, 11, 6, 1)):
    town_house(name, w, dep, floors, tiled)

h = House()                                                                       # the flats of make_madring.py, in bands
h.box(-15, -7, -2, 15, 7, 3.2, "bajo")
h.box(-15, -7, 3.2, 15, 7, 24.6, "ladrillo")
h.box(-14.6, -6.6, 24.6, 14.6, 6.6, 25, "terrado")
h.box(-4, -2.4, 25, 4, 2.4, 27, "bajo")
for f in range(7):
    z = 4 + f * 2.95
    for k in range(6):
        x = -12.3 + k * 4.92
        h.face([(x - .9, -7.06, z + .5), (x + .9, -7.06, z + .5), (x + .9, -7.06, z + 2), (x - .9, -7.06, z + 2)], "cristal")
    h.face([(14, 7.06, z + .9), (-14, 7.06, z + .9), (-14, 7.06, z + 2.2), (14, 7.06, z + 2.2)], "cristal")
    h.face([(14, 7.5, z), (-14, 7.5, z), (-14, 7.5, z + .9), (14, 7.5, z + .9)], "balcon")
    h.face([(14, 7.5, z + .9), (-14, 7.5, z + .9), (-14, 7, z + .9), (14, 7, z + .9)], "balcon")
h.save("bloque_ladrillo")

for colour, tall in (("rojo", 0), ("blanco", .5), ("gris", 0), ("azul", 0), ("amarillo", .1)):   # 4.4 m, nose towards -Y
    h = House()
    name = "coche_" + colour
    h.box(-.86, -2.2, .32, .86, 2.2, .86, name)
    a, b = [(-.84, -1.1), (.84, -1.1), (.84, 1.9), (-.84, 1.9)], [(-.68, -.55), (.68, -.55), (.68, 1.5), (-.68, 1.5)]
    for k in range(4):
        h.face([(*a[k], .86), (*a[(k + 1) % 4], .86), (*b[(k + 1) % 4], 1.42 + tall), (*b[k], 1.42 + tall)], "luna")
    h.face([(*p, 1.42 + tall) for p in b], name)
    for y in (-1.35, 1.35):
        h.box(-.9, y - .32, 0, .9, y + .32, .6, "rueda")
    h.save(name)


def crown(h, x, y, z, r, tall, turn):
    """A faceted crown of six sides: a dark underside and two rings of lighter leaves."""
    ring = lambda k, rr, zz: (x + rr * math.cos(turn + k * math.pi / 3), y + rr * math.sin(turn + k * math.pi / 3), zz)
    for k in range(6):
        a, b = ring(k, r * .8, z + tall * .12), ring(k + 1, r * .8, z + tall * .12)
        c, e = ring(k + .5, r, z + tall * .5), ring(k + 1.5, r, z + tall * .5)
        h.face([(x, y, z), b, a], "hoja_oscura")
        h.face([a, b, c], "hoja_oscura")
        h.face([b, e, c], "hoja")
        h.face([c, e, (x, y, z + tall)], "hoja")


for name, crowns in (("a", ((0, 0, 2.2, 2.1, 4.6, 0),)), ("b", ((0, 0, 2.0, 2.0, 3.6, .3), (.5, .3, 4.3, 1.4, 2.7, .8)))):
    h = House()
    for k in range(3):
        p, q = (.2 * math.cos(k * 2.094), .2 * math.sin(k * 2.094)), (.2 * math.cos(k * 2.094 + 2.094), .2 * math.sin(k * 2.094 + 2.094))
        h.face([(*p, 0), (*q, 0), (*q, 2.6), (*p, 2.6)], "tronco")
    for c in crowns:
        crown(h, *c)
    h.save("arbol_" + name)
