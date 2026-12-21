#!/usr/bin/env python3
"""Fill __TB_empty faces in a .map with the nearest real texture (per brush)."""
import re, sys
from math import dist

PATH = sys.argv[1]
FACE = re.compile(r'^\(([^)]+)\) \( ([^)]+) \) \( ([^)]+) \) (\S+) (.*)$')
ENT = re.compile(r'^\{$')

with open(PATH, encoding='latin-1') as f:
    text = f.read()

lines = text.splitlines()
faces = []  # (line_idx, texture, pts)
for i, line in enumerate(lines):
    m = FACE.match(line.strip())
    if not m: continue
    tex = m.group(4)
    pts_str = m.group(1)+'|'+m.group(2)+'|'+m.group(3)
    coords = []
    for p in pts_str.split('|'):
        x, y, z = map(float, p.strip().split())
        coords.append((x,y,z))
    faces.append((i, tex, coords, m.group(5)))

def center(c):
    return tuple(sum(a[i] for a in c)/len(c) for i in range(3))

empties = [f for f in faces if f[1] == '__TB_empty']
reals = [f for f in faces if f[1] != '__TB_empty']
if not empties or not reals:
    print(f"no fix needed ({len(empties)} empty of {len(faces)})")
    sys.exit(0)

# group empties by brush proximity: empty faces within 100u of each other share a nearest real texture
used = set()
for eidx, etex, epts, eres in empties:
    ec = center(epts)
    best, bd = None, 1e9
    for ridx, rtex, rpts, rres in reals:
        d = dist(ec, center(rpts))
        if d < bd:
            bd, best = d, rtex
    lines[eidx] = lines[eidx].replace('__TB_empty', best)
    print(f"line {eidx+1}: __TB_empty -> {best} (nearest {bd:.0f}u)")

with open(PATH, 'w', encoding='latin-1') as f:
    f.write('\n'.join(lines)+'\n')
print(f"filled {len(empties)} empty faces")
