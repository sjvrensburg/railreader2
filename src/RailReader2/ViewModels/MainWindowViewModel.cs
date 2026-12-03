using System.Collections.ObjectModel;
using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RailReader.Core;
using RailReader.Core.Analysis.WebGpu;
using RailReader.Core.Commands;
using RailReader.Core.Models;
using RailReader.Core.Ocr.RapidOcr;
using RailReader.Core.Services;
using RailReader.Renderer.Skia;
using RailReader2.Services;
using RapidOcrNet; // RapidOcrModelSet — the model-set type OcrModelDescriptor wraps

namespace RailReader2.ViewModels;

/// <summary>The side-panel tabs, used by ShowPane for menu-driven pane navigation. The enum order
/// matches the accordion's grid-row order (see <c>OutlinePanel</c>), so a section's row is just
/// <c>(int)Pane</c> — keep new panes appended.</summary>
public enum SidePane { Outline, Bookmarks, Index, Search, Comments, Portals }

// Core infrastructure: fields, constructor, animation, invalidation, config, status toast.
// See partial class files for: Documents, Navigation, Annotations, Search.
public sealed partial class MainWindowViewModel : ObservableObject, IDisposable
{
    private readonly DocumentController _controller;
    private readonly ILogger _logger;
    private Window? _window;
    private DispatcherTimer? _backgroundTimer;
    private InvalidationCallbacks? _invalidation;
    private bool _animationRequested;

    // Avalonia passes a UI-thread Stopwatch reading (taken when the render op runs — NOT a
    // presentation time) to RequestAnimationFrame callbacks. We use successive timestamps to compute
    // dt, then round it to whole frame periods via _framePacer. A null value means the next callback
    // is the first of a new animation sequence (after idle).
    private TimeSpan? _lastFrameTime;
    private readonly FramePacer _framePacer = new();
    // Whether the previous frame invalidated anything — if not, the interval ending this frame wasn't
    // paced by the display (see FramePacer) and must not feed its period estimate.
    private bool _lastFrameDrew = true;

    // Diagnostic (opt-in, read once): RR_FRAME_TIMING=1 logs per-frame raw/paced dt and the focused
    // view's horizontal step, batched into one log write per ~2 s so the logging itself doesn't
    // disturb the frame timing it measures.
    private static readonly bool s_frameTimingLog =
        Environment.GetEnvironmentVariable("RR_FRAME_TIMING") == "1";
    private readonly System.Text.StringBuilder _frameTimingBuffer = new();
    private int _frameTimingLines;

    // Last observed semi-auto park state, to fire AutoScrollParked notifications on transitions.
    // Core parks mid-Tick without raising StateChanged, so the poll loop watches for the edge.
    private bool _lastAutoScrollParked;

    [ObservableProperty] private int _activeTabIndex;
    [ObservableProperty] private bool _showOutline;

    /// <summary>Which side-panel section is currently expanded in the accordion, or null when
    /// every section is collapsed. The window key handler reads/sets it for the pane shortcuts,
    /// and the accordion keeps it in two-way sync with the open Expander. Null is meaningful:
    /// collapsing the open section clears it, so a later request for the same pane registers as
    /// a change and re-expands it.</summary>
    [ObservableProperty] private SidePane? _activePane = SidePane.Outline;

    /// <summary>Set by the Search pane while its input box has focus, so the window-level
    /// key handler lets text keys through instead of treating them as nav shortcuts.</summary>
    public bool IsSearchInputFocused { get; set; }

    /// <summary>
    /// Callback set by the code-behind to read the current sidebar column width
    /// from the grid (which may have been resized via GridSplitter).
    /// </summary>
    public Func<double>? ReadSidePanelWidth { get; set; }

    partial void OnShowOutlineChanged(bool value)
    {
        // Keep the active tab's sidebar state in sync
        if (ActiveTab is { } tab)
            tab.ShowSidePanel = value;
    }

    /// <summary>Show the side panel and switch it to the given pane (for discoverability
    /// via the View menu).</summary>
    public void ShowPane(SidePane pane)
    {
        ActivePane = pane;
        ShowOutline = true;
    }

    /// <summary>Toggle a side pane: hide the side panel if it is already the active pane,
    /// otherwise show the panel and switch to it (keyboard pane shortcuts).</summary>
    public void TogglePane(SidePane pane)
    {
        if (ShowOutline && ActivePane == pane)
            ShowOutline = false;
        else
        {
            ActivePane = pane;
            ShowOutline = true;
        }
    }

    /// <summary>Raised when bookmarks or navigation-back availability change, so the
    /// Bookmarks pane can refresh its list and Back button.</summary>
    public event Action? BookmarksChanged;
    internal void NotifyBookmarksChanged() => BookmarksChanged?.Invoke();

    /// <summary>Raised when a side pane navigates the document via a click, so the window can
    /// move keyboard focus to the viewport — otherwise the pane keeps the focus and subsequent
    /// arrows/scroll move its list instead of the page.</summary>
    public event Action? ViewportFocusRequested;

    /// <summary>Called when a side pane navigates the document via a click. A discrete jump
    /// shouldn't inherit continuous-scroll momentum from an arrow key that's still held (in rail
    /// mode that briefly fought the new position), so reset the held arrow input first, then ask
    /// the window to focus the viewport.</summary>
    public void RequestViewportFocus()
    {
        _controller.HandleArrowRelease(true);
        _controller.ClearPageEdgeHold();
        ViewportFocusRequested?.Invoke();
    }

    // --- Multi-viewport pane commands (raised to MainWindow, which owns the pane / window views) ---

    /// <summary>Add a split pane to the right of the focused one (VS Code "Split Right").</summary>
    public event Action? SplitRightRequested;
    /// <summary>Close the focused split pane / tear-off window (the primary pane can't be closed).</summary>
    public event Action? CloseSurfaceRequested;
    /// <summary>Move the focused split pane into its own floating window (or open a new window).</summary>
    public event Action? MoveSurfaceToWindowRequested;
    /// <summary>Collapse back to a single primary pane (close every extra pane + tear-off window).</summary>
    public event Action? CloseExtraSurfacesRequested;

    /// <summary>Whether viewport splitting / tear-off is available (a document must be open).</summary>
    public bool CanSplitViewport => ActiveTab is not null;

    public void RequestSplitRight() { if (ActiveTab is not null) SplitRightRequested?.Invoke(); }
    public void RequestCloseSurface() => CloseSurfaceRequested?.Invoke();
    public void RequestMoveSurfaceToWindow() { if (ActiveTab is not null) MoveSurfaceToWindowRequested?.Invoke(); }
    public void RequestCloseExtraSurfaces() => CloseExtraSurfacesRequested?.Invoke();

    [ObservableProperty] private bool _showMinimap;

    /// <summary>When armed (via the toolbar's "Start rail here" toggle), the next viewport click
    /// force-activates rail mode at that point regardless of zoom — see <see cref="ActivateRailAtClick"/>.
    /// Consumed (reset to false) by that click, by Escape, or by toggling the button off. Mutually
    /// exclusive with <see cref="FreezeArmMode"/> — both are viewport-placement gestures, so both
    /// notify <see cref="ViewportPlacementArmed"/>.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ViewportPlacementArmed))]
    [NotifyPropertyChangedFor(nameof(ToolBarOpacity))]
    private bool _armActivateRailClick;

    /// <summary>When set (via a Freeze-mode control), the pointer shows the matching guide line(s) and
    /// the next viewport click drops the freeze split there — see <see cref="PlaceFreeze"/>. Cleared by
    /// that click, by Escape, by re-picking the same mode, or on tab switch.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FreezePlacementArmed))]
    [NotifyPropertyChangedFor(nameof(ViewportPlacementArmed))]
    [NotifyPropertyChangedFor(nameof(ToolBarOpacity))]
    private FreezeMode _freezeArmMode;

    [ObservableProperty] private bool _showSettings;
    [ObservableProperty] private bool _showAbout;
    [ObservableProperty] private bool _showShortcuts;

    /// <summary>Header of the Settings tab to select on next open, or null for whatever tab was
    /// last shown. Set by <see cref="OpenSettingsTab"/>, consumed (and cleared) by MainWindow when
    /// it constructs the <c>SettingsWindow</c>.</summary>
    [ObservableProperty] private string? _settingsInitialTab;

    /// <summary>Opens Settings pre-scrolled to a specific tab (matched by its <c>TabItem.Header</c>
    /// text, e.g. "Scanned Pages") — used by toast actions that point the user at the setting that unblocks
    /// them, rather than just describing it in text.</summary>
    public void OpenSettingsTab(string tabHeader)
    {
        SettingsInitialTab = tabHeader;
        ShowSettings = true;
    }

    /// <summary>One-click fix for the PP-DocLayoutV3 advisories (issue #232, and the V4 migration
    /// prompt): switches the built-in layout model. Takes effect next launch, same "restart to apply"
    /// convention as every other layout-model setting — doesn't touch the live worker. When a file the
    /// switch needs isn't on disk yet — the target's model, or, with GPU acceleration on, its separate
    /// GPU model (Heron and V4 have one; V3 doesn't) — says so and opens the Settings page whose
    /// Download button fetches it.</summary>
    internal void SwitchLayoutModel(BuiltinAnalyzer target)
    {
        var customModel = CustomLayoutModelConfig.Load();
        customModel.BuiltinAnalyzer = target;
        // Only a target with no GPU model drops the GPU preference. A custom model being enabled is
        // not a reason: the preference applies again the moment the reader turns the custom model off.
        if (LayoutModelDownloader.GpuDescriptorFor(target) is null)
            customModel.Accelerator = AcceleratorPreference.Cpu;
        customModel.Save();
        var name = CustomLayoutModelLoader.DisplayNameOf(target);

        if (customModel.Enabled)
        {
            ShowModelToast(IsScanAllActive
                ? $"{name} chosen, but your custom model is still on. Turn it off in Settings ▸ Layout Model to use {name}."
                : $"{name} chosen, but your custom model is still on. Turn it off to use {name}.");
            if (!IsScanAllActive) OpenSettingsTab("Layout Model");
            return;
        }

        // Settings doesn't open during Scan All, so name the page instead of saying "here".
        bool canOpen = !IsScanAllActive;
        string Here(string tab) => canOpen ? "here" : $"in Settings ▸ {tab} after the scan";
        void Open(string tab) { if (canOpen) OpenSettingsTab(tab); }

        bool gpuOn = customModel.Accelerator == AcceleratorPreference.Gpu && WebGpuAccelerator.IsAvailable;
        // A GPU model that is the CPU file itself (V3's) is not a second download.
        var gpuDesc = gpuOn && LayoutModelDownloader.GpuDescriptorFor(target) is { } g
                      && g.FileName != LayoutModelDownloader.DescriptorFor(target)?.FileName
            ? g
            : null;
        bool gpuMissing = gpuDesc is not null && LayoutModelLocator.FindModelPath(gpuDesc) is null;
        // With the GPU model on disk the CPU file isn't needed to start (the GPU file runs on either).
        bool cpuMissing = !CustomLayoutModelLoader.IsCpuModelInstalled(target) && (gpuDesc is null || gpuMissing);

        if (cpuMissing && gpuMissing)
        {
            // Layout Model's Download fetches the GPU model too on a machine with a GPU.
            ShowModelToast($"Switched to {name}. Download it {Here("Layout Model")} (with its GPU model), then restart.");
            Open("Layout Model");
        }
        else if (cpuMissing)
        {
            ShowModelToast($"Switched to {name}. Download it {Here("Layout Model")}, then restart.");
            Open("Layout Model");
        }
        else if (gpuMissing)
        {
            ShowModelToast($"Switched to {name}. Download its GPU model {Here("Performance")} (~{gpuDesc!.ApproxSizeMb} MB), then restart.");
            Open("Performance");
        }
        else
        {
            ShowModelToast($"Switched to {name}. Restart to apply.");
        }
    }

    /// <summary>The startup model advisory (built in the constructor), shown once the main window is
    /// open — a toast queued before then would spend its time behind the splash screen.</summary>
    private Action? _startupAdvisory;

    /// <summary>Called from <c>window.Opened</c>: shows the startup model advisory, if any.</summary>
    public void ShowStartupAdvisory()
    {
        var advisory = _startupAdvisory;
        _startupAdvisory = null;
        advisory?.Invoke();
    }

    [ObservableProperty] private bool _showGoToPage;
    [ObservableProperty] private string? _cleanupMessage;

    [ObservableProperty] private bool _isFullScreen;
    [ObservableProperty] private bool _showFullScreenHeader;
    [ObservableProperty] private bool _showFullScreenFooter;
    [ObservableProperty] private bool _showBookmarkDialog;

    /// <summary>
    /// When true, the annotation toolbar's tool section is shown and annotation
    /// editing gestures are active. Text selection/copy remain available outside
    /// this mode. Toggled via the toolbar, the right-click menu, Ctrl+E, the Edit
    /// menu, or implicitly by picking an annotation tool (keys 1–5).
    /// </summary>
    [ObservableProperty] private bool _isAnnotationMode;

    partial void OnIsAnnotationModeChanged(bool value)
    {
        // Annotation mode is a pointer mode too: entering it displaces the reading guide.
        if (value && IsReadingGuideMode) IsReadingGuideMode = false;
        if (value) OfferAuthorName(); // before the first note is drawn, so it is signed if the reader agrees
        if (!value)
        {
            // Leaving annotation mode: drop any active tool and selected annotation
            // so the viewport returns to plain browse/pan. Entering preserves any
            // current text selection so markup can be applied immediately.
            SetAnnotationTool(AnnotationTool.None);
            SelectedAnnotation = null;
            OnPropertyChanged(nameof(SelectedAnnotation));
            InvalidateAnnotations();
        }
    }

    /// <summary>Raised after any annotation content mutation (add/edit/delete/undo/
    /// import/review-state) so views like the Comments panel can refresh.</summary>
    public event Action? AnnotationsMutated;
    internal void NotifyAnnotationsMutated() => AnnotationsMutated?.Invoke();

    // --- Scan All (whole-document figure discovery) ---
    [ObservableProperty] private bool _isScanAllActive;
    [ObservableProperty] private string _scanAllProgress = "";
    private DispatcherTimer? _scanAllTimer;
    private int _scanAllOriginalWindowPages;
    private int _scanAllLastScanned;
    private int _scanAllStallTicks;
    // ~30s of stalled progress (no page completed) before we give up — long
    // enough to ride out a slow page on a weak CPU, short enough to recover
    // from a wedged analysis worker without locking the UI indefinitely.
    // 150 ticks * 200ms _scanAllTimer interval = 30s (was 600 * 50ms — keep in sync with the interval).
    private const int ScanAllStallTickLimit = 150;

    /// <summary>True when the tab bar should be visible (not fullscreen, or hovering at top edge).</summary>
    public bool IsTabBarVisible => !IsFullScreen || ShowFullScreenHeader;

    /// <summary>True when the status bar should be visible (not fullscreen, or hovering at bottom edge).</summary>
    public bool IsStatusBarVisible => !IsFullScreen || ShowFullScreenFooter;

    partial void OnIsFullScreenChanged(bool value)
    {
        OnPropertyChanged(nameof(IsTabBarVisible));
        OnPropertyChanged(nameof(IsStatusBarVisible));
        if (!value)
        {
            ShowFullScreenHeader = false;
            ShowFullScreenFooter = false;
        }
    }

    partial void OnShowFullScreenHeaderChanged(bool value) => OnPropertyChanged(nameof(IsTabBarVisible));
    partial void OnShowFullScreenFooterChanged(bool value) => OnPropertyChanged(nameof(IsStatusBarVisible));

    public ObservableCollection<TabViewModel> Tabs { get; } = [];

    // Delegated state from controller subsystems
    public List<SearchMatch> SearchMatches => _controller.Search.SearchMatches;
    public List<SearchMatch>? CurrentPageSearchMatches => _controller.Search.CurrentPageSearchMatches;
    /// <summary>Search matches on a specific page (or null). Lets each viewport surface render its OWN
    /// page's highlights — a split pane / tear-off can sit on a different page than the focused view,
    /// for which <see cref="CurrentPageSearchMatches"/> (the focused view's page) would be wrong.</summary>
    public IReadOnlyList<SearchMatch>? MatchesForPage(int page) => _controller.Search.MatchesForPage(page);
    public int ActiveMatchIndex
    {
        get => _controller.Search.ActiveMatchIndex;
        set => _controller.Search.ActiveMatchIndex = value;
    }

    /// <summary>True when there is a reachable active search match. In a block-confined (portal)
    /// viewport the search can have matches but none the block clamp can scroll to, so Core reports
    /// <see cref="ActiveMatchIndex"/> == -1; this surfaces Core's
    /// <see cref="RailReader.Core.Commands.SearchResult.HasActiveMatch"/> predicate so a 1-based
    /// "{i} of {n}" counter guards on it and never renders "match 0 of N" (RailReaderCore 0.45.2).
    /// An unconfined view always reports true when matches exist.</summary>
    public bool HasActiveSearchMatch => _controller.Search.GetSearchState().HasActiveMatch;

    public AnnotationTool ActiveTool => _controller.Annotations.ActiveTool;
    public bool IsAnnotating => _controller.Annotations.IsAnnotating;
    public Annotation? SelectedAnnotation
    {
        get => _controller.Annotations.SelectedAnnotation;
        set => _controller.Annotations.SelectedAnnotation = value;
    }
    public Annotation? PreviewAnnotation => _controller.Annotations.PreviewAnnotation;
    public string ActiveAnnotationColor
    {
        get => _controller.Annotations.ActiveAnnotationColor;
        set => _controller.Annotations.ActiveAnnotationColor = value;
    }
    public float ActiveAnnotationOpacity
    {
        get => _controller.Annotations.ActiveAnnotationOpacity;
        set => _controller.Annotations.ActiveAnnotationOpacity = value;
    }
    public float ActiveStrokeWidth
    {
        get => _controller.Annotations.ActiveStrokeWidth;
        set => _controller.Annotations.ActiveStrokeWidth = value;
    }

    public string? SelectedText => _controller.Annotations.SelectedText;
    public List<HighlightRect>? TextSelectionRects => _controller.Annotations.TextSelectionRects;

    public Action<string>? CopyToClipboard
    {
        get => _controller.Annotations.CopyToClipboard;
        set => _controller.Annotations.CopyToClipboard = value;
    }

    public bool AutoScrollActive => _controller.AutoScrollActive;

    // --- Menu-item enablement gating (so impossible actions grey out) ---

    /// <summary>True when a document tab is open. Document-dependent menu items gate on this.</summary>
    public bool HasDocument => ActiveTab is not null;

    /// <summary>True when the active document is encrypted/password-protected. Flattened annotated
    /// export refuses an encrypted source, so "Export with Annotations" gates this out.</summary>
    public bool IsActiveDocumentEncrypted => !string.IsNullOrEmpty(ActiveTab?.Pdf.Password);

    /// <summary>"Export with Annotations" (flattened PDF) is possible only for an unencrypted open
    /// document — the annotation export service refuses an encrypted source.</summary>
    public bool CanExportAnnotated => HasDocument && !IsActiveDocumentEncrypted;

    /// <summary>Block copy-as-LaTeX/Markdown/Description require a configured VLM (a model, plus an endpoint
    /// unless the provider has a default one) and an
    /// open document). Copy-as-Image needs neither a VLM (it is a local crop) — it gates on <see cref="HasDocument"/>.</summary>
    public bool CanVlmCopyBlock => HasDocument && Services.VlmClients.EndpointFrom(AppConfig).IsConfigured;

    /// <summary>True when semi-auto scroll has parked on a stop unit (equation / table / figure /
    /// heading, or a column / page break) and is waiting for an explicit advance keypress. Drives
    /// the "parked — press D" affordance. Transitions are detected during the animation poll (Core
    /// parks mid-Tick and does not raise StateChanged for it), see <see cref="OnAnimationFrame"/>.</summary>
    public bool AutoScrollParked => _controller.AutoScrollParked;
    public bool RailPaused => _controller.RailPaused;

    public void ResumeRailFromPause()
        => Dispatch(_controller.ResumeRailFromPause, InvalidateCameraAndTab, animate: true);

    // Latched free pan: Ctrl held on its own for FreePanLatchHold, then released, leaves free pan on
    // (Core's BeginFreePan) until the next Ctrl release. Any other key, a press or a Ctrl+wheel while
    // Ctrl is down makes it a chord instead, so shortcuts and Ctrl-drag / Ctrl-zoom are unchanged. A
    // Ctrl release a dialog swallowed (a note opened mid free pan) leaves the pan on the same way.
    private static readonly TimeSpan FreePanLatchHold = TimeSpan.FromSeconds(1);
    private bool _ctrlHeld;
    private long _ctrlAloneSince; // 0 = this Ctrl press can no longer latch

    public void OnCtrlPressed()
    {
        if (_ctrlHeld) return; // key repeat, or a press whose release went to a dialog
        _ctrlHeld = true;
        _ctrlAloneSince = Stopwatch.GetTimestamp();
    }

    /// <summary>Ctrl is part of a chord (another key, a press, a Ctrl+wheel): no latch on release.</summary>
    public void OnCtrlChorded() => _ctrlAloneSince = 0;

    /// <summary>Ends a free pan, or latches one after a lone hold. True when it did either.</summary>
    public bool OnCtrlReleased()
    {
        bool latch = _ctrlAloneSince != 0 && Stopwatch.GetElapsedTime(_ctrlAloneSince) >= FreePanLatchHold;
        _ctrlHeld = false;
        _ctrlAloneSince = 0;
        if (RailPaused)
        {
            ResumeRailFromPause();
            return true;
        }
        if (!latch || IsScanAllActive || !_controller.BeginFreePan()) return false;
        InvalidateCameraAndTab();
        return true;
    }

    /// <summary>The window lost focus: its Ctrl release may never arrive, so forget the press.</summary>
    public void ResetCtrlTracking()
    {
        _ctrlHeld = false;
        _ctrlAloneSince = 0;
    }

    [ObservableProperty] private bool _jumpMode;
    partial void OnJumpModeChanged(bool value) => _controller.JumpMode = value;

    /// <summary>The mutable, file-backed config. UI binds to this; Core sees only an immutable snapshot via <see cref="CoreSettings"/>.</summary>
    public AppConfig AppConfig => _appConfig;
    private readonly AppConfig _appConfig;
    public ColourEffectShaders ColourEffects { get; }
    public DocumentController Controller => _controller;

    public TabViewModel? ActiveTab =>
        ActiveTabIndex >= 0 && ActiveTabIndex < Tabs.Count ? Tabs[ActiveTabIndex] : null;

    /// <summary>
    /// Human-readable name of the layout-detection model loaded at startup
    /// (e.g. "PP-DocLayoutV3", "Docling Heron", "Custom: foo.onnx"). Null if
    /// the analyzer failed to initialise (layout-less mode). Shown in the
    /// debug overlay so users can tell at a glance which model is active.
    /// </summary>
    public string? ActiveLayoutModelName { get; private set; }

    /// <summary>The accelerator actually resolved for layout analysis this session (a resolve-time
    /// signal — see <see cref="CustomLayoutModelLoader.Resolution.IsGpu"/>'s doc comment for the
    /// narrow edge case it doesn't catch). Frozen at startup like <see cref="ActiveLayoutModelName"/>;
    /// a Settings change here needs a restart to take effect — read this, not the live config, in
    /// anything that reports "what's actually running" (debug overlay, Models tab).</summary>
    public AcceleratorPreference ActiveLayoutAccelerator { get; private set; }

    /// <summary>The resolved layout architecture this session, or null for the custom-model path or
    /// no model at all. See <see cref="ActiveLayoutAccelerator"/>'s doc comment on "frozen at startup".</summary>
    public LayoutModelArchitecture? ActiveLayoutArchitecture { get; private set; }

    /// <summary>The built-in model the reader chose (<c>custom_layout_model.json</c>) as read at
    /// startup, or null when the custom-model path is enabled. Differs from
    /// <see cref="ActiveLayoutArchitecture"/> when the chosen model isn't on disk and the resolver fell
    /// back to another — the advisories key on this, so they never offer to replace a model the
    /// reader didn't pick. Frozen at startup like <see cref="ActiveLayoutAccelerator"/>.</summary>
    public BuiltinAnalyzer? ActiveLayoutChoice { get; private set; }

    /// <summary>The chosen built-in model wasn't on disk at startup, so the resolver loaded another
    /// (<see cref="ActiveLayoutModelName"/>). Frozen at startup; shown in Settings ▸ Models as well as
    /// the startup toast.</summary>
    public bool ActiveLayoutFellBack { get; private set; }

    /// <summary>GPU acceleration was on and a device present at startup, but the chosen model's
    /// separate GPU file (this descriptor) wasn't on disk, so layout runs on the CPU — else null.
    /// Frozen at startup; shown in Settings ▸ Models as well as the startup toast.</summary>
    public LayoutModelDescriptor? ActiveLayoutMissingGpuModel { get; private set; }

    /// <summary>Set in the constructor when OCR's GPU request was refused because layout holds the
    /// GPU; reported by <see cref="BuildStartupAdvisory"/>.</summary>
    private bool _ocrGpuSkippedAtStartup;

    /// <summary>"GPU" / "CPU" for the layout accelerator in use, for the debug badge and Settings ▸
    /// Models. A GPU resolution whose analyzer then had to be built on the CPU
    /// (<see cref="CustomLayoutModelLoader.GpuFellBackToCpu"/>, set when the worker constructs it)
    /// reads as CPU, so neither reports a GPU the session isn't using.</summary>
    public string ActiveLayoutAcceleratorLabel => ActiveLayoutAccelerator != AcceleratorPreference.Gpu ? "CPU"
        : CustomLayoutModelLoader.GpuFellBackToCpu ? "CPU (GPU failed to start)" : "GPU";

    /// <summary>Display name of the OCR language pack actually in use this session — the bundled
    /// default text when none is selected, or when the selected one isn't installed (mirrors
    /// <see cref="ResolveOcrModelSet"/>'s own silent fallback). Frozen at startup like
    /// <see cref="ActiveLayoutModelName"/>.</summary>
    public string? ActiveOcrModelName { get; private set; }

    /// <summary><see cref="RailReader.Core.Ocr.RapidOcr.OcrModelDescriptor.Id"/> of the OCR
    /// language pack actually in use this session, or null for the bundled default — the
    /// structured counterpart to <see cref="ActiveOcrModelName"/>, for callers that need to test
    /// against a specific pack (e.g. the OCR-GPU-with-Tiny-pack advisory) rather than compare
    /// display strings.</summary>
    public string? ActiveOcrModelSetId { get; private set; }

    /// <summary>The accelerator actually resolved for OCR this session — see
    /// <see cref="ActiveLayoutAccelerator"/>'s doc comment (same "frozen at startup" caveat).</summary>
    public AcceleratorPreference ActiveOcrAccelerator { get; private set; }

    /// <summary>Bundled-default display text for the OCR language pack, shared by
    /// <see cref="ResolveOcrModelSet"/> and Settings' own pack picker.</summary>
    internal const string BundledOcrPackDisplayName = "Default (bundled, Latin script)";

    /// <summary>
    /// Multi-line "what's actually running" text for the debug overlay's model badge (Shift+D) —
    /// layout model + accelerator, and OCR mode + pack + accelerator when OCR is on. Model/pack/
    /// accelerator info is frozen at startup (the <c>Active*</c> properties above); OCR mode itself
    /// is read live off <see cref="Controller"/> since — unlike the others — it doesn't need a
    /// restart to change (<c>DocumentController.OcrMode</c>'s setter applies immediately).
    /// </summary>
    public string DebugModelBadgeText
    {
        get
        {
            var layoutLine = $"Layout: {ActiveLayoutModelName} · {ActiveLayoutAcceleratorLabel}";

            var ocrMode = Controller.OcrMode;
            if (ocrMode == OcrMode.Off) return $"{layoutLine}\nOCR: Off";

            var ocrAccel = ActiveOcrAccelerator == AcceleratorPreference.Gpu ? "GPU" : "CPU";
            return $"{layoutLine}\nOCR: {ocrMode} · {ActiveOcrModelName} · {ocrAccel}";
        }
    }

    /// <summary>Path to the current session log file, or null if file logging unavailable.</summary>
    public string? LogFilePath => _logger.LogFilePath;

    /// <summary>Suboptimal-combo check (issue #232), shared by this constructor's startup toast and
    /// <c>SettingsWindow.UpdateModelsOverview</c>'s Models-tab panel — a single definition so the
    /// two can't silently diverge. Plain-FP32 PP-DocLayoutV3 on CPU is a materially worse CPU
    /// experience than an INT8 model (V4 or Heron); see <see cref="BuildStartupAdvisory"/> for
    /// the full rationale (why CPU, not just "which architecture"). Only when the reader chose V3
    /// (<paramref name="choice"/>): V3 reached by falling back from a model that isn't downloaded
    /// gets the "not downloaded" message instead, and a custom model (null) gets neither.</summary>
    public static bool IsLayoutFp32V3OnCpu(LayoutModelArchitecture? architecture, AcceleratorPreference accelerator,
        BuiltinAnalyzer? choice)
        => choice == BuiltinAnalyzer.PpDocLayoutV3
           && architecture == LayoutModelArchitecture.PPDocLayoutV3 && accelerator == AcceleratorPreference.Cpu;

    /// <summary>
    /// The one model advisory to show at startup, or null. Suboptimal-combo advisories (issue #232)
    /// are also shown persistently in Settings ▸ Models (SettingsWindow.UpdateModelsOverview), so
    /// this toast is a one-time-per-session heads-up, not the only place to see it — which matters
    /// because ShowStatusToast replaces whatever's currently shown, so only one is returned (two
    /// combined into one toast when both suboptimal-combo checks apply). Reads the frozen
    /// <c>Active*</c> state, never the live Settings selection.
    /// </summary>
    private Action? BuildStartupAdvisory(CustomLayoutModelConfig layoutChoice)
    {
        // 3. and 4. below are recorded for Settings ▸ Models whatever toast is shown.
        ActiveLayoutFellBack = ActiveLayoutChoice is { } chosenModel && ActiveLayoutArchitecture is { } activeArch
            && activeArch != CustomLayoutModelLoader.ArchitectureOf(chosenModel);
        var missingGpu = ActiveLayoutChoice is { } chosenForGpu && !ActiveLayoutFellBack
            && layoutChoice.Accelerator == AcceleratorPreference.Gpu && ActiveLayoutAccelerator == AcceleratorPreference.Cpu
            && WebGpuAccelerator.IsAvailable
            && LayoutModelDownloader.GpuDescriptorFor(chosenForGpu) is { } gpuFile && LayoutModelLocator.FindModelPath(gpuFile) is null
                ? gpuFile
                : null;
        ActiveLayoutMissingGpuModel = missingGpu;

        // A hand-edited config with both GPU switches on: layout kept the GPU, OCR was moved to CPU.
        // The reader asked for something they didn't get, so this comes first.
        if (_ocrGpuSkippedAtStartup)
        {
            return () => ShowStatusToast(
                "OCR GPU acceleration was skipped because layout GPU acceleration is already using the GPU slot —",
                "review Performance settings", () => OpenSettingsTab("Performance"));
        }

        // 1. Plain-FP32 PP-DocLayoutV3 on CPU is a materially worse CPU experience than an INT8
        //    model — most likely right after picking the "Faster scanned OCR" preset (forces layout
        //    to CPU) while BuiltinAnalyzer was still V3 from an earlier "Faster page navigation"
        //    session. Only when the reader chose V3.
        bool layoutSuboptimal = IsLayoutFp32V3OnCpu(ActiveLayoutArchitecture, ActiveLayoutAccelerator, ActiveLayoutChoice);
        // 2. OCR GPU acceleration measured NO speedup with the Tiny language pack (confirmed twice
        //    in the issue's own benchmark corpus — Tiny's recognition pass is too small to hide GPU
        //    dispatch overhead) — so having it on with Tiny just burns the exclusive GPU slot for
        //    nothing, when layout could be using it instead (~8x, on every page rather than only
        //    scanned ones).
        bool ocrGpuWastedOnTiny = IsOcrGpuWastedOnTinyPack(ActiveOcrAccelerator, ActiveOcrModelSetId);
        // 3. The chosen model isn't on disk and the resolver fell back to another.
        bool layoutFellBack = ActiveLayoutFellBack;
        // 4. GPU acceleration is on and a device is present, but the chosen model's GPU file (Heron's
        //    and V4's are separate downloads) isn't, so layout runs on the CPU.
        var gpuDesc = ActiveLayoutMissingGpuModel;
        bool gpuModelMissing = gpuDesc is not null;

        if (layoutSuboptimal && ocrGpuWastedOnTiny)
        {
            _logger.Warn("[Advisory] Both layout (FP32 V3 on CPU) and OCR (GPU with the no-win Tiny pack) acceleration look suboptimal this session — see Settings ▸ Models.");
            return () => ShowStatusToast(
                "Layout and OCR acceleration both look suboptimal this session —",
                "review in Settings", () => OpenSettingsTab("Models"));
        }
        if (layoutSuboptimal)
        {
            // Warn + one-click fix rather than silently overriding an explicit model choice. V4 first
            // (it keeps model reading order, the reason to have chosen V3), Heron second.
            _logger.Warn("[Advisory] Running FP32 PP-DocLayoutV3 on CPU — PP-DocLayoutV4 (INT8) or Docling Heron (INT8) would be faster here.");
            return () => ShowStatusToast(
                "Layout is running the heavier FP32 PP-DocLayoutV3 on CPU — PP-DocLayoutV4 keeps model reading order, orders text better and is about twice as fast —",
                [
                    new ToastButton("switch to V4", () => SwitchLayoutModel(BuiltinAnalyzer.PpDocLayoutV4)),
                    new ToastButton("switch to Heron", () => SwitchLayoutModel(BuiltinAnalyzer.Heron)),
                ],
                ModelChoiceToastDurationMs);
        }
        if (layoutFellBack)
        {
            var chosenName = CustomLayoutModelLoader.DisplayNameOf(ActiveLayoutChoice!.Value);
            return () => ShowStatusToast(
                $"{chosenName} isn't downloaded, so {ActiveLayoutModelName} is in use —",
                [new ToastButton("download it", () => OpenSettingsTab("Layout Model"))],
                ModelChoiceToastDurationMs);
        }
        if (gpuModelMissing)
        {
            var chosenName = CustomLayoutModelLoader.DisplayNameOf(ActiveLayoutChoice!.Value);
            return () => ShowStatusToast(
                $"{chosenName} is on the CPU: its GPU model isn't downloaded —",
                [new ToastButton($"download it (~{gpuDesc!.ApproxSizeMb} MB)", () => OpenSettingsTab("Performance"))],
                ModelChoiceToastDurationMs);
        }
        if (IsV3OnGpu(ActiveLayoutArchitecture, ActiveLayoutAccelerator, ActiveLayoutChoice) && !layoutChoice.V4MigrationOffered)
        {
            // V3 on the GPU is not slow, so no per-session advisory — but V4 supersedes it, so offer
            // the switch until the reader answers (it needs a download and changes rail stops
            // slightly). Recorded only on an answer: a toast another one replaced, or that timed out
            // unseen, is offered again next launch.
            _logger.Info("[Advisory] PP-DocLayoutV3 is active — offering PP-DocLayoutV4.");
            return () => ShowStatusToast(
                "PP-DocLayoutV4 supersedes PP-DocLayoutV3: better reading order, and faster —",
                [
                    new ToastButton("switch to V4", () => { MarkV4MigrationAnswered(); SwitchLayoutModel(BuiltinAnalyzer.PpDocLayoutV4); }),
                    new ToastButton("keep V3", MarkV4MigrationAnswered),
                ],
                ModelChoiceToastDurationMs);
        }
        if (ocrGpuWastedOnTiny)
        {
            // No single obviously-correct fix (disable OCR GPU? switch to Medium and download it?
            // give the slot to layout instead?), so this points at Settings rather than acting —
            // unlike the layout advisory above, which has one unambiguous fix.
            _logger.Warn("[Advisory] OCR GPU acceleration is on with the Tiny pack, which measured no GPU speedup — the slot would help layout analysis more.");
            return () => ShowStatusToast(
                "OCR GPU acceleration is on with the Tiny pack, which sees no measurable speedup on GPU — the slot would help layout analysis more —",
                "review Performance settings", () => OpenSettingsTab("Performance"));
        }
        return null;
    }

    private static void MarkV4MigrationAnswered()
    {
        var customModel = CustomLayoutModelConfig.Load();
        customModel.V4MigrationOffered = true;
        customModel.Save();
    }

    /// <summary>The reader chose PP-DocLayoutV3 and runs it on the GPU: not slow, but PP-DocLayoutV4
    /// supersedes it. Shared by the one-time startup offer and Settings ▸ Models' standing one.</summary>
    public static bool IsV3OnGpu(LayoutModelArchitecture? architecture, AcceleratorPreference accelerator,
        BuiltinAnalyzer? choice)
        => choice == BuiltinAnalyzer.PpDocLayoutV3
           && architecture == LayoutModelArchitecture.PPDocLayoutV3 && accelerator == AcceleratorPreference.Gpu;

    /// <summary>Suboptimal-combo check (issue #232), shared the same way as <see cref="IsLayoutFp32V3OnCpu"/>
    /// — OCR GPU acceleration on with the PP-OCRv6 Tiny pack, which the issue's own benchmark
    /// corpus measured no speedup from (confirmed twice).</summary>
    public static bool IsOcrGpuWastedOnTinyPack(AcceleratorPreference accelerator, string? modelSetId)
        => accelerator == AcceleratorPreference.Gpu && modelSetId == OcrModelRegistry.PPOCRv6Tiny.Id;

    /// <summary>
    /// Resolves the persisted OCR language-pack choice to a model set for <c>RapidOcrService</c>
    /// plus the display name actually in effect (the bundled default's, when <paramref name="modelSetId"/>
    /// is null, unknown, or selected-but-not-installed — the model set is null in all three of those
    /// cases too, so the display name is the only way to tell them apart from "a real pack, verified
    /// on disk").
    /// </summary>
    internal static (RapidOcrModelSet? ModelSet, string DisplayName, string? Id) ResolveOcrModelSet(string? modelSetId, ILogger logger)
    {
        if (modelSetId is null) return (null, BundledOcrPackDisplayName, null);

        if (OcrModelRegistry.ById(modelSetId) is not { } desc)
        {
            logger.Debug($"[OCR] Unknown language pack '{modelSetId}' in prefs; using the bundled default.");
            return (null, BundledOcrPackDisplayName, null);
        }

        // Locate() probes the same paths the downloader writes to and returns null unless every
        // file of the set (detector, recognizer, dictionary) is present.
        if (OcrModelLocator.Locate(desc.ModelSet) is null)
        {
            logger.Debug(
                $"[OCR] Language pack '{desc.DisplayName}' is selected but not installed; " +
                "using the bundled default. Download it in Settings ▸ Scanned Pages (advanced view), then restart.");
            return (null, BundledOcrPackDisplayName, null);
        }

        return (desc.ModelSet, desc.DisplayName, desc.Id);
    }

    public MainWindowViewModel(AppConfig config, ILogger? logger = null)
    {
        _appConfig = config;
        _logger = logger ?? RailReaderLogging.Logger;
        ColourEffects = new ColourEffectShaders(_logger);
        // Sidecar annotations (PDFs the store can't write back into) are named by content identity, not
        // path (Core 0.72.0), so they follow a moved, renamed or copied file like portals and rotation do.
        // OpenDocument resolves the identity before loading annotations, so Peek (no file access) is
        // enough here. A failed lookup is surfaced rather than silently reading or writing elsewhere.
        AnnotationService.Default.DocumentKeyResolver = DocumentIdentity.Peek;
        AnnotationService.Default.OnResolverFailure = (path, ex) => Dispatcher.UIThread.Post(() =>
            ShowStatusToast($"Couldn't locate the saved annotations for {Path.GetFileName(path)} — see the log."));
        _controller = new DocumentController(config.ToCoreSettings(), config, CompositeAnnotationStore.Default,
            new AvaloniaThreadMarshaller(), new RailReader.Renderer.Skia.SkiaPdfServiceFactory(), _logger);
        InitLibrary();
        var ocrPrefs = OcrPreferences.Load();
        var ocrMode = ocrPrefs.Mode;
        // A non-default choice takes effect on next launch, not live — AnalysisWorker constructs
        // the OCR service once, eagerly, at worker-thread startup (mirrors the layout-model
        // "Restart to apply" convention). Null falls back to RapidOcrService's own bundled default
        // (PP-OCRv5, Latin-only, no download needed).
        //
        // The choice is persisted the moment it is picked in the settings dropdown, which is well
        // before its ~138 MB of weights finish downloading (and the download may never happen at
        // all). Resolving it blindly would hand RapidOcrService a set whose files aren't on disk;
        // it throws FileNotFoundException, and OCR is then dead for the entire session — losing the
        // bundled recognizer too, which would have worked fine. So verify the set is actually
        // locatable and otherwise fall back to the bundled default; the settings status line already
        // tells the user the pack is uninstalled, and downloading it later just starts working.
        var (ocrModelSet, ocrModelName, ocrModelId) = ResolveOcrModelSet(ocrPrefs.ModelSetId, _logger);
        ActiveOcrModelName = ocrModelName;
        ActiveOcrModelSetId = ocrModelId;

        // Resolve layout FIRST — before deciding OCR's GPU eligibility — so that decision can be
        // gated on resolution.IsGpu, the actual answer, rather than a prediction from raw config
        // shape. A prediction can diverge from what ResolveModel really does whenever one of its
        // fallback paths kicks in (a custom model enabled but its files are missing/invalid falls
        // through to a GPU-eligible built-in; PP-DocLayout-S selected but its file is missing falls
        // through to GPU-eligible Heron, then V4, then V3) — and a diverged prediction here is exactly the
        // shape that puts both worker stages on WebGPU at once — a process crash on ONNX Runtime
        // ≤1.29 (onnxruntime#32561), and a configuration this app deliberately doesn't run (see the
        // OCR GPU gate below): OCR grabs the GPU slot believing layout won't use it, while layout's
        // real fallback lands on GPU too.
        var layoutChoice = CustomLayoutModelConfig.Load();
        ActiveLayoutChoice = layoutChoice.Enabled ? null : layoutChoice.BuiltinAnalyzer;
        CustomLayoutModelLoader.Resolution resolution;
        try
        {
            resolution = CustomLayoutModelLoader.ResolveModel(config, _logger);
        }
        catch (Exception ex)
        {
            _logger.Error("[ONNX] Layout model resolution failed", ex);
            resolution = default; // every field null/false — treated as "no model" below
        }
        ActiveLayoutAccelerator = resolution.IsGpu ? AcceleratorPreference.Gpu : AcceleratorPreference.Cpu;
        ActiveLayoutArchitecture = resolution.Architecture;

        // GPU for OCR and GPU for layout are mutually exclusive — an app policy, not a Core limit.
        // (On ONNX Runtime ≤1.29 two concurrent WebGPU Session.Run() calls crashed the process —
        // onnxruntime#32561, fixed by ORT 1.31 + WebGPU plugin 0.5; Core 0.87.1 validated both
        // AnalysisWorker stages on one GPU, RailReaderCore#193.) The rule stands because the
        // payoff depends on the OCR pack: beside GPU layout, the bundled pack and Tiny run OCR
        // slower on the GPU than on CPU, while Small and Medium still gain (see Core's
        // WebGpuAccelerator docs, re-measured for Core 0.91.0). Lifting it needs per-pack
        // placement, not just a removed check. Settings enforces "only one at a time" by
        // unchecking whichever wasn't just turned on, but a hand-edited sidecar file could still
        // have both set — reconcile defensively here too, with layout winning the tie (it's the
        // longer-standing feature, and its resolution is already computed above). See
        // OcrPreferences.Accelerator's doc comment.
        Action<Microsoft.ML.OnnxRuntime.SessionOptions>? ocrGpuHook = null;
        if (ocrPrefs.Accelerator == AcceleratorPreference.Gpu)
        {
            if (resolution.IsGpu)
            {
                _logger.Warn("[WebGPU] OCR GPU acceleration requested but layout GPU acceleration " +
                    "is also enabled — this app runs only one of the two on GPU at a time. Using CPU for OCR.");
                // Shown with the startup advisory (on window.Opened), ahead of it: a toast raised
                // here would sit behind the splash and then be replaced by that advisory.
                _ocrGpuSkippedAtStartup = true;
            }
            else
            {
                ocrGpuHook = WebGpuAccelerator.TryBuildSessionHook();
                if (ocrGpuHook is null)
                    _logger.Warn("[WebGPU] No compatible GPU device found for OCR — using CPU.");
            }
        }
        ActiveOcrAccelerator = ocrGpuHook is not null ? AcceleratorPreference.Gpu : AcceleratorPreference.Cpu;

        try
        {
            if (resolution.ModelPath != null && resolution.Capabilities != null && resolution.Factory != null)
            {
                _logger.Debug($"[ONNX] Starting worker with model: {resolution.ModelPath}");
                _controller.InitializeWorker(resolution.Capabilities, resolution.Factory,
                    ocrServiceFactory: () => new RapidOcrService(ocrModelSet, configureSession: ocrGpuHook), ocrMode: ocrMode);
                ActiveLayoutModelName = resolution.DisplayName;
            }
            else
            {
                // No ONNX model available: fall back to a model-free, pure-geometry analyzer so rail
                // reading still works (every block comes back BlockRole.Text — no role-keyed features).
                _logger.Debug("[ONNX] No model resolved; falling back to TextLayoutAnalyzer");
                _controller.InitializeWorker(
                    new LayoutModelCapabilities(TextLayoutAnalyzer.DefaultInputSize, [], ProvidesReadingOrder: false),
                    () => new TextLayoutAnalyzer(),
                    ocrServiceFactory: () => new RapidOcrService(ocrModelSet, configureSession: ocrGpuHook), ocrMode: ocrMode);
                ActiveLayoutModelName = "Text-only (no layout model)";
            }
        }
        catch (Exception ex)
        {
            _logger.Error("[ONNX] Worker init failed", ex);
            // Keep ActiveLayoutModelName non-null even on failure — the debug badge/advisories
            // already read ActiveLayoutAccelerator/Architecture unconditionally (set above), so a
            // null name here would be the only inconsistent piece of an otherwise-valid snapshot.
            ActiveLayoutModelName ??= "Unavailable (worker init failed)";
        }

        _startupAdvisory = BuildStartupAdvisory(layoutChoice);

        _controller.StateChanged += OnControllerStateChanged;
        _controller.StatusMessage += ShowStatusToast;
        // Push-based reading-context updates: Core fires these (on the UI thread) the moment the page
        // or rail reading position changes — including jumps that don't otherwise repaint the overlay
        // (e.g. NavigateToRole). Phase 3 removed the controller-level facades, so these are wired
        // per-viewport on the FOCUSED view (in WireFocusedSignals, re-pointed by FocusSurface) — the
        // old facade only ever fired for the focused view, so this is equivalent.
        WireAnnotationStoreSignals();
        SetupAnalysisResultSignal();
    }

    // Last-published menu-gating values, so a spurious ActiveTab raise re-publishes nothing.
    private bool _gateHasDocument, _gateEncrypted, _gateCanExport, _gateCanVlm;

    /// <summary>Menu-enablement gating (<see cref="HasDocument"/>, <see cref="CanExportAnnotated"/>,
    /// <see cref="CanVlmCopyBlock"/>) all derive from the active tab — open/close/switch, encryption —
    /// and the VLM config. Every one of those points re-raises <see cref="ActiveTab"/> (tab ops and
    /// <see cref="OnConfigChanged"/> included), so refresh the gating flags alongside it rather than
    /// touching each call site. <see cref="ActiveTab"/> is also re-raised on every animation frame
    /// (overlay refresh), so only re-publish a flag whose value actually changed — otherwise auto-scroll
    /// would needlessly re-evaluate every menu item's IsEnabled binding ~60×/s.</summary>
    protected override void OnPropertyChanged(System.ComponentModel.PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.PropertyName != nameof(ActiveTab)) return;

        ResumeReadAheadAfterRail();

        if (HasDocument is var hasDoc && hasDoc != _gateHasDocument)
        { _gateHasDocument = hasDoc; OnPropertyChanged(nameof(HasDocument)); }
        if (IsActiveDocumentEncrypted is var enc && enc != _gateEncrypted)
        { _gateEncrypted = enc; OnPropertyChanged(nameof(IsActiveDocumentEncrypted)); }
        if (CanExportAnnotated is var canExport && canExport != _gateCanExport)
        { _gateCanExport = canExport; OnPropertyChanged(nameof(CanExportAnnotated)); }
        if (CanVlmCopyBlock is var canVlm && canVlm != _gateCanVlm)
        { _gateCanVlm = canVlm; OnPropertyChanged(nameof(CanVlmCopyBlock)); }
        RefreshHistoryAvailability();
    }

    private void OnControllerStateChanged(string propertyName)
    {
        switch (propertyName)
        {
            case nameof(AutoScrollActive):
                OnPropertyChanged(nameof(AutoScrollActive));
                break;
        }
    }

    public void SetWindow(Window window)
    {
        _window = window;
        ApplyFontScale();
    }
    public void SetInvalidation(InvalidationCallbacks callbacks) => _invalidation = callbacks;

    // --- Viewport surfaces (multi-viewport: split panes + tear-off windows over one document) ---

    // Every live renderable surface (the primary docked pane + any extra split panes + tear-off
    // windows). The frame loop ticks each one's viewport independently; document-wide invalidations
    // broadcast to all. Always contains at least the primary DocumentView once the window is loaded.
    private readonly List<IViewportSurface> _surfaces = new();

    // Per-frame scratch: each live surface and its TickResult, reused so the hot loop allocates nothing.
    private readonly List<(IViewportSurface Surface, TickResult Result)> _tickScratch = new();
    // Per-frame snapshot of _surfaces, so a mid-frame (un)registration (the portal surface opening/
    // closing from EvaluatePortals) can't invalidate the tick enumeration. Reused to avoid per-frame alloc.
    private readonly List<IViewportSurface> _surfaceSnapshot = new();

    /// <summary>All live viewport surfaces (read-only). Consumed by the host's broadcast invalidation.</summary>
    public IReadOnlyList<IViewportSurface> Surfaces => _surfaces;

    /// <summary>True when more than one viewport surface is live — splitting or a tear-off is active.</summary>
    public bool HasMultipleSurfaces => _surfaces.Count > 1;

    public void RegisterSurface(IViewportSurface surface)
    {
        if (_surfaces.Contains(surface)) return;
        _surfaces.Add(surface);
        UpdateSurfaceFocusVisuals();
    }

    public void UnregisterSurface(IViewportSurface surface)
    {
        if (_surfaces.Remove(surface))
            UpdateSurfaceFocusVisuals();
    }

    /// <summary>The surface whose viewport is the controller's focused one (where input is routed), or null.</summary>
    public IViewportSurface? FocusedSurface
    {
        get
        {
            var vp = _controller.FocusedViewport;
            foreach (var s in _surfaces)
                if (ReferenceEquals(s.SurfaceViewport, vp)) return s;
            return null;
        }
    }

    /// <summary>The window that should own a modal dialog: the one hosting the focused surface (the
    /// pop-out portal or a tear-off pane when that is where the reader is working), else the main window.
    /// Owning it by the main window put the dialog behind an always-on-top portal/tear-off window, so a
    /// comment or note started there appeared to do nothing.</summary>
    private Window? DialogOwner
        => FocusedSurface is Avalonia.Visual v && Avalonia.Controls.TopLevel.GetTopLevel(v) is Window w && w.IsVisible
            ? w : _window;

    /// <summary>Make <paramref name="vp"/> the focused viewport — all keyboard/scroll/menu commands then
    /// act on this surface (Core routes host input through <c>FocusedViewport</c>). Idempotent.</summary>
    public void FocusSurface(IViewportSurface surface, Viewport vp, bool wireReadingSignals = true)
    {
        // Re-point the per-viewport reading-context subscription to the now-focused view (replaces the
        // removed controller-level PageChanged/ReadingPositionChanged facades — Phase 3). Done before
        // the already-focused early-return so the very first focus (primary on open) gets wired too.
        // The confined portal viewport opts OUT (wireReadingSignals:false): it takes INPUT focus for its
        // toolbar/keys, but a11y announcements + the portal pin loop must keep tracking the MAIN reading
        // view, not the satellite — otherwise focusing the pop-out hijacks both (its
        // PageChanged/ReadingPositionChanged would drive OnReadingContextChanged). This realises the
        // intent already documented at OnPortalPointerPressed ("the reading-position sync is unaffected").
        if (wireReadingSignals) WireFocusedSignals(vp);
        if (ReferenceEquals(_controller.FocusedViewport, vp)) return;
        _controller.FocusedViewport = vp;
        SyncLibraryBusy();
        // The controller's ambient size (input geometry) now tracks this surface.
        var (w, h) = surface.SurfaceSize;
        if (w > 0 && h > 0) _controller.FocusedViewport?.SetSize(w, h);
        UpdateSurfaceFocusVisuals();
        // The status bar / menu gating / rail toolbar reflect the focused view.
        InvalidateCamera();
        OnPropertyChanged(nameof(ActiveTab));
        // Freeze is per-viewport — the toolbar Freeze button's state/enable reflects the newly-focused view.
        OnPropertyChanged(nameof(IsFrozen));
        OnPropertyChanged(nameof(CanFreeze));
        // View rotation is per-document — the focused document may carry a different one.
        NotifyViewRotationChanged();
    }

    /// <summary>Focus the registered surface that currently renders <paramref name="vp"/> — used on a
    /// tab switch/open to route focus to the (active) tab's own viewport. Falls back to setting
    /// controller focus directly if no surface renders it yet. Idempotent.</summary>
    public void FocusViewport(Viewport vp)
    {
        RefreshTabLiveness();
        foreach (var s in _surfaces)
            if (ReferenceEquals(s.SurfaceViewport, vp))
            {
                FocusSurface(s, vp);
                return;
            }
        _controller.FocusedViewport = vp;
        WireFocusedSignals(vp);
        UpdateSurfaceFocusVisuals();
        SyncLibraryBusy();
        // The focused document may carry a different view rotation than the previous one.
        NotifyViewRotationChanged();
    }

    /// <summary>Keep each tab's own viewport live only while its tab is the active one (shown in the
    /// Document pane). Inactive tabs' viewports go non-live so RailReaderCore 0.44.0 (#77) can evict
    /// their page caches (<c>AnyViewportNeeds</c> honours <c>IsLive</c>) and skip them for
    /// reading-position persistence — resolving decision-#1 limitation (c). Secondary surface viewports
    /// (split panes / tear-offs) own their own <c>IsLive</c> and are never a tab's viewport, so they are
    /// untouched here. Cheap + idempotent: just toggles a flag, safe to call on every focus change.</summary>
    private void RefreshTabLiveness()
    {
        var active = ActiveTab;
        foreach (var t in Tabs)
            t.Viewport.IsLive = ReferenceEquals(t, active);
    }

    /// <summary>Remove <paramref name="vp"/> from whichever open document still owns it. Iterating the
    /// open tabs (all public API) keeps this safe whether the document is alive (frees the viewport now)
    /// or was already disposed (its model isn't found among the tabs → no-op, no double-free). Avoids
    /// touching the internal <c>Viewport.Owner</c>/<c>IsDisposed</c>. Shared by the secondary-pane
    /// teardown and the live portal viewport.</summary>
    internal void SafeRemoveViewport(Viewport vp)
    {
        foreach (var tab in Tabs)
            if (tab.State.Viewports.Contains(vp))
            {
                tab.State.RemoveViewport(vp);
                return;
            }
    }

    // The viewport whose PageChanged/ReadingPositionChanged currently drive OnReadingContextChanged.
    private Viewport? _signalWiredViewport;

    /// <summary>Subscribe the focused viewport's reading-context events to <see cref="OnReadingContextChanged"/>,
    /// unsubscribing the previously-focused one. Idempotent. Replaces the controller-level event facade
    /// removed in Phase 3 — the facade only ever fired for the focused view.</summary>
    private void WireFocusedSignals(Viewport vp)
    {
        if (ReferenceEquals(_signalWiredViewport, vp)) return;
        if (_signalWiredViewport is { } prev)
        {
            prev.PageChanged -= OnFocusedViewportPageChanged;
            prev.ReadingPositionChanged -= OnFocusedViewportReadingPositionChanged;
            prev.HistoryChanged -= RefreshHistoryAvailability;
        }
        _signalWiredViewport = vp;
        vp.PageChanged += OnFocusedViewportPageChanged;
        vp.ReadingPositionChanged += OnFocusedViewportReadingPositionChanged;
        vp.HistoryChanged += RefreshHistoryAvailability;
    }

    private void OnFocusedViewportPageChanged(int _)
    {
        SaveFocusedReadingPosition();
        OnReadingContextChanged();
    }
    private void OnFocusedViewportReadingPositionChanged(ReadingPosition _) => OnReadingContextChanged();

    /// <summary>Drop the focused-viewport reading-context subscription, releasing the strong reference
    /// the wiring holds. Needed when no viewport replaces it (last tab closed / shutdown) — otherwise
    /// <see cref="_signalWiredViewport"/> would keep a disposed viewport (and, via Viewport.Owner, its
    /// whole DocumentModel + PDFium handle) alive until the next document opens.</summary>
    private void UnwireFocusedSignals()
    {
        if (_signalWiredViewport is { } prev)
        {
            prev.PageChanged -= OnFocusedViewportPageChanged;
            prev.ReadingPositionChanged -= OnFocusedViewportReadingPositionChanged;
            prev.HistoryChanged -= RefreshHistoryAvailability;
        }
        _signalWiredViewport = null;
    }

    /// <summary>Light up the focused pane's border, but only when more than one surface is live (a lone
    /// viewport has no focus ambiguity, so it shows no border).</summary>
    public void UpdateSurfaceFocusVisuals()
    {
        bool multi = _surfaces.Count > 1;
        var focused = _controller.FocusedViewport;
        foreach (var s in _surfaces)
            s.SetFocusedVisual(multi && ReferenceEquals(s.SurfaceViewport, focused));
    }

    // --- Accessibility / automation queries (consumed by DocumentViewportAutomationPeer) ---

    /// <summary>The current rail reading position (page / block / line + role and extracted text), or
    /// null when not rail-reading. Role and text are computed in Core, so the a11y peer no longer has to
    /// hand-roll text extraction. See <see cref="DocumentController.GetReadingPosition"/>.</summary>
    public ReadingPosition? GetReadingPosition() => _controller.GetReadingPosition();

    /// <summary>Structured layout of a page (block roles, reading order, text previews) for the
    /// on-demand accessibility/automation read channel. Defaults to the current page; null until the
    /// page has been analysed. See <see cref="DocumentController.GetPageDescription"/>.</summary>
    public PageDescription? GetPageDescription(int? page = null) => _controller.GetPageDescription(page: page);

    private void AnnounceAccessibilityState() => _invalidation?.AnnounceAccessibility?.Invoke();

    /// <summary>The reading context (current page / rail line) changed: re-announce accessibility state
    /// and re-evaluate which portal the reading position is inside. Driven by Core's PageChanged /
    /// ReadingPositionChanged callbacks — the single place those two converge.</summary>
    private void OnReadingContextChanged()
    {
        AnnounceAccessibilityState();
        EvaluatePortals();
        // A page change can add/remove tables (CanFreeze) or take the focused view off its frozen page
        // (IsFrozen auto-clears in GetFreezeTiles) — keep the Freeze toggle's label/enable in sync.
        OnPropertyChanged(nameof(IsFrozen));
        OnPropertyChanged(nameof(CanFreeze));
        MaybeHintSidewaysBlock();
    }

    // --- Analysis result signal & animation ---

    /// <summary>
    /// Wire up push-based analysis draining (RailReaderCore #118) and the low-frequency background
    /// read-ahead timer. Before Core 0.61.4, nothing told the host when <c>AnalysisWorker</c> had a
    /// result sitting in its channel while no animation frame was running to drain it, so a ~100ms
    /// <c>_pollTimer</c> ran continuously whenever any analysis request was in flight just to notice —
    /// costing ~19% of a core on Avalonia 12 / X11 for the whole time it ran (#224). Core 0.61.4 added
    /// <see cref="DocumentController.ResultAvailable"/>, fired on the UI thread the instant a result is
    /// written to the worker's channel, so the poll timer is gone entirely: this reacts to the signal
    /// instead of discovering it on the next 100ms tick.
    /// </summary>
    private void SetupAnalysisResultSignal()
    {
        _controller.ResultAvailable = OnAnalysisResultAvailable;

        // Separate low-frequency timer for background read-ahead submission. Result draining no
        // longer needs it as its primary path (ResultAvailable above handles that push-driven), so
        // this mainly decides when to submit the *next* read-ahead page while the worker is idle —
        // still needs a periodic check since going idle isn't itself a pushed event. It also keeps a
        // cheap PollAnalysisResults() safety-net drain: ResultAvailable is a NuGet-consumed Core
        // callback this repo can't verify fires for every edge case, and this timer already runs on
        // its own cadence whenever there's background work, so re-draining here costs nothing extra
        // in DispatcherTimer overhead beyond what already existed (#224) — it's idempotent when
        // ResultAvailable already drained everything. Runs independently of the animation loop to
        // avoid interfering with zoom/scroll performance.
        _backgroundTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _backgroundTimer.Tick += (_, _) =>
        {
            if (_controller.Worker is null) return;

            var (gotResults, _, _) = _controller.PollAnalysisResults();
            if (gotResults)
                OnAnalysisDrainedOutsideFrame();
            EvaluatePortals(forceRender: gotResults && PortalResolvePending);

            bool hasWork = _controller.HasBackgroundAnalysisWork;
            if (!hasWork)
            {
                _backgroundTimer?.Stop();
                return;
            }

            // Rail reading never submits read-ahead (PDFium contention), so a tick here is pure
            // DispatcherTimer overhead — ~16–19 ms of UI thread on X11 (#224), i.e. a dropped frame,
            // which during auto-scroll is a visible hitch of speed × zoom × frame. Stop outright rather
            // than slowing the cadence; ResumeReadAheadAfterRail restarts it once rail ends.
            if (IsRailReading)
            {
                PauseReadAheadForRail();
                return;
            }

            // A running in-document search extracts every page's text on the UI thread; read-ahead
            // renders pages under the same process-wide PDFium lock, which made a long book's search
            // 2-3x slower (#301). Hold it back until the search ends (EndSearchWork restarts it).
            if (_searchWork > 0) return;

            if (_controller.Worker.IsIdle)
                _controller.TrySubmitBackgroundReadAhead();
        };
    }

    private int _searchWork;

    /// <summary>Marks an in-document search as running: background read-ahead and the library backfill
    /// hold back so they don't compete with it for PDFium (#301). Dispose when the search ends.</summary>
    public IDisposable BeginSearchWork()
    {
        _searchWork++;
        SyncLibraryBusy();
        return new SearchWorkScope(this);
    }

    private void EndSearchWork()
    {
        if (_searchWork == 0 || --_searchWork > 0) return;
        SyncLibraryBusy();
        StartBackgroundAnalysis();
    }

    private sealed class SearchWorkScope(MainWindowViewModel vm) : IDisposable
    {
        private bool _done;
        public void Dispose()
        {
            if (_done) return;
            _done = true;
            vm.EndSearchWork();
        }
    }

    // True while the background timer is stopped only because rail reading is in progress (with work
    // still pending), so ResumeReadAheadAfterRail knows to restart it.
    private bool _readAheadPausedForRail;

    private bool IsRailReading => _controller.FocusedViewport?.Owner?.Rail.Active == true;

    private void PauseReadAheadForRail()
    {
        _backgroundTimer?.Stop();
        _readAheadPausedForRail = true;
    }

    /// <summary>
    /// Restart background read-ahead that was paused for rail reading, once rail has ended. Called from
    /// the frame loop and on every <see cref="ActiveTab"/> change (tab switch, overlay refresh) — the
    /// paths rail deactivation arrives through. A bool check when nothing is paused.
    /// </summary>
    private void ResumeReadAheadAfterRail()
    {
        if (!_readAheadPausedForRail || IsRailReading) return;
        _readAheadPausedForRail = false;
        StartBackgroundAnalysis();
    }

    /// <summary>
    /// A result drained outside <see cref="RunAnimationFrame"/> can seat a view's rail — e.g. a document
    /// reopened at its saved rail zoom engages rail the moment its first analysis lands. Redraw the
    /// overlay and re-raise <see cref="ActiveTab"/>, as the frame loop does when its own pump gets
    /// results: the rail toolbar, status bar and menu gating key off it, and the snap animation that
    /// follows only reports camera changes, so without this they stay stale until the next line move.
    /// </summary>
    private void OnAnalysisDrainedOutsideFrame()
    {
        InvalidateOverlay();
        RefreshGuidesAfterAnalysis();
        OnPropertyChanged(nameof(ActiveTab));
    }

    /// <summary>
    /// Fired by <see cref="DocumentController.ResultAvailable"/> on the UI thread as soon as the
    /// analysis worker has a result sitting in its channel — before anything drains it. Mirrors the
    /// old <c>_pollTimer</c> tick body, minus the timer: while an animation frame is already requested,
    /// <see cref="RunAnimationFrame"/>'s own <c>PumpAnalysis</c> call will drain it on the next tick, so
    /// this is a no-op then (same gate the poll timer used).
    /// </summary>
    private void OnAnalysisResultAvailable()
    {
        if (_animationRequested) return;

        var (gotResults, needsAnim, _) = _controller.PollAnalysisResults();
        var tab = ActiveTab;
        if (tab is not null && !_animationRequested)
            tab.SubmitPendingLookahead(_controller.Worker);
        if (gotResults)
            OnAnalysisDrainedOutsideFrame();
        // Only force a portal re-evaluation when something is still waiting on analysis (a pinned
        // target's page, or an automatic reference's caption page) — otherwise the reading-position
        // callbacks + memo already cover the steady case, and forcing on every unrelated analysis
        // result would defeat the fast path.
        EvaluatePortals(forceRender: gotResults && PortalResolvePending);
        if (needsAnim)
            RequestAnimationFrame();
    }

    /// <summary>
    /// Start the background analysis timer if there's work to do.
    /// Called after adding a document.
    /// </summary>
    public void StartBackgroundAnalysis()
    {
        if (_backgroundTimer is null || _backgroundTimer.IsEnabled
            || !_controller.HasBackgroundAnalysisWork)
            return;
        if (IsRailReading)
            PauseReadAheadForRail(); // don't tick during rail reading; resumes when rail ends
        else
            _backgroundTimer.Start();
    }

    private bool _inAnimationFrame;

    /// <summary>True while the per-frame <c>OnAnimationFrame</c> is executing. The host defers
    /// structural portal-surface changes (register/host/teardown) when set — doing them mid-frame
    /// re-enters / mutates the surface list — but applies user-initiated ones (a peek) synchronously
    /// when clear, so they take effect before the next frame's portal evaluation can revise them.</summary>
    public bool IsInAnimationFrame => _inAnimationFrame;

    private void OnAnimationFrame(TimeSpan frameTime)
    {
        // Re-entrancy guard: a per-frame property change (e.g. ActiveTab → portal-view sync, or a
        // window Show pumping the dispatcher) must never nest a second frame — that would Clear/refill
        // the shared _tickScratch mid-enumeration ("Collection was modified"). A skipped nested frame is
        // harmless: the outer frame re-arms RequestAnimationFrame when anything is still animating.
        if (_inAnimationFrame) return;
        _inAnimationFrame = true;
        try { RunAnimationFrame(frameTime); }
        finally { _inAnimationFrame = false; }
    }

    private void RunAnimationFrame(TimeSpan frameTime)
    {
        _animationRequested = false;

        // Raw dt from Avalonia's compositor-synchronized timestamp — never a timer read inside this
        // callback: since Core 0.62.2 auto-scroll integrates exactly this dt, so a callback-time clock
        // would reintroduce the tick-latency judder it fixed. Deliberately UNcapped: Core applies its
        // own per-animation caps (33 ms for snap/zoom, 250 ms for auto-scroll, 1/30 s on a scroll
        // restart), and a host-side 1/30 s cap would make auto-scroll run slow below 30 fps.
        double rawDt = _lastFrameTime is { } last
            ? (frameTime - last).TotalSeconds
            : 1.0 / 60.0;
        _lastFrameTime = frameTime;
        SyncLibraryBusy(); // hold back library backfill while reading
        // Round to whole compositor frames: the timestamp carries dispatcher latency, and auto-scroll
        // turns any dt jitter into position jitter (see FramePacer).
        double dt = _framePacer.Pace(rawDt, presented: _lastFrameDrew);
        double timingOffsetXBefore = s_frameTimingLog ? _controller.FocusedViewport?.Camera.OffsetX ?? 0 : 0;

        // Multi-viewport frame: drain the analysis worker ONCE for the whole document (not per
        // view), then advance each live surface's own viewport and apply its own TickResult to that
        // surface's layers. Core 0.41.0 ticks/clamps/snaps and seats each viewport against its OWN
        // Viewport.Width/Height (kept current by DocumentView's vp.SetSize), so no ambient-size swap
        // is needed here — the single-surface path is byte-identical to the old Tick(dt).
        bool anyAnimating = false;
        bool anyDrew = false;
        var focused = _controller.FocusedViewport;
        _tickScratch.Clear();
        // Iterate a snapshot: TickViewport fires ReadingPositionChanged → EvaluatePortals, which can
        // synchronously open/close the pop-out and (un)register the portal surface mid-frame. The
        // snapshot keeps this enumeration valid; a surface registered this frame ticks the next one.
        _surfaceSnapshot.Clear();
        _surfaceSnapshot.AddRange(_surfaces);
        foreach (var surface in _surfaceSnapshot)
        {
            if (surface.SurfaceViewport is not { } vp) continue;
            var r = _controller.TickViewport(vp, dt, pumpAnalysis: false);
            // A frozen view's rail snap / auto-scroll re-aims the camera each frame (incl. the horizontal
            // snap to the line start); clamp it back so the body can't slide left of / above the frozen
            // panes and reveal the row labels / header behind them.
            ClampFrozenCamera(vp);
            _tickScratch.Add((surface, r));
            anyAnimating |= r.StillAnimating;
        }

        // Reading guide steer mode: advance engaged sticks along reading order + keep-in-view easing.
        // Runs only while a stick is engaged, so an idle guide costs nothing here.
        if (TickReadingGuide(dt)) { anyAnimating = true; anyDrew = true; }

        // One document-global analysis pump, quiescent only when nothing is animating (the gate the
        // single-view Tick(dt) applied to the focused view).
        var (gotResults, _, gotPageChange) = _controller.PumpAnalysis(quiescent: !anyAnimating);
        if (gotResults) RefreshGuidesAfterAnalysis(); // parked reading guides re-read their indices against a replaced analysis

        foreach (var (surface, r) in _tickScratch)
        {
            // A just-arrived analysis result (gotResults) can seat any view's rail, and an analysis
            // page change (gotPageChange) is document-global — so fold them into every surface.
            bool pageChanged = r.PageChanged || gotPageChange;
            bool overlayChanged = r.OverlayChanged || gotResults;
            bool isFocused = ReferenceEquals(surface.SurfaceViewport, focused);
            if (pageChanged)
            {
                // A page cross calls just RenderPage, so refresh this surface's per-page search and
                // annotation overlays alongside the page bitmap (otherwise the previous page's rects
                // stay painted over the new page).
                surface.RenderPage();
                surface.RenderSearch();
                surface.RenderAnnotations();
            }
            anyDrew |= pageChanged || overlayChanged || r.AnnotationsChanged || r.CameraChanged;
            if (overlayChanged) surface.RenderOverlay();
            if (r.AnnotationsChanged) surface.RenderAnnotations();
            if (r.CameraChanged)
            {
                surface.RenderCamera();
                if (isFocused) _invalidation?.UpdateZoomDisplay?.Invoke();
            }
            // The focused surface drives the status bar + menu/rail-toolbar gating, which read
            // FocusedViewport — refresh them when its page or overlay changed (so a focused split pane /
            // tear-off advancing its OWN page updates the page/zoom/rail readout, not just the primary's).
            if (isFocused && (overlayChanged || pageChanged)) OnPropertyChanged(nameof(ActiveTab));
        }
        _tickScratch.Clear();

        // Apply any live-portal re-aim requested by a pin DURING this frame's ticks now — after every
        // surface (including the portal viewport) has ticked — so the aim's camera/focus mutation can't
        // collide with the portal viewport's own same-frame clamp/snap (#193).
        ApplyDeferredPortalReaim();

        // Rail may have ended this frame (zoom-out below the threshold, page change) — restart any
        // read-ahead paused for it.
        ResumeReadAheadAfterRail();

        // Semi-auto scroll parks mid-Tick (no StateChanged for it), so watch the edge here and
        // surface it so the "parked — press D" affordance and status bar update.
        bool parked = _controller.AutoScrollParked;
        if (parked != _lastAutoScrollParked)
        {
            _lastAutoScrollParked = parked;
            OnPropertyChanged(nameof(AutoScrollParked));
        }

        if (s_frameTimingLog)
            LogFrameTiming(rawDt, dt, timingOffsetXBefore, anyAnimating);
        _lastFrameDrew = anyDrew;

        if (anyAnimating)
            RequestAnimationFrame();
        else
        {
            // The loop goes idle: the next frame starts fresh (1/60 s) rather than handing Core the
            // whole idle gap as dt. Any analysis still in flight after the last animating frame drains
            // itself via ResultAvailable (#118) — no poll timer needed to notice it.
            _lastFrameTime = null;
        }
    }

    private void LogFrameTiming(double rawDt, double dt, double offsetXBefore, bool animating)
    {
        var vp = _controller.FocusedViewport;
        double dx = (vp?.Camera.OffsetX ?? 0) - offsetXBefore;
        _frameTimingBuffer.Append(System.Globalization.CultureInfo.InvariantCulture,
            $"[frame] raw={rawDt * 1000:F2}ms paced={dt * 1000:F2}ms period={_framePacer.Period * 1000:F2}ms dx={dx:F3}px zoom={vp?.Camera.Zoom ?? 0:F2} auto={_controller.AutoScrollActive}\n");
        if (++_frameTimingLines >= 120 || !animating)
        {
            RailReaderLogging.Logger.Debug(_frameTimingBuffer.ToString().TrimEnd('\n'));
            _frameTimingBuffer.Clear();
            _frameTimingLines = 0;
        }
    }

    public void RequestAnimationFrame()
    {
        if (_animationRequested) return;
        _animationRequested = true;
        // RequestAnimationFrame is deprecated in Avalonia 12 in favour of compositor-based
        // animation timers, but those callbacks fire on the composition thread. Our per-frame
        // OnAnimationFrame (Controller.Tick + DocumentModel mutation + layer invalidation) must
        // run on the UI thread, so we keep the UI-thread-synced RequestAnimationFrame here.
#pragma warning disable CS0618 // Type or member is obsolete
        _window?.RequestAnimationFrame(OnAnimationFrame);
#pragma warning restore CS0618
    }

    public void InvalidateCanvas()
    {
        InvalidateAll();
        OnPropertyChanged(nameof(ActiveTab));
    }

    private bool _disposed;

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _controller.ResultAvailable = null;
        _backgroundTimer?.Stop();
        _scanAllTimer?.Stop();
        _startupRailTimer?.Stop();
        _toastTimer?.Dispose();
        UnwireFocusedSignals();
        DisposePortalImages();
        DisposeFreezeImages();
        ShutdownLibrary(); // before the models go: it snapshots their notes and OCR text
        _controller.Dispose();
    }

    /// <summary>
    /// Fire-and-forget a Task from a UI event handler, logging any fault.
    /// Use this only where the caller is an Avalonia event handler that cannot
    /// return Task (routed event, window.Opened, click handler lambda).
    /// </summary>
    public void FireAndForget(Task task, string context)
    {
        _ = task.ContinueWith(t =>
        {
            if (t.Exception is { } ex)
                _logger.Error($"[{context}] Unhandled task fault", ex);
        }, TaskContinuationOptions.OnlyOnFaulted);
    }

    // --- Status toast ---

    /// <summary>A clickable action shown beside a status toast's message.</summary>
    public sealed record ToastButton(string Label, Action Run);

    [ObservableProperty] private string? _statusToast;
    [ObservableProperty] private IReadOnlyList<ToastButton> _statusToastButtons = [];
    private Timer? _toastTimer;

    // How long a status toast stays on screen. Long enough to read a short sentence to completion
    // (the previous 1.5s clipped messages mid-read); the timer is reset on each new toast, so rapid
    // toggles still just show the latest.
    private const int ToastDurationMs = 4000;

    /// <summary>The layout-model advisories ask the reader to choose between models; give them time
    /// to read the reasons.</summary>
    private const int ModelChoiceToastDurationMs = 15000;

    /// <summary>See <see cref="ShowModelToast"/>.</summary>
    private const int ModelInfoToastDurationMs = 10000;

    public void ShowStatusToast(string message) => ShowStatusToast(message, null, null);

    /// <summary>A layout-model message with no action — kept up longer than a plain toast, since it
    /// usually appears as Settings opens and tells the reader what to do there.</summary>
    private void ShowModelToast(string message) => ShowStatusToast(message, [], ModelInfoToastDurationMs);

    /// <summary>Shows a toast with an optional clickable action (e.g. "Open OCR Settings") rendered
    /// next to the message in the status bar — see <see cref="StatusBarView"/> and
    /// <see cref="InvokeStatusToastAction"/>.</summary>
    public void ShowStatusToast(string message, string? actionLabel, Action? action)
        => ShowStatusToast(message, actionLabel is not null && action is not null ? [new ToastButton(actionLabel, action)] : [],
            ToastDurationMs);

    /// <summary>Shows a toast with several actions (a question the reader answers from the status bar),
    /// for <paramref name="durationMs"/> — longer than a plain toast when it asks for a decision.</summary>
    public void ShowStatusToast(string message, IReadOnlyList<ToastButton> buttons, int durationMs)
    {
        // Already showing this exact message → keep it as-is. Without this, a repeated trigger (e.g. every
        // scroll-wheel notch while zoom is frozen-locked) would dispose+recreate the timer on each call,
        // churning timers and re-arming the same toast indefinitely.
        // A different action (e.g. "Undo" for a second deletion with the same label) must replace the
        // shown one, or clicking it would run the stale closure: ToastButton equality compares the
        // delegates, and two closures are never equal.
        if (message == StatusToast && buttons.SequenceEqual(StatusToastButtons)) return;
        StatusToast = message;
        StatusToastButtons = buttons;
        _toastTimer?.Dispose();
        _toastTimer = new Timer(_ =>
            Dispatcher.UIThread.Post(() =>
            {
                // Only the toast this timer was armed for: a newer one has re-armed its own timer.
                if (!ReferenceEquals(StatusToastButtons, buttons) || StatusToast != message) return;
                StatusToast = null;
                StatusToastButtons = [];
            }),
            null, durationMs, Timeout.Infinite);
    }

    /// <summary>Invoked by <see cref="StatusBarView"/> when the user clicks one of the toast's actions.</summary>
    public void InvokeStatusToastAction(ToastButton button)
    {
        if (!StatusToastButtons.Contains(button)) return; // a stale click on a toast that has since changed
        _toastTimer?.Dispose();
        StatusToast = null;
        StatusToastButtons = [];
        button.Run();
    }

    // CompositeAnnotationStore.Default is a process-global singleton and its two signals are
    // settable Action properties (not events) — assign once here. A save can complete off the
    // UI thread, so marshal before touching the toast. Desktop-only: the CLI/Export hosts only
    // Load, never Save, so they never raise these.
    private void WireAnnotationStoreSignals()
    {
        CompositeAnnotationStore.Default.OnSidecarFallback = (_, reason) =>
            Dispatcher.UIThread.Post(() => ShowStatusToast(SidecarFallbackMessage(reason)));
        CompositeAnnotationStore.Default.OnSidecarMigration = _ =>
            Dispatcher.UIThread.Post(() => ShowStatusToast(
                "Your private notes will be written into this PDF the next time it is saved."));
    }

    private static string SidecarFallbackMessage(SidecarFallbackReason reason) => reason switch
    {
        SidecarFallbackReason.ReadOnly => "Annotations stored separately — this PDF is read-only.",
        SidecarFallbackReason.Signed => "Annotations stored separately — this PDF is signed.",
        _ => "Annotations stored separately from this PDF.",
    };

    // --- Config ---

    [RelayCommand]
    public void RunCleanup()
    {
        var (removed, freed) = CleanupService.RunCleanup();
        CleanupMessage = CleanupService.FormatReport(removed, freed);
    }

    public void SetDarkMode(bool dark)
    {
        AppConfig.DarkMode = dark;
        AppConfig.Save();
        Avalonia.Application.Current!.RequestedThemeVariant =
            dark ? Avalonia.Styling.ThemeVariant.Dark : Avalonia.Styling.ThemeVariant.Light;
    }

    /// <summary>Raised after <see cref="OnConfigChanged"/> applies a config edit (Settings, Reset to
    /// Defaults) — lets chrome that caches config values, like the rail toolbar's sliders, re-read them.</summary>
    public event Action? ConfigChanged;

    public void OnConfigChanged()
    {
        _controller.OnConfigChanged(_appConfig.ToCoreSettings());
        _appConfig.Save();
        ApplyFontScale();
        InvalidateAll();
        OnPropertyChanged(nameof(ActiveTab));
        ConfigChanged?.Invoke();
    }

    /// <summary>Hands Core a live slider value without <see cref="OnConfigChanged"/>'s save and broadcast.
    /// Core's <c>OnSliderChanged</c> stores the settings without re-seating the rail, so when the
    /// reading line (<see cref="CoreSettings.RailReadingLineFraction"/>) has changed since Core last saw
    /// it — the reading-line picker is still waiting on its debounce — this goes through
    /// <see cref="OnConfigChanged"/> instead; otherwise the later debounced <c>OnConfigChanged</c> would
    /// see no change and the line would never move.</summary>
    public void OnSliderChanged()
    {
        var settings = _appConfig.ToCoreSettings();
        if (settings.RailReadingLineFraction != _controller.Config.RailReadingLineFraction)
            OnConfigChanged();
        else
            _controller.OnSliderChanged(settings);
    }

    /// <summary>Live preview for a Settings slider drag: applies the value to Core and repaints the
    /// page/overlay layers that read it (line-focus dim, line padding, highlight opacity), without
    /// <see cref="OnConfigChanged"/>'s config save and full broadcast — the caller debounces that.</summary>
    public void OnSettingsSliderPreview()
    {
        OnSliderChanged();
        InvalidatePage();
        InvalidateOverlay();
    }

    // --- Scan All ---

    /// <summary>True when Scan All can be started (document open, not already scanning).</summary>
    public bool CanStartScanAll => !IsScanAllActive && ActiveTab is not null;

    [RelayCommand(CanExecute = nameof(CanStartScanAll))]
    public void StartScanAll()
    {
        var doc = _controller.FocusedViewport?.Owner;
        if (doc is null || IsScanAllActive) return;

        // Already fully scanned?
        if (doc.AnalysedPageCount >= doc.PageCount)
        {
            ShowStatusToast("All pages already scanned");
            return;
        }

        IsScanAllActive = true;
        if (ActiveTab is { } tab) tab.FullScanPeekIndex = null;
        _scanAllOriginalWindowPages = _appConfig.BackgroundAnalysisWindowPages;
        _scanAllLastScanned = doc.AnalysedPageCount;
        _scanAllStallTicks = 0;

        // Expand to whole-document sweep and re-centre the queue from page 0
        _appConfig.BackgroundAnalysisWindowPages = 0;
        _controller.OnConfigChanged(_appConfig.ToCoreSettings());

        // Reset background queue to start from page 0
        doc.QueueLookahead(0);

        // Scan timer: polls results + submits next page at 5 Hz. A single ONNX layout inference takes
        // 100ms-1s per page, so a faster poll buys nothing but steals UI-thread time from the sweep
        // it's driving via DispatcherTimer's per-tick cost on X11 (#224); progress text at 5x/s is
        // still smooth for a per-page counter, and it runs behind a modal overlay the user is watching.
        _scanAllTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        _scanAllTimer.Tick += OnScanAllTick;
        _scanAllTimer.Start();

        ScanAllProgress = $"Scanning… 0 of {doc.PageCount} pages";
        StartScanAllCommand.NotifyCanExecuteChanged();
    }

    private void OnScanAllTick(object? sender, EventArgs e)
    {
        var doc = _controller.FocusedViewport?.Owner;
        if (doc is null) { CancelScanAll(); return; }

        // Poll any completed analysis results
        _controller.PollAnalysisResults();

        // Submit next page if worker is idle
        bool workerIdle = _controller.Worker is { IsIdle: true };
        if (workerIdle)
            _controller.TrySubmitBackgroundReadAhead();

        int scanned = doc.AnalysedPageCount;
        int total = doc.PageCount;
        ScanAllProgress = $"Scanning… {scanned} of {total} pages";

        // Normal completion: every page analyzed.
        if (scanned >= total) { CompleteScanAll(); return; }

        // The queue is drained and the worker is idle, yet some pages are still
        // missing from the cache (e.g. they failed to render/analyze and were
        // dropped — the queue cursor never re-offers them). No further results
        // will ever arrive, so finish with what we have instead of spinning.
        if (workerIdle && !doc.HasPendingBackgroundWork) { CompleteScanAll(); return; }

        // Stall watchdog: if no page has completed for a sustained period — e.g.
        // the analysis worker thread faulted and is wedged (IsIdle stuck false,
        // queue never drains) — give up gracefully rather than locking the modal
        // overlay forever (only Escape would otherwise dismiss it).
        if (scanned > _scanAllLastScanned)
        {
            _scanAllLastScanned = scanned;
            _scanAllStallTicks = 0;
        }
        else if (++_scanAllStallTicks >= ScanAllStallTickLimit)
        {
            _logger.Error($"[ScanAll] Stalled at {scanned} of {total} pages — aborting sweep.");
            CompleteScanAll();
        }
    }

    private void CompleteScanAll() => TeardownScanAll(completed: true);

    public void CancelScanAll()
    {
        if (!IsScanAllActive) return;
        TeardownScanAll(completed: false);
    }

    /// <summary>
    /// Shared teardown for both completion and cancellation: stops the timer,
    /// persists the figure index, restores the analysis window, and clears state.
    /// On completion (not cancellation) it also trims distant page caches and
    /// reports a result toast.
    /// </summary>
    private void TeardownScanAll(bool completed)
    {
        var doc = _controller.FocusedViewport?.Owner;

        StopScanAllTimer();

        // Capture counts before trimming so the toast reflects the sweep result.
        int scanned = doc?.AnalysedPageCount ?? 0;
        int total = doc?.PageCount ?? 0;

        // Build the full figure index from whatever was scanned, store per-tab.
        if (doc is not null && ActiveTab is { } tab)
            tab.FullScanPeekIndex = PeekIndexBuilder.Build(doc.CanonicalAnalyses, doc.PageCount);

        // Restore the analysis window the user had before the sweep.
        _appConfig.BackgroundAnalysisWindowPages = _scanAllOriginalWindowPages;
        _controller.OnConfigChanged(_appConfig.ToCoreSettings());

        // On completion, trim distant page caches so the whole-document sweep
        // doesn't leave every page resident. Figure data survives on the tab.
        // Removed pages are re-analyzed on demand when navigated to.
        if (completed && doc is not null)
            TrimDistantAnalysisCache(doc);

        IsScanAllActive = false;
        ScanAllProgress = "";
        StartScanAllCommand.NotifyCanExecuteChanged();

        if (completed)
            ShowStatusToast(scanned >= total
                ? "Scan complete"
                : $"Scan finished — {scanned} of {total} pages (some could not be analysed)");
    }

    private void StopScanAllTimer()
    {
        if (_scanAllTimer is not null)
        {
            _scanAllTimer.Stop();
            _scanAllTimer.Tick -= OnScanAllTick;
            _scanAllTimer = null;
        }
    }

    /// <summary>
    /// Removes analysis cache entries for pages outside the normal analysis window
    /// around the current page. The per-tab <see cref="TabViewModel.FullScanPeekIndex"/>
    /// preserves the figure/equation/table data. Removed pages will be re-analyzed
    /// on demand when the user navigates near them.
    /// </summary>
    private void TrimDistantAnalysisCache(DocumentModel doc)
    {
        int window = _scanAllOriginalWindowPages;
        if (window <= 0) return; // whole-document mode: don't trim

        int center = doc.CurrentPage;
        int lo = Math.Max(0, center - window);
        int hi = Math.Min(doc.PageCount - 1, center + window);

        // Core owns the (page, params)-keyed analysis cache now (Phase 3) — ask it to drop every
        // page outside the keep-window. Replaces the old downcast-to-mutable-Dictionary hack.
        doc.EvictAnalysisOutside(lo, hi);
    }

    private const double BaseFontSize = 14.0;

    private void ApplyFontScale()
    {
        if (_window is not null)
            _window.FontSize = BaseFontSize * AppConfig.UiFontScale;
        // Lets MainWindow forward the new scale to windows it owns (the portal pop-out).
        OnPropertyChanged(nameof(CurrentFontSize));
    }

    public double CurrentFontSize => BaseFontSize * AppConfig.UiFontScale;

    // Phase 3: Core no longer keeps an ambient size — each viewport is sized via Viewport.SetSize.
    // This sizes the focused viewport (the surface the user is acting on); a DocumentView sizes its
    // own viewport directly in its layout handler.
    public void SetViewportSize(double w, double h) => _controller.FocusedViewport?.SetSize(w, h);

    /// <summary>The focused viewport's size, or (0,0) if none — replaces the removed
    /// <c>controller.GetViewportSize()</c> ambient accessor (Phase 3).</summary>
    private (double, double) FocusedViewportSize()
        => _controller.FocusedViewport is { } v ? (v.Width, v.Height) : (0.0, 0.0);

    // --- Invalidation helpers ---

    /// <summary>
    /// Common pattern: call a controller method, invalidate, optionally request animation.
    /// </summary>
    private void Dispatch(Action action, Action? invalidate = null, bool animate = false)
    {
        // Scan All is modal: every navigation/camera action routed through Dispatch
        // is suppressed for the scan's duration. Entry points that don't go through
        // Dispatch (NavigateBack/Forward, arrow Left/Right, HandleClick) carry their
        // own IsScanAllActive guard.
        if (IsScanAllActive) return;
        action();
        invalidate?.Invoke();
        if (animate) RequestAnimationFrame();
    }

    private void InvalidateCamera() => _invalidation?.InvalidateCamera?.Invoke();
    private void InvalidatePage() => _invalidation?.InvalidatePage?.Invoke();
    private void InvalidateOverlay() => _invalidation?.InvalidateOverlay?.Invoke();
    internal void InvalidatePortalMarkers() => _invalidation?.InvalidatePortalMarkers?.Invoke();

    /// <summary>Raised whenever the search layer is invalidated (match navigation, page
    /// change, results finalised) so the Search pane refreshes its "N of M" display.</summary>
    public event Action? SearchInvalidated;
    private void InvalidateSearch()
    {
        _invalidation?.InvalidateSearch?.Invoke();
        SearchInvalidated?.Invoke();
    }

    private void InvalidateAnnotations() => _invalidation?.InvalidateAnnotations?.Invoke();

    private void InvalidateAfterNavigation()
    {
        OnPropertyChanged(nameof(ActiveTab));
        InvalidateAll();
        RequestAnimationFrame();
    }

    private void InvalidateCameraAndTab()
    {
        InvalidateCamera();
        OnPropertyChanged(nameof(ActiveTab));
        OnPropertyChanged(nameof(CanFreeze));
    }

    private void InvalidateNavigation()
    {
        InvalidateCamera();
        InvalidateOverlay();
        InvalidatePage();
        OnPropertyChanged(nameof(ActiveTab));
        OnPropertyChanged(nameof(CanFreeze));
        RequestAnimationFrame();
    }

    private void InvalidateAll()
    {
        InvalidateCamera();
        InvalidatePage();
        InvalidateOverlay();
        InvalidateSearch();
        InvalidateAnnotations();
    }

    public void RequestCameraUpdate() => InvalidateCamera();
}

public sealed class InvalidationCallbacks
{
    public Action? InvalidateCamera { get; init; }
    public Action? InvalidatePage { get; init; }
    public Action? InvalidateOverlay { get; init; }
    public Action? InvalidateSearch { get; init; }
    public Action? InvalidateAnnotations { get; init; }

    /// <summary>Re-render the portal marker overlay (accent moved / portal added or removed).</summary>
    public Action? InvalidatePortalMarkers { get; init; }

    /// <summary>Tell the document viewport's accessibility peer to re-evaluate and announce its state.
    /// Driven by Core's PageChanged / ReadingPositionChanged callbacks.</summary>
    public Action? AnnounceAccessibility { get; init; }

    /// <summary>Refresh the focused viewport's zoom % in the status bar, without re-rendering any
    /// surface. The per-frame loop calls this when the focused surface's camera changed (the broadcast
    /// <see cref="InvalidateCamera"/> already folds the same status-bar update in).</summary>
    public Action? UpdateZoomDisplay { get; init; }
}
