#!/usr/bin/env python3
"""Builds the demo films in OpenScreen from the recorded takes, through its agent tools.

    build-films.py [rail|notes|portals ...]      # default: all three; output in tools/demo/out/edit/

Ported from Rail Narrator's build-films.py. A film is a title card, cuts of one take and an end card
(make-cards.py), with captions and a few zooms on what is being shown; mix-vo.py adds the voice. Every
time below is an anchor in the take's input log (timeline.py: `read+4.4`, `key:c:2`), so a take can be
recorded again without re-timing its film. Each film is an OpenScreen project in the profile
out/edit/os, which its editor can open, and <film>.json says where each cut lands on the film. The
feature reel is cut from these films afterwards (make-reel.py).

The window keeps to itself: captions stand in the band of wallpaper under it and the paper's credit in
the band above, so neither covers the page being read. For the same reason a zoom is not OpenScreen's
(which enlarges the whole frame, wallpaper and captions' places included) but is made afterwards by
ffmpeg inside the window, which stays where it is with its corners and shadow.
"""
import json, os, subprocess, sys, tempfile

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(HERE, ".."))
from osmcp import OpenScreen
from timeline import EDIT, INNER_X, INNER_Y, INNER_W, INNER_H, RADIUS, Take

PAPER = "Page shown: Vaswani et al., “Attention Is All You Need” (2017), arXiv:1706.03762"
# Folio (docs/system.css): mist wallpaper, ink captions on bone text; no accent colour.
LOOK = dict(wallpaper="#e4dfd4", aspectRatio="16:9", padding=36, borderRadius=22, shadowIntensity=0.45,
            cursor=dict(size=1.5))  # the smallest the tool takes
# The bands of wallpaper above and below the window are 78 px of 1080: y 3.6 and 96.4 are their middles.
CAPTION = dict(fontSize=38, fontFamily="Inter", bold=True, color="#efece4", background="#13120f", x=50, y=96.4)
CREDIT = dict(fontSize=20, fontFamily="Inter", bold=False, color="#13120f", background="#efece4", x=50, y=3.6,
              animation="none")
RAMP = 0.5   # seconds a zoom takes to go in, and to come back out

# cuts: (from, to) of the take.  captions: (from, to, words).  zooms: (from, to, scale, cx, cy), where
# cx, cy is the point of the window (0-1) the zoom centres on, as far as the window's edges allow.
FILMS = {
    "rail": dict(
        take="rail-20261210-105726", title="RailReader2: rail reading",
        cuts=[(1.3, "stop+0.35")],
        captions=[("open", "zoom-0.1", "Open a paper. Point at where you’ll read."),
                  ("zoom", "read-1.3", "Zoom in: the rail locks onto that line"),
                  ("read-1.2", "read+4.4", "Hold → to glide along the line"),
                  ("read+4.5", "auto-0.1", "…and on to the next one, by itself"),
                  ("auto", "focus-0.3", "P: auto-scroll reads on at your pace"),
                  ("focus-0.2", "colours-0.3", "F: line focus dims the rest"),
                  ("key:c:1-0.1", "key:c:2-0.2", "C: colour effects. High contrast"),
                  ("key:c:2-0.1", "key:c:3-0.2", "High visibility, for tired eyes"),
                  ("key:c:3-0.1", "key:c:4-0.2", "Amber, for late at night"),
                  ("key:c:4-0.1", "key:c:5-0.2", "Inverted, for a dark room"),
                  ("key:c:5-0.1", "stop+0.35", "…and back again")],
        zooms=[]),
    "notes": dict(
        take="notes-20261210-105303", title="RailReader2: notes and highlights",
        # The second cut skips the Comments pane as it opens, 220 px wide with its text cut short, and
        # the drag that widens it: the film goes from the menu item straight to the pane at a usable width.
        cuts=[(1.3, "click:4-0.05"), ("up:2+0.25", 37.4)],
        captions=[("open", "tool-0.1", "Zoom to a comfortable size"),
                  ("tool", "browse", "Press 1 and drag to highlight"),
                  ("browse+0.1", "click:1+0.1", "Double-click it to add a comment"),
                  ("click:1+0.2", "pane", "The note waits beside the text"),
                  ("pane+0.1", "click:4-0.05", "Every comment in one pane"),
                  ("up:2+0.25", "up:2+0.9", "Every comment in one pane"),
                  ("up:2+1.0", 37.4, "Saved into the PDF itself")],
        zooms=[("highlight+0.3", "browse-0.2", 1.5, 0.42, 0.56),     # the drag
               ("dblclick+0.3", "click:1+1.5", 1.4, 0.58, 0.36),     # the comment typed (dialog at the top), then shown
               ("up:2+1.3", 37.0, 1.6, 0.17, 0.45)]),                # the note in the Comments pane
    "portals": dict(
        take="portals-20261210-105603", title="RailReader2: portals",
        # The film opens on Section 3 with the Portals pane already open (the take's first 12 s open
        # the pane and turn the pages); the second cut skips four seconds of plain reading.
        cuts=[("zoom-0.9", "read+4.9"), ("read+8.9", "auto+10.6")],
        captions=[("zoom-0.8", "park+0.4", "Zoom in on the text under Figure 1"),
                  ("park+0.5", "read+2.6", "The figure is above, out of view"),
                  ("read+2.7", "read+4.9", "…and the text keeps referring to it"),
                  ("read+8.9", "read+12.1", "…and the text keeps referring to it"),
                  ("read+12.2", "popout+0.1", "This line cites Figure 1: there it is"),
                  ("popout+0.2", "auto-0.2", "Pop it out beside the text"),
                  ("auto-0.1", "auto+10.6", "Read on: the figure stays in view")],
        zooms=[("read+12.9", "popout+0.2", 1.35, 0.3, 0.62)]),      # the pinned figure in the pane
}


def inner_zoom(src, dst, zooms, total):
    """Zoom the window's own picture (not the frame around it) over each (from, to, scale, cx, cy)
    of the film, easing in and out."""
    step = lambda x: f"(clip({x},0,1)*clip({x},0,1)*(3-2*clip({x},0,1)))"
    z, cx, cy = "1", "0", "0"
    for a, b, scale, x, y in zooms:
        z += f"+{scale - 1:.4f}*{step(f'(t-{a})/{RAMP}')}*(1-{step(f'(t-{b - RAMP})/{RAMP}')})"
        cx += f"+{x}*between(t,{a},{b})"; cy += f"+{y}*between(t,{a},{b})"
    W, H = INNER_W, INNER_H
    with tempfile.TemporaryDirectory() as tmp:
        mask = os.path.join(tmp, "mask.png")
        subprocess.run(["magick", "-size", f"{W}x{H}", "xc:black", "-fill", "white", "-draw",
                        f"roundrectangle 0,0 {W - 1},{H - 1} {RADIUS},{RADIUS}", mask], check=True)
        graph = (f"[0:v]format=yuv444p,split=3[bg][w0][w1];[w0]crop={W}:{H}:{INNER_X}:{INNER_Y}[base];"
                 f"[w1]crop={W}:{H}:{INNER_X}:{INNER_Y},"
                 f"scale=w='2*ceil({W}*({z})/2)':h='2*ceil({H}*({z})/2)':eval=frame:flags=lanczos[big];"
                 f"[base][big]overlay=x='-clip(({cx})*w-{W}/2,0,w-{W})':y='-clip(({cy})*h-{H}/2,0,h-{H})':"
                 f"eval=frame,format=rgba[zoomed];[1:v]format=gray[m];[zoomed][m]alphamerge[win];"
                 f"[bg][win]overlay={INNER_X}:{INNER_Y},format=yuv420p[v]")
        subprocess.run(["ffmpeg", "-v", "error", "-y", "-i", src, "-loop", "1", "-framerate", "60", "-i", mask,
                        "-filter_complex", graph, "-map", "[v]", "-map", "0:a?", "-t", f"{total:.3f}",
                        "-c:v", "libx264", "-crf", "15", "-preset", "slow", "-c:a", "copy",
                        "-movflags", "+faststart", dst], check=True)


def build(o, name, f):
    cards = json.load(open(os.path.join(HERE, "cards.json")))
    take = Take(f["take"])
    cuts = [(take.at(a), take.at(b)) for a, b in f["cuts"]]
    p = o.call("createProject", title=f["title"], videoPath=take.video)
    pid = p["projectId"]
    call = lambda tool, **a: o.call(tool, projectId=pid, **a)
    doc = call("getCurrentDocument")
    for z in doc["zoomRanges"]:  # the zooms planned from the clicks; the film's own are made by inner_zoom
        call("removeModifier", id=z["id"])
    call("setEditorSettings", **LOOK)
    first, asset = doc["clips"][0]["id"], doc["primaryAssetId"]

    # The timeline: title card, the cuts, end card. `starts` is where each cut begins on the film.
    title = call("importMedia", path=os.path.join(EDIT, "cards", name + "-title.mp4"), kind="video")["assetId"]
    end = call("importMedia", path=os.path.join(EDIT, "cards", name + "-end.mp4"), kind="video")["assetId"]
    call("setClipRange", clipId=first, sourceStartSec=cuts[0][0], sourceEndSec=cuts[0][1])
    call("insertClip", assetId=title, beforeClipId=first)
    for a, b in cuts[1:]:
        call("insertClip", assetId=asset, sourceStartSec=a, sourceEndSec=b)
    call("insertClip", assetId=end)
    t, starts = cards[name + "-title"]["seconds"], []
    for a, b in cuts:
        starts.append(round(t, 3)); t += b - a
    end_at, total = round(t, 3), round(t + cards[name + "-end"]["seconds"], 3)

    def at(anchor):  # an anchor of the take -> a second of the film
        sec = take.at(anchor)
        for (a, b), s in zip(cuts, starts):
            if a - 1e-6 <= sec <= b + 1e-6:
                return round(s + sec - a, 3)
        raise ValueError(f"{name}: {anchor} ({sec} s of the take) is cut out of the film")

    shown = None
    for a, b, words in f["captions"]:  # a caption carried over a cut does not animate in again
        call("addAnnotation", startSec=at(a), endSec=at(b), text=words,
             animation="none" if words == shown else "rise", **CAPTION)
        shown = words
    call("addAnnotation", startSec=starts[0], endSec=end_at, text=PAPER, **CREDIT)
    zooms = [(at(a), at(b), scale, cx, cy) for a, b, scale, cx, cy in f["zooms"]]

    path = os.path.join(EDIT, name + ".mp4")
    if not os.environ.get("RR_DEMO_NO_EXPORT"):
        flat = os.path.join(EDIT, name + ".flat.mp4") if zooms else path
        call("exportVideo", path=flat, quality="good", fps=60)
        if zooms:
            inner_zoom(flat, path, zooms, total)
            os.remove(flat)
    try:
        sheet = call("getContactSheet", count=24)
    except RuntimeError as e:   # seen once straight after an export; the film itself is not affected
        print(f"{name}: no contact sheet ({e})"); sheet = {}
    json.dump(dict(projectId=pid, film=path, take=f["take"], seconds=total, end_at=end_at, cuts=cuts, starts=starts,
                   zooms=zooms, sheet=sheet.get("_images")), open(os.path.join(EDIT, name + ".json"), "w"), indent=1)
    print(name, total, "s", sheet.get("_images"))


if __name__ == "__main__":
    with OpenScreen(os.path.join(EDIT, "os"), image_dir=os.path.join(EDIT, "frames")) as o:
        for name in sys.argv[1:] or FILMS:
            build(o, name, FILMS[name])
