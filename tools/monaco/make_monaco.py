#!/usr/bin/env python3
"""Bakes the Circuit de Monaco into src/Domain/Track/TrackData.Generated.cs and writes the landmark
progress table src/Domain/Track/MonacoLandmarks.cs.

Source: mc-1929.geojson from github.com/bacinger/f1-circuits (MIT licence), the real centre line of the
current 3.337 km layout traced from OpenStreetMap. Heights are the real profile (harbour ~2 m, Casino
~46 m above sea level, ~44 m of climb from the harbour to Casino Square).

Run from the repo root:  python3 tools/monaco/make_monaco.py
"""
import json
import math
import os
import re

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, "..", ".."))
GEOJSON = os.path.join(HERE, "mc-1929.geojson")
DATA = os.path.join(ROOT, "src", "Domain", "Track", "TrackData.Generated.cs")
LANDMARKS = os.path.join(ROOT, "src", "Domain", "Track", "MonacoLandmarks.cs")

SAMPLES = 720
UNITS_PER_METRE = float(os.environ.get("UPM", 2.2))   # bigger than the other circuits so the Mirabeau-hairpin legs (~30 m apart) stay apart
TRACK_WIDTH = int(os.environ.get("TW", 28))  # narrow streets (Barcelona is 44)
START_INDEX = 121.0     # geojson vertex of the start/finish line on Boulevard Albert 1er
MARGIN = 120            # canvas padding around the layout

# Real heights (m above sea level) at geojson vertices; interpolated along the lap.
HEIGHTS = {
    112: 4.0, 120: 5.0, 128: 6.0,                # Anthony Noghes, start line, Sainte Devote
    135: 14.0, 140: 26.0, 145: 36.0,             # Beau Rivage climb
    150: 42.0, 155: 45.0, 0: 46.0, 5: 44.0,      # Massenet, Casino Square (highest)
    10: 38.0, 20: 33.0, 25: 30.0, 30: 26.0,      # Mirabeau Haute, Grand Hotel hairpin
    35: 18.0, 40: 10.0,                          # Mirabeau Bas, Portier
    45: 9.0, 50: 8.0, 55: 5.0, 60: 4.0,          # tunnel, Nouvelle Chicane
    65: 3.0, 70: 2.5, 80: 2.0, 90: 2.0,          # Tabac, swimming pool (lowest)
    100: 2.5, 105: 3.0, 110: 3.5,                # Rascasse
}

# Landmarks (geojson vertex index) for the scenery builder.
LANDMARKS_AT = {
    "SainteDevote": 129,
    "BeauRivage": 140,
    "Massenet": 152,
    "Casino": 1,
    "MirabeauHaute": 11,
    "Hairpin": 26,
    "MirabeauBas": 34,
    "Portier": 39,
    "TunnelStart": 41.5,
    "TunnelEnd": 52.0,
    "Chicane": 57,
    "Tabac": 64,
    "PoolEntry": 70,
    "PoolExit": 88,
    "Rascasse": 102,
    "AnthonyNoghes": 110,
    "HarbourStart": 53,   # outside of the circuit is harbour / sea from here...
    "HarbourEnd": 101,    # ...to here
    "SeaStart": 39.5,     # the tunnel runs along the shore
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


def open_hairpin(pts, apex=21, first=6, last=37, legs=(11, 31), spread=9.0):
    """Moves the two legs of the Mirabeau - Grand Hotel hairpin apart.

    In reality they are two adjacent roads ~12 m apart (centre to centre) with a wall between; the game's
    road is wider than the real one relative to the cars, so drawn at that spacing the legs would overlap.
    Each leg moves sideways by up to `spread` metres (the apex stays put; the shift fades out towards
    Casino and Portier), which keeps the shape of the hairpin and of both Mirabeau corners.
    """
    ax, ay = pts[apex]
    mx = (pts[legs[0]][0] + pts[legs[1]][0]) / 2
    my = (pts[legs[0]][1] + pts[legs[1]][1]) / 2
    ux, uy = mx - ax, my - ay
    norm = math.hypot(ux, uy)
    ux, uy = ux / norm, uy / norm
    wx, wy = -uy, ux
    # Which side the incoming leg is on.
    side_in = math.copysign(1, (pts[legs[0]][0] - ax) * wx + (pts[legs[0]][1] - ay) * wy)
    out = list(pts)
    for i in range(first, last + 1):
        towards = max(-1.0, min(1.0, (i - apex) / 3.0))          # -1 incoming leg, +1 outgoing, 0 at apex
        if i <= legs[0]:
            fade = (i - first) / (legs[0] - first)
        elif i >= legs[1]:
            fade = (last - i) / (last - legs[1])
        else:
            fade = 1.0
        fade = 0.5 - 0.5 * math.cos(math.pi * max(0.0, min(1.0, fade)))
        d = side_in * (-towards) * spread * fade
        out[i] = (pts[i][0] + wx * d, pts[i][1] + wy * d)
    return out


def cumulative(pts):
    cum = [0.0]
    for i in range(1, len(pts)):
        cum.append(cum[-1] + math.dist(pts[i], pts[i - 1]))
    total = cum[-1] + math.dist(pts[-1], pts[0])
    return cum, total


def arc_of(index, cum, pts, total):
    """Arc length (m) of a fractional vertex index."""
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


def main():
    pts = open_hairpin(load())
    cum, total = cumulative(pts)
    s0 = arc_of(START_INDEX, cum, pts, total)
    print(f"lap {total:.0f} m, start at {s0:.0f} m")

    samples = []
    for k in range(SAMPLES):
        x, y = point_at(s0 + total * k / SAMPLES, cum, pts, total)
        samples.append((x * UNITS_PER_METRE, y * UNITS_PER_METRE))
    minx = min(p[0] for p in samples)
    miny = min(p[1] for p in samples)
    samples = [(p[0] - minx + MARGIN, p[1] - miny + MARGIN) for p in samples]

    def progress(index):
        return ((arc_of(index, cum, pts, total) - s0) % total) / total

    # Points block.
    rows = []
    flat = [f"{v:.3f}".rstrip("0").rstrip(".") for p in samples for v in p]
    for i in range(0, len(flat), 16):
        rows.append("                " + ", ".join(flat[i:i + 16]) + ",")
    entry = (
        "        new RawTrack(\n"
        "            Id: \"monaco-circuit\",\n"
        "            Name: \"Circuit de Monaco\",\n"
        f"            TrackWidth: {TRACK_WIDTH},\n"
        "            Biome: TrackBiome.Urban,\n"
        "            TimeOfDay: TimeOfDay.Day,\n"
        "            PitForwardBias: null,\n"
        "            Points: new double[]\n"
        "            {\n" + "\n".join(rows) + "\n"
        "            }),\n"
    )
    src = open(DATA).read()
    src = re.sub(r"        new RawTrack\(\n            Id: \"monaco-circuit\".*?\}\),\n", "", src, flags=re.S)
    marker = "    };\n}"
    idx = src.rindex(marker)
    src = src[:idx] + entry + src[idx:]
    open(DATA, "w").write(src)

    # Heights and landmarks.
    keys = sorted((progress(i), h) for i, h in HEIGHTS.items())
    lm = sorted((progress(i), name) for name, i in LANDMARKS_AT.items())
    out = [
        "// <auto-generated>",
        "// Written by tools/monaco/make_monaco.py from the real Circuit de Monaco. Do not edit by hand.",
        "// </auto-generated>",
        "namespace DemoRacing.Domain.Track;",
        "",
        "/// <summary>Real height profile and named places of the Circuit de Monaco, as lap progress (start line = 0).</summary>",
        "public static class MonacoLandmarks",
        "{",
        "    /// <summary>(progress, metres above sea level) keyframes of the racing line.</summary>",
        "    public static readonly (double P, double H)[] Heights =",
        "    {",
    ]
    for p, h in keys:
        out.append(f"        ({p:.4f}, {h:.1f}),")
    out.append("    };")
    out.append("")
    for p, name in lm:
        out.append(f"    public const double {name} = {p:.4f};")
    out.append("}")
    open(LANDMARKS, "w").write("\n".join(out) + "\n")
    print("written", DATA, LANDMARKS)


if __name__ == "__main__":
    main()
