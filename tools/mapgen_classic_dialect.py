#!/usr/bin/env python3
"""Strip MAPGEN's Valve-220 texture axes so TrenchBroom and GtkRadiant can read the .map.

MAPGEN's .map: pts tex [ a b c s ] [ d e f s ] rot scaleU scaleV contents flags value
TB expects:         pts tex shifty shiftx rot scaleU scaleV contents flags value

The axis blocks are MAPGEN/q2tool-220 syntax; the classic dialect folds their scale values into the
scaleU/scaleV fields, which already sit right after the rotation. Output compiles via q2tool as
a classic map. Use mapgen_to_trenchbroom <map.map> [out.map].
"""
import re, sys

FACE = re.compile(r"^(.+?) (\S+) \[ ([^\]]+) \] \[ ([^\]]+) \] (.+)$")

src = sys.argv[1]
dest = sys.argv[2] if len(sys.argv) > 2 else src[:-4] + "_tb.map"
n = 0
with open(src, encoding="latin-1") as i, open(dest, "w", encoding="latin-1") as o:
    for line in i:
        m = FACE.match(line)
        if m:
            pts, tex, ua, va, tail = m.groups()
            rot, scv1, scv2, rest = tail.split(None, 3)  # rot scaleU scaleV, then contents flags value
            o.write(f"{pts} {tex} 0 0 {rot} {scv1} {scv2} {rest}\n")
            n += 1
        elif '"mapversion" "220"' in line:
            o.write(line.replace('"220"', '"200"'))
        elif line.strip() == "// Format: Valve":
            o.write("// Format: Quake\n")
        else:
            o.write(line)
print(f"converted {n} faces -> {dest}")
