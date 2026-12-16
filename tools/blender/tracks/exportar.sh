#!/usr/bin/env bash
# Exports a circuit from its .blend to the game: the scenery (assets/tracks/baked/<id>.glb) and the trazado
# (src/Domain/Track/TrackData.Blender.Generated.cs, for the simulator, the AI and the cameras).
#   tools/blender/tracks/exportar.sh austria-circuit        (or "todos" for every .blend)
# BLENDER: path to the Blender executable (default: blender).
set -euo pipefail
HERE="$(cd "$(dirname "$0")" && pwd)"
BLENDER="${BLENDER:-blender}"
ids=("$@")
[[ "${1:-}" == "todos" ]] && ids=($(cd "$HERE" && ls *.blend | sed 's/\.blend$//'))
for id in "${ids[@]}"; do
  "$BLENDER" -b "$HERE/$id.blend" -P "$HERE/track_blend.py" -- exportar "$id"
done
(cd "$HERE/../../trackdata" && dotnet run -- gen "$HERE")
echo "Listo. Abre Godot (o godot --headless --import) para que importe los glb nuevos."
