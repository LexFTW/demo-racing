#!/usr/bin/env bash
# After changing a circuit's trazado in Blender: rebuilds the Generado collection (ground, asphalt, kerbs,
# walls, stands...) from the new line and exports everything. Decorado and any other collection are kept;
# hand changes inside Generado are lost, so move whatever you retouched there to Decorado first.
#   tools/blender/tracks/regenerar.sh austria-circuit
# BLENDER: Blender executable (default: blender). GODOT: Godot 4 .NET executable (default: godot).
set -euo pipefail
HERE="$(cd "$(dirname "$0")" && pwd)"
REPO="$(cd "$HERE/../../.." && pwd)"
BLENDER="${BLENDER:-blender}"
GODOT="${GODOT:-godot}"
id="$1"
tmp="$(mktemp -d)"
# 1. The new trazado goes to the game data, so the generators build along it.
"$BLENDER" -b "$HERE/$id.blend" -P "$HERE/track_blend.py" -- exportar "$id"
(cd "$REPO/tools/trackdata" && dotnet run -- gen "$HERE")
# 2. The game generates the circuit again (needs a window: the instanced scenery is read from the renderer).
(cd "$REPO" && dotnet build && "$GODOT" --path . -- --bake-track="$id" --bake-out="$tmp/$id.glb")
# 3. Generado is swapped for the new bake and the scenery exported again.
"$BLENDER" -b "$HERE/$id.blend" -P "$HERE/track_blend.py" -- regenerar "$id" "$tmp/$id.glb"
"$BLENDER" -b "$HERE/$id.blend" -P "$HERE/track_blend.py" -- exportar "$id"
rm -rf "$tmp"
echo "Listo: $id regenerado. Abre Godot para que importe el glb nuevo."
