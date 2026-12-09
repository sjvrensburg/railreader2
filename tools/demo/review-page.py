#!/usr/bin/env python3
"""Builds a review page for a take: preview video, contact sheet, manifest and input log.

    review-page.py <take dir>

Writes <take>/review.html (full page, for the localhost file server) and
<take>/review-artifact.html (body-only fragment with everything embedded as data URIs, for
publishing as an artifact). The preview is downscaled to keep the embedded page a few MB.
"""
import base64, html, json, os, subprocess, sys

T = os.path.abspath(sys.argv[1])
manifest = json.load(open(os.path.join(T, "manifest.json")))
embed = os.path.join(T, "embed.mp4")
if not os.path.exists(embed):
    subprocess.run(["ffmpeg", "-v", "error", "-y", "-i", os.path.join(T, "export.mp4"),
                    "-vf", "scale=960:-2", "-r", "30", "-crf", "27", "-preset", "fast", "-an", embed], check=True)


def data(path, mime):
    return f"data:{mime};base64," + base64.b64encode(open(path, "rb").read()).decode()


steps = [json.loads(l) for l in open(os.path.join(T, "input.jsonl")) if '"step"' in l]
rows = "".join(f"<tr><td>{s['t']:.1f}s</td><td>{html.escape(s['name'])}</td></tr>" for s in steps)
video = data(embed, "video/mp4")
sheet = data(os.path.join(T, "sheet.jpg"), "image/jpeg")

body = f"""
<style>
  .rv {{ font-family: Inter, system-ui, sans-serif; color: #13120f; background: #efece4;
        max-width: 1100px; margin: 0 auto; padding: 24px 16px 64px; }}
  .rv h1 {{ font-family: 'Instrument Serif', Georgia, serif; font-weight: 400; font-size: 2rem; margin: 0 0 4px; }}
  .rv h2 {{ font-family: 'Instrument Serif', Georgia, serif; font-weight: 400; font-size: 1.4rem; margin: 32px 0 8px; }}
  .rv .sub {{ color: #6c6a62; margin: 0 0 20px; }}
  .rv video, .rv img {{ width: 100%; max-width: 100%; border-radius: 10px; border: 1px solid #e4dfd4; }}
  .rv table {{ border-collapse: collapse; }} .rv td {{ padding: 3px 14px 3px 0; font-size: 0.9rem; }}
  .rv td:first-child {{ color: #6c6a62; font-variant-numeric: tabular-nums; }}
  .rv .note {{ background: #f6f3eb; border: 1px solid #e4dfd4; border-radius: 10px; padding: 12px 16px; font-size: 0.9rem; }}
</style>
<div class="rv">
  <h1>Demo take review — {html.escape(manifest['script'])}</h1>
  <p class="sub">{html.escape(manifest['document'])} · {manifest['duration_s']} s · {manifest['display']} ·
     recorded {html.escape(manifest['t0_utc'][:19])} UTC · {html.escape(manifest['recorder'])}</p>
  <div class="note">Raw take with OpenScreen's default look (wallpaper, auto-zooms). The film edit replaces
     the look, removes the auto-zooms and adds cuts, captions, cards and voice-over. Preview is 960×540/30;
     the master <code>export.mp4</code> beside this page is 1080p/60.</div>
  <h2>Preview</h2>
  <video controls preload="metadata" src="{video}"></video>
  <h2>Contact sheet (every ~3.5 s)</h2>
  <img src="{sheet}" alt="contact sheet">
  <h2>Named steps</h2>
  <table>{rows}</table>
</div>
"""

open(os.path.join(T, "review-artifact.html"), "w").write(body)
open(os.path.join(T, "review.html"), "w").write(
    "<!doctype html><html><head><meta charset='utf-8'><meta name='viewport' content='width=device-width, initial-scale=1'>"
    f"<title>Take review — {html.escape(manifest['script'])}</title></head><body>{body}</body></html>")
print(os.path.join(T, "review.html"))
