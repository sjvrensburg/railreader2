#!/usr/bin/env python3
"""Builds the demo films in OpenScreen from the recorded takes, through its agent tools.

    build-films.py [rail|notes|portals ...]      # default: all three; output in tools/demo/out/edit/

Ported from Rail Narrator's build-films.py, without its voice-over (RailReader2's films are silent:
cards, captions and the app). A film is a title card, cuts of one take and an end card (make-cards.py),
with captions on the frame and a few zooms on what is being shown. Every time below is a second of the
take's own recording (its input.jsonl gives them); the script works out where each lands on the film.
Each film is an OpenScreen project in the profile out/edit/os, which its editor can open. The feature
reel is cut from these films afterwards (make-reel.py).
"""
import glob, json, os, sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(HERE, ".."))
from osmcp import OpenScreen

OUT = os.path.abspath(os.path.join(HERE, "..", "out"))
EDIT = os.path.join(OUT, "edit")
PAPER = "Page shown: Vaswani et al., “Attention Is All You Need” (2017), arXiv:1706.03762"
# Folio (docs/system.css): mist wallpaper, ink captions on bone text; no accent colour.
LOOK = dict(wallpaper="#e4dfd4", aspectRatio="16:9", padding=36, borderRadius=22, shadowIntensity=0.45,
            cursor=dict(size=1.5))  # the smallest the tool takes
CAPTION = dict(fontSize=46, fontFamily="Inter", bold=True, color="#efece4", background="#13120f", x=50, y=87)
CREDIT = dict(fontSize=20, fontFamily="Inter", bold=False, color="#13120f", background="#efece4", x=50, y=96.4,
              animation="none")

# cuts: (from, to) seconds of the take.  captions: (from, to, words).  zooms: (from, to, scale, cx, cy[, "hide"]).
# A zoom is measured from the padded picture, which fills 85% of the frame: 1.5 shows 78% of the window.
FILMS = {
    "rail": dict(
        take="rail-20261209-151544", title="RailReader2: rail reading",
        cuts=[(1.3, 24.0), (28.9, 32.6), (35.1, 49.4)],
        captions=[(1.5, 4.2, "Open a paper. Point at where you’ll read."),
                  (4.3, 7.9, "Zoom in: the rail locks onto that line"),
                  (8.0, 13.6, "Hold → to glide along the line"),
                  (13.7, 19.0, "…and on to the next one, by itself"),
                  (19.1, 24.0, "P: auto-scroll reads on at your pace"),
                  (28.9, 32.6, "F: line focus dims the rest"),
                  (35.2, 47.0, "C: colour effects for tired eyes"),
                  (47.1, 49.4, "…and back again")],
        zooms=[]),
    "notes": dict(
        take="notes-20261209-145542", title="RailReader2: notes and highlights",
        cuts=[(1.3, 35.0)],
        captions=[(1.5, 5.3, "Zoom to a comfortable size"),
                  (5.4, 11.0, "Press 1 and drag to highlight"),
                  (11.1, 19.9, "Double-click it to add a comment"),
                  (20.0, 22.3, "The note waits beside the text"),
                  (22.4, 30.0, "Every comment in one pane"),
                  (30.1, 35.0, "Saved into the PDF itself")],
        zooms=[(7.6, 10.8, 1.5, 0.42, 0.55, "hide"), (12.8, 19.8, 1.4, 0.5, 0.62), (30.0, 34.6, 1.6, 0.17, 0.45, "hide")]),
    "portals": dict(
        take="portals-20261209-151713", title="RailReader2: portals",
        cuts=[(9.6, 24.0), (28.0, 51.0)],
        captions=[(9.7, 13.2, "With the Portals pane open, turn to Section 3"),
                  (14.2, 19.0, "Zoom in on the text under Figure 1"),
                  (19.2, 24.0, "The figure is above, out of view"),
                  (28.0, 31.2, "The figure is above, out of view"),
                  (31.4, 36.5, "This line cites Figure 1: there it is"),
                  (36.7, 40.2, "Pop it out beside the text"),
                  (40.4, 51.0, "Read on: the figure stays in view")],
        zooms=[(31.5, 35.8, 1.6, 0.15, 0.45)]),
}


def build(o, name, f):
    cards = json.load(open(os.path.join(HERE, "cards.json")))
    take = glob.glob(os.path.join(OUT, f["take"], "recording-*.mp4"))[0]
    p = o.call("createProject", title=f["title"], videoPath=take)
    pid = p["projectId"]
    call = lambda tool, **a: o.call(tool, projectId=pid, **a)
    doc = call("getCurrentDocument")
    for z in doc["zoomRanges"]:  # the zooms planned from the clicks; the film's own are placed below
        call("removeModifier", id=z["id"])
    call("setEditorSettings", **LOOK)
    first, asset = doc["clips"][0]["id"], doc["primaryAssetId"]

    # The timeline: title card, the cuts, end card. `starts` is where each cut begins on the film.
    title = call("importMedia", path=os.path.join(EDIT, "cards", name + "-title.mp4"), kind="video")["assetId"]
    end = call("importMedia", path=os.path.join(EDIT, "cards", name + "-end.mp4"), kind="video")["assetId"]
    call("setClipRange", clipId=first, sourceStartSec=f["cuts"][0][0], sourceEndSec=f["cuts"][0][1])
    call("insertClip", assetId=title, beforeClipId=first)
    for a, b in f["cuts"][1:]:
        call("insertClip", assetId=asset, sourceStartSec=a, sourceEndSec=b)
    call("insertClip", assetId=end)
    t, starts = cards[name + "-title"]["seconds"], []
    for a, b in f["cuts"]:
        starts.append(t); t += b - a
    end_at, total = t, t + cards[name + "-end"]["seconds"]

    def at(sec):  # a second of the take -> a second of the film
        for (a, b), s in zip(f["cuts"], starts):
            if a - 1e-6 <= sec <= b + 1e-6:
                return round(s + sec - a, 3)
        raise ValueError(f"{name}: {sec} s of the take is cut out of the film")

    for a, b, scale, cx, cy, *hide in f["zooms"]:  # "hide": the pointer is idle there, and in the way
        call("addZoom", startSec=at(a), endSec=at(b), customScale=scale, focus=dict(cx=cx, cy=cy), focusMode="manual",
             hideCursor=bool(hide))
    shown = None
    for a, b, words in f["captions"]:  # a caption carried over a cut does not animate in again
        call("addAnnotation", startSec=at(a), endSec=at(b), text=words,
             animation="none" if words == shown else "rise", **CAPTION)
        shown = words
    call("addAnnotation", startSec=starts[0], endSec=end_at, text=PAPER, **CREDIT)

    path = os.path.join(EDIT, name + ".mp4")
    if not os.environ.get("RR_DEMO_NO_EXPORT"):
        call("exportVideo", path=path, quality="good", fps=60)
    sheet = call("getContactSheet", count=24)
    json.dump(dict(projectId=pid, film=path, seconds=round(total, 2), cuts=f["cuts"], starts=starts,
                   sheet=sheet.get("_images")), open(os.path.join(EDIT, name + ".json"), "w"), indent=1)
    print(name, round(total, 2), "s", sheet.get("_images"))


if __name__ == "__main__":
    with OpenScreen(os.path.join(EDIT, "os"), image_dir=os.path.join(EDIT, "frames")) as o:
        for name in sys.argv[1:] or FILMS:
            build(o, name, FILMS[name])
