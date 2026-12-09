#!/usr/bin/env python3
"""Bakes the Bahrain International Circuit (Grand Prix layout) into src/Domain/Track/TrackData.Generated.cs
and writes the landmark table src/Domain/Track/BahrainLandmarks.cs.

Source: bh-2002.geojson from github.com/bacinger/f1-circuits (MIT licence), the real centre line of the
5.412 km Grand Prix layout traced from OpenStreetMap. Clockwise.

Heights: Sakhir is nearly flat, ~18 m between the lowest point (Turn 1) and the highest (Turns 9-10,
then the off-camber drop into Turn 10 and down towards Turn 11).

Run from the repo root:  python3 tools/bahrain/make_bahrain.py
"""
import json
import math
import os
import re

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, "..", ".."))
GEOJSON = os.path.join(HERE, "bh-2002.geojson")
DATA = os.path.join(ROOT, "src", "Domain", "Track", "TrackData.Generated.cs")
LANDMARKS = os.path.join(ROOT, "src", "Domain", "Track", "BahrainLandmarks.cs")

SAMPLES = 720
MARGIN = 120
UNITS_PER_METRE = float(os.environ.get("UPM", 1.3))   # same proportion as the other circuits (Bahrain 1.31)
TRACK_WIDTH = int(os.environ.get("TW", 50))
START_BEFORE_T1 = 290.0  # m: the real grid is ~265 m from Turn 1 (pole), the line a little further back

# Heights (m above the lowest point, Turn 1) at geojson vertices; interpolated along the lap.
HEIGHTS = {
    0: 2.0, 3: 0.0, 9: 2.5, 12: 4.5,                 # Turn 1 (lowest), T2-T3
    16: 6.5, 24: 8.5, 30: 10.5, 38: 13.0,            # up through T4, the T5-T7 esses, T8 hairpin
    45: 16.0, 49: 18.0,                              # T9 to the top of T10 (highest)
    53: 14.5, 58: 11.5, 64: 10.0,                    # off-camber drop, the straight down to T11
    71: 8.0, 80: 6.0, 85: 4.0, 89: 2.5,              # T12, T13, straight to T14-T15
}

# Named places (geojson vertex index).
LANDMARKS_AT = {
    "T1": 3.5, "T2": 8, "T3": 11, "T4": 16, "T5": 24, "T6": 27.5, "T7": 33, "T8": 38.5,
    "T9": 45, "T10": 49.5, "T11": 58.5, "T12": 71, "T13": 80.5, "T14": 87, "T15": 89.5,
    "Straight2Start": 12.5, "Straight2End": 13.8,
    "Straight3Start": 51.5, "Straight3End": 55.6,
    "LastCornerExit": 90.5,
    "PitEntry": 89.6, "PitExit": 1.6,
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
        "            Id: \"bahrain-circuit\",\n"
        "            Name: \"Bahrain International Circuit\",\n"
        f"            TrackWidth: {TRACK_WIDTH},\n"
        "            Biome: TrackBiome.Desert,\n"
        "            TimeOfDay: TimeOfDay.Night,\n"
        "            PitForwardBias: null,\n"
        "            Points: new double[]\n"
        "            {\n" + "\n".join(rows) + "\n"
        "            }),\n"
    )
    src = open(DATA).read()
    pattern = r"        new RawTrack\(\n            Id: \"bahrain-circuit\".*?\}\),\n"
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
        "// Written by tools/bahrain/make_bahrain.py from the real Bahrain International Circuit. Do not edit by hand.",
        "// </auto-generated>",
        "namespace DemoRacing.Domain.Track;",
        "",
        "/// <summary>Height profile and named places of Bahrain (2023 layout), as lap progress (start line = 0).</summary>",
        "public static class BahrainLandmarks",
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
