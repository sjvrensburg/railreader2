# railreader2 User Guide

Everything you need to know to get the most out of railreader2.

> **Web version:** This guide is also available as an [HTML page](https://sjvrensburg.github.io/railreader2/guide.html) with inline screenshots and lightbox image viewing.

## Contents

1. [Getting Started](#getting-started)
2. [Basic Navigation](#basic-navigation)
3. [Rail Mode](#rail-mode)
4. [View Rotation](#view-rotation)
5. [Auto-Scroll](#auto-scroll)
6. [Jump Mode](#jump-mode)
7. [Line Focus & Highlight](#line-focus--highlight)
8. [Freeze Panes](#freeze-panes)
9. [Colour Effects](#colour-effects)
10. [Search](#search)
11. [Library Search](#library-search)
12. [Annotations](#annotations)
13. [PDF Links](#pdf-links)
14. [Text Selection](#text-selection)
15. [Bookmarks](#bookmarks)
16. [Index Pane](#index-pane)
17. [Comments](#comments)
18. [Portals](#portals)
19. [Copy as LaTeX (VLM)](#copy-as-latex-vlm)
20. [CLI Tool](#cli-tool)
21. [Settings](#settings)
22. [Troubleshooting](#troubleshooting)
23. [Keyboard Shortcuts](#keyboard-shortcuts)
24. [Menu Bar](#menu-bar)

---

## Getting Started

### Download and install

The AI layout model is bundled in all packages.

- **Linux:** Download `railreader2-x86_64.AppImage` from [GitHub Releases](https://github.com/sjvrensburg/railreader2/releases/latest), make it executable (`chmod +x railreader2-x86_64.AppImage`), and run it.
- **Windows (Microsoft Store):** Install directly from the [Microsoft Store](https://apps.microsoft.com/store/detail/9P9J8KZ6RVZP) for automatic updates, no SmartScreen warnings, and clean install/uninstall. The Store release may lag behind the GitHub release by a few days due to certification review.
- **Windows (standalone installer):** Download `railreader2-setup-x64.exe` from [GitHub Releases](https://github.com/sjvrensburg/railreader2/releases/latest) and run it. Optionally associate `.pdf` files during setup. This always has the latest version immediately.

### Updates

A few seconds after its first start, RailReader2 asks whether it should check for a new version once a day. Until you say yes it makes no network requests. The check asks GitHub for the latest release and sends nothing about you or your documents. Change your answer under **Settings → Reading → Updates**, or check any time with **Help → Check for Updates…**.

When there is a new version:
- **AppImage:** RailReader2 downloads the new AppImage, checks it against the signed release information, and replaces the file you run. **Restart Now** reopens it at the document you were reading. If it can't write to the AppImage's folder, it points you to the download page instead.
- **Windows installer:** RailReader2 downloads and checks the new installer, then installs it silently when it closes. **Restart and Install** closes RailReader2, installs and reopens it; **Install When I Close** waits until you're done.
- **Linux tarball:** you're pointed to the release page to download the new archive.
- **Microsoft Store:** the Store updates RailReader2; **Help → Check for Updates…** opens its Store page.

**Skip This Version** stops the daily check mentioning that version. Your annotations and settings are saved before any restart.

### Opening a PDF

Use **File > Open** or press `Ctrl+O` to open a PDF, or drag one (or several) from your file manager onto the window — each opens in its own tab, and a dropped `.railreading` package is imported as from File > Open. (An image dropped on a page is [placed there](#adding-images).) You can also pass a file path as a command-line argument. When no file is open, a welcome panel shows an **Open a PDF…** button and a few quick hints for getting started with rail reading. Once you have opened some documents, it also lists your **recent documents** — each with a picture of its first page, how far you've read ("page 41 of 230") and how many notes it has — and a box for [searching all of them](#library-search). Click a document to open it where you left off. To take one off the list, right-click it and choose **Remove from Recent Documents**, or use **File > Recent Files > Remove from Recent**. This only shortens the list: the document's notes, portals and library entry stay.

### First steps

Once a PDF is open, scroll through pages with `PgDn`/`PgUp`, zoom with `+`/`-` or mouse wheel, and pan by dragging. When you zoom past 3x, **rail mode** activates automatically — this is where the AI-guided reading begins. Press `R` to [start rail reading at the current zoom](#start-rail-here-any-zoom) instead.

---

### Messages

Messages that matter appear as cards at the bottom left of the page: something failed (red), needs your attention or an answer (amber), or finished or couldn't be done (blue). Red and amber cards stay until you answer or close them. Blue ones go after a few seconds, but not while you point at them or while you are in another program. Small confirmations, such as the name of the colour effect you just chose, show briefly in the status bar instead (in fullscreen, where there is no status bar, as a card).

## Basic Navigation

### Zoom and pan

**Mouse wheel** zooms towards the cursor. `+` and `-` keys zoom in and out. All zoom actions animate smoothly over ~180ms with cubic ease-out. Rapid scroll wheel inputs accumulate into the in-progress animation for fluid zooming. Press `0` to fit the page to the window. Use **View > Fit Width** to fill the viewport horizontally.

**Click and drag** to pan. Arrow keys also pan when not in rail mode.

### Page navigation

| Key | Action |
|-----|--------|
| `PgDn` / `PgUp` | Next / previous page |
| `Home` / `End` | First / last page |
| `Ctrl+G` | Go to a specific page number |
| `Space` | Next line (in rail mode) or next page |

> **Quick go-to:** Double-click the page number in the status bar to type a page number directly and press Enter to navigate.

> **Edge-hold page navigation:** When not in rail mode, holding `Down` or `S` at the bottom of the page for 400ms automatically advances to the next page. Similarly, holding `Up` or `W` at the top of the page goes to the previous page.

### Margin cropping

Press `Ctrl+Shift+M` to toggle **margin cropping**, or enable it in Settings. When on, fit/centre operations (the `0` key, plus the page-flip on edge-hold) target the detected content area instead of the full page, so whitespace margins don't waste screen space at high zoom.

The crop is computed from the analysed layout blocks and grows automatically as more pages are analysed — it never clips content.

Margin cropping never pushes you into rail mode: if the tighter fit would cross the rail zoom threshold, the fit is capped just below it. Toggling while zoomed past fit-width leaves your camera alone; the effect takes hold on your next fit or page flip.

### Minimap and outline

Press `Ctrl+M` to toggle the **minimap** — a page thumbnail in the corner. Click or drag inside it to navigate. Hover over the minimap to reveal the **grip handle** along the top edge and the **resize handle** at the corner pointing into the screen (top-left when docked bottom-right). Drag the grip to move, drag the resize handle to grow or shrink. The minimap maintains the page's aspect ratio, and both position and size persist across sessions.

When you enlarge the minimap past its thumbnail resolution, it transparently switches to rendering from the primary view's high-DPI page bitmap so the enlarged thumbnail stays crisp.

The **side panel** is a single-open accordion with six sections — **Outline**, **Bookmarks**, **Index**, **Search**, **Comments**, and **Portals**. Opening one section collapses the others, so the open section always fills the panel. Toggle the whole panel with the **sidebar button** (the panel icon at the left of the tab strip), or jump straight to a section: `Ctrl+Shift+O` opens **Outline** (table of contents — click entries to jump to sections), `Ctrl+Shift+B` opens **Bookmarks** (see [Bookmarks](#bookmarks)), `Ctrl+Shift+I` opens the **Index** pane (a browsable index of all detected figures, tables, and equations — see [Index Pane](#index-pane)), and `Ctrl+F` opens **Search**.

When you click an entry in any section — an outline heading, a search result, a bookmark, a figure — keyboard focus moves to the page, so scrolling immediately drives the document rather than the list. (In the Outline, arrow keys still browse the tree; only a mouse click hands focus to the page.)

### Multi-tab

Open multiple PDFs in tabs with `Ctrl+O`. Each tab has independent zoom, position, and analysis state. Switch tabs with `Ctrl+Tab` or by clicking. Drag tabs to reorder.

**Right-click any tab** to open a context menu with:
- **Duplicate Tab** — opens the same PDF in a new tab
- **Close Tab** — closes the tab

Opening a file that is already open — or duplicating a tab — does not load the PDF a second time. The two tabs share one underlying document: the PDF handle, the layout/text caches, and the annotations are shared (so there is no duplicate analysis work, and an annotation made in one tab appears in the other), while each tab keeps its own page, zoom, and rail position.

**Tab bar overflow:** When many tabs are open, they shrink with ellipsis text. Use the mouse wheel to scroll the tab bar horizontally, or click the overflow button (a downward chevron) at the end of the tab bar to see all tabs and jump to one.

Switching tabs automatically exits any active annotation mode to prevent accidental edits on the wrong document.

### Split panes and tear-off windows

To see one document at several positions at once — for example, keeping a figure in view while you read the text that discusses it — you can split the viewport:

- **Split Right** (View ▸ Split Editor ▸ Split Right, or `Ctrl+\`) adds another pane beside the current one. Panes sit side by side and are resized by dragging the splitter between them. Add as many as you like; close one with **Close Pane** (`Ctrl+Shift+\`), or **Close All Extra Panes** to return to a single view.
- **Move Pane to New Window** (in the same menu) tears the focused pane off into its own floating, always-on-top window for a second monitor.

Every pane and window is an independent viewport showing the same document with its own page, zoom, and rail position. **Click a pane to focus it** — keyboard, scroll, and menu commands then act on the focused pane. Closing all extra panes returns to a single view.

### Continuous scrolling

Off by default. Turn on **Scroll continuously from page to page** in Settings > Reading to let plain mouse-wheel scrolling in browse mode flow smoothly across page boundaries instead of jumping page to page — `Ctrl`+wheel still zooms. The minimap gains a thin document-position strip along its right edge while it's on. Rail mode is unaffected: it stays page-local, and the wheel still zooms at rail zoom regardless of this setting. Takes effect immediately, no restart.

---

## Rail Mode

Rail mode is the core feature of railreader2. When you zoom past the threshold (default 3x), the AI layout analysis detects text blocks and reading order, and navigation locks to those blocks. Non-active regions are dimmed so you can focus on the current block and line.

![Rail mode](img/rail_mode.png)
*Rail mode — line-by-line reading at high magnification with the current line highlighted*

### Free pan

Hold `Ctrl` and drag to temporarily pan freely, even zooming out below the rail threshold. While you pan, the page is drawn clean — the rail dim and line overlay are suppressed so nothing obscures the figure you're inspecting. This lets you quickly check a figure, equation, or footnote elsewhere on the same page without losing your place. Release `Ctrl` to snap back to your original reading position and zoom level.

To stay in free pan without holding the key, hold `Ctrl` on its own for about a second, until the **Free pan** banner at the top of the page says you can release it, and let go: free pan stays on, and plain drags pan freely (handy while you add notes or highlights around a figure). The banner stays while free pan is on. Tap `Ctrl` on its own to snap back. Pressing another key or clicking while holding `Ctrl` keeps the usual shortcut and drag behaviour, and doesn't end free pan. You can also go to another tab and come back: the page is as you left it, and `Ctrl` still takes you back to your line.

### Zoom position preservation

Zooming while reading a line now preserves your horizontal scroll position, so you can adjust magnification without losing your place in the text.

### Line-by-line navigation

| Key | Action |
|-----|--------|
| `Down` / `S` | Next line |
| `Up` / `W` | Previous line |
| `Right` / `D` | Hold to scroll forward along the line |
| `Left` / `A` | Hold to scroll backward |
| `Home` / `End` | Snap to start/end of current line |

When you reach the last line of a block, pressing `Down` advances to the next navigable block. At the last block on a page, it advances to the next page.

### Click to jump

Click on any detected block in rail mode to jump directly to it. The view snaps to the line you clicked and keeps your place along it; press `Home` for the start of the line.

### Start rail here (any zoom)

You don't have to zoom past the threshold to rail-read. Press `R` (or **Rail > Start Rail Here**) to start rail mode on the block nearest the centre of the view at your current zoom — the camera doesn't lurch to a higher magnification. To choose the starting block yourself, click the **Start rail here** button on the toolbar, then click where you want to begin. Press `R` again or `Escape` to leave.

### Horizontal scrolling

Holding `Right`/`D` scrolls horizontally along the current line with speed ramping — it starts slow and accelerates. `Ctrl + mouse wheel` also scrolls horizontally. The speed ramp time and max speed are configurable in Settings.

> **Tip:** Press `Shift+D` to toggle the debug overlay, which shows all detected layout blocks with their class labels, confidence scores, and reading order.

### Rail toolbar

When rail mode is active, a floating toolbar appears with **P** (auto-scroll), **J** (jump mode), **F** (line focus dim), and **H** (line highlight) toggle buttons, plus a speed/distance slider.

### Reading guide (experimental)

The reading guide is an **experimental** feature for reading at lower zoom, hidden unless you tick **Enable experimental features** under Settings > Reading (shown with **Show advanced settings**). Once enabled, turn it on with the **Reading guide** toolbar button, **Rail > Reading Guide**, or `K`. Click a word, then hold `Shift` and nudge the pointer like a joystick to carry a word-and-line highlight along the text at your reading pace; above the rail threshold the same nudge scrolls the rail. Settings > Reading > **Reading Guide** can switch it to simply marking the word under the pointer instead. Press `K` or `Escape` to leave the mode. It may change or be removed in a later release.

---

## View Rotation

Quarter-turn the whole displayed page — useful for sideways scans or a wide table laid out in landscape. Rotate with `Ctrl+R` (clockwise) / `Ctrl+Shift+R` (counter-clockwise), from the **View > Rotate** menu, or from a block's right-click context menu. Rotation is per-document (shared by every tab or pane viewing the same file) and persists across sessions.

In rail mode, if the current line lands on a block that's sideways relative to the page's rotation, a one-time message points you at `U` ("Rotate to Read Block") — pressing it rotates the whole page just enough to make that block upright and re-runs layout analysis on it, so you get real per-line detection instead of guessed geometry. Press `U` again once it's upright to reset rotation back to 0. A status bar badge shows the current rotation (e.g. "Rotated 90°") with a one-click reset button.

With the **PP-DocLayoutV4** layout model you don't have to wait for rail: when a page you open reads as turned on its side (a scan fed in sideways, say), a message offers to **rotate the view** the right way — once per page. Pages with an upright text layer are never offered a turn. The other layout models don't predict page orientation, so they don't show this.

**Annotations can't be authored while rotated** — the toolbar's Annotate button is greyed out and existing annotations aren't shown, because their stored geometry is always in the page's unrotated frame. Rotate back to 0° to see and edit them again.

---

## Auto-Scroll

Press `P` in rail mode to toggle **semi-automatic auto-scroll**. The view flows through prose line by line on its own — but instead of running unattended through the whole document, it **parks** (stops and waits for you) whenever it reaches something worth pausing on, then continues at your signal. This keeps the easy, mechanical part automatic while leaving the "am I done with this?" decision to you.

- **Where it parks:** auto-scroll stops on arrival at a non-prose block — a display equation, table, figure, or heading — and at the end of a column and a page. Continuous prose flows straight through, even across paragraph breaks.
- **Continuing:** while parked, press `D` or `S` (or `Right`/`Down`) to resume flow. The status bar and a small on-page banner show **"Parked — press D to continue"** so a stop never looks like a freeze.
- **Inspect while parked:** pan and zoom (and `Ctrl`+drag free-pan) stay fully live while parked, so you can study a parked equation or figure for as long as you like before continuing.
- **Reading beat:** within prose, a brief pause is held at the end of every line before moving to the next, giving your eyes time to settle. If the move between lines feels too quick, choose a slower **Reading pace** (Settings > Reading).
- **Speed:** adjust with the rail toolbar slider or the `[` / `]` keys; holding `D`/`Right` during flow temporarily boosts speed.
- **What parks:** the set of block types that park is configurable — Settings > Auto-Scroll > **Stop and wait at** (headings, equations, tables, figures by default; uncheck any to flow through it instead).
- **Auto-scroll trigger:** optionally, auto-scroll can start automatically after holding `D` or `Right` for a configurable delay. Enable this in Settings > Auto-Scroll > **Also start it by holding D or →**; the hold time is in the advanced view.
- **Stop:** press `Escape`, `P`, or an opposing navigation key (`Up`, `Left`) to exit auto-scroll entirely.

The status bar shows an **"Auto-Scroll"** indicator while flowing and **"Parked — press D to continue"** while stopped.

---

## Jump Mode

Press `J` in rail mode to toggle **jump mode**. Instead of continuous scrolling, `Right`/`D` and `Left`/`A` perform saccade-style jumps — advancing by a configurable percentage of the visible width (default 25%).

Hold `Shift` with `Right` or `Left` to perform a **short jump** at half the normal distance. This is useful for fine-grained positioning within a line.

This mimics natural reading eye movements and is useful for scanning text quickly. Adjust jump distance with `[` / `]` or in Settings > Reading (advanced view).

> **Note:** Auto-scroll and jump mode are mutually exclusive. Enabling one disables the other.

---

## Line Focus & Highlight

### Line focus dim

When enabled, line focus dim applies a smooth feathered dimming overlay to the entire page except the active line in rail mode. Non-active lines fade toward the background colour, reducing peripheral distraction while maintaining a clean visual transition.

![Line focus dim](img/line_focus_blur.png)
*Line focus dim — non-active lines are dimmed to reduce distraction*

Toggle with the `F` key, the **F** button on the rail toolbar, or in Settings > Reading > **Mark the line you're on**. In the advanced view, dim intensity is adjustable from 0 (off) to 1 (maximum), as is the line padding (how much extra space stays fully visible around the active line).

### Line highlight tint

The active line in rail mode can have a configurable colour tint applied as an overlay. This makes the current line stand out more clearly, especially at high magnification. Toggle independently with the `H` key or the **H** button on the rail toolbar. Line highlight works with or without line focus dim enabled.

Choose from five presets in Settings > Reading > **Highlight colour**:

| Tint | Description |
|------|-------------|
| **Auto** | Adapts to the active colour effect (amber tint for Amber, green for HighContrast/HighVisibility, etc.) |
| **Yellow** | Warm yellow highlighter |
| **Cyan** | Cool cyan tint |
| **Green** | Soft green tint |
| **None** | No tint — line is highlighted by dimming only |

Opacity is adjustable from 0.0 (invisible) to 1.0 (fully opaque) in the advanced view. The default is Auto at 25% opacity.

---

## Freeze Panes

Pin part of a page in place — like Excel's *Freeze Panes* — so a header row, a label column, or both stay visible while the rest of the page scrolls under them. It is **page-wide and works on any page**, not just detected tables, and it does not depend on table detection at all.

Open the **Freeze** button (the snowflake) on the toolbar — it is always available whenever a page is loaded — and pick a mode:

- **Rows** — then click in the page to freeze everything **above** a horizontal line.
- **Columns** — then click to freeze everything **left of** a vertical line.
- **Both** — then click to freeze above **and** left of a crossing point. Shortcut: press `Z` to arm "both" directly.

The pointer shows a guide line while a placement is armed; the click drops the split exactly where you point — there is no snapping to detected boundaries (which are sometimes wrong). The two axes compose: freeze rows first, then add a column freeze to build up to "both". The frozen strips stay pinned in place, re-rendered crisply as you zoom, while the body scrolls freely.

Each split pane and tear-off window freezes **independently**, and a freeze belongs to the page it was set on — it clears automatically when that view moves to another page. To release it, click **Unfreeze** in the Freeze flyout, use the **❄ Frozen — Unfreeze** chip that appears in the frozen pane's corner, or press `Z` again. Press `Escape` to cancel a placement you've armed but not yet dropped.

---

## Colour Effects

Four GPU-accelerated colour filters are available, applied only to PDF content (not the UI). Access via **View > Colour Effect**, Settings > Appearance, or press `C` to cycle through effects on the focused document.

Each document keeps its own colour effect independently — you can have one PDF in Amber and another in High Contrast. The effect is saved with the reading position and restored when you reopen the file.

| Effect | Description |
|--------|-------------|
| **Amber Filter** | Warm tint that reduces blue light and perceived haze. Good for extended reading. |
| **High Contrast** | White-on-black rendering with an S-curve for maximum contrast. Reduces glare. |
| **High Visibility** | Yellow-on-black for maximum legibility at the cost of colour information. |
| **Invert** | Simple colour inversion for dark backgrounds. |

<p align="center">
  <img src="img/colour_effects.png" alt="Amber colour filter" width="45%">
  &nbsp;
  <img src="img/colour_effect_high_contrast.png" alt="High contrast with rail mode" width="45%">
</p>

Each effect has adjustable intensity (0.0 to 1.0). Rail mode overlay colours automatically adapt to the active colour effect for readable contrast.

> **Tip:** Press `C` to quickly cycle through colour effects. The status bar briefly shows the active effect name.

---

## Search

Press `Ctrl+F` to open the **Search** section of the side panel (one of the accordion sections, alongside Outline, Bookmarks, Index, Comments, and Portals). Type your query — results appear automatically after a brief debounce. Clicking a result jumps to the match and hands keyboard focus back to the page.

![Search highlights](img/search_highlights.png)
*Search results — matches grouped by page in the sidebar, highlighted on the page in yellow with the active match in orange*

- **Results panel:** Matches are grouped by page with text snippets showing the match term in context (bolded). Click any result to jump directly to that match.
- **Navigate matches:** `Enter` / `Shift+Enter` in the search input, `F3` / `Shift+F3` globally, or the arrow buttons in the panel.
- **Case sensitivity:** Toggle with the `Aa` button.
- **Regex:** Toggle with the `.*` button for regular expression search.
- **Match count:** The panel shows the current match index and total count (e.g. "3 of 42").
- **Clear:** Click the clear button (✕) to remove all highlights and results, or press `Escape`.

---

## Library Search

Library search looks through every PDF you have opened in railreader2 at once. It finds words in the pages, the outline (table of contents), your notes and comments, comments that other people wrote into the PDF, your named bookmarks, file names, and the title, author and keywords stored in the PDF. Use it when you remember what a paper said but not which paper said it.

Open it with `Ctrl+Shift+F`, **File > Search Library…**, the search box on the welcome screen, or **Search all documents ↗** in the Search panel (which carries your search over). The Library window works with no document open, and stays open while you read.

### Typing a search

- Every word must appear on the page (or in the note): `bootstrap confidence band`.
- Put a phrase in quotes to find the words together: `"wild bootstrap"`.
- End a word with `*` to find words that start with it: `heterosced*`.
- Put `-` before a word to leave out results that contain it: `ridge -lasso`.
- Capitals and accents don't matter, and common word endings are matched loosely: `estimators` also finds *estimation*, and `diagnosing` finds *diagnosis*.

There is no special syntax to get wrong: any other punctuation is treated as ordinary text.

### Results

Results are grouped by document, the best match first, with up to three snippets each. Matched words are in bold, and each snippet says where it came from: *page 12*, *outline*, *your note*, *reviewer comment (name)*, *bookmark*, or *OCR text, unverified* for text that was read from a scanned page. A note's colour category is shown too, if you have given its colour a name (**Settings > Reading > Annotations**, advanced view).

Use the checkboxes to search only page text, notes and comments, the outline, or titles and file names; **Only documents with notes**; or, once you've named a colour, a single **colour category**.

Click a result, or move to it with the arrow keys and press `Enter`. The document opens (or its tab comes to the front) at that page:

- for a note or comment, the note is selected, as in the [Comments](#comments) panel;
- otherwise the Search panel opens with your words highlighted on that page. In a long book the highlighting can take a few seconds to appear.

A comment counts as *your note* when its author is the name in **Settings > Reading > Annotations**, or when it has no author and RailReader2 saved it into the PDF; anyone else's is a *reviewer comment*. (Unsigned notes saved before version 3.89 carry no such mark and count as reviewer comments.)

### Which documents are included

- Every PDF is added when you open it. The documents you had opened before this feature existed are added in the background after the app starts; this pauses while you are rail reading. The Library window shows "Indexing 3 of 12…" while it runs.
- Your notes are brought up to date when you close the document.
- **Password-protected PDFs** are found only by file name: their text is never stored.
- **Scanned pages** are searchable only if they have a text layer ([Add a Text Layer](#scanned-pages)) or were read with OCR while you had the document open.

### Moved and deleted files

A document whose file is no longer where it was is shown greyed, with two buttons:

- **Locate…** — choose the file in its new place. It is accepted only if it is the same document (the same contents), and nothing changes otherwise.
- **Remove from Library** — forgets the document's search entry. Your notes, bookmarks and portals are kept, and the document comes back if you open it again.

### Privacy

The library is stored only on your computer, in `library` inside the settings folder (`~/.config/railreader2/library` on Linux, `%APPDATA%\railreader2\library` on Windows). It holds a copy of your documents' text and notes, and the first-page pictures shown on the welcome screen. Nothing is sent anywhere.

**Settings > Library** (in the advanced view) shows its size and has two buttons. **Rebuild Index** reads every document you have opened again. **Clear Index** deletes it: documents come back only as you open them again. Neither touches your PDFs, notes or portals.

### AI tools

AI tools such as Claude Code, Claude Desktop and Codex can read your library while you work with them, so you can ask "what did I note about identification in the minimum-wage papers?" without opening a PDF. They connect to railreader2's MCP server, which comes with the app. It is **off** until you turn it on.

1. Open **Settings > Library** (advanced view) and find **AI Tools**. Tick **Let AI tools read my library**.
2. Tick each tool to connect. A switch adds railreader2's entry to that tool's own settings, and unticking it removes the entry again; nothing else in the tool's settings is touched. A tool that isn't installed is greyed out. Start a new session of the tool afterwards.
3. For any other MCP client, **Copy Setup** copies the entry to paste into its settings.

**What a tool can read:** your notes and comments (with their replies, colour categories, and whether they are yours or a reviewer's), your named bookmarks, and the page text of the documents you have opened, with each document's title, authors and file name. **What it can't:** file paths or folder names, the PDF files themselves or any images, and anything at all from password-protected documents. It can only read; it can't change your documents or notes.

**Hiding documents:** right-click a document in the Library window (**File ▸ Search Library…**, or `Ctrl+Shift+F`) or a recent document on the start screen and choose **Hide from AI Tools**, or use **Hide a Folder…** under AI Tools to hide everything in a folder. The same section lists every hidden folder and document, with **Remove** and **Unhide** buttons and **Unhide All Documents**. A hidden document is treated as if it weren't in your library. Turning AI tools off, or hiding a document, applies at once, even to a tool that is already connected.

**Where your notes go:** what a tool reads is sent to that tool's AI provider (for example, Anthropic for Claude and OpenAI for Codex) under their terms. The MCP server itself makes no network connection: it talks only to the program that started it. See the [privacy policy](privacy.html).

**Without an MCP client:** **Copy Notes for AI** in the [Comments](#comments) panel copies the notes it lists as Markdown, to paste into any chat or document.

**From the command line:** the server is `RailReader2.Mcp` in the app's folder, `railreader2-mcp` in the Microsoft Store version, and `railreader2-x86_64.AppImage --mcp` for the AppImage. Add `status`, `enable`, `disable`, `hide <document>` or `hide --folder <dir>` (and `unhide`) to manage it. The command-line tools' `railreader2-cli mcp` is the same server. The Store version keeps its settings in a private folder the separate command-line tools can't see, so use `railreader2-mcp` there.

---

## Annotations

Toggle **Annotation Mode** from the toolbar's Annotate button (or `Ctrl+E`, the Edit menu, or a block's right-click context menu) to reveal the annotation tool row.

![Annotations](img/annotations.png)
*Annotations — highlights and text notes on a PDF page*

| Tool | Key | Description |
|------|-----|-------------|
| **Highlight** | `1` | Drag over text to highlight. Uses character-level detection for precise selection. |
| **Underline** | — | Drag over text to underline. |
| **Strikethrough** | — | Drag over text to strike through. |
| **Squiggly** | — | Drag over text for a squiggly underline. |
| **Pen** | `2` | Freehand drawing. |
| **Rectangle** | `3` | Draw rectangular outlines or filled regions. |
| **Text Note** | `4` | Click to place a note. Shows as a small folded-corner icon; click the icon in browse mode to expand/collapse the popup. Click an existing note in Text Note mode to edit. |
| **Text Box** | — | Typewriter-style free text; drag a box, then type its text in the note editor. |
| **Eraser** | `5` | Click on an annotation to remove it (not an image: select it and press `Delete`). |

Underline, Strikethrough, Squiggly, and Text Box have no numeric shortcut — pick them from the toolbar.

**Signing your notes.** Every note and reply is saved with the name in **Settings > Reading > Annotations > Your name**, and that name goes into the PDF with them, so people you send the file to can see it. While the name is blank, the first time you start annotating in a session RailReader2 offers your computer account's name in a message card: choose **Use**, **Another name…** to type your own, or **Stay unnamed** (it won't ask again). It never fills in a name without asking. The same name is suggested next to the box in Settings.

### Tool cursors

Each annotation tool shows a distinct mouse cursor so you always know the active mode:
- **Highlight, Underline, Strikethrough, Squiggly, Pen, Rectangle, Text Note, Text Box** — crosshair cursor
- **Eraser** — no-entry cursor
- **Text Select** — I-beam cursor
- **Browse (no tool)** — default arrow cursor

### Annotation toolbar: colour & thickness

In annotation mode, the toolbar's **Colour** button opens a flyout with one shared five-colour palette — Yellow, Green, Red, Blue, and Black — used by every colour-capable tool (Highlight, Underline, Squiggly, Strikethrough, Pen, Rectangle, Text Note, and Text Box). Each tool remembers its own last-picked colour independently, so switching tools doesn't change another tool's colour.

The **Thickness** button opens a flyout with three stroke presets — thin, normal, thick — but only applies to **Pen** and **Rectangle**; it's disabled for every other tool.

### Annotation z-order

Annotations are drawn in a fixed z-order: highlights appear below freehand strokes and rectangles, which appear below text notes and text boxes. Within each tier, annotations are drawn in the order they were created.

### Popup notes

Text notes display as a compact folded-corner icon (16px). In browse mode, click the icon to expand a floating popup showing the full note text with word wrapping. Click again to collapse. Double-click or use the Text Note tool to edit.

### Comments on highlights

Any highlight, underline, strikethrough, or squiggle can carry a comment, like a sticky note attached to the marked text. In browse mode, **double-click** the highlight to open the same note editor used for text notes; or right-click it and choose **Add Comment...** (**Edit Comment...** once it has one), or use Edit > **Add/Edit Comment...** with the highlight selected. A highlight with a comment shows a small note icon at the end of its first line, and the comment pops up beside it while the highlight is selected. Clearing the text removes the comment. Rectangles and pen strokes take a comment the same way from the right-click menu. Comments appear in the side panel's **Comments** list and in the Markdown export, and are saved into the PDF as the annotation's contents, so other PDF readers show them too.

### Merging overlapping highlights

A highlight you draw over one of the same kind and colour joins it, so highlighting a passage twice or drawing over the end of a highlight leaves one highlight, not two. This never touches a highlight that someone else made. To turn it off, untick Edit > **Merge Overlapping Highlights** > **Automatically When Drawing**.

For highlights that already overlap, right-click one and choose **Merge Overlapping Highlights** to combine it with every highlight of the same kind and colour that it overlaps into a single annotation (the item only appears when there is something to merge with). Edit > **Merge Overlapping Highlights** does the same for the selected highlight, or for the **Whole Page** at once. Every merge is one undo step. If two overlapping highlights carry different comments they are left alone — edit or clear one first. A reviewer's highlight that lives inside a read-only or signed PDF can't be merged, because the PDF can't be changed to remove it.

### Spell checking in notes

The note editor used by Text Note and Text Box underlines misspelled words as you type. **Right-click** an underlined word for suggestions, **Add to Dictionary**, or **Ignore**; press `F7` to jump to the next misspelling and open the same menu. Single letters, all-caps abbreviations, words with digits, LaTeX commands, and URLs are skipped.

British and American English dictionaries are built in. Turn checking on or off and pick the dictionary in Settings > **Spelling**. In the advanced view you can manage your personal dictionary (words added there are accepted whichever dictionary is selected) and find the folder for adding other languages — any Hunspell `.aff` + `.dic` pair, such as LibreOffice's dictionaries.

### Select, move, and resize

In **browse mode** (no annotation tool active), click on any annotation to select it (shown with a dashed blue outline). Drag a selected annotation to move it. Text markup (highlight, underline, strikethrough, squiggly) can be selected, deleted, commented on, and merged, but not moved — it belongs to the text it was made on, so dragging over it pans the page as usual. For freehand annotations, 8 resize handles appear on the bounding box — drag a handle to scale proportionally. All move and resize actions support undo/redo.

### Delete selected annotation

Press `Delete` or `Backspace` in browse mode to remove the selected annotation. This uses the same undo-supported removal as the eraser.

### Adding images

Copy a picture anywhere (a screenshot, **Copy image** in a browser, an image file in your file manager, or **Copy Image** on a figure in RailReader2) and press `Ctrl+V`. It appears in the middle of the part of the page you are looking at, selected. Drag it to move it, or drag a corner to resize it; it keeps its proportions. Right-click and choose **Paste Here** to place it at the pointer.

You can also **drag images onto a page**, from your file manager or another app: they land where you drop them. (Some browsers hand over only a link, not the picture. Copy the image and paste it instead.) This works in split panes and tear-off windows too.

A pasted or dropped image is an annotation: you can add a comment to it, copy it, delete it with `Delete` and undo every step. It is saved in the PDF, and other PDF readers show it as a stamp. Ink and notes always show on top of it, and the eraser leaves it alone. Very large pictures are scaled down to 8 megapixels. If you copied both an image and an annotation, `Ctrl+V` pastes the one you copied last.

### Copy and paste

Select a text note, text box, rectangle, pen stroke, or image and press `Ctrl+C` to copy it (or `Ctrl+X` to cut it). `Ctrl+V` pastes it onto the current page — of the same document or any other open one. Pasting back onto the page it came from offsets each copy slightly so it doesn't sit on top of the original. Right-click on the page and choose **Paste Here** to place it at the pointer instead. A pasted annotation is a new annotation of its own, saved like any other, and `Ctrl+Z` undoes the paste.

Text markup isn't copied as an annotation; `Ctrl+C` on a selected highlight copies the text under it instead. Copying a note or text box also puts its text on the system clipboard, for pasting into other apps. Right-clicking an annotation offers the same copy, cut, and delete actions. Pasting is unavailable while the view is rotated.

### Undo and redo

`Ctrl+Z` undoes the last annotation action (including moves, resizes, and deletions). `Ctrl+Y` or `Ctrl+Shift+Z` redoes. Each tab has an independent undo/redo stack.

### Persistence

Annotations are saved automatically to internal storage (`~/.config/railreader2/annotations/` on Linux, `%APPDATA%\railreader2\annotations\` on Windows). They load automatically when you reopen the file, even after it has been moved, renamed or copied, because they are matched to the file's content rather than its location. When the same PDF is open in multiple tabs, all tabs share the same annotation data — edits in one tab are immediately visible in the other, with independent undo/redo stacks per tab.

### Export

Use **File > Export with Annotations** to create a new PDF with annotations rendered into the pages. The original PDF is not modified.

Use **File > Export Annotations as JSON** to save all annotations and bookmarks for the current document to a JSON file. This is useful for backup, scripting, or sharing with other RailReader2 users.

Use **File > Import Annotations...** to import annotations from a JSON file. Imported annotations are merged with any existing annotations on the active document — your annotations are preserved, and the imported ones are added alongside them. Duplicate bookmarks (same name and page) are skipped.

### Moving a reading session to another computer

Use **File > Save Reading Package...** to bundle the PDF with everything RailReader2 keeps for it: your annotations and bookmarks, portals, view rotation, colour filter and the page and zoom you were at. The result is a single `.railreading` file you can copy to another computer or send to someone.

Open the package with **File > Open** (or double-click it, where your system has registered the file type). If that computer already has the same document, RailReader2 offers to **add the package to your copy**: your notes stay, the package's are added alongside them (ones your copy already has are skipped), and you go to where the package left off. Otherwise it asks where to save the PDF and opens it with everything restored.

A password-protected PDF stays encrypted inside the package, and the password is not included, but your notes are stored as plain text, so RailReader2 asks before packaging one.

---

## PDF Links

Clickable links embedded in PDF documents are fully supported.

### Internal links (cross-references)

Clicking an internal link — such as a citation reference, figure number, table of contents entry, or equation reference — navigates directly to the target location. The view scrolls to the exact position specified by the link destination, not just the page. This works in both browse mode and rail mode. In rail mode, links take priority over block-snapping.

### External links (URLs)

Clicking an external link (a URL) opens a confirmation dialog showing the full URL. Click **Open** to launch it in your default browser, or **Cancel** to dismiss. Only `http://` and `https://` URLs are allowed; other schemes are blocked for security.

### Back and forward

After following a link or jumping to a bookmark, press `Alt+Left` or `` ` `` (backtick) to go back. Press `Alt+Right` to go forward. Each tab maintains its own independent navigation history. The back button in the bookmarks panel also works.

### Hover feedback

When the mouse hovers over a clickable link, the cursor changes to a hand pointer. This works in browse mode (when no annotation tool is active).

---

## Text Selection

The floating toolbar in the top-left corner provides three modes:

- **Browse** — Default pan mode.
- **Text Select** — Click and drag to select text. Selection uses character-level bounding boxes for precise results.
- **Copy** — Appears when text is selected. Click to copy, or use `Ctrl+C`.

Press `Escape` to cancel selection and return to browse mode.

---

## Bookmarks

Press `B` to bookmark the current page, or click **+ Add Bookmark** in the bookmarks panel. A dialog lets you name the bookmark (pre-filled with "Page N").

### Managing bookmarks

Press `Ctrl+Shift+B` to open the **Bookmarks** section of the side panel. Each bookmark shows its name and page number.

- **Navigate:** Click a bookmark to jump to that page (zoom resets to fit the page).
- **Rename:** Click the **Rename** button on a bookmark to change its name.
- **Delete:** Click the **Delete** button to remove a bookmark.
- **Back:** After navigating to a bookmark, a **"Back to previous location"** button appears at the top of the list. Click it or press `` ` `` (backtick) to return to where you were.

### Duplicate handling

If you bookmark a page that already has a bookmark, the existing bookmark's name is updated instead of creating a duplicate.

### Persistence

Bookmarks are stored in the same annotation file as highlights, notes, and other annotations. They persist across sessions automatically.

---

## Index Pane

Press `Ctrl+Shift+I` to open the **Index** pane — a browsable index of all figures, tables, and equations detected by the layout analysis model. It is one of the side-panel accordion sections (alongside Outline, Bookmarks, Search, Comments, and Portals). Click an entry to jump to it, or **right-click** it to open it in the detachable [portal](#portals) pop-out window.

### How it works

RailReader2 progressively analyses all pages in the background when idle. As pages are scanned, detected figures, tables, and equations appear in the pane. A progress indicator shows how many pages have been scanned (e.g., "12 of 20 pages scanned"). Background scanning pauses automatically during rail mode to avoid interfering with reading.

### Scan All

Background analysis only reaches pages near where you have been reading. To index the **entire** document at once, click **Scan All** at the top of the pane — it sweeps every page for figures, tables, and equations and reports progress as it goes. The result is kept with the document, so switching tabs and back does not lose it. Use this when you want a complete figure index immediately rather than waiting for the background pass.

### Browsing entries

Each entry shows:

- **Figures and tables** — a thumbnail crop of the detected region
- **Equations** — the extracted text content from the PDF text layer (e.g., Unicode math symbols)

Use the **Figures**, **Tables**, and **Equations** toggle buttons at the top to filter by category. Click any entry to navigate to that page (focus returns to the page so you can scroll straight away). **Right-click** an entry instead to open it in the [portal pop-out window](#pop-out-window) — a quick way to park a figure on a second monitor while you keep reading; **Lock** it there to keep it pinned.

---

## Comments

The side panel's **Comments** section gathers every text note and reviewer comment in the document into one scrollable list, so you can read or jump between them without scrolling the pages.

- **Sources:** your own text-note annotations and **in-PDF reviewer comments** — comments authored in other PDF tools (Acrobat, Preview, etc.) and embedded in the file — are shown together.
- **Filter:** use the **All / Reviewer / Yours** filter at the top to narrow the list by source.
- **Jump:** click any entry to navigate to its page; focus returns to the page so you can keep scrolling.
- **Review state:** for in-PDF reviewer comments, you can change the review state inline from the list.
- **Copy Notes for AI:** copies the notes the list shows (the filters apply) as Markdown: grouped by page, replies under the note they answer, and the text each highlight marks quoted. Paste it into an AI chat or any document. See also [AI tools](#ai-tools).

---

## Portals

A **portal** links a reference in the text — a "see Figure 3", a "cf. Table 2", an "(Eq. 7)" — to the figure, table, or equation it points to. Once linked, the target stays in view while you rail-read past the reference, so you never have to scroll away from the paragraph to see what it cites. The linked target appears in the side panel's **Portals** section and, optionally, in a detachable always-on-top pop-out window you can drag to a second monitor.

### Creating a portal

Right-click a detected block on the page and choose **Create Portal — Keep This Block In View While Reading**. Or use the two-step **Set as Portal Target** → **Link Target to Current Paragraph** when it is easier to mark the figure first and find the reference afterwards.

Sources are **line-precise**: the link fires at the exact line you were on, so several references in one paragraph (line 2 → Figure 3, line 8 → Figure 4) each surface their own target in turn. The shown target stays pinned until you reach a *different* portal's source, so it never flickers as you scroll.

### On-page markers

Subtle, always-on markers show where portals are anchored on the current page: a small **gutter dot** beside each source line and a **corner badge** on each target block. The currently-shown portal is drawn accented. Click a marker to act on it — a source shows its target, a target jumps back to its source; a marker standing for several portals opens a chooser.

### Pop-out window

Click **Pop out ↗** in the Portals pane (or click the docked preview) to detach the target into a floating, borderless, always-on-top window — useful on a multi-monitor setup. The window hosts a **live viewport** of the target rather than a still image, so you can rail-read, freeze panes, and annotate inside it just like the main view; it follows the reading position and re-aims as you cross new references. Drag its top bar to move it, the corner grip to resize; scroll to zoom and drag to pan inside it, double-click to fit. The **Pin** toggle controls always-on-top, **Lock** freezes the current target so reading on (or an auto-pin) won't replace it until you unlock, and **Dock** returns it to the panel. Its size and position are remembered between pop-outs.

### Temporary peek

To glance at a block without saving a link, right-click it and choose **Open in Portal (Temporary)** — or right-click any entry in the [Index pane](#index-pane). It opens in the pop-out window only, leaves any saved portal's tracking untouched, and dismisses itself once you read on (unless you **Lock** it).

### Managing portals

The Portals pane lists every portal in the document. Rename one inline, click **Go to source** to jump to and frame its reference, or **Delete** to remove it. Portals are saved per-document in a sidecar keyed by the PDF's content (SHA-256), so they persist across sessions and survive the file being moved, renamed or copied.

> **Acknowledgement:** the portal concept — and the name — is borrowed from [Sioyek](https://sioyek.info/), a PDF reader for research papers whose Portals feature inspired this one.

---

## Copy as LaTeX (VLM)

Press `Ctrl+L` to send the current rail block to a Vision Language Model and copy the result to the clipboard. The action adapts to the block type:

- **Equations** → copied as LaTeX
- **Tables** → copied as Markdown
- **Figures** → copied as a brief description

You can also **right-click** any detected block to open a context menu with **Copy as LaTeX**, **Copy as Markdown**, **Copy Description**, and **Copy Image** options. The same four actions are available from the **Edit menu** (Copy Block as LaTeX / Markdown / Description / Image), where they act on the current rail block.

### Setup

Open **Settings > AI Assistant** (turn on **Show advanced settings** first) and configure:

- **Provider** — **OpenAI-compatible** (Ollama, vLLM, LM Studio, OpenAI, Gemini and other servers that speak the OpenAI API) or **Anthropic (Claude)**
- **Endpoint** — the URL of an OpenAI-compatible API (e.g., `http://localhost:11434/v1` for Ollama). For Claude, leave it blank to use `https://api.anthropic.com`, or enter a gateway that speaks Anthropic's Messages API
- **Model** — the model name (e.g., `qwen2.5-vl:7b`, `lightonai/LightOnOCR-2-1B`, `gpt-4o`, or for Claude `claude-sonnet-5-5`)
- **API Key** — leave blank for local endpoints that don't require authentication. For Claude, leave it blank to use the `ANTHROPIC_API_KEY` environment variable. Switching provider clears the endpoint and key, so one provider's key is never sent to another

Use the **Test Connection** button to verify your setup. The API key is stored locally in your config file.

### Structured JSON output

Under **Settings > AI Assistant** there's a **Use structured JSON schema responses** checkbox (off by default). Enabling it forces the model to return a JSON object matching a strict schema (`{latex}`, `{markdown}`, or `{description}`), which produces cleaner output on capable models — no stray `$$` wrappers, code fences, or prompt echoes. Recommended for GPT-4o, Qwen2.5-VL, Gemini, and other instruction-tuned vision models served via an OpenAI-compatible API that honours `response_format: json_schema`.

Some local or OCR-specialised models (LightOnOCR, certain older Ollama builds) don't reliably support JSON schema and may return truncated or mis-escaped output. If you see errors, disable this checkbox.

### Photographed pages

Turn on **Straighten blocks on tilted pages** under **Settings > AI Assistant** (off by default) if you copy equations or tables from photographed pages. When a page is clearly tilted or skewed, by about 2° or more, the block is straightened before the model sees it. Straight pages are sent as they are, and the page on screen and **Copy Image** don't change. It needs the **PP-DocLayoutV4** layout model (**Settings > Layout Model**), the only one that measures how a page is tilted. The command-line equivalent is `export --rectify`.

### Recommended models

- **Cloud (OpenAI):** `gpt-5.4-nano-2026-03-17` — best accuracy for equations and tables. Requires an API key from [platform.openai.com](https://platform.openai.com). Note: sends cropped block images to external servers.
- **Cloud (Claude):** `claude-sonnet-5-5` — choose **Anthropic (Claude)** as the provider. Requires an API key from [console.anthropic.com](https://console.anthropic.com), billed per use. Note: sends cropped block images to Anthropic.
- **Local (Ollama):** `qwen2.5-vl:7b` — good general-purpose vision model, no data leaves your machine
- **Local (vLLM + LightOnOCR):** `lightonai/LightOnOCR-2-1B` — specialised OCR model, fast local inference

See the [VLM setup guide](vllm-guide.md) for detailed instructions on all three options.

---

## CLI Tool

RailReader2 ships a standalone headless CLI for automated PDF extraction. Download `railreader2-cli-linux-x64.tar.gz` (Linux) or `railreader2-cli-win-x64.zip` (Windows) from [GitHub Releases](https://github.com/sjvrensburg/railreader2/releases/latest), then extract the archive. On Linux, make the binary executable with `chmod +x RailReader2.Cli`.

### ONNX model

The CLI uses the layout model chosen in the app (Docling Heron-INT8 by default; PP-DocLayoutV4, PP-DocLayout-S and PP-DocLayoutV3 are alternatives). If the GUI is installed, the CLI finds the models automatically from the shared cache. If the GUI isn't installed, download the models by running `./scripts/download-model.sh` from source. The `structure` command works without the model but skips layout analysis.

### render — export pages as PNG

Renders PDF pages as PNG images, with optional colour effects and annotation overlay.

```
railreader2-cli render <pdf> [options]
```

| Option | Description |
|--------|-------------|
| `--pages <range>` | Page range, e.g. `"1,3,5-10"` (default: all) |
| `--dpi <int>` | Render DPI (default: 300) |
| `--effect <name>` | Colour effect: `none`, `highcontrast`, `highvisibility`, `amber`, `invert` |
| `--intensity <float>` | Effect intensity 0.0–1.0 (default: 1.0) |
| `--annotations` | Burn annotations into rendered pages |
| `--output-dir <path>` | Output directory (default: `./screenshots`) |

```bash
# Render first 5 pages with amber filter
railreader2-cli render paper.pdf --pages 1-5 --effect amber --output-dir ./out

# Render all pages with annotations baked in
railreader2-cli render paper.pdf --annotations --dpi 150
```

### structure — extract document structure

Extracts the PDF outline, ONNX layout blocks, and per-block text as JSON.

```
railreader2-cli structure <pdf> [options]
```

| Option | Description |
|--------|-------------|
| `--output <path>` | Output JSON file path (default: stdout) |
| `--include-text` | Include extracted text per layout block |
| `--analyze` | Run ONNX layout analysis to detect blocks |
| `--pages <range>` | Page range for analysis (default: all) |

```bash
# Full structure with layout analysis and text
railreader2-cli structure paper.pdf --analyze --include-text --output structure.json

# Just the outline (no model needed)
railreader2-cli structure paper.pdf
```

### annotations — export annotations

Exports annotations as rich JSON (with extracted text, layout block correlations, and nearest section headings) or as an annotated PDF.

```
railreader2-cli annotations <pdf> [options]
```

| Option | Description |
|--------|-------------|
| `--output <path>` | Output file path (default: stdout for JSON) |
| `--format <json\|pdf>` | Export format (default: json) |
| `--include-text` | Extract text under each annotation |
| `--include-blocks` | Correlate annotations with layout blocks (implies ONNX analysis) |
| `--pages <range>` | Only export annotations on these pages, e.g. `"1,3,5-10"` |
| `--password <pwd>` | Password for an encrypted source PDF (annotated-PDF export of an encrypted source is refused) |

```bash
# Rich JSON export with text and layout context
railreader2-cli annotations paper.pdf --include-text --include-blocks --output annotations.json

# Export as annotated PDF
railreader2-cli annotations paper.pdf --format pdf --output paper.annotated.pdf
```

### vlm — transcribe blocks via a vision LLM

Sends detected equation, table, and figure crops to an OpenAI-compatible vision API and writes the transcriptions as JSON. Equations become LaTeX, tables become Markdown, figures become one-sentence descriptions. Works with any endpoint the GUI's **Copy as LaTeX** feature supports (OpenAI, Ollama, vLLM, LMStudio, etc.).

```
railreader2-cli vlm <pdf> [options]
```

**Selection:**

| Option | Description |
|--------|-------------|
| `--classes <list>` | Comma-separated subset: `equation`, `table`, `figure` |
| `--all` | Shortcut for all three classes |
| `--pages <range>` | Page range (e.g. `1,3,5-10`) |
| `--page <n> --block <i>` | Transcribe a single block by page + block index |
| `--min-confidence <f>` | Skip blocks below this detection confidence (0–1) |
| `--from-structure <path>` | Reuse an existing `structure --analyze` JSON instead of re-running ONNX |

**Endpoint config (override `Settings > AI Assistant`):**

| Option | Description |
|--------|-------------|
| `--provider <p>` | `openai` (OpenAI-compatible, default) or `anthropic` (Claude; `--endpoint` optional, key from `--api-key`, Settings or `$ANTHROPIC_API_KEY`) |
| `--endpoint <url>` | OpenAI-compatible endpoint |
| `--model <name>` | Model identifier |
| `--api-key <key>` | API key (or set `$OPENAI_API_KEY`; blank for local endpoints) |
| `--prompt-style <style>` | `instruction` (default) or `ocr` — the latter works better with OCR-specialised models |

Per-class overrides allow routing different block types to different backends (e.g. local LightOnOCR for equations, cloud GPT-4o for figure descriptions) in a single run. Each class gets its own fallback-chained `{endpoint, model, api-key}` trio:

```
--equation-endpoint / --equation-model / --equation-api-key
--table-endpoint    / --table-model    / --table-api-key
--figure-endpoint   / --figure-model   / --figure-api-key
```

**Output & post-processing:**

| Option | Description |
|--------|-------------|
| `--output <path>` | JSON output (default: stdout) |
| `--dpi <n>` | Crop render DPI (default: 300) |
| `--concurrency <n>` | Parallel VLM requests (default: 1) |
| `--dump-crops <dir>` | Write the PNG crops to disk (useful for debugging) |
| `--no-structured-output` | Disable JSON schema response format (default: on — use when the model doesn't support strict JSON schema) |
| `--no-html-to-md` | Keep HTML tables as-is (default: convert to Markdown) |

```bash
# Transcribe every equation and table in a paper to LaTeX/Markdown
railreader2-cli vlm paper.pdf --classes equation,table \
    --endpoint https://api.openai.com/v1 --model gpt-5.4-nano-2026-03-17 \
    --output transcriptions.json

# Dry run — dump the detected crops without calling any API
railreader2-cli vlm paper.pdf --all --dump-crops ./crops/

# Mixed routing: local Ollama for equations, OpenAI for figures
railreader2-cli vlm paper.pdf --classes equation,figure \
    --equation-endpoint http://localhost:11434/v1 --equation-model qwen2.5-vl:7b \
    --figure-endpoint https://api.openai.com/v1 --figure-model gpt-5.4-nano-2026-03-17 \
    --output rich.json

# Reuse a pre-computed structure JSON (skip ONNX)
railreader2-cli structure paper.pdf --analyze --output structure.json
railreader2-cli vlm paper.pdf --from-structure structure.json --all --output vlm.json
```

When `--api-key` is not set, the command falls back to the `OPENAI_API_KEY` environment variable before finally consulting the saved AppConfig — letting you run the command without putting your key on the command line or in shell history.

### references — resolve figure/table mentions

Detects mentions of figures and tables in the text ("see Figure 3"), resolves each one to the caption and block that define it, and reports mentions it cannot resolve as abstentions. With `--ground-truth`, it also scores the resolver against a labels file.

```
railreader2-cli references <pdf> [options]
```

| Option | Description |
|--------|-------------|
| `--pages <range>` | Pages to analyse (default: all) |
| `--layout <model>` | Layout model: `heron`, `v4`, `ppdoclayout` or `pps` (default: your configured model) |
| `--ground-truth <path>` | Labels JSON; adds precision/recall/F1, a failure list and naive baselines |
| `--min-precision <0-1>` | Exit with code 2 if overall precision is lower (needs `--ground-truth`) |
| `--output <path>` | Output JSON file path (default: stdout) |

Labels are 0-based: `{"mentions":[{"page":2,"kind":"Figure","number":"3","target_page":1,"target_block":4}], "empty_pages":[5]}` — omit `target_*` to require abstention; `empty_pages` must resolve nothing.

```bash
# Report every resolved and abstained mention
railreader2-cli references paper.pdf --output references.json

# Benchmark the resolver against labels, failing the run below 90% precision
railreader2-cli references paper.pdf --ground-truth labels.json --min-precision 0.9
```

### export — convert PDF to Markdown

Exports a PDF to structured Markdown using layout analysis, VLM transcription, and annotation extraction. Heading hierarchy is resolved by matching detected heading blocks against the PDF outline tree. Degrades gracefully depending on available tools.

```
railreader2-cli export <pdf> [options]
```

**Output:**

| Option | Description |
|--------|-------------|
| `--output <path>` | Markdown output file (default: stdout) |
| `--pages <range>` | Page range (e.g. `1,3,5-10`) |
| `--password <pwd>` | Password for an encrypted source PDF |
| `--no-page-breaks` | Omit page break markers (`---`) between pages |

**Content:**

| Option | Description |
|--------|-------------|
| `--no-vlm` | Disable VLM transcription (equations/tables/figures become placeholders) |
| `--no-annotations` | Exclude annotations from output |
| `--figure-dir <dir>` | Save figure PNGs and reference them in the Markdown |

**VLM config (override `Settings > AI Assistant`):**

| Option | Description |
|--------|-------------|
| `--provider <p>` | `openai` (OpenAI-compatible, default) or `anthropic` (Claude; `--endpoint` optional, key from `--api-key`, Settings or `$ANTHROPIC_API_KEY`) |
| `--endpoint <url>` | OpenAI-compatible endpoint |
| `--model <name>` | Model identifier |
| `--api-key <key>` | API key (or set `$OPENAI_API_KEY`; blank for local endpoints) |
| `--concurrency <n>` | Parallel VLM requests (default: 2) |
| `--prompt-style <style>` | `instruction` (default) or `ocr` |
| `--no-structured-output` | Disable JSON schema response format |

If any VLM call fails (a bad key, an unknown model, an unreachable server), the export still writes the Markdown — those blocks use their text layer — logs a warning per block, and exits with status 1. A failure every later call would repeat (a missing or rejected key, an unknown model) stops VLM calls for the rest of the export, as do three unreachable-server failures in a row.

```bash
# Basic export (text + headings, equations/figures as placeholders)
railreader2-cli export paper.pdf --no-vlm --output paper.md

# Full fidelity with VLM (LaTeX equations, Markdown tables, figure descriptions)
railreader2-cli export paper.pdf \
    --endpoint https://api.openai.com/v1 --model gpt-5.4-nano-2026-03-17 \
    --output paper.md

# Export with figure images saved to disk
railreader2-cli export paper.pdf --figure-dir ./figures --output paper.md

# Export specific pages without annotations
railreader2-cli export paper.pdf --pages 1-10 --no-annotations --output chapter1.md
```

**Graceful degradation:**

| Available tools | Behaviour |
|----------------|-----------|
| ONNX + VLM + Annotations | Full fidelity: headings, LaTeX equations, pipe tables, figure images/descriptions, annotation blockquotes |
| ONNX only (no VLM) | Headings + text + `[equation]`/`[figure]` placeholders + code-block tables |
| Neither | Plain text per page with heading markers from the PDF outline |

### package / unpack — reading packages

`package` bundles a PDF with the annotations, bookmarks, portals, rotation and reading position RailReader2 has stored for it into a `.railreading` file (see [Moving a reading session to another computer](#moving-a-reading-session-to-another-computer)). `unpack` checks a package and extracts its PDF and JSON files. It doesn't add anything to RailReader2's own storage: open the package in the app to restore the session.

```
railreader2-cli package <pdf> [options]
railreader2-cli unpack <package> [options]
```

| Option | Description |
|--------|-------------|
| `--output <path>` | `package`: file to write (default: `<name>.railreading` beside the PDF) |
| `--allow-encrypted` | `package`: package a password-protected PDF (it stays encrypted; notes are stored as plain text) |
| `--password <pwd>` | `package`: password of an encrypted PDF, to read its annotations |
| `--output-dir <dir>` | `unpack`: where to extract (default: a folder named after the package) |

### update — check for a new release

`update check` asks GitHub for the latest release, verifies its signed release information, and lists the files it offers. Its exit code is 0 when you're up to date, 2 when a newer version exists and 1 on an error, so scripts can act on it. `update download` also fetches one file and checks its size and checksum against the signed information. Neither installs anything: the RailReader2 app updates its own installation (see [Updates](#updates)).

```
railreader2-cli update check
railreader2-cli update download --channel appimage --output-dir ~/Downloads
```

| Option | Description |
|--------|-------------|
| `--channel <name>` | `download`: `appimage`, `inno` (the Windows installer) or `tarball` |
| `--output-dir <dir>` | `download`: where to save the file (default: the current folder) |

### library — search the library from the command line

`library search` runs a [library search](#library-search) and prints the matches. `library status` shows how many documents, pages and notes the library holds and its size. Both only read the app's library; they never change it, so they are safe to run while the app is open.

```
railreader2-cli library search "wild bootstrap" [--json] [--limit 20]
railreader2-cli library status [--documents]
```

| Option | Description |
|--------|-------------|
| `--json` | `search`: print the results as JSON |
| `--limit <n>` | `search`: the most results to print (default: 20) |
| `--documents` | `status`: also list every document |

---

## Settings

Press `Ctrl+,` or use the menu to open Settings. Changes take effect immediately and are saved automatically.

Settings opens in a **simple view**: five pages holding the settings most readers change. Turn on **Show advanced settings** at the bottom of the window to reveal the fine-tuning controls on those pages (shown indented beneath the simple ones) and seven more pages — Rendering, Analysis, Layout Model, Performance, Models, AI Assistant and Library. The switch is remembered. Links from in-app notices that point at an advanced page reveal the advanced view for that visit only.

Colour effect, margin cropping and the current-line style are kept per document — `C`, `F`, `H` and the View/Rail menus change only the document you're looking at. Settings shows the focused document's values; changing one there sets both that document and the default for documents you open later.

### Reading
- **Start rail reading at:** Zoom level at which rail mode activates (default 3.0×).
- **Reading pace:** **Relaxed**, **Normal** (default) or **Brisk**. Sets how quickly the view glides between lines, how fast hold-to-scroll moves and accelerates, and the auto-scroll pause at the end of each line, all together. Shows *Custom* once any of those has been tuned by hand (including with the rail toolbar's speed slider). *Advanced:* the individual values — line-to-line glide (snap duration, ms), hold-to-scroll start and top speed (10–160), time to reach top speed (s), and auto-scroll line pause (ms, 0 to disable).
- **Mark the line you're on:** Don't mark it / Highlight it / Dim the other lines / Highlight and dim — the same two effects as the `H` and `F` keys. **Highlight colour:** Auto, Yellow, Cyan, Green, None. *Advanced:* highlight opacity, dim amount, and the space kept around the line (it sizes both the highlight band and the undimmed area).
- **Crop page margins:** Fit pages to their detected content.
- **Scroll continuously from page to page:** Off by default. Lets browse-mode mouse-wheel scrolling flow smoothly across page boundaries instead of jumping page to page — see [Continuous scrolling](#continuous-scrolling) under Basic Navigation for the full behaviour.
- **Reading Guide** (only shown once experimental features are enabled): how the guide follows the pointer — **steer**, **point** while holding `Shift`, or point **always** — and whether to mark the word being read (see [Reading guide](#reading-guide-experimental)).
- **Updates:** **Check for updates once a day**, and **Check Now** (see [Updates](#updates)). The Microsoft Store version is updated by the Store.
- *Advanced:* **Enable experimental features** — shows features that are still rough around the edges and may change or be removed. Currently adds the [reading guide](#reading-guide-experimental).
- *Advanced:* **Jump distance** — percentage of the visible width for jump mode (5–80%).

### Appearance
- **Dark mode:** Switch the UI to a dark theme.
- **Menu and panel text size:** Scales all UI text (default 1.25×).
- **Colour effect** and **Strength:** The page colour filter (see [Colour Effects](#colour-effects)).
- *Advanced:* **Motion blur** during scroll and zoom, and its amount; **Pixel snapping**, which quantises the camera to the pixel grid to reduce text shimmer while moving.

### Auto-Scroll
- **Stop and wait at:** Headings, equations and algorithms, tables, figures and charts (all on by default). Unchecked types flow through like prose; column and page breaks always stop. *Advanced:* the full per-block-type list.
- **Also start it by holding D or →:** Optionally auto-start auto-scroll after holding `D`/`Right`. *Advanced:* the hold time.
- Scroll speed is set with the rail toolbar's slider; the end-of-line pause follows **Reading pace**.

### Scanned Pages

A scanned page is a picture of text. It carries no text layer, so everything built on one stops working: line-by-line rail reading, search, text selection, table cells, Markdown export, and VLM grounding. Text recognition (OCR) reads the text back off the image so those features behave as they would on a born-digital page. It is off by default and costs nothing until you turn it on.

- **On scanned pages:**
  - **Do nothing** (default) — no OCR, no cost.
  - **Find the lines only** — detects where the lines of text are, but does not read them. Enough to restore rail mode's line-by-line movement on a scan; search and selection still have nothing to work with.
  - **Read the text** — detects *and* recognises the text, restoring every text-dependent feature. Pair it with the PP-DocLayout-S layout model at 1920 (advanced view ▸ Layout Model) for the best results; the 800px models rasterise pages too small for reliable recognition.

  Changing this drops cached analysis for affected pages, so open scans re-analyse immediately — no restart.

  **Reading the text is CPU-heavy**, and it runs on its own worker thread, separate from layout analysis — so a scanned page's recognition no longer blocks layout analysis of other open documents. It still queues behind any other scanned page already being recognised, since OCR itself runs on a single thread. On a slow language pack a page can still take a while; it isn't frozen, and the session log records each page as it completes.

- *Advanced:* **Skew correction:** Scans are rarely square on the glass, and line detection is exactly the step that a tilt breaks — under a degree is enough to fragment a paragraph into a couple of huge rail lines, or to fuse neighbouring lines into one. This measures the page's tilt from the OCR results and compensates for it when grouping text into lines. Pages that are already square are left untouched. On by default; it needs OCR, so the checkbox is disabled while OCR is set to Do nothing.

  Two known limits: the line-focus dim and line highlight bands stay square, so on a visibly tilted page they clip the ends of a line slightly; and the interiors of tables are not deskewed.

- *Advanced:* **Language pack:** The recogniser bundled with the app reads Latin-script text well and little else. The optional PP-OCRv6 packs add broad multilingual coverage (Latin + CJK and more) in three tiers. Pick one and press **Download language pack** — files are saved to your config folder, so this works from a read-only AppImage — then **restart** for it to take effect.

  The tiers trade accuracy against speed, and the spread is large:

  | Pack | Download | Recognition speed |
  |------|----------|-------------------|
  | Tiny | ~6 MB | Fastest |
  | Small | ~31 MB | Moderate |
  | Medium | ~138 MB | Slowest — a minute or more per scanned page is normal |

  **Tiny or Small are the right default for reading.** Choose Medium only when you need the accuracy and can accept the wait. The status line under the dropdown states each pack's cost and whether it is installed.

  If you select a pack but never download it, the app quietly falls back to the bundled recogniser rather than turning OCR off; the log says so at startup.

- **Saving the text into a copy:** Reading the text on the fly costs time every time you open the scan. **File ▸ Add a Text Layer (OCR)…** reads the pages without text once and saves the text, invisibly over the printed words, in a copy named `<name>_ocr.pdf` beside the original. The copy opens in place of the original's tab and can be searched, selected and highlighted in any PDF reader, with no OCR cost from then on; the original is not changed. Pages that already have text are left alone, and running it again on the copy replaces the earlier layer. The same action is offered when you try to highlight a page that has no text.

  The dialog lets you pick an installed language pack and shows a rough time for the whole document, then a running estimate once the first page is done. You can keep reading while it works; **Cancel** (or closing the dialog) stops it without saving anything. Recognition is CPU-heavy; on a laptop the bundled pack takes a few seconds a page, Medium a few minutes. Mathematics is mostly misread, and the app marks recognised text as unverified. If the original is digitally signed, the copy's signatures are no longer valid, and the app says so. Annotations stored inside the PDF are carried into the copy; annotations the app keeps beside a read-only PDF stay with the original.

  From the command line: `railreader2-cli ocr scan.pdf [--pack default|tiny|small|medium] [--output copy.pdf]`.

### Spelling
- **Check spelling in notes** (on by default) and **Dictionary** (British and American English bundled). *Advanced:* the folder for extra Hunspell dictionaries, and your personal dictionary (add or remove words). See [Spell checking in notes](#spell-checking-in-notes).

### Advanced-only pages
- **Rendering — Render quality:** Pick a render-DPI preset — **Ultra** (800 DPI), **Quality** (600), **High** (525, the default), **Balanced** (450), **Medium** (400), **Performance** (350), or **Custom**. Higher presets re-rasterise pages at a greater DPI cap for sharper text and deeper zoom, at the cost of more memory and more frequent re-renders; lower presets favour fluidity. The change applies to the open page immediately — no restart. With **Custom**, set your own maximum DPI (150–1200) and tier step (the DPI granularity at which the page re-rasterises; smaller steps render more crisply at intermediate zoom but re-raster more often).
- **Analysis:** Lookahead pages, background analysis range and page cache range; **Rail stops on** (which block types rail mode navigates — model-independent); **Centred block types** (which block types are centred horizontally when narrower than the viewport; headings are excluded by default so they stay left-aligned).
- **Layout Model:** Choose between Docling Heron-INT8 (default, bundled, ~66 MB), PP-DocLayoutV4 (~62 MB download; the model decides reading order), PP-DocLayout-S and PP-DocLayoutV3 (legacy, superseded by V4), with a **Download model** button. See the [Heron layout model guide](heron-layout-model.md) and the [PP-DocLayoutV4 guide](pp-doclayoutv4.md) for trade-offs. **Custom layout model:** optionally replace the built-in model with your own ONNX (PP-style I/O contract) + class-mapping JSON.
- **Performance — GPU acceleration:** Off by default. A preset picker (CPU only / Faster page navigation / Faster scanned-document OCR) or individual toggles run layout analysis *or* OCR on your GPU via WebGPU — not both at once. Layout on GPU is roughly 8–10x faster on supported hardware and applies only to Docling Heron, PP-DocLayoutV4 and PP-DocLayoutV3 (PP-DocLayout-S and any custom model always run on CPU); everything falls back to CPU automatically if no compatible GPU is found. **Needs a restart.** Heron's and PP-DocLayoutV4's GPU models are separate one-time downloads (run `./scripts/download-model.sh heron-gpu` or `v4-gpu`, or use the in-app **Download GPU model** button); PP-DocLayoutV3 needs no extra download. On Linux laptops with two GPUs, **Display GPU** draws the window on the discrete GPU instead.
- **Models:** Read-only — which layout model, OCR pack and accelerators are actually running this session, what a restart would change, and advisories for combinations that work against each other.
- **AI Assistant:** The vision-language-model endpoint for Copy as LaTeX — see [Copy as LaTeX (VLM)](#copy-as-latex-vlm).
- **Library:** How many documents, pages and notes the [library search](#library-search) holds and how much space it takes, with **Rebuild Index** and **Clear Index** (see [Privacy](#privacy)). **AI Tools:** let AI tools read your library, connect Claude Code, Claude Desktop or Codex, and hide folders (see [AI tools](#ai-tools)).

### Config file

Configuration is stored at `~/.config/railreader2/config.json` (Linux) or `%APPDATA%\railreader2\config.json` (Windows). You can edit it directly; restart the app to apply changes.

---

## Troubleshooting

RailReader2 writes a diagnostic log during each session. If you encounter a problem, the log helps developers understand what happened.

### The app seems to freeze on a scanned page

Almost always OCR working, not a crash. Full recognition runs on its own worker thread (separate from layout analysis, so it no longer blocks other open documents), but a second scanned page still queues behind one already being recognised — and with the **Medium** language pack a single page can take a minute or more. Switch to the **Tiny** or **Small** pack (Settings ▸ Scanned Pages, advanced view), or set scanned pages to **Find the lines only**, which restores rail reading on scans without the recognition cost. The session log records each page as it completes, so you can confirm progress.

### "OCR model failed to load"

The selected language pack isn't installed. Open Settings ▸ Scanned Pages with **Show advanced settings** on, press **Download language pack**, and restart. Recent versions fall back to the bundled recogniser instead of disabling OCR, so this message means only that your chosen pack is unavailable — not that OCR is broken.

### A scan reads as one giant rail line

Line grouping is being defeated by page tilt. Check that **Skew correction** is enabled (Settings ▸ Scanned Pages, advanced view) and that scanned pages are set to **Find the lines only** or **Read the text** — skew is measured from the OCR results, so it can do nothing with OCR off. If it is already on, the page may exceed the ±5° correction limit, or carry two differently-tilted columns, which the correction deliberately declines to guess at.

### Rail mode works, but figures and tables aren't recognised

The layout model couldn't be loaded, so railreader2 has fallen back to a simpler layout built from the PDF's text layer. Rail reading still moves line by line, but blocks aren't classified, so anything that depends on block types — auto-scroll stops, the Index pane, semantic jumps, figure portals — has nothing to work with. Settings ▸ Models (advanced view) shows *Text-only (no layout model)* in this case; download a model from Settings ▸ Layout Model if needed. A scan with no text layer also needs [OCR](#scanned-pages) for this fallback to find any text.

### Exporting the log

- **Help → Export Diagnostic Log...** opens a save dialog to export a copy of the current session log.
- **Help → About** shows the log file path at the bottom of the dialog. Click the copy icon next to the path to copy it to the clipboard, then attach the file to a bug report.

The log file is located at:
- **Linux:** `~/.config/railreader2/session.log`
- **Windows:** `%APPDATA%\railreader2\session.log`
- **macOS:** `~/Library/Application Support/railreader2/session.log`

The log is overwritten at the start of each session. Old `.log` files are automatically removed after 7 days by the cleanup service.

---

## Keyboard Shortcuts

### General

| Key | Action |
|-----|--------|
| `Ctrl+O` | Open file |
| `Ctrl+W` | Close tab |
| `Ctrl+Tab` | Next tab |
| `Ctrl+\` | Split editor (add a pane to the right) |
| `Ctrl+Shift+\` | Close the focused pane |
| `Ctrl+Q` | Quit |
| `Ctrl+,` | Settings |
| `Ctrl+M` | Toggle minimap |
| `Ctrl+Shift+M` | Toggle margin cropping |
| `Ctrl+Shift+O` | Open Outline section |
| `Ctrl+Shift+B` | Open Bookmarks section |
| `Ctrl+Shift+I` | Open Index section (figures / tables / equations) |
| `Ctrl+Shift+H` / `G` / `T` / `E` | Jump to next heading / figure / table / equation |
| `Ctrl+G` | Go to page |
| `Ctrl+E` | Toggle annotation mode |
| `Ctrl+R` / `Ctrl+Shift+R` | Rotate view clockwise / counter-clockwise |
| `F1` | Keyboard shortcuts dialog |
| `F11` | Toggle fullscreen |

### Navigation

| Key | Action |
|-----|--------|
| `PgDn` / `PgUp` | Next / previous page |
| `Home` / `End` | First / last page |
| `Space` | Next line (rail) or next page |
| `+` / `-` | Zoom in / out |
| `0` | Fit page to window |
| `Shift+D` | Toggle debug overlay |

### Rail Mode

| Key | Action |
|-----|--------|
| `R` | Start rail here at the current zoom (press again or `Escape` to exit) |
| `K` | Reading guide on/off (experimental; enable it in Settings first) |
| `U` | Rotate to read the current sideways rail block (press again to reset) |
| `Z` | Freeze panes (both axes) / unfreeze |
| `Down` / `S` | Next line |
| `Up` / `W` | Previous line |
| `Right` / `D` | Scroll forward (hold) |
| `Left` / `A` | Scroll backward (hold) |
| `Shift+Right` / `Shift+Left` | Short jump — half distance (jump mode) |
| `Home` / `End` | Line start / end |
| `P` | Toggle auto-scroll (semi-automatic; `D`/`S` to continue when parked) |
| `J` | Toggle jump mode |
| `B` | Add bookmark for current page |
| `Alt+Left` / `` ` `` | Navigate back |
| `Alt+Right` | Navigate forward |
| `C` | Cycle colour effect on the focused document |
| `F` | Toggle line focus dim |
| `H` | Toggle line highlight |
| `Ctrl+Drag` | Free pan (release Ctrl to snap back) |
| Hold `Ctrl` ~1 s | Keep free pan on (tap Ctrl to snap back) |
| `[` / `]` | Adjust speed or jump distance |
| `Shift+[` / `Shift+]` | Adjust blur intensity |
| Click | Jump to block |

### Search & Annotations

| Key | Action |
|-----|--------|
| `Ctrl+F` | Open search panel |
| `Ctrl+Shift+F` | Search all your documents (Library) |
| `F3` / `Shift+F3` | Next / previous match |
| `1` / `2` / `3` / `4` / `5` | Highlight / Pen / Rectangle / Text Note / Eraser |
| Right-click | Annotation actions (copy / cut / delete / paste here) + block actions (Copy as LaTeX / Markdown / Description / Image) + toggle Annotation Mode |
| `Ctrl+Z` | Undo |
| `Ctrl+Y` / `Ctrl+Shift+Z` | Redo |
| `Delete` / `Backspace` | Delete selected annotation (browse mode) |
| `Ctrl+L` | Copy current block as LaTeX / Markdown / description (VLM) |
| `Ctrl+C` | Copy selected text, or the selected annotation (a highlight copies its text) |
| `Ctrl+X` | Cut selected annotation |
| `Ctrl+V` | Paste an image or a copied annotation onto the current page |
| `F7` | Next misspelling (in the note editor) |
| `Escape` | Cancel / close / stop / exit fullscreen |

---

## Menu Bar

Every command is reachable from the menu bar by name — handy for discovery, keyboard navigation, and assistive technologies. There are six menus:

- **File** — open, recent files, **Search Library…**, duplicate / close tab, export & import annotations, settings, quit.
- **Edit** — find, annotation mode, undo / redo, and **Copy Block as LaTeX / Markdown / Description / Image** (the same VLM block actions as the block right-click menu, acting on the current rail block).
- **View** — zoom and fit, **Rotate**, side panels, minimap, fullscreen, **Split Editor** (split right, move pane to a new window, close panes), debug overlay, colour effects.
- **Rail** — **Start Rail Here**, **Reading Guide**, and **Rotate to Read Block** (`R` / `K` / `U`), then the rail-reading toggles: **Auto-Scroll**, **Jump Mode**, **Line Focus Dim**, **Line Highlight**, and **Add Bookmark** (mirroring the `P` / `J` / `F` / `H` / `B` shortcuts).
- **Navigation** — go to / previous / next / first / last page, and semantic **Jump to Next / Previous** heading, figure, table, or equation.
- **Help** — keyboard shortcuts, check for updates, about, diagnostic log, clean-up.

**Availability.** Menu items grey out when their action isn't currently possible: *Export with Annotations* is disabled for an encrypted (password-protected) PDF — a flattened copy would be unencrypted, so it's refused; the block-copy items need a configured VLM endpoint; and document-dependent commands are disabled when no document is open.

**Access keys (mnemonics).** Each menu and item carries an `Alt`+letter access key — the underlined letter in its label. Press and hold `Alt` to reveal them, then the letter to activate: `Alt+F` File, `Alt+E` Edit, `Alt+V` View, `Alt+R` Rail, `Alt+N` Navigation, `Alt+H` Help. Access keys are kept distinct within each menu — for example *Copy Block as Markdown* uses `Alt+K` (not `Alt+M`, which already belongs to *Annotation Mode*).

