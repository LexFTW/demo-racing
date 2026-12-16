"""Bahrain International Circuit drawn from scratch (v2): the trazado as an editable Bezier curve.

  python3 sakhir.py trazado <out.blend>      new .blend with only the curve "Trazado" (control points on the
                                              real OSM vertices, heights of the real profile)
  python3 sakhir.py landmarks <trazado.json> rewrite src/Domain/Track/BahrainLandmarks.cs for the exported line

Source: tools/bahrain/bh-2002.geojson (github.com/bacinger/f1-circuits, MIT), the real 5.41 km Grand Prix
layout. Same scale as v1 (1.3 track units per metre, a track unit is 0.1 world units) and the same start,
290 m before Turn 1. The landmark and height tables (by OSM vertex) are the ones of tools/bahrain/make_bahrain.py.
"""
import json
import math
import os
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.abspath(os.path.join(HERE, "..", "..", "..", ".."))
sys.path.insert(0, os.path.join(REPO, "tools", "bahrain"))
import make_bahrain as v1  # noqa: E402  (geojson loading, landmark and height tables)

WORLD_PER_METRE = v1.UNITS_PER_METRE * 0.1
MARGIN = 26.0          # world units between the drawing's bounding box and the origin
HEIGHT_SCALE = 0.2     # real metres -> world (as TrackElevation's BahrainRealToWorld)


def osm():
    """OSM vertices in metres (x east, y south) and the arc length at each."""
    raw = v1.load()
    cum, total = v1.cumulative(raw)
    return raw, cum, total


def height_at_vertex(index, n):
    """Real height (m) at an OSM vertex index: the profile's keyframes are placed by distance along the lap (the
    trace's vertices bunch up in the bends, so interpolating by index would make the slopes steep there) and
    eased between with a cosine, like TrackElevation."""
    raw, cum, total = osm()
    keys = sorted((v1.arc_of(k, cum, raw, total), h) for k, h in v1.HEIGHTS.items())
    s = v1.arc_of(index, cum, raw, total)
    ext = [(a - total, h) for a, h in keys] + keys + [(a + total, h) for a, h in keys]
    for (a0, h0), (a1, h1) in zip(ext, ext[1:]):
        if a0 <= s <= a1:
            t = (s - a0) / max(a1 - a0, 1e-9)
            return h0 + (h1 - h0) * (1 - math.cos(t * math.pi)) / 2
    return keys[0][1]


def control_points():
    """(x, z, height) world points: the start line first, then every OSM vertex in driving order."""
    raw, cum, total = osm()
    n = len(raw)
    s_t1 = v1.arc_of(v1.LANDMARKS_AT["T1"], cum, raw, total)
    s0 = (s_t1 - v1.START_BEFORE_T1) % total
    # Start point on the OSM polyline, and the vertex index it sits after.
    k0 = max(i for i in range(n) if cum[i] <= s0)
    start = v1.point_at(s0, cum, raw, total)
    t = (s0 - cum[k0]) / max(((cum[k0 + 1] if k0 + 1 < n else total) - cum[k0]), 1e-9)
    order = [(start, k0 + t)] + [(raw[(k0 + 1 + j) % n], (k0 + 1 + j) % n) for j in range(n)]
    xs = [p[0] for p, _ in order]
    ys = [p[1] for p, _ in order]
    ox, oy = min(xs) * WORLD_PER_METRE - MARGIN, min(ys) * WORLD_PER_METRE - MARGIN
    pts = []
    for (x, y), idx in order:
        # Skip a vertex that falls on top of the inserted start point.
        if pts and math.hypot(x * WORLD_PER_METRE - ox - pts[0][0], y * WORLD_PER_METRE - oy - pts[0][1]) < 1.0:
            continue
        pts.append((x * WORLD_PER_METRE - ox, y * WORLD_PER_METRE - oy, height_at_vertex(idx, n) * HEIGHT_SCALE))
    return pts


MIN_RADIUS = 3.5  # world units: the road is 5 wide, so the inside of the tightest bend keeps 1 unit of radius


def radii(pts, step=3):
    """Turn radius at each point of a closed polyline (x, z, h), over +-step points."""
    n = len(pts)
    out = []
    for i in range(n):
        a, b, c = pts[i - step], pts[i], pts[(i + step) % n]
        h1 = math.atan2(b[1] - a[1], b[0] - a[0])
        h2 = math.atan2(c[1] - b[1], c[0] - b[0])
        d = (h2 - h1 + math.pi) % (2 * math.pi) - math.pi
        ds = math.hypot(c[0] - a[0], c[1] - a[1])
        out.append(ds / abs(d) if abs(d) > 1e-9 else 1e9)
    return out


def even(pts, n=720):
    cum = [0.0]
    for a, b in zip(pts, pts[1:] + pts[:1]):
        cum.append(cum[-1] + math.hypot(b[0] - a[0], b[1] - a[1]))
    total, out, j = cum[-1], [], 0
    for k in range(n):
        s = total * k / n
        while cum[j + 1] < s:
            j += 1
        a, b = pts[j], pts[(j + 1) % len(pts)]
        t = (s - cum[j]) / max(cum[j + 1] - cum[j], 1e-9)
        out.append((a[0] + (b[0] - a[0]) * t, a[1] + (b[1] - a[1]) * t))
    return out


def relax(obj, track_blend, passes=80):
    """The OSM trace has a vertex every ~45 m, so auto handles can pinch a hairpin tighter than the road allows:
    where the line turns tighter than MIN_RADIUS, the nearest control point moves a little towards the middle of
    its neighbours (the bend opens out), until none does."""
    bp = obj.data.splines[0].bezier_points
    n = len(bp)
    for it in range(passes):
        line = even(track_blend.trazado_points(obj))
        r = radii(line)
        bad = [i for i, v in enumerate(r) if v < MIN_RADIUS]
        if not bad:
            print(f"[sakhir] relaxed in {it} passes, tightest radius {min(r):.2f}")
            return
        moved = set()
        for i in bad:
            x, z = line[i]
            k = min(range(1, n), key=lambda j: (bp[j].co.x - x) ** 2 + (-bp[j].co.y - z) ** 2)  # never the start
            if k in moved:
                continue
            moved.add(k)
            a, b = bp[k - 1].co, bp[(k + 1) % n].co
            mid = (a + b) / 2
            bp[k].co.x += (mid.x - bp[k].co.x) * 0.12
            bp[k].co.y += (mid.y - bp[k].co.y) * 0.12
        obj.data.update_tag()
    print(f"[sakhir] still {len(bad)} samples tighter than {MIN_RADIUS} after {passes} passes")


def build_trazado(out_blend):
    import bpy
    sys.path.insert(0, os.path.dirname(HERE))
    import track_blend
    bpy.ops.wm.read_factory_settings(use_empty=True)
    pts = control_points()
    col = track_blend.collection(track_blend.TRAZADO)
    curve = bpy.data.curves.new(track_blend.TRAZADO, "CURVE")
    curve.dimensions = "3D"
    curve.resolution_u = 24
    curve.bevel_depth = 0.15
    sp = curve.splines.new("BEZIER")
    sp.bezier_points.add(len(pts) - 1)
    for bp, (x, z, h) in zip(sp.bezier_points, pts):
        bp.co = (x, -z, h)
        bp.handle_left_type = bp.handle_right_type = "AUTO"
    sp.use_cyclic_u = True
    obj = bpy.data.objects.new(track_blend.TRAZADO, curve)
    col.objects.link(obj)
    relax(obj, track_blend)
    obj.show_in_front = True
    obj["samples"] = 720
    obj["track_id"] = "bahrain-circuit"
    mat = bpy.data.materials.new("Trazado")
    mat.diffuse_color = (1.0, 0.85, 0.0, 1)
    curve.materials.append(mat)
    flag = bpy.data.objects.new("Salida", None)
    flag.empty_display_type = "SINGLE_ARROW"
    flag.empty_display_size = 6
    flag.location = (pts[0][0], -pts[0][1], pts[0][2])
    col.objects.link(flag)
    bpy.ops.wm.save_as_mainfile(filepath=out_blend, compress=True)
    print(f"[sakhir] trazado: {len(pts)} control points -> {out_blend}")


def write_landmarks(trazado_json):
    """Landmarks and heights as lap progress of the exported (resampled) line: each OSM vertex index is placed
    on the OSM polyline, then on the nearest point of the line."""
    data = json.load(open(trazado_json))
    line = data["points"]
    n_line = len(line)
    # Resample like tools/trackdata gen does, to the lap fraction of each sample.
    cum = [0.0]
    for a, b in zip(line, line[1:] + line[:1]):
        cum.append(cum[-1] + math.hypot(b[0] - a[0], b[1] - a[1]))
    total = cum[-1]
    raw, rcum, rtotal = osm()
    # Same transform as control_points(): metres -> world, the box of the start point and the OSM vertices.
    xs = [p[0] for p in raw]; ys = [p[1] for p in raw]
    s_t1 = v1.arc_of(v1.LANDMARKS_AT["T1"], rcum, raw, rtotal)
    start = v1.point_at((s_t1 - v1.START_BEFORE_T1) % rtotal, rcum, raw, rtotal)
    sx = min(xs + [start[0]]) * WORLD_PER_METRE - MARGIN
    sy = min(ys + [start[1]]) * WORLD_PER_METRE - MARGIN
    ox, oy = sx, sy

    def progress_of_vertex(index):
        x, y = v1.point_at(v1.arc_of(index, rcum, raw, rtotal), rcum, raw, rtotal)
        wx, wz = x * WORLD_PER_METRE - ox, y * WORLD_PER_METRE - oy
        best, bi = 1e18, 0
        for i, p in enumerate(line):
            d = (p[0] - wx) ** 2 + (p[1] - wz) ** 2
            if d < best:
                best, bi = d, i
        return cum[bi] / total

    keys = sorted((progress_of_vertex(i), h) for i, h in v1.HEIGHTS.items())
    lm = sorted((progress_of_vertex(i), name) for name, i in v1.LANDMARKS_AT.items())
    out = [
        "// <auto-generated>",
        "// Written by tools/blender/tracks/bahrain/sakhir.py for the trazado drawn in Blender (v2). Do not edit by hand.",
        "// </auto-generated>",
        "namespace DemoRacing.Domain.Track;",
        "",
        "/// <summary>Height profile and named places of Bahrain (2023 layout), as lap progress (start line = 0).</summary>",
        "public static class BahrainLandmarks",
        "{",
        "    /// <summary>Real lap length (m) of the traced centre line.</summary>",
        f"    public const double LapMetres = {total / WORLD_PER_METRE:.0f};",
        "",
        "    /// <summary>(progress, metres above the lowest point) keyframes of the racing line.</summary>",
        "    public static readonly (double P, double H)[] Heights =",
        "    {",
    ]
    out += [f"        ({p:.4f}, {h:.1f})," for p, h in keys]
    out += ["    };", ""]
    out += [f"    public const double {name} = {p:.4f};" for p, name in lm]
    out.append("}")
    path = os.path.join(REPO, "src", "Domain", "Track", "BahrainLandmarks.cs")
    open(path, "w").write("\n".join(out) + "\n")
    print(f"[sakhir] landmarks -> {path} (lap {total / WORLD_PER_METRE:.0f} m)")


if __name__ == "__main__":
    args = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else sys.argv[1:]
    if args[0] == "trazado":
        build_trazado(args[1])
    elif args[0] == "landmarks":
        write_landmarks(args[1])
