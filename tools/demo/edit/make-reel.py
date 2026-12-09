#!/usr/bin/env python3
"""The feature reel: the best moments of the three films, crossfaded, between the reel's own title
and end cards.

    make-reel.py [OUT]      # default tools/demo/out/edit/reel.mp4; needs ffmpeg and ImageMagick

Run after build-films.py and make-cards.py. The segments are cut from the exported films, so their
captions, cursor and zooms come along. The reel cards are full-frame like every card; they are set
into the films' frame (mist wallpaper, padding, rounded corners, shadow) by laying them over a frame
of a film's own title card, so the reel opens and closes in the same frame as the footage.
"""
import os, subprocess, sys, tempfile

HERE = os.path.dirname(os.path.abspath(__file__))
EDIT = os.path.abspath(os.path.join(HERE, "..", "out", "edit"))
OUT = os.path.abspath(sys.argv[1] if len(sys.argv) > 1 else os.path.join(EDIT, "reel.mp4"))
FADE = 0.4
# The films' inner frame (OpenScreen's padding 36 at 1920x1080), measured on an exported frame.
INNER_X, INNER_Y, INNER_W, INNER_H, RADIUS = 138, 78, 1643, 924, 22

# (film, start, end) in film seconds; each starts with its caption on screen.
SEGMENTS = [
    ("rail", 6.6, 15.9),      # zoom in, the rail locks on, hold → to glide
    ("rail", 26.3, 30.0),     # F: line focus
    ("rail", 30.1, 41.6),     # C: colour effects
    ("notes", 9.6, 13.1),     # drag to highlight
    ("notes", 16.6, 22.0),    # comment it
    ("notes", 32.2, 36.7),    # every comment in one pane, saved into the PDF
    ("portals", 21.4, 36.0),  # the cited figure comes to you, popped out beside the text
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
    with tempfile.TemporaryDirectory() as tmp:
        clips = [(framed_card("reel-title", tmp), None, None)]
        clips += [(os.path.join(EDIT, f"{film}.mp4"), a, b) for film, a, b in SEGMENTS]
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
        chain, prev, t = [], "v0", 0.0
        for i in range(1, len(clips)):
            t += lengths[i - 1] - FADE
            chain.append(f"[{prev}][v{i}]xfade=transition=fade:duration={FADE}:offset={t:.3f}[x{i}]")
            prev = f"x{i}"
        total = sum(lengths) - FADE * (len(clips) - 1)
        graph = ";".join(parts + chain) + f";anullsrc=r=48000:cl=stereo,atrim=0:{total:.3f}[a]"
        run("ffmpeg", "-v", "error", "-y", *args, "-filter_complex", graph, "-map", f"[{prev}]",
            "-map", "[a]", "-c:v", "libx264", "-crf", "18", "-preset", "slow", "-pix_fmt", "yuv420p",
            "-c:a", "aac", "-movflags", "+faststart", OUT)
        print(f"{OUT}: {total:.1f} s")


if __name__ == "__main__":
    main()
