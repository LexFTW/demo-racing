#!/usr/bin/env bash
# Plans the surroundings of a circuit again (decorar.py with ciudad.py), takes what stands on the paddock away, checks
# that no building runs into another (choques.py) and exports the scenery to the game.
#   tools/blender/tracks/barrios.sh madring-circuit        (or "todos")
# PYTHON: a Python with the bpy module (default: python3).
set -euo pipefail
HERE="$(cd "$(dirname "$0")" && pwd)"
ids=("$@")
[[ "${1:-}" == "todos" ]] && ids=($(cd "$HERE" && ls *.blend | sed 's/\.blend$//'))
for id in "${ids[@]}"; do
  "${PYTHON:-python3}" - "$HERE" "$id" <<'P'
import runpy, sys
here, track = sys.argv[1:3]
sys.path.insert(0, here)
sys.argv = ["decorar.py", "--", track]
import bpy, track_blend
save = track_blend.save
track_blend.save = lambda t: None
runpy.run_path(here + "/decorar.py", run_name="__main__")
track_blend.clear_paddock()
import choques
n, bad, road, on_track = choques.check()
print(f"[choques] {track}: {n} edificios, {len(bad)} choques, {len(road)} en la calzada, {len(on_track)} en la pista", bad[:5])
if bad or road or on_track:
    raise SystemExit(1)
save(track)
track_blend.export_scenery(track)
P
done
echo "Listo. Abre Godot (o godot --headless --import) para que importe los glb nuevos."
