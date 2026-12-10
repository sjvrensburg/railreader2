#!/usr/bin/env python3
"""The feature reel: the best moments of the three films, between the reel's own title and end cards.

    make-reel.py [OUT]      # default tools/demo/out/edit/reel.mp4; needs ffmpeg and ImageMagick

Run after build-films.py and make-cards.py. The segments are cut from the exported films, so their
captions, cursor and zooms come along; each is given as two anchors of its film's take (timeline.py),
so it stays on its action when a film is rebuilt. Cards crossfade into the footage; between two pieces
of footage the fade is three frames, because a longer one lays one page of text over another. The reel
cards are full-frame like every card; they are set into the films' frame (mist wallpaper, padding,
rounded corners, shadow) by laying them over a frame of a film's own title card, so the reel opens and
closes in the same frame as the footage. Writes reel.json (where each segment lands) for mix-vo.py.
"""
import json, os, subprocess, sys, tempfile

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
from timeline import EDIT, INNER_X, INNER_Y, INNER_W, INNER_H, RADIUS, Film

OUT = os.path.abspath(sys.argv[1] if len(sys.argv) > 1 else os.path.join(EDIT, "reel.mp4"))
FADE, CUT = 0.4, 0.05   # card <-> footage, footage <-> footage

# (film, from, to); each starts with its caption on screen.
SEGMENTS = [
    ("rail", "zoom", "read+4.4"),                # zoom in, the rail locks on, hold → to glide
    ("rail", "focus-0.3", "key:c:5-0.9"),        # F: line focus, then C: colour effects (one stretch: no jump)
    ("notes", "highlight+0.2", "browse-0.05"),   # drag to highlight
    ("notes", "dblclick+1.5", "done-0.05"),      # comment it
    ("notes", "up:2+0.6", 37.2),                 # every comment in one pane, saved into the PDF
    ("portals", "read+12.2", "auto+5.6"),        # the cited figure comes to you, popped out beside the text
]


def run(*cmd):
    subprocess.run(cmd, check=True)


def framed_card(name, tmp):
    """A reel card set into the films' frame."""
    plate, mask = os.path.join(tmp, "plate.png"), os.path.join(tmp, "mask.png")
    if not os.path.exists(plate):
        run("ffmpeg", "-v", "error", "-y", "-ss", "2", "-i", os.path.join(EDIT, "rail.mp4"),
            "-frames:v", "1", plate)
        run("magick", "-size", f"{INNER_W}x{INNER_H}", "xc:black", "-fill", "white", "-draw",
            f"roundrectangle 0,0 {INNER_W - 1},{INNER_H - 1} {RADIUS},{RADIUS}", mask)
    out = os.path.join(tmp, f"{name}.mp4")
    run("ffmpeg", "-v", "error", "-y", "-loop", "1", "-i", plate,
        "-i", os.path.join(EDIT, "cards", f"{name}.mp4"), "-loop", "1", "-i", mask,
        "-filter_complex",
        f"[1:v]scale={INNER_W}:{INNER_H}:flags=lanczos,format=rgba[c];[2:v]format=gray[m];"
        f"[c][m]alphamerge[cm];[0:v][cm]overlay={INNER_X}:{INNER_Y}:shortest=1,fps=60,format=yuv420p[v]",
        "-map", "[v]", "-map", "1:a", "-c:v", "libx264", "-crf", "16", "-preset", "slow",
        "-c:a", "aac", "-shortest", out)
    return out


def duration(path):
    return float(subprocess.check_output(["ffprobe", "-v", "error", "-show_entries", "format=duration",
                                          "-of", "csv=p=0", path]).decode())


def main():
    films = {name: Film(name) for name in {s[0] for s in SEGMENTS}}
    segments = []
    for film, a, b in SEGMENTS:
        f = films[film]
        a, b = film_at(f, a), film_at(f, b)
        segments.append((film, a, b))
    with tempfile.TemporaryDirectory() as tmp:
        clips = [(framed_card("reel-title", tmp), None, None)]
        clips += [(os.path.join(EDIT, f"{film}.mp4"), a, b) for film, a, b in segments]
        clips.append((framed_card("reel-end", tmp), None, None))
        args, parts, lengths = [], [], []
        for i, (path, a, b) in enumerate(clips):
            if a is None:
                args += ["-i", path]
                lengths.append(duration(path))
            else:
                args += ["-ss", f"{a}", "-t", f"{b - a}", "-i", path]
                lengths.append(b - a)
            parts.append(f"[{i}:v]fps=60,format=yuv420p,setpts=PTS-STARTPTS,settb=1/60000[v{i}]")
        chain, prev, t, starts = [], "v0", 0.0, [0.0]
        for i in range(1, len(clips)):
            fade = FADE if clips[i - 1][1] is None or clips[i][1] is None else CUT
            t += lengths[i - 1] - fade
            starts.append(round(t, 3))
            chain.append(f"[{prev}][v{i}]xfade=transition=fade:duration={fade}:offset={t:.3f}[x{i}]")
            prev = f"x{i}"
        total = t + lengths[-1]
        graph = ";".join(parts + chain) + f";anullsrc=r=48000:cl=stereo,atrim=0:{total:.3f}[a]"
        run("ffmpeg", "-v", "error", "-y", *args, "-filter_complex", graph, "-map", f"[{prev}]",
            "-map", "[a]", "-c:v", "libx264", "-crf", "16", "-preset", "slow", "-pix_fmt", "yuv420p",
            "-c:a", "aac", "-movflags", "+faststart", OUT)
        json.dump(dict(film=OUT, seconds=round(total, 3), end_at=starts[-1],
                       segments=[dict(film=film, **{"from": a, "to": b, "at": s})
                                 for (film, a, b), s in zip(segments, starts[1:-1])]),
                  open(os.path.join(EDIT, "reel.json"), "w"), indent=1)
        print(f"{OUT}: {total:.1f} s")


def film_at(film, anchor):
    """A segment's edge: an anchor of the film's take, or a bare number, a second of the take."""
    sec = film.take.at(anchor)
    for (a, b), s in zip(film.info["cuts"], film.info["starts"]):
        if a - 1e-6 <= sec <= b + 1e-6:
            return round(s + sec - a, 3)
    raise ValueError(f"{film.name}: {anchor} is cut out of the film")


if __name__ == "__main__":
    main()
