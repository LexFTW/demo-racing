#!/usr/bin/env python3
"""Bakes the Silverstone Grand Prix circuit into src/Domain/Track/TrackData.Generated.cs and writes the
landmark table src/Domain/Track/SilverstoneLandmarks.cs.

Source: gb-1948.geojson from github.com/bacinger/f1-circuits (MIT licence), the real centre line of the
current 5.891 km Arena layout (since 2010) traced from OpenStreetMap. Clockwise, start/finish on the
Hamilton Straight between Club and Abbey, in front of the Wing pit building (since 2011).

Heights: Silverstone is a former RAF airfield and almost flat, ~11 m between the lowest point (Vale) and
the highest (the crest between Copse and Maggotts). The keyframes below follow that shape.

Run from the repo root:  python3 tools/silverstone/make_silverstone.py
"""
import json
import math
import os
import re

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, "..", ".."))
GEOJSON = os.path.join(HERE, "gb-1948.geojson")
DATA = os.path.join(ROOT, "src", "Domain", "Track", "TrackData.Generated.cs")
LANDMARKS = os.path.join(ROOT, "src", "Domain", "Track", "SilverstoneLandmarks.cs")

SAMPLES = 720
UNITS_PER_METRE = float(os.environ.get("UPM", 1.3))   # same proportion as the other circuits (Barcelona 1.31)
TRACK_WIDTH = int(os.environ.get("TW", 46))
START_BEFORE_ABBEY = 60.0  # m: start/finish line on the Hamilton Straight just before Abbey, so the grid
                           # (22 cars, drawn ~3.5x real size) reaches back along the straight towards Club
MARGIN = 120

# Real heights (m above sea level) at geojson vertices; interpolated along the lap.
HEIGHTS = {
    68: 151.5, 72: 152.0, 74: 152.0,                 # Hamilton Straight, Abbey
    79: 151.0, 86: 150.5, 92: 150.0, 100: 150.5,     # Farm, Village, the Loop, Aintree (the Arena)
    106: 152.0, 111: 153.5, 119: 154.0,              # Wellington Straight climbs to Brooklands, Luffield
    126: 155.0, 131: 156.0, 0: 157.0,                # Woodcote, National pit straight
    3: 158.0, 8: 160.5, 13: 161.0,                   # Copse, the crest, Maggotts (highest)
    18: 159.5, 24: 158.0,                            # Becketts, Chapel
    30: 156.0, 34: 153.0, 40: 150.5,                 # down the Hangar Straight to Stowe
    48: 150.0, 55: 149.5, 62: 150.5,                 # Vale (lowest), Club
}

# Named places (geojson vertex index) for the scenery and the race director.
LANDMARKS_AT = {
    "Abbey": 73.6,
    "Farm": 79,
    "Village": 87.5,
    "Loop": 93.5,
    "Aintree": 100,
    "WellingtonStart": 104,
    "WellingtonEnd": 108.5,
    "Brooklands": 111,
    "Luffield": 119,
    "Woodcote": 126.5,
    "NationalPitsStart": 129.5,
    "NationalPitsEnd": 133.5,
    "Copse": 3.5,
    "Maggotts": 13,
    "Becketts": 17.5,
    "Chapel": 23,
    "HangarStart": 27.5,
    "HangarEnd": 35.5,
    "Stowe": 40,
    "Vale": 54.5,
    "Club": 63,
    "ClubExit": 68.5,
    "PitEntry": 66.5,
    "PitExit": 76.0,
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
    s0 = to_arc(LANDMARKS_AT["Abbey"]) - START_BEFORE_ABBEY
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
        "            Id: \"silverstone-circuit\",\n"
        "            Name: \"Silverstone\",\n"
        f"            TrackWidth: {TRACK_WIDTH},\n"
        "            Biome: TrackBiome.Temperate,\n"
        "            TimeOfDay: TimeOfDay.Day,\n"
        "            PitForwardBias: null,\n"
        "            Points: new double[]\n"
        "            {\n" + "\n".join(rows) + "\n"
        "            }),\n"
    )
    src = open(DATA).read()
    pattern = r"        new RawTrack\(\n            Id: \"silverstone-circuit\".*?\}\),\n"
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
        "// Written by tools/silverstone/make_silverstone.py from the real Silverstone circuit. Do not edit by hand.",
        "// </auto-generated>",
        "namespace DemoRacing.Domain.Track;",
        "",
        "/// <summary>Height profile and named places of Silverstone (Grand Prix layout), as lap progress (start line = 0).</summary>",
        "public static class SilverstoneLandmarks",
        "{",
        "    /// <summary>Real lap length (m) of the traced centre line.</summary>",
        f"    public const double LapMetres = {total:.0f};",
        "",
        "    /// <summary>(progress, metres above sea level) keyframes of the racing line.</summary>",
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
