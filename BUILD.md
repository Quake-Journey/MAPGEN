# Building MAPGEN from source

## The generator (`pipeline.exe`)

MinGW-w64 GCC (C17) and zlib. From the repository's root:

```
python -c "import sys; sys.path.insert(0, 'tools'); from pathlib import Path; from check_mapgen_pipeline import build; print(build(Path('build')))"
```

`tools/check_mapgen_pipeline.py` lists the sources (`SOURCES`) and the flags.

On Linux the check script does not run (its donor and pinned-compiler paths are
Windows paths), but the same sources build with the same flags plus the two the
host needs - `_GNU_SOURCE` for the crash record's `backtrace`/`dladdr`, and
`_DEFAULT_SOURCE` for `off_t` and `strnlen` under strict C17 - and `-ldl`:

```
gcc -std=c17 -O2 -Wall -Wextra -D_GNU_SOURCE -D_DEFAULT_SOURCE \
    -DUSE_LITTLE_ENDIAN=1 -DUSE_CLIENT=0 -DUSE_SERVER=0 -DUSE_NEW_GAME_API=0 \
    -Iinc -Isrc/mapgen \
    $(sed -n '37,83p' tools/check_mapgen_pipeline.py | grep -o '"[^"]*\.c"' | tr -d '"') \
    -o build/bin/pipeline -lm -lz -ldl
```

The driver compiles through `sh` here rather than `cmd.exe`, so its quote
pairs are ordinary `sh` quoting; every other source was already portable.

## The map compiler (`q2tool.exe`)

The generator compiles maps with a pinned, patched build of q2tools-220 (GPL-2.0): `tools/build_pinned_compiler.py`
with the patches `tools/mapgen_patch_*.py`; `tools/mapgen_pinned_compiler.py` names the qualified build.

## MAPGEN Studio

.NET 10 SDK:

```
dotnet publish tools/mapgen_studio/MapgenStudio/MapgenStudio.csproj -c Release -r win-x64 --self-contained true -o out
```

Put `engine/pipeline.exe` and `engine/q2tool.exe` beside `MapgenStudio.exe`, and the `tools/` scripts the map checks
use in `tools/` beside it.

## The guide

`tools/check_mapgen_studio_guide.py --shots` retakes the screenshots from the current build;
`tools/mapgen_studio_guide_docx.py` and `tools/mapgen_studio_guide_html.py` make the DOCX and HTML.
