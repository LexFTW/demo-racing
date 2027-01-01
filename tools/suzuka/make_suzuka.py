#!/usr/bin/env python3
"""Bakes the Suzuka Circuit into src/Domain/Track/TrackData.Generated.cs and writes the landmark table
src/Domain/Track/SuzukaLandmarks.cs.

Source: jp-1962.geojson from bacinger/f1-circuits (MIT). 5.807 km, 18 corners, a figure of eight: the back straight
crosses over the road from Degner to the hairpin. Ground heights: laser survey of the Geospatial Information Authority of
Japan (GSI, 5 m grid, https://maps.gsi.go.jp/development/elevation_s.html) at the points marked below; the rest is
interpolated between them, with the published gradient of the pit straight (-2.8 %).

Places are given in metres along the trace from its first vertex, the start line.

Run from the repo root:  python3 tools/suzuka/make_suzuka.py
"""
import json
import math
import os
import re

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, "..", ".."))
GEOJSON = os.path.join(HERE, "jp-1962.geojson")
DATA = os.path.join(ROOT, "src", "Domain", "Track", "TrackData.Generated.cs")
LANDMARKS = os.path.join(ROOT, "src", "Domain", "Track", "SuzukaLandmarks.cs")

SAMPLES = 720
MARGIN = 120
UNITS_PER_METRE = 1.3   # same proportion as the other circuits
TRACK_WIDTH = 44        # ~11.5 m: the real road goes from 10 m in the Esses to 15 m on the start straight

# (m along the trace, m above sea level, measured by GSI).
LOW = 18.1
HEIGHTS = [
    (0, 31.7, True), (300, 23.4, True), (430, 19.8, False), (540, LOW, False), (600, 18.4, True), (740, 20.3, False),
    (900, 23.8, True), (1200, 32.6, False), (1550, 43.0, True), (1700, 47.3, False), (1850, 50.3, True), (1970, 50.6, False),
    (2090, 48.8, False), (2200, 46.0, False), (2324, 43.5, True), (2450, 46.0, False), (2580, 51.2, False), (2700, 55.5, True),
    (2900, 55.9, False), (3150, 55.6, False), (3400, 57.2, False), (3540, 58.3, False), (3620, 57.7, True), (3800, 55.0, False),
    (4050, 51.8, False), (4450, 49.7, True), (4695, 50.7, False), (4850, 50.3, True), (5000, 51.6, False), (5200, 54.3, True),
    (5290, 52.2, False), (5400, 46.6, False), (5500, 42.0, False), (5600, 38.2, False),
]

# The 18 corners (apexes) and what else the game needs to know, in m along the trace.
LANDMARKS_AT = {
    "T1": 460, "T2": 605, "T2Exit": 715, "T3": 872, "T4": 985, "T5": 1154, "T6": 1308, "T7": 1526, "T7Exit": 1870, "T8": 2066,
    "T9": 2220, "T10": 2559, "T11": 2696, "T11Exit": 2770, "T12": 3150, "T13": 3584, "T14": 3746, "T14Exit": 3960,
    "BackStraightEnd": 4660, "T15": 4746, "T16": 5150, "T17": 5223, "T18": 5330, "LastCornerExit": 5530,
    "PitEntry": 5470, "PitExit": 395,
}


def load():
    coords = json.load(open(GEOJSON))["features"][0]["geometry"]["coordinates"]
    if coords[0] == coords[-1]:
        coords = coords[:-1]
    lat0 = sum(c[1] for c in coords) / len(coords)
    lon0 = sum(c[0] for c in coords) / len(coords)
    r = 6371000.0
    # Canvas: x east, y south (y down), like the other baked circuits.
    pts = [((lo - lon0) * math.cos(math.radians(lat0)) * math.pi / 180 * r,
            -(la - lat0) * math.pi / 180 * r) for lo, la in coords]
    return pts


def cumulative(pts):
    cum = [0.0]
    for i in range(1, len(pts)):
        cum.append(cum[-1] + math.dist(pts[i], pts[i - 1]))
    return cum, cum[-1] + math.dist(pts[-1], pts[0])


def point_at(s, cum, pts, total):
    s %= total
    n = len(pts)
    for i in range(n):
        nxt = (i + 1) % n
        end = total if nxt == 0 else cum[nxt]
        if cum[i] <= s <= end:
            t = (s - cum[i]) / max(end - cum[i], 1e-9)
            a, b = pts[i], pts[nxt]
            return (a[0] + (b[0] - a[0]) * t, a[1] + (b[1] - a[1]) * t)
    return pts[0]


def spline(pts, per_metre=0.5):
    """Centripetal Catmull-Rom through the GeoJSON's vertices (one every ~35 m): bends become arcs, not polygons."""
    n = len(pts)
    out = []
    for i in range(n):
        p0, p1, p2, p3 = pts[i - 1], pts[i], pts[(i + 1) % n], pts[(i + 2) % n]
        def tj(ti, a, b):
            return ti + max(math.dist(a, b), 1e-6) ** 0.5
        t0 = 0.0
        t1 = tj(t0, p0, p1)
        t2 = tj(t1, p1, p2)
        t3 = tj(t2, p2, p3)
        steps = max(2, int(math.dist(p1, p2) * per_metre))
        for k in range(steps):
            t = t1 + (t2 - t1) * k / steps
            def lerp(a, b, ta, tb):
                return tuple(((tb - t) * a[d] + (t - ta) * b[d]) / (tb - ta) for d in range(2))
            a1 = lerp(p0, p1, t0, t1); a2 = lerp(p1, p2, t1, t2); a3 = lerp(p2, p3, t2, t3)
            b1 = lerp(a1, a2, t0, t2); b2 = lerp(a2, a3, t1, t3)
            out.append(lerp(b1, b2, t1, t2))
    return out


# Where the real roads are closer together than the game's (wider) ones leave room for, a stretch is moved a little to one
# side: (middle of the stretch, towards or away from this other place, metres at the middle, metres either side it eases over).
MOVES = [
    (3170, 4270, -26.0, 480.0),   # the long right-hander after the hairpin and the back straight run ~36 m apart:
    (4270, 3170, -26.0, 480.0),   # each goes away from the other
    (1010, 55, -50.0, 560.0),     # the Esses, away from the pits: the paddock goes between them
]


def spread(samples, total):
    n = len(samples)
    out = list(samples)
    for own, other, by, reach in MOVES:
        a, b = (samples[round(at / total * n) % n] for at in (own, other))
        if own == 1010:                                       # square to the start straight
            p, q = samples[0], samples[round(300 / total * n)]
            d = math.dist(p, q)
            towards = ((q[1] - p[1]) / d, -(q[0] - p[0]) / d)
        else:
            d = math.dist(a, b)
            towards = ((b[0] - a[0]) / d, (b[1] - a[1]) / d)
        for k in range(n):
            u = abs(k * total / n - own) / reach
            if u < 1:
                w = by * (0.5 + 0.5 * math.cos(math.pi * u))
                out[k] = (out[k][0] + towards[0] * w, out[k][1] + towards[1] * w)
    return out


def main():
    raw = load()
    rcum, rtotal = cumulative(raw)
    pts = spline(raw)
    cum, total = cumulative(pts)
    print(f"lap {total:.0f} m (trace {rtotal:.0f} m)")
    samples = [point_at(total * k / SAMPLES, cum, pts, total) for k in range(SAMPLES)]

    samples = spread(samples, total)

    # Where it crosses itself: the lower road first (after Degner), the bridge half a lap later.
    crossings = []
    for i in range(SAMPLES):
        for j in range(i + 2, SAMPLES - (1 if i == 0 else 0)):
            a, b, c, d = samples[i], samples[(i + 1) % SAMPLES], samples[j], samples[(j + 1) % SAMPLES]
            den = (b[0] - a[0]) * (d[1] - c[1]) - (b[1] - a[1]) * (d[0] - c[0])
            if abs(den) < 1e-9:
                continue
            t = ((c[0] - a[0]) * (d[1] - c[1]) - (c[1] - a[1]) * (d[0] - c[0])) / den
            u = ((c[0] - a[0]) * (b[1] - a[1]) - (c[1] - a[1]) * (b[0] - a[0])) / den
            if 0 <= t < 1 and 0 <= u < 1:
                crossings.append(((i + t) / SAMPLES, (j + u) / SAMPLES))
    assert len(crossings) == 1, crossings
    under, over = crossings[0]
    print(f"crossover: under at {under * total:.0f} m, over at {over * total:.0f} m")

    samples = [(x * UNITS_PER_METRE, y * UNITS_PER_METRE) for x, y in samples]
    minx = min(p[0] for p in samples)
    miny = min(p[1] for p in samples)
    samples = [(p[0] - minx + MARGIN, p[1] - miny + MARGIN) for p in samples]

    rows = []
    flat = [f"{v:.3f}".rstrip("0").rstrip(".") for p in samples for v in p]
    for i in range(0, len(flat), 16):
        rows.append("                " + ", ".join(flat[i:i + 16]) + ",")
    entry = (
        "        new RawTrack(\n"
        "            Id: \"suzuka-circuit\",\n"
        "            Name: \"Suzuka\",\n"
        f"            TrackWidth: {TRACK_WIDTH},\n"
        "            Biome: TrackBiome.Temperate,\n"
        "            TimeOfDay: TimeOfDay.Day,\n"
        "            PitForwardBias: null,\n"
        "            Points: new double[]\n"
        "            {\n" + "\n".join(rows) + "\n"
        "            }),\n"
    )
    src = open(DATA).read()
    pattern = r"        new RawTrack\(\n            Id: \"suzuka-circuit\".*?\}\),\n"
    if re.search(pattern, src, flags=re.S):
        src = re.sub(pattern, lambda _: entry, src, count=1, flags=re.S)
    else:
        idx = src.rindex("    };\n}")
        src = src[:idx] + entry + src[idx:]
    open(DATA, "w").write(src)

    marks = {name: at / rtotal for name, at in LANDMARKS_AT.items()}
    marks["Underpass"] = under
    marks["Bridge"] = over
    out = [
        "// <auto-generated>",
        "// Written by tools/suzuka/make_suzuka.py from the real Suzuka Circuit. Do not edit by hand.",
        "// </auto-generated>",
        "namespace DemoRacing.Domain.Track;",
        "",
        "/// <summary>Height profile and named places of the Suzuka Circuit, as lap progress (start line = 0).</summary>",
        "public static class SuzukaLandmarks",
        "{",
        "    /// <summary>Real lap length (m) of the traced centre line.</summary>",
        f"    public const double LapMetres = {total:.0f};",
        "",
        "    /// <summary>(progress, metres above the lowest point) keyframes of the racing line.</summary>",
        "    public static readonly (double P, double H)[] Heights =",
        "    {",
    ]
    out += [f"        ({at / rtotal:.4f}, {h - LOW:.1f})," for at, h, _ in HEIGHTS]
    out += ["    };", ""]
    out += [f"    public const double {name} = {p:.4f};" for name, p in sorted(marks.items(), key=lambda kv: kv[1])]
    out += ["}", ""]
    open(LANDMARKS, "w").write("\n".join(out))


if __name__ == "__main__":
    main()
