# Using PP-DocLayoutV4 as the Layout Model

RailReader2 ships with **Docling Heron-INT8** as its default layout model.
**PP-DocLayoutV4**, from the PaddleOCR family (released December 2026), is
bundled beside it (INT8, for the CPU). You can choose it for every document, and
RailReader2 uses it by itself on processors that
[can't run Heron-INT8 correctly](heron-layout-model.md#processors-without-vnni). It succeeds PP-DocLayoutV3: if you use V3, switch to V4.

---

## When to choose V4

V4 decides the **reading order itself**, as V3 did, instead of leaving it to the
geometric XY-Cut++ resolver that Heron and PP-DocLayout-S use. It gets reading
order right more often than both:

| Measured on 344 academic pages | Blocks read out of order |
|---|---|
| PP-DocLayoutV4 (INT8) | 0.05 % |
| PP-DocLayoutV4 (FP32) | 0.12 % |
| PP-DocLayoutV3 | 0.37 % |
| XY-Cut++ (Heron / PP-S) | 0.2–0.4 % |

Against V3 it is also:

- **Faster.** The INT8 model takes about 0.44× V3's CPU time per page; Heron-INT8
  takes about 0.35×. On a GPU, V4 runs about 5× faster than on the CPU.
- **More robust** on rotated, skewed, noisy or low-resolution scans: it finds
  the same blocks as on a clean page more often, and their order changes less.
- **Better on charts**: it finds figure titles and splits multi-panel figures.

It also detects **rotated block outlines** (shown in the debug overlay).

**When to keep Heron.** V4 splits a **screenshot of an app** into its individual
buttons, menus and fields, where Heron and V3 see one image. Rail mode then
stops on every control. For software manuals and how-to guides, stay with
Heron.

---

## Install

### From Settings (recommended)

1. **File → Settings…** (`Ctrl+,`), turn on **Show advanced settings**, and open
   **Layout Model**.
2. Choose **PP-DocLayoutV4 (model reading order)** and press **Download model**.
   This installs the INT8 CPU model (~62 MB, `PP-DocLayoutV4-int8.onnx`) into
   your config folder and checks its SHA-256.
3. Restart RailReader2.

**For the GPU:** under **Performance**, turn on GPU acceleration and press
**Download GPU model** to install the FP32 model (~136 MB,
`PP-DocLayoutV4.onnx`). The GPU uses FP32 because the reduced-precision
variants detect blocks less reliably on the GPU. If only the FP32 file is
installed, V4 runs it on the CPU too, more slowly.

### Helper script (source build)

```bash
./scripts/download-model.sh v4        # INT8, CPU (~62 MB)
./scripts/download-model.sh v4-gpu    # FP32, GPU (~136 MB)
```

### Direct download

| File | URL |
|---|---|
| `PP-DocLayoutV4-int8.onnx` (save it under this name) | https://huggingface.co/stefanj0/PP-DocLayoutV4-int8-onnx/resolve/main/PP-DocLayoutV4-int8-v2.onnx |
| `PP-DocLayoutV4.onnx` | https://huggingface.co/stefanj0/PP-DocLayoutV4-ONNX/resolve/main/PP-DocLayoutV4.onnx |

These are ONNX exports of
[PaddlePaddle/PP-DocLayoutV4_safetensors](https://huggingface.co/PaddlePaddle/PP-DocLayoutV4_safetensors)
(Apache-2.0); the original release has no ONNX file. Put them where the other
models go (the first match wins):

| OS      | Recommended folder |
|---------|--------------------|
| Linux   | `~/.config/railreader2/models/` |
| macOS   | `~/Library/Application Support/railreader2/models/` |
| Windows | `%APPDATA%\railreader2\models\` |

---

## Switch by editing `custom_layout_model.json`

In the same config folder, set:

```json
{
  "enabled": false,
  "builtin_analyzer": "PpDocLayoutV4"
}
```

Valid values: `"Heron"` (default), `"PpDocLayoutV4"`, `"PpDocLayoutS"`,
`"PpDocLayoutV3"`. Restart after editing. The CLI reads the same file; its
`references --layout` option also accepts `v4`.

---

## If the model is missing

The app never stops for a missing model. It falls back, with a line in the
diagnostic log, to the closest model that is installed:

| Chosen | Tried in order |
|---|---|
| PP-DocLayoutV4 | V4 → V3 → Heron |
| PP-DocLayoutV3 | V3 → V4 → Heron |
| Heron | Heron → V4 → V3 |
| PP-DocLayout-S | PP-S → Heron → V4 → V3 |

V4 and V3 fall back to each other first because both supply reading order and
use the same block classes.

---

## Coming from V3

If V3 is running on the CPU, RailReader2 suggests a faster model at startup
(and in **Settings → Models**): **switch to V4** first, **switch to Heron**
second. If V3 is on the GPU, you are offered V4 once. Nothing switches without
your click, and V3 stays selectable as *PP-DocLayoutV3 (legacy)*.

Expect rail stops to differ slightly after switching: V4 draws some blocks at a
different granularity (for example, it splits a multi-panel figure).
