#!/usr/bin/env python3
"""Bakes the Red Bull Ring (Spielberg) into src/Domain/Track/TrackData.Generated.cs and writes the
landmark table src/Domain/Track/AustriaLandmarks.cs.

Source: at-1969.geojson from github.com/bacinger/f1-circuits (MIT licence), the real centre line of the
4.318 km Grand Prix layout traced from OpenStreetMap. Clockwise.

Heights: ~63 m between the lowest point (Turn 10, at the foot of the main straight) and the highest (Remus,
Turn 3). The main straight climbs to Turn 1 (Niki Lauda) and keeps climbing all the way up the long straight
past the Turn 2 kink to the Remus hairpin; from there the lap runs downhill: the straight to Schlossgold
(Turn 4), the sweeping 5, the long left-handers 6 (Rauch) and 7 (Würth), Turn 8 and the two last
right-handers 9 (Jochen Rindt) and 10 back onto the main straight.

Run from the repo root:  python3 tools/austria/make_austria.py
"""
import json
import math
import os
import re

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, "..", ".."))
GEOJSON = os.path.join(HERE, "at-1969.geojson")
DATA = os.path.join(ROOT, "src", "Domain", "Track", "TrackData.Generated.cs")
LANDMARKS = os.path.join(ROOT, "src", "Domain", "Track", "AustriaLandmarks.cs")

SAMPLES = 560
MARGIN = 120
UNITS_PER_METRE = float(os.environ.get("UPM", 1.3))   # same proportion as the other circuits (Bahrain 1.31)
TRACK_WIDTH = int(os.environ.get("TW", 47))
START_BEFORE_T1 = float(os.environ.get("SB", 330.0))  # m before Turn 1 (the line halfway up the main straight)

# Heights (m above the lowest point, Turn 10) at geojson vertices; interpolated along the lap.
HEIGHTS = {
    0: 9.0, 3: 15.0,                                  # up the main straight to Turn 1
    7: 30.0, 11: 42.0, 14: 54.0, 17: 63.0,           # the long climb past the T2 kink to Remus (highest)
    21: 61.0, 26: 55.0, 29.5: 51.0,                  # down the straight to Schlossgold
    33: 45.0, 38: 37.0, 44: 30.0, 49: 26.0,          # downhill through 5 and 6 (Rauch)
    53: 20.0, 58: 15.0, 61: 12.0, 64: 8.0,           # Würth (7), Turn 8
    67: 5.0, 72.5: 1.5, 75: 0.0, 79: 3.0,            # Jochen Rindt (9), Turn 10 (lowest), the foot of the main straight
}

# Named places (geojson vertex index).
LANDMARKS_AT = {
    "T1": 3, "T1Exit": 5, "T2": 11, "T3": 17, "T3Exit": 19.5, "T4": 29.5, "T4Exit": 33,
    "T5": 36, "T6": 44, "T7": 53, "T8": 61, "T9": 67.5, "T10": 73, "T10Exit": 76,
    "PitEntry": 76.2, "PitExit": 1.7,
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
        "            Id: \"austria-circuit\",\n"
        "            Name: \"Austria\",\n"
        f"            TrackWidth: {TRACK_WIDTH},\n"
        "            Biome: TrackBiome.Temperate,\n"
        "            TimeOfDay: TimeOfDay.Day,\n"
        "            PitForwardBias: null,\n"
        "            Points: new double[]\n"
        "            {\n" + "\n".join(rows) + "\n"
        "            }),\n"
    )
    src = open(DATA).read()
    pattern = r"        new RawTrack\(\n            Id: \"austria-circuit\".*?\}\),\n"
    if re.search(pattern, src, flags=re.S):
        src = re.sub(pattern, lambda _: entry, src, count=1, flags=re.S)
    else:
        idx = src.rindex("    };\n}")
        src = src[:idx] + entry + src[idx:]
    open(DATA, "w").write(src)

    keys = sorted((progress(i), h) for i, h in HEIGHTS.items())
    # TrackLibrary.PlaceStartLine moved the start line 15 samples (of 560) down the straight, for the grid to fit.
    lm = sorted(((progress(i) - 15 / 560) % 1, name) for name, i in LANDMARKS_AT.items())
    out = [
        "// <auto-generated>",
        "// Written by tools/austria/make_austria.py from the real Red Bull Ring. Do not edit by hand.",
        "// </auto-generated>",
        "namespace DemoRacing.Domain.Track;",
        "",
        "/// <summary>Height profile and named places of the Red Bull Ring, as lap progress (start line = 0).</summary>",
        "public static class AustriaLandmarks",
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
