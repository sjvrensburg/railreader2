#!/bin/bash
# The cards use the website's fonts (docs/index.html loads Instrument Serif, Inter and IBM Plex Mono
# from Google Fonts). Headless Chrome needs them as files, so copy the OFL-licensed woff2 files and
# their licences out of the sister project's committed site/fonts into tools/demo/fonts/ (untracked).
set -eu
HERE=$(cd "$(dirname "$0")" && pwd)
SRC=${RR_DEMO_FONTS_SRC:-$HOME/Projects/rail-narrator/site/fonts}
[ -d "$SRC" ] || { echo "no fonts at $SRC — set RR_DEMO_FONTS_SRC to a folder with the woff2 files" >&2; exit 1; }
mkdir -p "$HERE/fonts"
cp "$SRC"/inter-var.woff2 "$SRC"/instrument-serif.woff2 "$SRC"/instrument-serif-italic.woff2 \
   "$SRC"/ibm-plex-mono-400.woff2 "$SRC"/OFL-*.txt "$HERE/fonts/"
ls "$HERE/fonts"
