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

writeFileSync(new URL("./tracks.json", import.meta.url), JSON.stringify(out));
for (const t of out) {
  const xs = t.points.map((p) => p[0]), ys = t.points.map((p) => p[1]);
  console.log(t.id, t.points.length, "bbox", Math.round(Math.max(...xs) - Math.min(...xs)), "x", Math.round(Math.max(...ys) - Math.min(...ys)));
}
