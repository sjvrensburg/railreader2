#!/usr/bin/env python3
"""Lay the voice-over (make-vo.py) onto an exported film.

    mix-vo.py FILM ...       # e.g. rail; writes out/edit/<film>-vo.mp4 beside the silent film
                             # RR_DEMO_VO_DIR=vo-maeve reads that folder and writes <film>-vo-maeve.mp4

Each line starts at an anchor of the film (timeline.py): `title+0.4` and `end+0.4` count from the film's
first frame and from its end card, anything else is a moment of the take (`read-0.3`, `key:c:2`), so a
line names an action just before or as it happens on screen, and stays with it when the take is
recorded again or the film is cut differently. In the reel an anchor names its film first
(`rail:zoom+0.5`). The build stops if two lines overlap or the last one runs past the end; another
voice speaks at another pace, so RR_DEMO_VO_SLIP (seconds, default 0) lets a line start that much later
than written when the line before it is still being spoken. The picture is copied as it is; the voice
is the only sound.
"""
import json, os, subprocess, sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
from timeline import EDIT, Film

VO_DIR = os.environ.get("RR_DEMO_VO_DIR", "vo")
VO = os.path.join(EDIT, VO_DIR)
GAP = 0.25   # the least silence between two lines
SLIP = float(os.environ.get("RR_DEMO_VO_SLIP", "0"))   # how far a line may start after its written time

LINES = {
    "rail": [("rail-1", "title+0.4"),     # over the title card, into the open paper
             ("rail-2", "aim+1.75"),       # the pointer is on its way to the text; the zoom follows
             ("rail-3", "zoom+2.2"),      # the zoom lands
             ("rail-4", "read-0.3"),      # Right goes down
             ("rail-5", "read+2.9"),      # ends as the rail turns to the next line (about read+8)
             ("rail-6", "auto+0.0"),      # P
             ("rail-7", "auto+4.5"),
             ("rail-8", "focus+0.0"),     # F
             ("rail-9", "colours-1.2"),   # "High contrast" as it comes on
             ("rail-9b", "key:c:2-0.1"),
             ("rail-10", "key:c:3+0.2"),
             ("rail-11", "key:c:4+0.2"),
             ("rail-12", "key:c:5+0.1"),
             ("rail-13", "end+0.4")],
    "notes": [("notes-1", "title+0.4"),
              ("notes-2", "zoom+0.4"),      # the pointer, then the wheel
              ("notes-3", "key:1-0.4"),     # 1, then the drag
              ("notes-4", "comment+0.3"),   # the double-click follows
              ("notes-5", "click:1+0.2"),   # OK: the note is shown beside the highlight
              ("notes-6", "pane+0.3"),      # View > Side Panel > Comments
              ("notes-7", "up:2+0.9"),      # the pane, at its usable width
              ("notes-8", "end+0.4")],
    "portals": [("portals-1", "title+0.4"),
                ("portals-3", "zoom+0.6"),     # the pointer goes to the text, then the zoom
                ("portals-4", "park+0.3"),     # reading; the figure is above
                ("portals-5", "read+2.8"),
                ("portals-6", "read+11.2"),    # the citing line; the pin comes at about read+12.3
                ("portals-7", "popout+0.3"),   # the click follows
                ("portals-8", "auto-0.2"),     # P
                ("portals-9", "auto+5.0"),
                ("portals-10", "end+0.4")],
    "reel": [("reel-1", "title+0.4"),
             ("reel-2", "rail:zoom+0.6"),
             ("reel-3", "rail:read-0.3"),
             ("reel-4", "rail:focus+0.0"),
             ("reel-5", "rail:colours+0.0"),
             ("reel-6", "notes:highlight+0.5"),
             ("reel-7", "notes:dblclick+1.7"),
             ("reel-8", "notes:up:2+0.8"),
             ("reel-9", "portals:read+12.4"),
             ("reel-10", "portals:popout+0.3"),
             ("reel-11", "end+0.3")],
}


def duration(path):
    return float(subprocess.check_output(["ffprobe", "-v", "error", "-show_entries", "format=duration",
                                          "-of", "csv=p=0", path]).decode())


def mix(film):
    src, out = os.path.join(EDIT, f"{film}.mp4"), os.path.join(EDIT, f"{film}-{VO_DIR}.mp4")
    seconds = json.load(open(os.path.join(VO, "vo.json")))["lines"]
    total, end, timeline = duration(src), 0.0, Film(film)
    args, parts = [], []
    for i, (name, anchor) in enumerate(LINES[film]):
        start, length = timeline.at(anchor), seconds[name]["seconds"]
        if start < end + GAP <= start + SLIP:
            print(f"  {name}: starts {end + GAP - start:.2f} s late")
            start = round(end + GAP, 3)
        if start < end + GAP - 1e-6:
            sys.exit(f"{film}: {name} ({anchor}) at {start} s starts before the line before it ends ({end:.2f} s)")
        end = start + length
        if end > total - 0.3:
            sys.exit(f"{film}: {name} ends at {end:.2f} s, past the film's end ({total:.2f} s)")
        print(f"  {name}: {start:5.2f}-{end:5.2f}  {seconds[name]['text']}")
        args += ["-i", os.path.join(VO, f"{name}.wav")]
        ms = int(round(start * 1000))
        parts.append(f"[{i + 1}:a]adelay={ms}|{ms}[a{i}]")
    n = len(parts)
    graph = ";".join(parts) + ";" + "".join(f"[a{i}]" for i in range(n)) + \
        f"amix=inputs={n}:normalize=0:duration=longest,apad,atrim=0:{total:.3f}[a]"
    subprocess.run(["ffmpeg", "-v", "error", "-y", "-i", src, *args, "-filter_complex", graph,
                    "-map", "0:v", "-map", "[a]", "-c:v", "copy", "-c:a", "aac", "-b:a", "192k",
                    "-movflags", "+faststart", out], check=True)
    print(f"{out}: {total:.1f} s")


for film in sys.argv[1:] or LINES:
    mix(film)
