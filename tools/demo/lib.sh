# Input helpers for take scripts. Sourced by run-take.sh inside the take's X11 session.
# Every action is logged to $TAKE_DIR/input.jsonl with seconds since the recorder reported
# "Recording started" (t0), so the log lines up with the video to within about 0.1 s.


t() { echo "$(now) - $T0" | bc -l | sed 's/^\./0./;s/^-\./-0./' | cut -c1-8; }
jlog() { printf '{"t":%s,%s}\n' "$(t)" "$1" >> "$TAKE_DIR/input.jsonl"; }

PX=960; PY=540
xdotool mousemove $PX $PY

pause() { sleep "$1"; }
step()  { jlog "\"ev\":\"step\",\"name\":\"$1\""; }

# ptr_to X Y [ms]: ease-in-out move, so the editable cursor looks like a hand, not a teleport.
ptr_to() {
  local x1=$1 y1=$2 ms=${3:-700} n i s x y
  n=$(( ms / 30 )); [ $n -lt 2 ] && n=2
  for i in $(seq 1 $n); do
    s=$(( (i*1000/n) )); s=$(( s*s*(3000-2*s)/1000000 ))
    x=$(( PX + (x1-PX)*s/1000 )); y=$(( PY + (y1-PY)*s/1000 ))
    xdotool mousemove $x $y; sleep 0.03
  done
  PX=$x1; PY=$y1; xdotool mousemove $PX $PY
  jlog "\"ev\":\"move\",\"x\":$PX,\"y\":$PY"
}
click()  { xdotool click 1; jlog "\"ev\":\"click\",\"x\":$PX,\"y\":$PY,\"button\":1"; }
# click_at X Y: move there, settle, click.
click_at() { ptr_to "$1" "$2" "${3:-700}"; pause 0.35; click; }
wheel()  { # wheel down|up COUNT
  local b=5; [ "$1" = up ] && b=4
  for i in $(seq 1 $2); do xdotool click $b; sleep 0.12; done
  jlog "\"ev\":\"wheel\",\"dir\":\"$1\",\"count\":$2"
}
# zoom_wheel up|down COUNT [MS]: one smooth zoom of COUNT wheel notches over about MS (default 1600).
# Plain `wheel` spaces notches ~220 ms apart (xdotool's start-up per click), longer than Core's 180 ms
# zoom tween, so the zoom moves in visible pulses. xwheel.py sends them through XTest from one process
# with an ease-in-out spacing (~70 ms mid-zoom, ~110 ms at the ends), so the tweens chain into one continuous zoom.
zoom_wheel() {
  python3 -I "$HERE/xwheel.py" "$1" "$2" "${3:-1600}"
  jlog "\"ev\":\"wheel\",\"dir\":\"$1\",\"count\":$2,\"ms\":${3:-1600}"
}
# drag X1 Y1 X2 Y2 [MS]: move to X1 Y1, press, glide to X2 Y2 over MS (default 900), release. A
# highlight drag in annotation mode, at a reader's pace.
drag() {
  ptr_to "$1" "$2" 600; pause 0.25
  xdotool mousedown 1; jlog "\"ev\":\"down\",\"x\":$PX,\"y\":$PY,\"button\":1"
  ptr_to "$3" "$4" "${5:-900}"; pause 0.15
  xdotool mouseup 1;   jlog "\"ev\":\"up\",\"x\":$PX,\"y\":$PY,\"button\":1"
}
dblclick() { xdotool click --repeat 2 --delay 90 1; jlog "\"ev\":\"dblclick\",\"x\":$PX,\"y\":$PY"; }
key()    { xdotool key "$1"; jlog "\"ev\":\"key\",\"key\":\"$1\""; }
# hold KEYSYM MS: press and hold, then release — RailReader2's hold-to-scroll along a rail line.
hold()   { xdotool keydown "$1"; sleep "$(echo "$2 / 1000" | bc -l)"; xdotool keyup "$1"
           jlog "\"ev\":\"hold\",\"key\":\"$1\",\"ms\":$2"; }
typing() { xdotool key --clearmodifiers shift; xdotool type --delay 90 "$1"; jlog "\"ev\":\"type\",\"chars\":${#1}"; }
shot()   { import -window root "$TAKE_DIR/$1.png"; jlog "\"ev\":\"shot\",\"file\":\"$1.png\""; }
