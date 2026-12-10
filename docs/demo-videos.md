# Making the demo videos

How RailReader2's demo films are made, ported from the sister project Rail Narrator's pipeline
(`rail-narrator/tools/demo/` and its `docs/demo-videos.md`, which was written as the porting guide).
Everything runs unattended on a machine with no screen: the application is driven by a script,
[OpenScreen](https://github.com/getopenscreen/openscreen) records it, and OpenScreen's own agent tools
cut the take into a film. The scripts are in `tools/demo/`; `tools/demo/README.md` is the reference
for their options.

Made with OpenScreen 2.4.0 on Fedora, X11, against the installed AppImage
(`~/.local/bin/railreader2-linux-x86_64.AppImage`).

## The shape of it

```
take script ──► run-take.sh ──► a take: video, pointer track, input log        (tools/demo/out/<take>/)
vo.tsv      ──► make-vo.py   ──► voice-over lines, each checked by Whisper      (out/edit/vo/)
cards.json  ──► make-cards.py──► title and end cards as short videos            (out/edit/cards/)
both        ──► build-films.py ► an OpenScreen project per film, and its MP4    (out/edit/)
the films   ──► make-reel.py ──► the feature reel, cut from the three films     (out/edit/reel.mp4)
a film + vo ──► mix-vo.py    ──► the narrated film                              (out/edit/<film>-vo.mp4)
```

The voice-over is the locked voice `analyst` of a
[VoxCPM2 speech server](https://github.com/sjvrensburg/voxcpm2-speech-server) on this machine
(127.0.0.1:8115), preferred by ear over the first films' voice, Phonon's Maeve.
`RR_DEMO_VO_ENGINE=phonon` (Rail Narrator's speech library, through `edit/phonon.py`) or `zonos` (a
ZONOS3-Mini server) uses another engine, and `RR_DEMO_VO_DIR=vo-maeve` keeps a second voice's lines and
films (`<film>-vo-maeve.mp4`) beside the first. `make-vo.py` keeps a take only when Whisper hears it as
written, and leaves a line alone when its words and voice have not changed. The script is dense on
purpose: a first version with long silences between lines read as dead air.

**No time is a bare second of a film.** Captions, cuts, zooms, the reel's segments and every
voice-over line are written as anchors in the take's input log (`edit/timeline.py`): `read+4.4` is
4.4 s after the take script's `step read`, `key:c:2` the second press of C, `click:4` the fourth
click; `title+0.4` and `end+0.4` count from a film's first frame and from its end card, and in the
reel `rail:zoom+0.6` names a moment of the film rail. `build-films.py` writes `<film>.json` (where
each cut lands on the film) and `make-reel.py` `reel.json`, and `mix-vo.py` resolves each line through
them. So a take recorded again, a film cut differently or a voice that speaks at another pace is a
rebuild, not a re-timing; `mix-vo.py` still refuses overlaps or a line running past the end
(`RR_DEMO_VO_SLIP` lets a line start late behind a slower voice, to see how far the anchors are off).

**The window keeps to itself.** Captions stand in the band of wallpaper under the window and the
paper's credit in the band above, so neither covers the page being read (the first films' captions sat
on the bottom line of text). For the same reason a zoom is not OpenScreen's, which enlarges the whole
frame — wallpaper, corners and the captions' places with it: `build-films.py` exports the film flat
and zooms the window's own picture afterwards with ffmpeg (`inner_zoom`), so the frame stays put.
`make-reel.py` crossfades cards into footage, but cuts between two pieces of footage in three frames:
a longer fade lays one page of text over another.

Two decisions carry most of the result (both inherited from Rail Narrator):

- **A take is long and plain; the film is made in the edit.** A take shows one thing from start to
  end at the application's own pace, with no captions and no hurry. Cuts, zooms, captions and the
  voice-over are all added afterwards, from a script that can be run again.
- **Everything is a script with times in it.** Nothing is placed by hand in an editor, so a changed
  caption or a new take is a rebuild, and the films stay consistent with one another.

## The films

Three films of about thirty seconds each, on "Attention Is All You Need" (Vaswani et al., 2017,
arXiv:1706.03762) — the same paper the README screenshots use. It is fetched by
`tools/demo/fetch-paper.sh`, never committed, and credited on the frame for the whole time it is
visible.

1. **Rail reading** — open the paper, zoom past the rail threshold, read line by line (Down, hold
   Right), let auto-scroll (P) glide and park at an equation, line focus (F). The core claim.
2. **Notes and highlights** — press 1 and drag a highlight, double-click it to comment, the
   Comments pane, saved into the PDF. The film skips the pane as it opens (220 px wide, its text cut
   short) and the drag that widens it.
3. **Portals** — rail-read a line citing a figure, the auto-pin keeps the figure in view, pop-out
   window. The film opens on Section 3 with the Portals pane already open; the take's first twelve
   seconds (opening the pane, turning the pages) are setup. (Freeze panes is the alternate if portals
   prove hard to stage.)

Each film: a title card (3–5 s), cuts of one take with captions, an end card. VLM features (Copy as
LaTeX) are deliberately out of the first films: Core caches no VLM answers, so every take would make
a live API call.

## What was ported, and what is RailReader2's own

Carried over from Rail Narrator unchanged in structure: `run-take.sh`, `lib.sh`, `openbox-rc.xml`,
`export-take.sh`, `osmcp.py`, and (for the edit phase) `make-cards.py`, `make-reel.py`,
`build-films.py`. The private-session mechanics are the same: `dbus-run-session` (no portal picker),
a private X display `:77` 1920×1080 + openbox (undecorated; the main window maximized, dialogs at their own size, centred low), OpenScreen's editable cursor overlay, input
logged to `input.jsonl` in seconds from "Recording started", cleanup by the take's folder — never by
name.

RailReader2's own differences, each verified against the code:

1. **Profile isolation is a HOME override, not XDG dirs.** Core's `AppConfig.ConfigDir`
   (`RailReader.Core.Pdfium/AppConfig.cs`) hardcodes `$HOME/.config/railreader2` on Linux and does
   not read `XDG_CONFIG_HOME`; config, session.log, annotations, portals, library.db and
   document_ids.json all hang off it. The take launches the app with `HOME=$TAKE_DIR/rr/home`, so
   everything lands inside the take folder. (An upstream XDG/`RR_CONFIG_DIR` override would be
   cleaner; not needed for the films.)
2. **The app is silent.** No narration step, no null sink, no `--system-audio`. Rail Narrator's
   "two voices, never at once" rule goes away: the voice-over can run throughout, and cuts fall
   where the picture allows. Whisper still verifies every voice-over line, and the exported film.
3. **Startup is seeded, not clicked through.** `config.json` is written before launch
   (`ui_font_scale` 2.25, dark mode, `rail_reading_line_fraction` 0.33 as the screenshots use,
   `annotation_author` pre-set so the annotation take never meets the name question), and
   `RR_DISABLE_UPDATES=1` suppresses the one-time update prompt. With the AppImage's bundled Heron
   model and a fresh profile, no model advisory fires. `RR_FRAME_TIMING=1` logs frame times to the
   take's session.log — the Xvfb smoothness check.
4. **No models setup.** The AppImage bundles the layout model at `$APPDIR/models`; Rail Narrator's
   `setup-models.sh` has no counterpart. A source-build take would need `./scripts/download-model.sh`.
5. **Input is key-driven.** Rail Narrator mostly pressed Play and waited; the rail is driven with
   Down/Right/P, so `lib.sh` adds `hold KEYSYM MS` (keydown/keyup) for hold-to-scroll. Plain wheel
   zooms in single-page mode.
6. **Zoom is a per-take parameter.** The right magnification depends on the paper's column width:
   this single-column paper is read at about 575% in the committed screenshots; a two-column paper
   would want more. `ZOOM_NOTCHES` in the take script is calibrated with shots, not guessed.
7. **The brand is the website's (`docs/`, the "Folio" system).** Bone `#efece4`, ink `#13120f`,
   stone `#6c6a62`, mist `#e4dfd4` — warm monochrome, **no amber accent** (Rail Narrator's cards use
   one; ours must not). Instrument Serif, Inter and IBM Plex Mono, the same three fonts; headless
   Chrome needs them as files, so `setup-fonts.sh` copies the OFL woff2 files from
   `rail-narrator/site/fonts` into untracked `tools/demo/fonts/`. Logo: `docs/img/logo.png`.
8. **The X server is GPU-backed, not Xvfb.** Rail Narrator's Xvfb works for a video player, but
   RailReader2 under Xvfb gets no GL context and draws pages on Skia's CPU raster path: 20+ ms a
   frame at rail zoom, ~6 distinct frames a second in auto-scroll — the choppy first takes. A
   rootful Xwayland inside a headless labwc (`WLR_BACKENDS=headless`, socket in the take folder)
   gives the app hardware GLX through glamor on the render node with no visible output: measured
   0 frames over 20 ms and 456 distinct frames of 480 over 8 s of auto-scroll. The application's
   source is not changed for the films; they show the app as users run it.
9. **The app name in voice-over.** Whisper hears "RailReader2" unpredictably; mid-film lines avoid
   the name, and the end-card line's heard form is normalized in `make-vo.py`'s `words()` after one
   empirical test.

## Choreography: move like a practised reader

Takes are performed the way someone who reads with the app every day would use it, not as a feature
tour. Aim before zooming: the pointer goes to where reading starts and the zoom grows around it
(`zoom_wheel`, one eased motion), so the rail engages on that line with only a small settle — zooming
into a margin makes the rail yank the view sideways to the text. Then the hand leaves the mouse (the
pointer goes to the frame's edge) and reading is done from the keyboard: hold Right to glide along a
line and keep holding through the line end, where the rail turns to the next line by itself; hand
over to auto-scroll (P) and change display options (F) while it runs, as a reader would.

## Decisions (approved 2026-12-09)

| Decision | Choice |
|---|---|
| Profile isolation | HOME override now; upstream Core override a possible follow-up |
| Binary taken | The installed AppImage (what users run) |
| Third film | Portals (freeze panes the alternate) |
| Footage look | Dark theme, `ui_font_scale` 2.25 at 1920×1080, rail zoom about 1070% (approved 2026-12-09 as 1.5 / 700% on 1280×720 footage — the same look); light Folio cards |
| VLM | Excluded from the first films |
| App name in VO | Out of mid-film lines; end-card heard form normalized |
| Audio plumbing | No `--system-audio`, no null sink |

## Known limits of the app at the films' UI scale

Seen in the footage, and worked around in the takes rather than hidden in the edit:

- A note's comment dialog is 420×260 whatever `ui_font_scale` is, so at 2.25 its spelling status was
  cut to "No spelli…". `openbox-rc.xml` gives the dialog 760×360. (#328)
- `CommentsView.axaml` and `PortalsView.axaml` set fixed font sizes (10–12) on the Reply/Edit/Delete
  buttons, dates and the auto-pin checkboxes, so those stay small beside scaled text. (#327)
- At 2.25 the menu bar's descenders are clipped ("Navigation"); at 1.75 (the portals take) they are not. (#329)

## Checking a film nobody has watched

The same three checks as Rail Narrator: a contact sheet and full frames at each caption, zoom and
card (take frames with `ffmpeg -ss T -frames:v 1`: an `fps=1/2` sheet shows each slot's last frame, up
to a second later than its label); the exported film's sound through Whisper (every voice-over line present, in order); and
loudness (`getAudioReport`, `ffmpeg ebur128`, about −16 LUFS). RailReader2-specific frame checks:
the rail line is actually highlighted, zooms actually zoom, no advisory toast in frame, the paper's
credit visible throughout. A person still listens once. Previews, not masters, are sent for review:
`ffmpeg -vf scale=1280:-2 -r 30 -crf 24`.

**Reviewing over SSH**: takes and previews are served from `tools/demo/out/` by a localhost-only
file server (`python3 -m http.server 8765 --bind 127.0.0.1 --directory tools/demo/out`), reached
through an SSH local forward (`ssh -L 8765:127.0.0.1:8765 <this machine>`); each milestone also gets
a self-contained review page (video and frames embedded) published as an artifact.

## Order of work

1. Scaffold + one take and its raw preview, to settle the text size, theme, zoom and coordinates —
   and to measure rendering smoothness (done: Xvfb was choppy, the headless-labwc Xwayland is not;
   see 8 above).
2. The remaining takes.
3. Voice-over and cards (the VoxCPM2 speech server must be running; whisper.cpp checks it).
4. One film end to end, checked and shown, before the others are built to the same pattern.
