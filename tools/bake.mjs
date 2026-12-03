// Bakes every circuit's raw centre line (scaled, direction/start applied, before padding)
// into a JSON file the C# TrackLibrary loads at runtime. Mirrors buildTrackFromSvgPath.ts
// and buildTrack.ts from the web demo, minus the DOM dependency.
import { readFileSync, writeFileSync } from "node:fs";
import { svgPathProperties } from "svg-path-properties";

// Usage: node tools/bake.mjs <web-demo>/src/entities/track/tracks   (then: node tools/gen.mjs)
const SRC = process.argv[2] ?? "../MotorsportManagerRaceSimulatorDemo/src/entities/track/tracks";
const SAMPLES = 720;

const svgTracks = [
  { file: "barcelonaTrackPath.ts", id: "barcelona-circuit", name: "Circuit de Barcelona-Catalunya", worldWidth: 1000, trackWidth: 44, reverse: false, offset: 0, pitForwardBias: -0.2, biome: "temperate", timeOfDay: "day" },
  { file: "bahrainTrackPath.ts", id: "bahrain-circuit", name: "Bahrain International Circuit", worldWidth: 1200, trackWidth: 50, reverse: true, offset: 605, biome: "desert", timeOfDay: "night" },
  { file: "madringTrackPath.ts", id: "madring-circuit", name: "Madring", worldWidth: 1200, trackWidth: 43, reverse: false, offset: 0, biome: "urban", timeOfDay: "night" },
  { file: "brasilTrackPath.ts", id: "brasil-circuit", name: "Brasil", worldWidth: 1450, trackWidth: 44, reverse: false, offset: 175, biome: "temperate", timeOfDay: "evening" },
  { file: "silverstoneTrackPath.ts", id: "silverstone-circuit", name: "Silverstone", worldWidth: 1100, trackWidth: 47, reverse: true, offset: 360, biome: "temperate", timeOfDay: "day" },
  { file: "spaTrackPath.ts", id: "spa-circuit", name: "Spa", worldWidth: 1100, trackWidth: 47, reverse: true, offset: 690, biome: "temperate", timeOfDay: "day" },
  { file: "austriaTrackPath.ts", id: "austria-circuit", name: "Austria", worldWidth: 1100, trackWidth: 50, reverse: true, offset: 440, biome: "temperate", timeOfDay: "day" },
];

const round = (v) => Math.round(v * 1000) / 1000;
const out = [];

for (const t of svgTracks) {
  const src = readFileSync(`${SRC}/${t.file}`, "utf8");
  const d = src.match(/_TRACK_PATH\s*=\s*"([^"]+)"/)[1];
  const vbWidth = Number(src.match(/_VIEWBOX\s*=\s*\{\s*width:\s*([\d.]+)/)[1]);
  const props = new svgPathProperties(d);
  const total = props.getTotalLength();
  const scale = t.worldWidth / vbWidth;
  let pts = [];
  for (let i = 0; i < SAMPLES; i++) {
    const u = t.reverse ? 1 - i / SAMPLES : i / SAMPLES;
    const p = props.getPointAtLength(u * total);
    pts.push([round(p.x * scale), round(p.y * scale)]);
  }
  if (t.offset) {
    const o = ((t.offset % SAMPLES) + SAMPLES) % SAMPLES;
    pts = pts.slice(o).concat(pts.slice(0, o));
  }
  const { file, reverse, offset, worldWidth, ...meta } = t;
  out.push({ ...meta, points: pts });
}

// Summit Circuit: Catmull-Rom spline through waypoints, resampled by arc length (buildTrack.ts).
{
  const wp = [[150,460],[520,460],[700,460],[820,400],[860,300],[820,200],[700,150],[560,170],[500,230],[540,290],[650,300],[700,230],[650,140],[480,100],[300,110],[180,160],[140,240],[190,300],[300,310],[340,380],[280,440]];
  const cr = (p0, p1, p2, p3, t) => {
    const t2 = t * t, t3 = t2 * t;
    return [0, 1].map((k) => 0.5 * (2 * p1[k] + (-p0[k] + p2[k]) * t + (2 * p0[k] - 5 * p1[k] + 4 * p2[k] - p3[k]) * t2 + (-p0[k] + 3 * p1[k] - 3 * p2[k] + p3[k]) * t3));
  };
  const n = wp.length, raw = [];
  for (let i = 0; i < n; i++) for (let s = 0; s < 40; s++) raw.push(cr(wp[(i - 1 + n) % n], wp[i], wp[(i + 1) % n], wp[(i + 2) % n], s / 40));
  const cum = [0];
  for (let i = 1; i < raw.length; i++) cum.push(cum[i - 1] + Math.hypot(raw[i][0] - raw[i - 1][0], raw[i][1] - raw[i - 1][1]));
  const totalLen = cum[cum.length - 1] + Math.hypot(raw[0][0] - raw[raw.length - 1][0], raw[0][1] - raw[raw.length - 1][1]);
  const pts = [];
  let ri = 0;
  for (let s = 0; s < SAMPLES; s++) {
    const target = (s / SAMPLES) * totalLen;
    while (ri < cum.length - 1 && cum[ri + 1] < target) ri++;
    const a = raw[ri], b = raw[Math.min(ri + 1, raw.length - 1)];
    const segLen = (cum[Math.min(ri + 1, cum.length - 1)] - cum[ri]) || 1;
    const tt = Math.min(1, Math.max(0, (target - cum[ri]) / segLen));
    pts.push([round(a[0] + (b[0] - a[0]) * tt), round(a[1] + (b[1] - a[1]) * tt)]);
  }
  out.push({ id: "summit-circuit", name: "Summit Circuit", trackWidth: 26, biome: "temperate", timeOfDay: "day", points: pts });
}

writeFileSync(new URL("./tracks.json", import.meta.url), JSON.stringify(out));
for (const t of out) {
  const xs = t.points.map((p) => p[0]), ys = t.points.map((p) => p[1]);
  console.log(t.id, t.points.length, "bbox", Math.round(Math.max(...xs) - Math.min(...xs)), "x", Math.round(Math.max(...ys) - Math.min(...ys)));
}
