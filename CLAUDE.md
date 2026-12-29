# CLAUDE.md

Guidance for Claude Code when working in this repository. Per-feature detail is in [docs/dev/](docs/dev/): **read the file for the area you are changing before you change it** (table below).

## Project Overview

**railreader2** is a desktop PDF viewer with AI-guided "rail reading" for high magnification viewing. C# on .NET 10, Avalonia 12 (UI), PDFium (PDF rasterisation), SkiaSharp 3 (GPU rendering through Avalonia's Skia backend) and ONNX layout detection (Docling Heron INT8 by default, the only bundled model; PP-DocLayoutV4, PP-DocLayoutV3 (legacy) and PP-S are downloads).

## Build and Development Commands

**Prerequisites**: .NET 10 SDK (all projects target `net10.0`).

```bash
# Build app + CLI + tests (default solution)
dotnet build RailReader2.slnx

# Run the application (-- separates dotnet args from app args)
dotnet run -c Release --project src/RailReader2 -- <path-to-pdf>

# Run without arguments (shows welcome screen)
dotnet run -c Release --project src/RailReader2

# Run the CLI headless tool
dotnet run -c Release --project src/RailReader2.Cli -- render <pdf> --output-dir ./out
dotnet run -c Release --project src/RailReader2.Cli -- structure <pdf> --output out.json
dotnet run -c Release --project src/RailReader2.Cli -- annotations <pdf> --include-text --output ann.json
dotnet run -c Release --project src/RailReader2.Cli -- vlm <pdf> --output vlm.json
dotnet run -c Release --project src/RailReader2.Cli -- export <pdf> --no-vlm --output doc.md
dotnet run -c Release --project src/RailReader2.Cli -- ocr <pdf> --pack tiny        # writes <name>_ocr.pdf

# Run tests (Core tests live upstream in RailReaderCore)
dotnet test tests/RailReader.Export.Tests      # export, CLI, library, updates, services
dotnet test tests/RailReader2.UiTests          # the real window, headless

# Run specific test class
dotnet test tests/RailReader.Export.Tests --filter "ClassName=RailReader.Export.Tests.HeadingLevelResolverTests"

# Run specific test method
dotnet test tests/RailReader.Export.Tests --filter "FullyQualifiedName~TestMethodName"

# Regenerate README/website screenshots from the real UI (headless, writes into docs/img/)
dotnet run --project src/Tools/RenderHarness.Headless -c Release            # all shots
dotnet run --project src/Tools/RenderHarness.Headless -c Release --only rail_mode

# Publish self-contained release
dotnet publish src/RailReader2 -c Release -r linux-x64 --self-contained   # Linux
dotnet publish src/RailReader2 -c Release -r win-x64 --self-contained     # Windows

# Download ONNX model (required for AI layout)
./scripts/download-model.sh
```

**Always use `-c Release`** — debug builds are significantly slower.

## Architecture

```
RailReader2.slnx                  # Default: app + CLI + screenshot tool + tests
├── src/RailReader2/              # Thin Avalonia UI shell
├── src/RailReader2.Cli/          # Headless CLI tool (zero Avalonia)
├── src/RailReader2.References/   # Reference resolver (ReferenceIndex), shared by app + CLI
├── src/RailReader2.Library/      # Library search index (SQLite FTS5) — LibraryIndex/Indexer/Query/Writer, shared by app + CLI (Core-only)
├── src/RailReader2.Mcp/           # railreader2-mcp: small NativeAOT MCP server (Library-only) that ships inside the app's packages
├── src/RailReader2.Shared/       # OcrTextLayer, PortalSet, ViewRotationStore, ReadingPackage — shared by app + CLI (Core-only)
├── src/Tools/RenderHarness.Headless/ # Headless doc-screenshot generator (references the GUI project)
├── tests/RailReader.Export.Tests/ # xUnit tests for the upstream Export package (Core tests live upstream)
└── tests/RailReader2.UiTests/    # xUnit tests that drive the real main window under Avalonia.Headless
```

The portable core (`RailReader.Core`, `.Core.Pdfium`, `.Core.Analysis`, `.Core.Analysis.WebGpu`, `.Renderer.Skia`, `.Core.Vlm.OpenAI`, `.Core.Vlm.Anthropic`, `.Core.Ocr.RapidOcr`, `.Export`) lives in the separate [RailReaderCore](https://github.com/sjvrensburg/RailReaderCore) repository and is consumed here as NuGet packages. **Update all of them to the same version together.** Types such as `DocumentController`, `DocumentModel` (`DocumentState` in older notes), `Viewport`, `AppConfig`, `AnnotationService`, `LayoutAnalyzer`, `SkiaPdfService`, `OverlayRenderer` and `RailReaderLogging` come from there. Core grants `InternalsVisibleTo` to `RailReader2`, `RailReader2.Cli`, `RailReader.Export` and `RailReader.Export.Tests` only.

`DocumentController` (Core) is the facade; `MainWindowViewModel` (partials by feature) is a thin wrapper for Avalonia concerns. A `DocumentModel` holds per-document state (PDF, caches, annotations, display prefs); a `Viewport` holds one view of it (camera, page, rail, size). Two tabs of one file share a `DocumentModel`.

### Where the detail is

| Changing | Read |
|---|---|
| Window, view models, tabs and panes, Settings, task cards, config files | [docs/dev/ui-shell.md](docs/dev/ui-shell.md) |
| Page drawing, GPU tiles, continuous scroll, freeze panes, colour effects | [docs/dev/rendering.md](docs/dev/rendering.md) |
| Layout models, OCR, GPU acceleration, VLM, debug overlay, advisories | [docs/dev/layout-and-ocr.md](docs/dev/layout-and-ocr.md) |
| Rail mode, reading guide, view rotation | [docs/dev/reading.md](docs/dev/reading.md) |
| Annotations, comments, text layers, spell check, stylus, encrypted PDFs | [docs/dev/annotations.md](docs/dev/annotations.md) |
| Portals, auto-pinning, document identity | [docs/dev/portals.md](docs/dev/portals.md) |
| Library search, `.railreading` packages, in-app updates | [docs/dev/library-and-packages.md](docs/dev/library-and-packages.md) |
| CLI, MCP server, Markdown export, screenshots, release packaging | [docs/dev/cli-and-tools.md](docs/dev/cli-and-tools.md) |
| Releases and the Store | [DISTRIBUTION.md](DISTRIBUTION.md) |

Put new feature detail in those files. Add to this one only a rule that applies widely or prevents a serious mistake.

### Tests

- `tests/RailReader.Export.Tests/`: export, CLI, library, references, updates, shell services. A test that writes a PDF with SkiaSharp holds `TestPdf.Exclusive()` while it does (parallel writing corrupts text on Windows).
- `tests/RailReader2.UiTests/`: the real `MainWindow` and view model under Avalonia.Headless with real Skia drawing. A test body runs inside `UiThread.Run` and uses `AppSession` (key presses, drags, generated PDFs); wait with `UiThread.WaitFor`, never a fixed sleep. A failing test prints the recent app log. Tests pass with or without a layout model on disk (CI has none).
- Core's own tests live upstream.
- **Setting `XDG_CONFIG_HOME` does not redirect the app's config folder.** The UI tests redirect it through Core's internal test hook; the RenderHarness writes to the real one unless `HOME` is changed.

## Thread Safety

- **UI thread**: All Avalonia UI, keyboard/mouse, state building, and the PDFium calls the shell makes itself (text, links, outline)
- **Composition thread**: `CompositionCustomVisualHandler.OnRender()` draws via Skia. Receives immutable state snapshots from UI thread via `SendHandlerMessage()`. Disposes retired `SKImage` instances. Never accesses `DocumentModel` directly.
- **Analysis Worker**: Two dedicated stage threads (Core 0.57.0+), each fed by its own `Channel<T>` — an OCR stage and a layout-inference stage. `AnalysisWorker.Submit` routes a request that already carries char boxes straight to layout, so a scanned page's recognition never blocks another document's inference. **Results arrive out of submission order** — every `AnalysisResult` carries its own `(file, page, params)` key, so nothing downstream may depend on ordering. A request the analyzer failed (or that was stranded by a fatal analyzer startup failure) is reported through `AnalysisWorker.PollFailure()` (Core 0.77.0) and drained inside `PollAnalysisResults`; a view waiting on it is resubmitted once, then gives up and clears its rail. `DocumentController.ResultAvailable` fires for failures too, so the shell's handler must only poll, never assume a result — it does (`OnAnalysisResultAvailable`).
- **Thread pool**: `RenderPagePixmap()` and DPI upgrades via `Task.Run()`
- **Shutdown** (Core 0.83.1, #276): `DocumentController.Dispose` → `AnalysisWorker.Dispose` cancels the in-flight inference and waits up to `AnalysisWorker.ShutdownTimeout` (5 s) for both stage threads to release their ONNX Runtime sessions. Before that, a close during GPU analysis let the process tear down native libraries under a live WebGPU session — SIGSEGV in `libnvidia-glcore` or a jump to null, 12/20 fast closes on Heron FP32. Don't make the window close skip `vm.Dispose()`.
- **Critical**: PDFium is not thread-safe even across documents, so every PDFium call must run inside Core's process-wide `lock (PdfiumGate.Lock)`. Core's own services (rendering, text, links, outline, annotation read/write/export) already take it, which is why page renders and the annotated-PDF export can run on the thread pool; never P/Invoke PDFium from the shell outside that gate. Hand a background job a snapshot of any live model state it reads (the annotated export copies the annotation lists on the UI thread first), not the live collections. Never modify `DocumentModel` from the analysis worker — use `IThreadMarshaller` to post to UI thread. Never dispose `SKImage` on the UI thread if the composition thread may still be drawing it — use `RetireImage` message for deferred disposal.
- **In-document search competes for the PDFium gate** (#301): the Search pane extracts every page's text on the UI thread, so while it runs `MainWindowViewModel.BeginSearchWork()` holds back background read-ahead and the library backfill (measured on a 615-page book during library indexing: 10.6–12.0 s → 3.7–6.7 s). Foreground library jobs (the document just opened) are not held. **Progressive search** (Core 0.89.0): the pane searches from the library hit's page (or the current page) forwards and wraps, `FinalizeSearch`es as soon as a match is found (for a library hit, only one on or after its page, or the view would bounce), then installs the full list with `SearchService.UpdateMatches`, which keeps the active match and never navigates; the counter reads "Searching…" in between (`_filling`). On the 615-page book a library hit's highlight shows in ~50 ms instead of after the whole search.
- The `DocumentModel` analysis cache is written via UI thread marshalling, read during animation frame polls — no locks needed.

## Rules that prevent real mistakes

**Images and drawing**
- Apply the camera inside the Skia draw calls, never as an Avalonia `MatrixTransform` (it jitters on Windows).
- `SKImage.FromBitmap()` runs on the UI thread. A tile's `Subset` must live as long as its GPU texture, and a `TileSet` keeps its `Source` referenced; breaking either has crashed the app.
- Avoid `SaveLayer` per frame except where `PdfPageLayer` already uses it for blur.

**Timers and idle cost**
- **`DispatcherTimer` is expensive on Avalonia 12 / X11**: about 16–19 ms of UI-thread time per tick, whatever the tick does. Never leave one running in a steady state. Prefer a push callback or the animation-frame loop, start it only when there is work, and use ≥ 500 ms if you must poll. Short-lived timers, or ones behind a modal overlay, are fine.
- Never leave an indeterminate `ProgressBar` attached, even hidden: it keeps the dispatcher spinning. Progress bars here are determinate.
- If the app is warm at rest, start with `top -H -p <pid>`: a busy main thread is this kind of bug.

**Input and focus**
- Host input acts on `controller.FocusedViewport`, not `ActiveTab`: with split panes or tear-off windows they can be different documents.
- Page stepping goes through `MainWindowViewModel.StepPage`, so it stays out of Back/Forward history.
- Pen and stylus detection only adds behaviour; it never gates the mouse paths.
- There is deliberately no cell-by-cell table navigation. Don't add it back.

**Reader's data**
- Only the app calls `DocumentIdentity.Resolve`; the CLI uses `ReadOnlyResolver` or `Lookup`. The app never calls `Refresh()`. `OpenDocument` resolves the identity before loading annotations: keep that order.
- Never overwrite an existing PDF when importing a package: its notes, portals and rotation would pass to the new file.
- Never hand-clone an annotation into a document (`CloneForPaste` resets `/NM`; a duplicate is silently dropped). Refuse merges the store can't write back.
- Ink can hold several strokes: read `FreehandAnnotation` through `Strokes()`, not `Points` alone.
- Never write a plaintext copy of an encrypted PDF, index its text or make a thumbnail of it.
- Never put the reader's account name into annotations without asking.
- Never pass reader input to FTS5 `MATCH`; go through `LibraryQuery`. `LibraryWriter` is the only writer of the index.
- Library results sent to AI tools never include file paths or hidden documents, and the consent switch fails closed.
- No network request for updates before the reader has answered the prompt; parse nothing before its signature is checked; the Store build never checks.
- Never hand one VLM provider's key to another.
- Save config-dir JSON through Core's `JsonSidecar`.
- Don't make closing the window skip `vm.Dispose()`: native GPU sessions must be released first.

**Layout, OCR and GPU**
- Layout and OCR never both run on the GPU. Decide from `CustomLayoutModelLoader.ResolveModel(...).IsGpu`, not from the config's shape.
- `Active*` properties say what is running now (frozen at startup); settings are what a restart would use. Don't mix them.
- Never hand an OCR or layout service a model that isn't on disk: resolve it first (`ResolveOcrModelSet`, `LayoutModelLocator.FindCpuModel`).
- Reference resolution abstains rather than guesses. Measure changes with `scripts/references-benchmark.sh`, and library ranking with `library bench`.

**UI conventions**
- Bindings are compiled by default (`AvaloniaUseCompiledBindingsByDefault`).
- Put a new setting in the advanced view (`adv` class) unless most readers will want it. OCR options go on Scanned Pages, GPU options on Performance. Style selectors in the Settings window start with `Window`, not `v|SettingsWindow`. Don't put `adv`/`simple-only` on a control whose `IsVisible` code also sets.
- A message the reader must not miss (a failure, a question, a result they wait for) goes through `ShowNotice`; `ShowStatusToast` is only for small confirmations. One-shot delays use `UiDelay`, not `DispatcherTimer`.
- A notice's action opens a task card, not a Settings page. Anything that asks the reader to restart offers **Restart now**.
- Text sizes follow the UI font scale (`RelativeFontSizeConverter`), and buttons get minimum sizes, not fixed ones. Check layouts at scale 2.0 in a short window.
- Popups have their own visual root and don't inherit the font size: set it.
- Async event handlers go through `UiTask.Run`, so an exception can't end the app.
- `docs/user-guide.md` and the hand-maintained `docs/guide.html` say the same thing: update both.

## Configuration

`~/.config/railreader2/config.json` (Linux), `%APPDATA%\railreader2\config.json` (Windows), `~/Library/Application Support/railreader2/config.json` (macOS). Core's `AppConfig` holds the main settings; app-only settings live in small `*_prefs.json` files beside it. Details: [ui-shell.md](docs/dev/ui-shell.md).

## Key Development Notes

- PP-DocLayoutV3 outputs `[N, 7]` tensors with reading order as the 7th column (Global Pointer Mechanism). Heron and PP-S output `[N, 6]` without reading order; reading order is determined post-inference via XY-Cut++
- `PdfOutlineExtractor` uses direct PDFium P/Invoke (`FPDF_*`/`FPDFBookmark_*`) since PDFtoImage doesn't expose bookmarks
- `PdfiumResolver.Initialize()` must be called before any PDFium P/Invoke — registers a `DllImportResolver` that maps "pdfium" to the correct platform-specific native library (pdfium.dll / libpdfium.so / libpdfium.dylib). Called in the GUI entry point
- ONNX runtime pre-loading in `LayoutAnalyzer` static constructor handles Linux (.so) and macOS (.dylib); Windows uses OnnxRuntime's own resolver
- SkiaSharp 3.x explicitly overrides Avalonia's bundled SkiaSharp 2.88 — required for `SKRuntimeEffect.CreateColorFilter()`
- DISTRIBUTION.md documents the release process for all channels (GitHub, Microsoft Store)
- `scripts/`: `download-model.sh` (downloads Heron-INT8 + PP-DocLayoutV3 ONNX models), `references-benchmark.sh`, and the in-app update release helpers `generate-update-signing-key.sh` (one-time) / `write-update-manifest.py` (CI)
- `CleanupService.RunCleanup()` runs at startup and via Help menu (removes cache, temp, old logs)
- `SplashWindow` shows during startup; heavy init deferred via `Dispatcher.Post` at Background priority
- `window.Opened` can fire before `OnLoaded` wiring — guard against this in startup sequencing
- Accessibility/automation: `DocumentViewportAutomationPeer` (on `ViewportPanel`) exposes viewport state to AT-SPI/UIA; chrome carries `AutomationProperties.Name`/`AutomationId`. Inert with no a11y client connected. Avalonia's AT-SPI backend ignores `AutomationProperties.LiveSetting` (Windows/UIA only) — Linux line-advance announcements come from the peer raising `NameProperty`. The peer reads structured state from RailReaderCore's `RailReader.Core.Commands` API (`GetReadingPosition` for the rail line, `GetPageDescription` for the page outline) and is announced via the `PageChanged`/`ReadingPositionChanged` controller callbacks; all extraction is cached on the UI thread so D-Bus-thread queries only read cached strings. `NavigateToRole` (semantic jumps) is AT-SPI-actionable through its Navigation-menu items

## Releases

A `v*` tag runs `.github/workflows/release.yml`, which first runs all of `test.yml`. `main` takes changes by pull request with five required checks; if a job in `test.yml` is renamed, update the branch protection too.
- `.iss` paths are relative to the `.iss` file. The Store needs the version's fourth part to be `0` (CI forces it).
- The Store rejects a second, hidden `Application` in the MSIX manifest: `railreader2-mcp.exe` is an execution alias on the main one.
- `<Version>` in `RailReader2.csproj` is the single source of truth.

## Debugging

`Shift+D` shows the debug overlay (blocks, confidence, reading order, the models in use). Rail mode starts above 3x zoom; if no blocks are found, run `./scripts/download-model.sh`. Logs are in `session.log` in the config folder. Timing: `RR_FRAME_TIMING=1`, `RR_GPU_UPLOAD_TIMING=1`, `RR_SEARCH_TIMING=1`. `RR_DISABLE_LIBRARY_INDEX=1` and `RR_DISABLE_UPDATES=1` switch those features off.
