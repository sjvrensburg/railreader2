# Demo takes

Records RailReader2 with [OpenScreen](https://github.com/getopenscreen/openscreen) in a private X11
session, so a take can be made unattended and repeated. The design and the films' plan:
`docs/demo-videos.md`.

```bash
tools/demo/fetch-paper.sh                                        # the paper, once (untracked)
tools/demo/run-take.sh tools/demo/scripts/rail.sh tools/demo/docs/attention-is-all-you-need.pdf
tools/demo/run-take.sh tools/demo/scripts/rail.sh paper.pdf --shot-only   # a picture, to find coordinates
```

`tools/demo/export-take.sh <take dir> [out.mp4]` renders a take with OpenScreen's cursor, background
and zooms. `RR_DEMO_QUALITY=medium` (720p) gives a smaller file for a preview.

Needs `Xvfb`, `openbox`, `xdotool`, ImageMagick (`import`), `bc`, OpenScreen 2.4 and the RailReader2
AppImage (`RAILREADER2`, `OPENSCREEN` override the paths). The AppImage bundles the layout model, so
there is no models setup; the edit phase additionally needs the ZONOS3-Mini speech server,
whisper.cpp, headless Chrome, ffmpeg and `tools/demo/setup-fonts.sh` (fonts from the sister project).

## What a take is

`tools/demo/out/<script>-<time>/` (not tracked):

| File | What it holds |
|---|---|
| `recording-*.mp4` | 1920×1080, 60 fps, silent (the app makes no sound) |
| `recording-*.mp4.cursor.json` | OpenScreen's pointer and click samples; the editor's cursor styling and auto-zoom read it |
| `take.openscreen` | OpenScreen project that references the recording |
| `input.jsonl` | every move, click, wheel, key, hold and named `step`, in seconds after the recorder said "Recording started" |
| `session.log` | the app's own log (`RR_FRAME_TIMING=1` frame lines), from the take's own profile |
| `manifest.json` | script, document, duration, start time (UTC and Unix) |

`input.jsonl` and the video can be about 0.1 s apart. Line them up on a click if frame accuracy
matters.

## How it is kept apart from the real desktop

- The session runs under its own `dbus-run-session`, so no portal can open a picker on your screen.
- **The app runs with `HOME` pointed into the take folder** (`rr/home`): Core's `ConfigDir` is
  `$HOME/.config/railreader2` and ignores `XDG_CONFIG_HOME`, so this is what isolates config,
  annotations, portals, the library index and logs. OpenScreen uses throwaway XDG profiles inside
  the take folder. Neither your settings nor your recordings are read or written.
- `RR_DISABLE_UPDATES=1` keeps the update prompt and checks away; the seeded `config.json` sets the
  take's look (dark, UI scale 1.33, reading line at 0.33) and the annotation author name.
- Cleanup finds the application by the take's own folder, never by name: the reader may be running
  their own copy.

## Writing a script

A script sets `DURATION` (seconds, fixed up front: OpenScreen's CLI records for a set time) and
defines `take()`, using `pause`, `step NAME`, `ptr_to X Y [ms]`, `click_at X Y`, `click`,
`wheel down|up N`, `key KEYSYM`, `hold KEYSYM MS`, `typing TEXT` and `shot NAME` (`lib.sh`). Key
names are X keysyms (`Control_L+e`, not `ctrl+e`). Plain wheel zooms (single-page mode); past
`rail_zoom_threshold` (3×) the rail engages. Zoom is a parameter (`ZOOM_NOTCHES`): the right
magnification depends on the paper's column width — calibrate it with the shots.

Environment knobs: `RR_DEMO_UI_SCALE` (1.33), `RR_DEMO_DARK` (true), `RR_DEMO_LINE_FRACTION` (0.33),
`RR_DEMO_AUTHOR` (Stefan), `RR_DEMO_RENDER_QUALITY` (2 = High), `RR_DEMO_SETTINGS` (extra
`config.json` fields, e.g. `'"motion_blur": false'`), `RR_DEMO_CURSOR_SIZE` (1.1), `LOAD_WAIT` (8 s),
`RR_DEMO_DISPLAY` (77), `RR_DEMO_EXPORT_DISPLAY` (78).

## Reviewing over SSH

```bash
python3 -m http.server 8765 --bind 127.0.0.1 --directory tools/demo/out   # on this machine
ssh -L 8765:127.0.0.1:8765 <this machine>                                 # from your client
# then open http://localhost:8765/<take>/export.mp4 (or the review page) in your browser
```
