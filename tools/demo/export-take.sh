#!/bin/bash
# Renders a take's OpenScreen project to MP4 with OpenScreen's own compositor (its cursor, background
# and zooms), in a private X11 session. A preview is the same with a smaller file:
#   tools/demo/export-take.sh tools/demo/out/rail-.../ [out.mp4]
set -u
[ -z "${RR_DEMO_INNER:-}" ] && RR_DEMO_INNER=1 exec dbus-run-session -- "$0" "$@"
T=$(realpath "$1"); OUT=${2:-$T/export.mp4}
export XDG_RUNTIME_DIR=${XDG_RUNTIME_DIR:-/run/user/$(id -u)} DISPLAY=:${RR_DEMO_EXPORT_DISPLAY:-78}
Xvfb "$DISPLAY" -screen 0 1920x1080x24 -nolisten tcp & X=$!
trap 'kill $X 2>/dev/null' EXIT
sleep 1.5
export XDG_CONFIG_HOME=$T/os/c XDG_CACHE_HOME=$T/os/s XDG_DATA_HOME=$T/os/d
timeout 300 "${OPENSCREEN:-/opt/Openscreen/openscreen}" export "$T/take.openscreen" -o "$OUT" \
  --quality "${RR_DEMO_QUALITY:-good}" ${RR_DEMO_EXPORT_ARGS:-} --json 2>&1 | grep -E '"done"|"error"' | cut -c1-240
