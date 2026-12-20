#!/usr/bin/env bash
# Build the pinned q2tool (p7-p13 patched) on Linux and install into engine/.
set -euo pipefail
REPO="${1:-$HOME/mgwork/repo}"
DIST="${2:-$HOME/.local/share/mapgen-studio-dist}"
SRC="$REPO/deps/q2tools-220"
BUILD=/tmp/q2tools-build

[[ -f "$SRC/CMakeLists.txt" ]] || { echo "no $SRC - fetch q2tools-220 into deps/ first"; exit 1; }

for p in p7_reserved_entries p8_loadtga_ownership p9_link_plane_faces p10_script_double_free p11_reflectivity_from_pak p12_base_winding_precision p13_memory_files; do
    echo "== $p"
    python3 "$REPO/tools/mapgen_patch_${p}.py" "$SRC" --check || python3 "$REPO/tools/mapgen_patch_${p}.py" "$SRC"
done

cmake -G Ninja -DCMAKE_BUILD_TYPE=Release -S "$SRC" -B "$BUILD"
cmake --build "$BUILD"

install -m755 "$BUILD/q2tool" "$DIST/engine/q2tool"
install -m755 "$REPO/build/bin/pipeline" "$DIST/engine/pipeline"
ls -lh "$DIST/engine"