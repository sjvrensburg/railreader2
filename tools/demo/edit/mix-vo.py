#!/usr/bin/env python3
"""Lay the voice-over (make-vo.py) onto an exported film.

    mix-vo.py FILM ...       # e.g. rail; writes out/edit/<film>-vo.mp4 beside the silent film

Each line starts at a second of the film (title card included), placed against what the line is about:
a line names an action just before or as it happens on screen. The build stops if two lines overlap or
the last one runs past the end. The picture is copied as it is; the voice is the only sound.
"""
import json, os, subprocess, sys

HERE = os.path.dirname(os.path.abspath(__file__))
EDIT = os.path.abspath(os.path.join(HERE, "..", "out", "edit"))
VO = os.path.join(EDIT, "vo")
GAP = 0.25   # the least silence between two lines

# (line, start) in film seconds.  rail.mp4: footage = take + 2.3 s, end card from 51.7.
LINES = {
    "rail": [("rail-1", 0.4),     # over the title card, into the open paper
             ("rail-2", 4.9),     # the pointer moves to the text (take 2.6-3.7)
             ("rail-3", 7.8),     # the zoom lands (take 4.3-6.1)
             ("rail-4", 11.0),    # Right held from take 9.2
             ("rail-5", 13.8),    # ends as the line advances (take ~17.3)
             ("rail-6", 21.3),    # P at take 19.1
             ("rail-7", 25.6),    # auto-scroll reading on
             ("rail-8", 31.4),    # F at take 29.2
             ("rail-9", 37.6),    # C at take 35.3 (high contrast); "high visibility" as it comes on (take 38.2)
             ("rail-10", 43.5),   # amber (take 41.2)
             ("rail-11", 46.4),   # inverted (take 44.1)
             ("rail-12", 49.4),   # back to none (take 47.0)
             ("rail-13", 52.1)],  # the end card
    # notes.mp4: footage = take + 2.1 s, end card from 37.1.
    "notes": [("notes-1", 0.4),   # the title card
              ("notes-2", 4.3),   # the wheel at take 4.1
              ("notes-3", 8.3),   # 1 at take 6.5, the drag take 8.2-10.0
              ("notes-4", 13.6),  # the double-click at take 13.0
              ("notes-5", 20.8),  # OK at take 18.4, click away at take 21.2
              ("notes-6", 25.3),  # View > Side Panel > Comments, take 23.8-26.6
              ("notes-7", 30.6),  # the pane widened at take 28.7
              ("notes-8", 37.6)], # the end card
    # portals.mp4: take 9.6-24.0 -> 3.6-18.0 (take - 6.0); take 28.0-51.0 -> 18.0-41.0 (take - 10.0);
    # end card from 41.0.
    "portals": [("portals-1", 0.4),    # the title card
                ("portals-2", 3.6),    # Page Down at take 10.9, 11.7
                ("portals-3", 7.6),    # the pointer at take 14.2, the zoom at take 16.5
                ("portals-4", 11.0),   # reading, the figure above
                ("portals-5", 15.7),
                ("portals-6", 21.4),   # the citing line, the pin (take 31.4)
                ("portals-7", 26.5),   # Pop out at take 37.3
                ("portals-8", 30.2),   # P at take 40.4
                ("portals-9", 35.8),
                ("portals-10", 41.5)], # the end card
    # reel.mp4 (make-reel.py): title 0-4.2, then rail 3.8, rail 12.7, notes 29.5, notes 32.6, notes 37.6,
    # portals 41.7, end card 55.9.
    "reel": [("reel-1", 0.4),      # the title card
             ("reel-2", 4.35),     # the zoom (reel 3.8-5.6)
             ("reel-3", 8.5),      # Right held (reel 8.7)
             ("reel-4", 13.0),     # F (reel 13.0)
             ("reel-5", 19.1),     # C (reel 19.1, 22.0, 25.0, 27.9)
             ("reel-6", 29.9),     # the drag (reel 30.2-32.0)
             ("reel-7", 32.9),     # the comment typed
             ("reel-8", 37.8),     # the Comments pane
             ("reel-9", 41.95),    # the pin (reel 41.7)
             ("reel-10", 47.0),    # Pop out (reel 47.6), P (reel 50.7)
             ("reel-11", 56.1)],   # the end card
}


def duration(path):
    return float(subprocess.check_output(["ffprobe", "-v", "error", "-show_entries", "format=duration",
                                          "-of", "csv=p=0", path]).decode())


def mix(film):
    src, out = os.path.join(EDIT, f"{film}.mp4"), os.path.join(EDIT, f"{film}-vo.mp4")
    seconds = json.load(open(os.path.join(VO, "vo.json")))["lines"]
    total, end = duration(src), 0.0
    args, parts = [], []
    for i, (name, start) in enumerate(LINES[film]):
        length = seconds[name]["seconds"]
        if start < end + GAP:
            sys.exit(f"{film}: {name} at {start} s starts before the line before it ends ({end:.2f} s)")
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
