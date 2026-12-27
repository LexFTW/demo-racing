#!/usr/bin/env python3
"""Bakes the Autodromo Nazionale Monza into src/Domain/Track/TrackData.Generated.cs and writes the landmark table
src/Domain/Track/MonzaLandmarks.cs.

Source: it-1922.geojson from github.com/bacinger/f1-circuits (MIT licence), the real centre line of the 5.793 km
Grand Prix layout traced from OpenStreetMap. Clockwise.

Turns: T1-T2 the Variante del Rettifilo (right-left), T3 the Curva Grande, T4-T5 the Variante della Roggia
(left-right), T6 and T7 the two Lesmos, the Serraglio (a kink, under the old banking), T8-T9-T10 the Variante
Ascari (left-right-left) and T11 the Parabolica (Curva Alboreto).

Run from the repo root:  python3 tools/monza/make_monza.py
"""
import json
import math
import os
import re

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, "..", ".."))
GEOJSON = os.path.join(HERE, "it-1922.geojson")
DATA = os.path.join(ROOT, "src", "Domain", "Track", "TrackData.Generated.cs")
LANDMARKS = os.path.join(ROOT, "src", "Domain", "Track", "MonzaLandmarks.cs")

SAMPLES = 720
MARGIN = 120
UNITS_PER_METRE = float(os.environ.get("UPM", 1.3))   # same proportion as the other circuits
TRACK_WIDTH = int(os.environ.get("TW", 46))   # ~12 m
START_BEFORE_T1 = float(os.environ.get("SB", 600.0))  # m before Turn 1

# The two chicanes and Ascari are narrower than the road drawn at this scale: they are opened out sideways, so
# they read as chicanes (first and last vertex of each, and by how much).
CHICANES = [(2, 13, 1.45), (35, 43, 1.6)]

# Heights (m above the lowest point, the Parabolica) at geojson vertices; interpolated along the lap. ~13 m in all:
# up gently through the Curva Grande to the Lesmos (highest), down to the dip under the old banking at the
# Serraglio, a little up to Ascari and down the back straight to the Parabolica.
HEIGHTS = {
    0: 4.0, 3: 3.4, 13: 3.8, 22: 5.5, 32: 7.5, 38: 9.0, 46: 11.5, 53: 13.0, 60: 11.8,
    64: 7.0, 69: 2.6, 73: 3.6, 77: 5.0, 85: 5.2, 91: 4.4, 93: 2.2, 97: 0.4, 102: 0.0, 111: 1.0, 119: 2.8,
}

# Named places (geojson vertex index).
LANDMARKS_AT = {
    "T1": 3.7, "T2": 10, "T2Exit": 13, "CurvaGrandeStart": 16, "T3": 25, "CurvaGrandeEnd": 32,
    "T4": 37, "T5": 40.7, "T5Exit": 43, "T6": 52, "T6Exit": 57, "T7": 60.6, "T7Exit": 63.2,
    "SerraglioStart": 63.6, "Serraglio": 68.5, "Underpass": 70.6, "SerraglioEnd": 73.6, "T8": 76, "T9": 84.5, "T10": 89.5, "T10Exit": 92,
    "BackStraightStart": 92.2, "BackStraightEnd": 94.6, "T11": 98, "T11Apex": 103, "T11Exit": 116, "LastCornerExit": 116,
    "PitEntry": 119.6, "PitExit": 1.55,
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
    for a, b, more in CHICANES:
        # Away from the line between the ends of the chicane's two straights.
        (ax, ay), (bx, by) = pts[a], pts[b]
        length = math.dist(pts[a], pts[b])
        ux, uy = (bx - ax) / length, (by - ay) / length
        for i in range(a, b + 1):
            along = (pts[i][0] - ax) * ux + (pts[i][1] - ay) * uy
            off = (pts[i][0] - ax) * -uy + (pts[i][1] - ay) * ux
            pts[i] = (ax + ux * along - uy * off * more, ay + uy * along + ux * off * more)
    return pts


def cumulative(pts):
    cum = [0.0]
    for i in range(1, len(pts)):
        cum.append(cum[-1] + math.dist(pts[i], pts[i - 1]))
    return cum, cum[-1] + math.dist(pts[-1], pts[0])


def arc_of(index, cum, pts, total):
    n = len(pts)
    i = int(math.floor(index)) % n
    t = index - math.floor(index)
    nxt = (i + 1) % n
    seg = (total - cum[i]) if nxt == 0 else cum[nxt] - cum[i]
    return cum[i] + seg * t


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
    """Centripetal Catmull-Rom through the OSM vertices (one every ~45 m): bends become arcs, not polygons."""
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


def smooth_closed(samples, passes=2):
    """Light smoothing: the OSM trace has a vertex every ~45 m, so its bends are polygons."""
    n = len(samples)
    for _ in range(passes):
        samples = [((samples[i - 1][0] + 2 * samples[i][0] + samples[(i + 1) % n][0]) / 4,
                    (samples[i - 1][1] + 2 * samples[i][1] + samples[(i + 1) % n][1]) / 4) for i in range(n)]
    return samples


def main():
    raw = load()
    rcum, rtotal = cumulative(raw)
    pts = spline(raw)
    cum, total = cumulative(pts)
    # Landmark vertex indices refer to the OSM trace: map them through arc-length ratios onto the spline.
    def to_arc(index):
        return arc_of(index, rcum, raw, rtotal) / rtotal * total
    s0 = (to_arc(LANDMARKS_AT["T1"]) - START_BEFORE_T1) % total
    print(f"lap {total:.0f} m, start at {s0:.0f} m")

    samples = [point_at(s0 + total * k / SAMPLES, cum, pts, total) for k in range(SAMPLES)]
    samples = smooth_closed(samples)
    samples = [(x * UNITS_PER_METRE, y * UNITS_PER_METRE) for x, y in samples]
    minx = min(p[0] for p in samples)
    miny = min(p[1] for p in samples)
    samples = [(p[0] - minx + MARGIN, p[1] - miny + MARGIN) for p in samples]

    def progress(index):
        return ((to_arc(index) - s0) % total) / total

    rows = []
    flat = [f"{v:.3f}".rstrip("0").rstrip(".") for p in samples for v in p]
    for i in range(0, len(flat), 16):
        rows.append("                " + ", ".join(flat[i:i + 16]) + ",")
    entry = (
        "        new RawTrack(\n"
        "            Id: \"monza-circuit\",\n"
        "            Name: \"Monza\",\n"
        f"            TrackWidth: {TRACK_WIDTH},\n"
        "            Biome: TrackBiome.Temperate,\n"
        "            TimeOfDay: TimeOfDay.Day,\n"
        "            PitForwardBias: null,\n"
        "            Points: new double[]\n"
        "            {\n" + "\n".join(rows) + "\n"
        "            }),\n"
    )
    src = open(DATA).read()
    pattern = r"        new RawTrack\(\n            Id: \"monza-circuit\".*?\}\),\n"
    if re.search(pattern, src, flags=re.S):
        src = re.sub(pattern, lambda _: entry, src, count=1, flags=re.S)
    else:
        idx = src.rindex("    };\n}")
        src = src[:idx] + entry + src[idx:]
    open(DATA, "w").write(src)

    keys = sorted((progress(i), h) for i, h in HEIGHTS.items())
    lm = sorted((progress(i), name) for name, i in LANDMARKS_AT.items())
    out = [
        "// <auto-generated>",
        "// Written by tools/monza/make_monza.py from the real Autodromo Nazionale Monza. Do not edit by hand.",
        "// </auto-generated>",
        "namespace DemoRacing.Domain.Track;",
        "",
        "/// <summary>Height profile and named places of the Autodromo Nazionale Monza, as lap progress (start line = 0).</summary>",
        "public static class MonzaLandmarks",
        "{",
        "    /// <summary>Real lap length (m) of the traced centre line.</summary>",
        f"    public const double LapMetres = {total:.0f};",
        "",
        "    /// <summary>(progress, metres above the lowest point) keyframes of the racing line.</summary>",
        "    public static readonly (double P, double H)[] Heights =",
        "    {",
    ]
    out += [f"        ({p:.4f}, {h:.1f})," for p, h in keys]
    out += ["    };", ""]
    out += [f"    public const double {name} = {p:.4f};" for p, name in lm]
    out.append("}")
    open(LANDMARKS, "w").write("\n".join(out) + "\n")
    print("written", DATA, LANDMARKS)


if __name__ == "__main__":
    main()
