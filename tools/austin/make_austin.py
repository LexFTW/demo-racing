#!/usr/bin/env python3
"""Bakes the Circuit of the Americas (Austin, Texas) into src/Domain/Track/TrackData.Generated.cs and writes the
landmark table src/Domain/Track/AustinLandmarks.cs.

Source: us-2012.geojson from github.com/bacinger/f1-circuits (MIT licence), the real centre line of the
5.513 km Grand Prix layout traced from OpenStreetMap. Anticlockwise.

Heights: ~41 m in all. The steep climb up the start straight to the Turn 1 hairpin (the highest point), down
through the esses (T2-T9) and T10 to the Turn 11 hairpin, the long back straight falling to Turn 12 (the
lowest), and gently back up through the stadium section (T12-T15), the triple-apex right (T16-T18), T19 and
the last left, T20, onto the start straight.

Turns (as they come in the trace): T1 left hairpin up the hill, T2 right, the esses T3 left, T4 right, T5 left,
T6 right, T7 right, T8 left, T9 right, the fast left T10, T11 the left hairpin onto the back straight, T12 the
hard left at its end, T13 and T14 right, T15 the long left, T16-T17-T18 the triple-apex right, T19 left and T20
the last left onto the start straight.

Run from the repo root:  python3 tools/austin/make_austin.py
"""
import json
import math
import os
import re

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, "..", ".."))
GEOJSON = os.path.join(HERE, "us-2012.geojson")
DATA = os.path.join(ROOT, "src", "Domain", "Track", "TrackData.Generated.cs")
LANDMARKS = os.path.join(ROOT, "src", "Domain", "Track", "AustinLandmarks.cs")

SAMPLES = 600
MARGIN = 120
UNITS_PER_METRE = float(os.environ.get("UPM", 1.3))   # same proportion as the other circuits
TRACK_WIDTH = int(os.environ.get("TW", 50))   # COTA is wide: ~15 m, 40 m into Turn 1
START_BEFORE_T1 = float(os.environ.get("SB", 270.0))  # m before Turn 1: the grid fits on the straight behind

# Heights (m above the lowest point, Turn 12) at geojson vertices; interpolated along the lap.
HEIGHTS = {
    0: 17.0, 1: 26.0, 10: 35.5,                       # the climb to the Turn 1 hairpin (highest)
    16: 34.0, 25: 27.0, 38: 22.0, 53: 17.0, # down through the esses
    67: 14.0, 76: 12.0, 82: 9.0, 88: 6.0,             # T9, T10 and down to the Turn 11 hairpin
    95: 4.0, 102: 0.0,                                # the back straight down to Turn 12 (lowest)
    109: 1.5, 115: 2.5, 128: 4.5, 140: 6.5,           # the stadium section and the triple-apex right
    151: 7.5, 157: 8.0, 165: 8.5,                     # T19, T20 and onto the start straight
}

# Named places (geojson vertex index).
LANDMARKS_AT = {
    "T1": 7, "T1Exit": 10.5, "T2": 16, "T3": 25.5, "T4": 31, "T5": 38, "T6": 45, "T7": 53, "T8": 58,
    "T9": 67, "T9Exit": 70.5, "T10": 75.5, "T10Exit": 77.5, "T11": 87.5, "T11Exit": 91,
    "BackStraightStart": 92, "BackStraightEnd": 100, "T12": 102, "T12Exit": 104, "T13": 108.5,
    "T14": 114.5, "T15": 128.5, "T15Exit": 131, "T16": 134, "T17": 140, "T18": 147.5, "T18Exit": 151.5,
    "T19": 156.5, "T20": 165, "T20Exit": 167.5, "LastCornerExit": 167.5,
    "PitEntry": 168, "PitExit": 2.5,
}


def load():
    coords = json.load(open(GEOJSON))["features"][0]["geometry"]["coordinates"]
    if coords[0] == coords[-1]:
        coords = coords[:-1]
    lat0 = sum(c[1] for c in coords) / len(coords)
    lon0 = sum(c[0] for c in coords) / len(coords)
    r = 6371000.0
    # Canvas: x east, y south (y down), like the other baked circuits.
    return [((lo - lon0) * math.cos(math.radians(lat0)) * math.pi / 180 * r,
             -(la - lat0) * math.pi / 180 * r) for lo, la in coords]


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
        "            Id: \"austin-circuit\",\n"
        "            Name: \"Austin\",\n"
        f"            TrackWidth: {TRACK_WIDTH},\n"
        "            Biome: TrackBiome.Temperate,\n"
        "            TimeOfDay: TimeOfDay.Day,\n"
        "            PitForwardBias: null,\n"
        "            Points: new double[]\n"
        "            {\n" + "\n".join(rows) + "\n"
        "            }),\n"
    )
    src = open(DATA).read()
    pattern = r"        new RawTrack\(\n            Id: \"austin-circuit\".*?\}\),\n"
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
        "// Written by tools/austin/make_austin.py from the real Circuit of the Americas. Do not edit by hand.",
        "// </auto-generated>",
        "namespace DemoRacing.Domain.Track;",
        "",
        "/// <summary>Height profile and named places of the Circuit of the Americas (Austin), as lap progress (start line = 0).</summary>",
        "public static class AustinLandmarks",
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
