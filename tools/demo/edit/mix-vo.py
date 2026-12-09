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
    "rail": [("rail-1", 0.6),     # over the title card, into the open paper
             ("rail-2", 6.2),     # the zoom (take 4.3-6.1)
             ("rail-3", 11.0),    # Right held from take 9.2
             ("rail-4", 16.8),    # the line advance at take ~17.3
             ("rail-5", 21.3),    # P at take 19.1
             ("rail-6", 31.4),    # F at take 29.2
             ("rail-7", 37.5),    # C at take 35.3
             ("rail-8", 52.1)],   # the end card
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
