#!/bin/bash
# Records one demo take of RailReader2 with OpenScreen, in a private X11 session.
#
#   tools/demo/run-take.sh tools/demo/scripts/rail.sh path/to/document.pdf [--shot-only]
#
# A take is a folder tools/demo/out/<script>-<time>/ holding: the OpenScreen recording (video and
# cursor track; the app is silent, so no audio), input.jsonl (every pointer move, click, key, wheel
# and named step, in seconds from the recording's start), session.log (the app's own log, with
# RR_FRAME_TIMING frame lines) and manifest.json. Nothing outside the repository is written, and the
# reader's own profile is never used: the app runs with HOME pointed into the take folder, because
# Core's AppConfig.ConfigDir is $HOME/.config/railreader2 (it does not read XDG_CONFIG_HOME).
#
# Needs: Xvfb, openbox, xdotool, ImageMagick (import), bc, OpenScreen
# (/opt/Openscreen/openscreen or OPENSCREEN), the AppImage (RAILREADER2, default
# ~/.local/bin/railreader2-linux-x86_64.AppImage).
set -u
HERE=$(cd "$(dirname "$0")" && pwd)
SCRIPT=$(realpath "$1"); PDF=$(realpath "$2"); MODE=${3:-record}

if [ -z "${RR_DEMO_INNER:-}" ]; then
  # A bus of its own: no portal on it can open a picker on the reader's desktop.
  RR_DEMO_INNER=1 exec dbus-run-session -- "$0" "$@"
fi

export XDG_RUNTIME_DIR=${XDG_RUNTIME_DIR:-/run/user/$(id -u)}
OPENSCREEN=${OPENSCREEN:-/opt/Openscreen/openscreen}
RAILREADER2=${RAILREADER2:-$HOME/.local/bin/railreader2-linux-x86_64.AppImage}
D=${RR_DEMO_DISPLAY:-77}; export DISPLAY=:$D
NAME=$(basename "$SCRIPT" .sh)
export TAKE_DIR=$HERE/out/$NAME-$(date +%Y%m%d-%H%M%S)
# One cache for every take (shader caches and the like), so a take after a warm-up starts sooner.
CACHE=${RR_DEMO_CACHE:-$HERE/cache}
mkdir -p "$TAKE_DIR"/{rr/home,os/c,os/s,os/d,docs} "$CACHE"
: > "$TAKE_DIR/input.jsonl"
PIDS=""
now() { date +%s.%N; }
cleanup() {
  # Find the app by this take's folder (never by name: the reader may run their own copy).
  pkill -TERM -f -- "$TAKE_DIR/docs/" 2>/dev/null; sleep 2; pkill -KILL -f -- "$TAKE_DIR/docs/" 2>/dev/null
  for p in $PIDS; do kill "$p" 2>/dev/null; done
}
trap cleanup EXIT

# shellcheck disable=SC1090
. "$SCRIPT"        # defines DURATION and take()

Xvfb :$D -screen 0 1920x1080x24 -nolisten tcp & PIDS="$PIDS $!"; sleep 1.5
openbox --config-file "$HERE/openbox-rc.xml" & PIDS="$PIDS $!"; sleep 1

cp "$PDF" "$TAKE_DIR/docs/"; DOC=$TAKE_DIR/docs/$(basename "$PDF")
# The app's profile for the take: a HOME of its own (ConfigDir hangs off it), with the settings the
# take needs written beforehand. RR_DEMO_SETTINGS adds fields: RR_DEMO_SETTINGS='"motion_blur": false'.
# The author name is seeded so the annotation take never meets the name question; updates are off so
# no first-run prompt appears. The AppImage bundles the layout model ($APPDIR/models).
CFG="$TAKE_DIR/rr/home/.config/railreader2"; mkdir -p "$CFG"
cat > "$CFG/config.json" <<JSON
{"ui_font_scale": ${RR_DEMO_UI_SCALE:-1.33}, "dark_mode": ${RR_DEMO_DARK:-true},
 "rail_reading_line_fraction": ${RR_DEMO_LINE_FRACTION:-0.33},
 "annotation_author": "${RR_DEMO_AUTHOR:-Stefan}", "render_quality": ${RR_DEMO_RENDER_QUALITY:-2}${RR_DEMO_SETTINGS:+, $RR_DEMO_SETTINGS}}
JSON
rr_env() { env HOME="$TAKE_DIR/rr/home" XDG_CACHE_HOME="$CACHE" RR_DISABLE_UPDATES=1 RR_FRAME_TIMING=1 "$@"; }

setsid bash -c "exec env HOME='$TAKE_DIR/rr/home' XDG_CACHE_HOME='$CACHE' RR_DISABLE_UPDATES=1 RR_FRAME_TIMING=1 '$RAILREADER2' '$DOC'" > "$TAKE_DIR/rn.log" 2>&1 &
for _ in $(seq 1 60); do xdotool search --name "railreader2" >/dev/null 2>&1 && break; sleep 0.5; done
sleep "${LOAD_WAIT:-8}"
xdotool mousemove 960 540

if [ "$MODE" = --shot-only ]; then import -window root "$TAKE_DIR/calibrate.png"; echo "$TAKE_DIR/calibrate.png"; exit 0; fi

( export XDG_CONFIG_HOME="$TAKE_DIR/os/c" XDG_CACHE_HOME="$TAKE_DIR/os/s" XDG_DATA_HOME="$TAKE_DIR/os/d"
  timeout $((DURATION+60)) "$OPENSCREEN" record --duration "$DURATION" --project "$TAKE_DIR/take.openscreen" --json > "$TAKE_DIR/rec.out" 2>&1 ) &
REC=$!
until grep -q "Recording started" "$TAKE_DIR/rec.out" 2>/dev/null; do sleep 0.05; done
T0=$(now); WALL0=$(date -u +%FT%T.%NZ)
echo "$T0" > "$TAKE_DIR/t0.txt"
. "$HERE/lib.sh"
take
wait $REC
cp "$TAKE_DIR"/os/c/openscreen/recordings/* "$TAKE_DIR/" 2>/dev/null
# OpenScreen draws its cursor several times the system size by default; 1.1 is about the size of an
# ordinary pointer. RR_DEMO_CURSOR_SIZE changes it, and so can the editor afterwards.
python3 -I -c "
import json,sys
p=sys.argv[1]; d=json.load(open(p)); d['editor']['cursorSize']=float(sys.argv[2])
json.dump(d,open(p,'w'),indent=1)" "$TAKE_DIR/take.openscreen" "${RR_DEMO_CURSOR_SIZE:-1.1}"
cp "$CFG/session.log" "$TAKE_DIR/" 2>/dev/null
cat > "$TAKE_DIR/manifest.json" <<JSON
{"script":"$NAME","document":"$(basename "$PDF")","duration_s":$DURATION,"display":"1920x1080",
 "t0_unix":$T0,"t0_utc":"$WALL0","recorder":"openscreen-$(rpm -q --qf %{VERSION} openscreen 2>/dev/null)",
 "note":"input.jsonl 't' is seconds after the recorder logged 'Recording started'; expect up to ~0.1 s skew to the first video frame"}
JSON
echo "take: $TAKE_DIR"
