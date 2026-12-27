#!/usr/bin/env python3
"""Bakes the Qiddiya Speed Park Track into src/Domain/Track/TrackData.Generated.cs and writes the landmark table
src/Domain/Track/QiddiyaLandmarks.cs.

Source: sa-2028.geojson, the Grand Prix loop as mapped in OpenStreetMap from the works
((c) OpenStreetMap contributors, ODbL 1.0). 7.2 km, anticlockwise. The circuit is still being built: the layout, its
length and its numbering can change. Ground heights: SRTM 30 m (NASA, public domain), taken before the works and
smoothed. The Blade's height is the published one (Turn 1 is 70 m up).

Unlike the other circuits the places are given in metres along the trace (from the first vertex), which is how they
were read off the map.

Run from the repo root:  python3 tools/qiddiya/make_qiddiya.py
"""
import json
import math
import os
import re

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, "..", ".."))
GEOJSON = os.path.join(HERE, "sa-2028.geojson")
DATA = os.path.join(ROOT, "src", "Domain", "Track", "TrackData.Generated.cs")
LANDMARKS = os.path.join(ROOT, "src", "Domain", "Track", "QiddiyaLandmarks.cs")

SAMPLES = 720
MARGIN = 120
UNITS_PER_METRE = float(os.environ.get("UPM", 1.3))   # same proportion as the other circuits
TRACK_WIDTH = int(os.environ.get("TW", 46))   # ~12 m
START = 2150.0   # m along the trace: the whole grid fits on the straight behind it

# Ground height (m above sea level) every 1 % of the lap from the first vertex (SRTM).
SRTM = [690, 697, 702, 695, 697, 697, 695, 697, 695, 699, 698, 697, 695, 693, 692, 693, 693, 692, 690, 692, 692, 692, 691, 691, 687,
        688, 686, 687, 684, 683, 685, 683, 680, 682, 680, 679, 676, 679, 678, 679, 680, 677, 677, 675, 679, 682, 679, 681, 682, 682,
        685, 687, 685, 687, 690, 689, 689, 691, 690, 693, 696, 700, 700, 703, 701, 699, 702, 707, 702, 699, 699, 699, 701, 706, 705,
        705, 705, 710, 707, 710, 705, 707, 704, 703, 702, 704, 705, 703, 704, 702, 698, 697, 700, 698, 700, 697, 697, 696, 696, 691]
LOW = 677.0

# The Blade: the same climb and descent either side of the hairpin at the top, as (m from its apex, m above the ground
# beneath): its two arms meet at the same height all along, so they share one deck near the tip.
BLADE_APEX = 2762.0
BLADE_HEIGHT, BLADE_LENGTH, BLADE_EASE = 70.0, 430.0, 120.0


def blade_arm(d):
    """Metres above the ground, d metres from the apex: an even slope, eased over the first and last 120 m."""
    slope = BLADE_HEIGHT / (BLADE_LENGTH - BLADE_EASE)
    if d < BLADE_EASE: return BLADE_HEIGHT - slope * d * d / (2 * BLADE_EASE)
    if d > BLADE_LENGTH - BLADE_EASE: return slope * max(0.0, BLADE_LENGTH - d) ** 2 / (2 * BLADE_EASE)
    return BLADE_HEIGHT - slope * (d - BLADE_EASE / 2)


BLADE_DECK = (BLADE_APEX - 367, BLADE_APEX + 367)   # where it stands on pillars; before and after it is a ramp

# The 21 corners (apexes) and what else the game needs to know, in m along the trace.
LANDMARKS_AT = {
    "T1": 2762, "T1Exit": 2835, "T2": 3553, "T3": 3868, "T3Exit": 3935, "T4": 4398, "T5": 4583, "T6": 4643, "T7": 4889, "T8": 4934,
    "T8Exit": 5060, "BackStraightEnd": 5670, "T9": 5714, "T10": 5794, "T11": 6220, "T12": 6405, "T13": 6525, "T14": 6745,
    "T15": 6845, "T16": 7011, "T17": 7111, "T18": 275, "T18Exit": 400, "ParkStraightEnd": 1090, "T19": 1211, "T20": 1331,
    "T21": 1576, "LastCornerExit": 1640, "PitEntry": 1628, "PitExit": 2388,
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


def ground(u):
    """Smoothed ground height at lap fraction u from the first vertex (gaussian, ~150 m)."""
    n = len(SRTM)
    tot = w = 0.0
    for i, h in enumerate(SRTM):
        d = (u * n - i + n / 2) % n - n / 2
        g = math.exp(-d * d / (2 * 2.2**2))
        tot += g * h
        w += g
    return tot / w - LOW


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
    # Places are in metres along the raw trace: scaled onto the (slightly longer) spline.
    def to_arc(metres):
        return metres / rtotal * total
    s0 = to_arc(START)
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
        "            Id: \"qiddiya-circuit\",\n"
        "            Name: \"Qiddiya\",\n"
        f"            TrackWidth: {TRACK_WIDTH},\n"
        "            Biome: TrackBiome.Desert,\n"
        "            TimeOfDay: TimeOfDay.Night,\n"
        "            PitForwardBias: null,\n"
        "            Points: new double[]\n"
        "            {\n" + "\n".join(rows) + "\n"
        "            }),\n"
    )
    src = open(DATA).read()
    pattern = r"        new RawTrack\(\n            Id: \"qiddiya-circuit\".*?\}\),\n"
    if re.search(pattern, src, flags=re.S):
        src = re.sub(pattern, lambda _: entry, src, count=1, flags=re.S)
    else:
        idx = src.rindex("    };\n}")
        src = src[:idx] + entry + src[idx:]
    open(DATA, "w").write(src)

    lap_at = [START + rtotal * k / 72 for k in range(72)]
    # The hill of the lap every 100 m, and the Blade every 20.
    metres = sorted({round(m % rtotal, 1) for m in lap_at if abs(m % rtotal - BLADE_APEX) > BLADE_LENGTH + 20} | {float(m) for m in range(int(BLADE_APEX - BLADE_LENGTH), int(BLADE_APEX + BLADE_LENGTH) + 1, 20)})
    keys = sorted((progress(m), ground(m / rtotal) + blade_arm(abs(m - BLADE_APEX))) for m in metres)
    lm = sorted((progress(i), name) for name, i in LANDMARKS_AT.items())
    out = [
        "// <auto-generated>",
        "// Written by tools/qiddiya/make_qiddiya.py from the Qiddiya Speed Park Track. Do not edit by hand.",
        "// </auto-generated>",
        "namespace DemoRacing.Domain.Track;",
        "",
        "/// <summary>Height profile and named places of the Qiddiya Speed Park Track, as lap progress (start line = 0).</summary>",
        "public static class QiddiyaLandmarks",
        "{",
        "    /// <summary>Real lap length (m) of the traced centre line.</summary>",
        f"    public const double LapMetres = {total:.0f};",
        "",
        "    /// <summary>(progress, metres above the lowest point) keyframes of the racing line, the Blade included.</summary>",
        "    public static readonly (double P, double H)[] Heights =",
        "    {",
    ]
    out += [f"        ({p:.4f}, {h:.1f})," for p, h in keys]
    out += ["    };", "", "    /// <summary>Where the Blade stands on its pillars, clear of the ground.</summary>",
            f"    public const double BladeStart = {progress(BLADE_DECK[0]):.4f};", f"    public const double BladeEnd = {progress(BLADE_DECK[1]):.4f};",
            "    /// <summary>Where it leaves the ground's own profile, before and after the deck.</summary>",
            f"    public const double RampStart = {progress(BLADE_APEX - BLADE_LENGTH):.4f};", f"    public const double RampEnd = {progress(BLADE_APEX + BLADE_LENGTH):.4f};", ""]
    out += [f"    public const double {name} = {p:.4f};" for p, name in lm]
    out.append("}")
    open(LANDMARKS, "w").write("\n".join(out) + "\n")
    print("written", DATA, LANDMARKS)


if __name__ == "__main__":
    main()
