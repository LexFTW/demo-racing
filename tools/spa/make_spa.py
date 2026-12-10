#!/usr/bin/env python3
"""Bakes the Circuit de Spa-Francorchamps into src/Domain/Track/TrackData.Generated.cs and writes the
landmark table src/Domain/Track/SpaLandmarks.cs.

Source: be-1925.geojson from github.com/bacinger/f1-circuits (MIT licence), the real centre line of the
7.004 km Grand Prix layout traced from OpenStreetMap. Clockwise.

Heights: ~100 m between the lowest point (Stavelot) and the highest (Les Combes). From the start the road
falls past La Source down to Eau Rouge, climbs Raidillon and the whole Kemmel straight up to Les Combes,
then drops through Malmedy, Rivage, Pouhon and Fagnes to Stavelot, and climbs back through Blanchimont to
the Bus Stop.

Run from the repo root:  python3 tools/spa/make_spa.py
"""
import json
import math
import os
import re

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, "..", ".."))
GEOJSON = os.path.join(HERE, "be-1925.geojson")
DATA = os.path.join(ROOT, "src", "Domain", "Track", "TrackData.Generated.cs")
LANDMARKS = os.path.join(ROOT, "src", "Domain", "Track", "SpaLandmarks.cs")

SAMPLES = 720
MARGIN = 120
UNITS_PER_METRE = float(os.environ.get("UPM", 1.3))   # same proportion as the other circuits (Bahrain 1.31)
TRACK_WIDTH = int(os.environ.get("TW", 47))
START_BEFORE_T1 = float(os.environ.get("SB", 220.0))  # m before La Source (the line on the short straight after the Bus Stop)

# Heights (m above the lowest point, Stavelot) at geojson vertices; interpolated along the lap.
HEIGHTS = {
    0: 34.0, 3: 32.0, 7: 22.0, 10: 12.0, 12: 5.0,     # start, La Source, down the old pit straight to Eau Rouge
    16: 20.0, 19: 34.0, 22: 40.0,                    # Raidillon to the top
    25: 55.0, 29: 78.0, 30: 92.0,                    # the Kemmel straight climbs on
    33: 100.0, 38: 98.0, 43: 92.0,                   # Les Combes (highest), Malmedy
    46: 78.0, 50: 72.0, 59: 62.0,                    # down to Rivage, the left after it
    63: 52.0, 70: 44.0, 77: 37.0, 81: 26.0,          # Pouhon
    86: 20.0, 93: 14.0, 100: 6.0, 108: 0.0,          # Fagnes, Campus, Stavelot (lowest)
    116: 5.0, 124: 14.0, 134: 22.0,                  # up the Blanchimont curves
    142: 30.0, 148: 32.0,                            # the Bus Stop
}

# Named places (geojson vertex index).
LANDMARKS_AT = {
    "LaSource": 3, "EauRouge": 12.5, "Raidillon": 17, "RaidillonTop": 21.5,
    "KemmelStart": 23.5, "KemmelEnd": 30.2,
    "LesCombes": 33, "LesCombesLeft": 37.5, "Malmedy": 43, "Rivage": 50, "NoName": 59,
    "Pouhon": 70, "PouhonExit": 77, "Fagnes": 86, "Campus": 92.5, "PaulFrere": 100.5, "Stavelot": 108,
    "Blanchimont": 124, "BusStop": 142.5, "BusStopExit": 148.5,
    "PitEntry": 139.8, "PitExit": 0.55,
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
    s0 = (to_arc(LANDMARKS_AT["LaSource"]) - START_BEFORE_T1) % total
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
        "            Id: \"spa-circuit\",\n"
        "            Name: \"Spa\",\n"
        f"            TrackWidth: {TRACK_WIDTH},\n"
        "            Biome: TrackBiome.Temperate,\n"
        "            TimeOfDay: TimeOfDay.Day,\n"
        "            PitForwardBias: null,\n"
        "            Points: new double[]\n"
        "            {\n" + "\n".join(rows) + "\n"
        "            }),\n"
    )
    src = open(DATA).read()
    pattern = r"        new RawTrack\(\n            Id: \"spa-circuit\".*?\}\),\n"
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
        "// Written by tools/spa/make_spa.py from the real Circuit de Spa-Francorchamps. Do not edit by hand.",
        "// </auto-generated>",
        "namespace DemoRacing.Domain.Track;",
        "",
        "/// <summary>Height profile and named places of Spa-Francorchamps, as lap progress (start line = 0).</summary>",
        "public static class SpaLandmarks",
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
