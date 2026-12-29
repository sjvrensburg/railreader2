using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using RailReader.Core;
using RailReader.Core.Models;
using RailReader.Renderer.Skia;
using RailReader2.ViewModels;
using SkiaSharp;
// The x:Name="Viewport" control (ViewportPanel) collides with the Core Viewport type;
// alias the type so per-view references are unambiguous.
using CoreViewport = RailReader.Core.Viewport;

namespace RailReader2.Views;

/// <summary>
/// Self-contained PDF viewport: the layered <see cref="ViewportPanel"/> + composition
/// layers, minimap, annotation toolbar, and scan-all overlay, plus all per-document
/// render-state building and invalidation. Renders a given <see cref="TabViewModel"/>
/// (its <see cref="Tab"/>); global state (config, colour effects, viewport size,
/// animation scheduling) comes from <see cref="MainWindowViewModel"/> via <c>Shared</c>.
///
/// This was extracted verbatim from MainWindow so a DocumentView can later be instantiated
/// per Dock document; behaviour for the single-active case is unchanged.
/// </summary>
public partial class DocumentView : UserControl, IViewportSurface
{
    private MainWindowViewModel? _shared;
    private TabViewModel? _tab;
    // True when _images is owned by this view (a detached/secondary surface created its own) and
    // must be retired (composition-thread dispose, not UI-thread — railreader2#191) on rebind/teardown;
    // false when borrowed from _tab.Images (the primary surface's, which it must NOT dispose).
    private bool _ownsImages;
    // A freshly-bound secondary viewport that had no layout size yet: centre it on first SizeChanged.
    private bool _pendingCenter;
    // The viewport this surface renders. Today always the tab's Primary view; a split-pane /
    // tear-off surface will render a detached viewport of the same document (multi-viewport).
    // Per-view geometry (camera/rail/page/dims) is read from here; model + focused state
    // (annotations, analysis cache, selection, search, display prefs) stays on _tab / _shared.
    private CoreViewport? _viewport;
    // Per-view GPU-image lifecycle for _viewport (_tab.Images while _viewport is the Primary view;
    // a detached surface gets its own).
    private ViewportImages? _images;
    private bool _wired;

    // Minimap-redraw throttle: skip imperceptible sub-pixel indicator moves.
    private double _lastMinimapOx;
    private double _lastMinimapOy;
    private double _lastMinimapZoom;
    private SKImage? _lastMinimapImage;

    // Cache for the z-ordered annotation list of each visible page (the anchor and any
    // continuous-scroll neighbours). The sort only changes when the page's annotation set changes
    // (add/remove/merge); pan/zoom frames reuse it. Snapshot = the source's members, in order, at
    // sort time. Pruned to the visible pages on every build so it never outgrows the window.
    private readonly Dictionary<int, (List<Annotation> Source, List<Annotation> Snapshot, List<Annotation> Result)>
        _annoSortByPage = [];
    private readonly List<int> _annoSortStale = [];

    // Cache for the active search-match local index. Only changes on match
    // navigation or page change, not while the camera moves.
    private int _searchIdxPage = -1;
    private int _searchIdxActive = int.MinValue;
    private object? _searchIdxMatches;
    private int _searchIdxResult = -1;

    // Cache for the page-space portal marker list. Marker positions depend only on page + portal set;
    // the accent depends on the displayed portal. So rebuild only when (page, count, displayed) change —
    // camera-only frames reuse it and just re-send a fresh matrix.
    private List<PortalMarkerInfo>? _markerCache;
    private TabViewModel? _markerTab;       // cache is per-document: two tabs can share (page,count,displayed)
    private int _markerPage = int.MinValue;
    private int _markerCount = -1;
    private string? _markerDisplayed = "\u0000"; // sentinel distinct from null and any portal id

    // Armed freeze-mode guide line(s) for THIS pane: the mode + the pointer position in SCREEN space.
    // Null when not arming. Set by ViewportPanel as the pointer moves while a freeze mode is armed.
    private (FreezeMode Mode, double X, double Y)? _freezeGuide;

    public DocumentView()
    {
        InitializeComponent();
        // The floating Unfreeze chip clears THIS pane's freeze (per-viewport) and refreshes immediately.
        FreezeChip.Click += (_, _) =>
        {
            if (_shared is { } vm && _viewport is { } vp)
            {
                vm.UnfreezeViewport(vp);
                RenderFreezePanes();
            }
        };
    }

    public TabViewModel? Tab => _tab;

    /// <summary>Wire the viewport to the shared VM and render the given tab. Call once after
    /// the view is in the tree (the host sets Shared before the layers need it).</summary>
    public void Initialize(MainWindowViewModel shared, TabViewModel? tab)
    {
        _shared = shared;
        _tab = tab;
        _viewport = tab?.Viewport;
        _images = tab?.Images;

        Viewport.ViewModel = shared;
        Viewport.OwnerView = this; // so screen↔page mapping uses THIS pane's viewport camera
        Minimap.ViewModel = shared;
        Minimap.OwnerView = this; // so the minimap reflects + drives THIS pane's viewport, not the primary
        ToolBar.ViewModel = shared;

        _ownsImages = false; // borrowing tab.Images
        // Size THIS pane's own viewport (Phase 3: no controller ambient size any more).
        _viewport?.SetSize(Viewport.Bounds.Width, Viewport.Bounds.Height);
        if (!_wired)
        {
            Viewport.SizeChanged += OnViewportSizeChanged;
            // A press anywhere in this pane makes it the focused surface (input routes here). Tunnel +
            // handledEventsToo so it fires even when ViewportPanel marks the event handled for its own
            // drag/click logic.
            Viewport.AddHandler(InputElement.PointerPressedEvent, OnViewportPressedForFocus,
                RoutingStrategies.Tunnel, handledEventsToo: true);
            _wired = true;
        }

        UpdateLayerBindings(tab);

        // window.Opened (which calls OpenDocument) can fire before this finishes wiring.
        // If a tab is already present, re-center and push fresh state now that layout
        // is complete (CenterPage previously ran with the wrong viewport size).
        if (_viewport is { } vp && Viewport.Bounds.Width > 0)
        {
            vp.CenterPage(Viewport.Bounds.Width, Viewport.Bounds.Height);
            vp.UpdateRailZoom(Viewport.Bounds.Width, Viewport.Bounds.Height);
            UpdatePagePanelSize(tab);
            UpdateLayerBindings(tab);
        }
    }

    public void Teardown()
    {
        if (_wired)
        {
            Viewport.SizeChanged -= OnViewportSizeChanged;
            Viewport.RemoveHandler(InputElement.PointerPressedEvent, OnViewportPressedForFocus);
            _wired = false;
        }
        if (_ownsImages)
        {
            // Retire (don't UI-thread Dispose) the owned page textures — the compositor may
            // still be drawing them on a reading-driven portal teardown (railreader2#191).
            if (_images is { } owned) RetireOwnedImages(owned);
            _images = null;
            _ownsImages = false;
        }
        // Retire this surface's freeze crops on the FreezePaneLayer's composition thread before dropping
        // the viewport reference: a UI-thread dispose could free a raster bitmap while OnRender is still
        // drawing it. The VM hands the crops over WITHOUT disposing; clearing the layer state first drops
        // the layer's reference so the queued RetireImage frees them only after the clear is processed.
        // Teardown is close/shutdown-only (never relocate), so taking the freeze here can't lose a live one.
        if (_shared is { } fvm && _viewport is { } fvp)
        {
            FreezeLayer.UpdateState(EmptyFreeze);
            foreach (var img in fvm.TakeFreezeCrops(fvp))
                if (!FreezeLayer.TrySendMessage(new RetireImage(img)))
                    img.Dispose();
        }
        // Drop references so a late event (a queued pointer / size change during the reparent or
        // close) can't reach a removed/disposed Core viewport through OwnerView → SurfaceViewport.
        Viewport.OwnerView = null;
        Minimap.OwnerView = null;
        _viewport = null;
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        // Re-parenting (e.g. moving a docked split pane into a tear-off window) tears down each
        // composition layer's visual and recreates it empty on re-attach (CompositionLayerControl
        // nulls its visual on detach). A static pane produces no TickResult change, so the frame
        // loop won't repaint it — re-push this surface's full state here so it isn't blank until a
        // later resize/interaction. No-op on the initial attach: _viewport is still null then
        // (Initialize runs afterwards and pushes state itself).
        if (_shared is not null && _viewport is not null)
        {
            UpdatePagePanelSize(_tab);
            UpdateAllLayers();
            Minimap.InvalidateVisual();
        }
    }

    // ── IViewportSurface ──────────────────────────────────────────────────────────

    /// <summary>The Core viewport this surface renders (per-view camera/rail/page), or null.</summary>
    public CoreViewport? SurfaceViewport => _viewport;

    public (double Width, double Height) SurfaceSize => (Viewport.Bounds.Width, Viewport.Bounds.Height);

    public void SetFocusedVisual(bool focused)
        => FocusBorder.BorderThickness = new Thickness(focused ? 2 : 0);

    /// <summary>Render this surface against a specific viewport of the active document (a split pane /
    /// tear-off window), with its own <see cref="ViewportImages"/>. The model state (annotations,
    /// analysis cache, prefs) stays on <see cref="Tab"/>; only the per-view geometry + page images move.
    /// Disposes the previously-owned images if any.</summary>
    public void BindViewport(CoreViewport vp, ViewportImages images, bool ownsImages)
    {
        if (_ownsImages && _images is { } old && !ReferenceEquals(old, images))
            RetireOwnedImages(old); // composition-thread dispose; UpdateAllLayers below re-pushes the new image
        _viewport = vp;
        _images = images;
        _ownsImages = ownsImages;

        // A detached viewport needs its own wake hooks: Core sets DpiRenderReady / fires the analysis
        // fan-out off the UI thread, and only an animation frame picks those up. (The primary view's
        // equivalent is wired via tab.OnDpiRenderComplete in Initialize.)
        if (_shared is { } vm)
        {
            vp.OnDpiRenderComplete = () => vm.RequestAnimationFrame();
            vp.RequestAnimation = () => vm.RequestAnimationFrame();
        }

        var (ww, wh) = (Viewport.Bounds.Width, Viewport.Bounds.Height);
        if (ww > 0 && wh > 0)
        {
            vp.SetSize(ww, wh);
            vp.CenterPage(ww, wh);
            vp.UpdateRailZoom(ww, wh);
            _pendingCenter = false;
        }
        else
        {
            // Not laid out yet (a freshly-created pane); centre on the first SizeChanged.
            _pendingCenter = true;
        }
        UpdatePagePanelSize(_tab);
        UpdateAllLayers();
        Minimap.InvalidateVisual();
    }

    /// <summary>
    /// Disposes a now-detached OWNED <see cref="ViewportImages"/> (a secondary / tear-off / portal
    /// surface's own page wraps) on a thread-safe boundary. They are drawn on the composition
    /// thread, so a direct UI-thread <c>Dispose()</c> could free one mid-render — the
    /// same hazard the page and freeze layers avoid with <c>RetireImage</c> (railreader2#191; the portal
    /// view made this teardown reading-driven, widening the window). Drops the page layer's image
    /// reference first (a null-image state, which also frees the layer's GPU upload), then hands each wrap
    /// to the <see cref="PageLayer"/> composition thread for disposal — processed FIFO after the cleared
    /// state, so a texture is freed only once the layer has stopped drawing it. Falls back to a UI-thread
    /// dispose only when the layer's visual is already gone (the compositor is no longer drawing here).
    /// </summary>
    public void RetireImages(IReadOnlyList<SKImage> images)
    {
        foreach (var img in images)
            if (!PageLayer.TrySendMessage(new RetireImage(img)))
                img.Dispose();
    }

    private void RetireOwnedImages(ViewportImages images)
    {
        PageLayer.UpdateState(BlankPage);
        foreach (var img in images.TakeRetiredImages())
            if (!PageLayer.TrySendMessage(new RetireImage(img)))
                img.Dispose();
    }

    private void OnViewportPressedForFocus(object? sender, PointerPressedEventArgs e)
    {
        if (_shared is { } vm && _viewport is { } vp)
            vm.FocusSurface(this, vp);
    }

    /// <summary>Whether a drag's pointer is over this view's pages.</summary>
    internal bool IsUnder(DragEventArgs e)
        => _viewport is not null && IsEffectivelyVisible && new Rect(Viewport.Bounds.Size).Contains(e.GetPosition(Viewport));

    /// <summary>Focuses this view, as a press would, on the page a drop landed on; returns the point on it.</summary>
    internal (double PageX, double PageY) TakeDropAt(DragEventArgs e)
    {
        if (_shared is { } vm && _viewport is { } vp) vm.FocusSurface(this, vp);
        return Viewport.PagePointForDrop(e.GetPosition(Viewport));
    }

    /// <summary>Switch the rendered tab (active document changed).</summary>
    public void SetTab(TabViewModel? tab)
    {
        // SetTab is driven by OnPropertyChanged(nameof(ActiveTab)), which also fires once
        // per OverlayChanged animation frame (rail line advance / auto-scroll) and after
        // every InvalidateCanvas/OnConfigChanged. In all those same-tab cases the layers
        // were already repainted (InvalidateOverlay / InvalidateAll) just before, so the
        // full tab-switch path here — rebuild+resend all four layer states, re-wire the
        // per-frame DPI closure, and force an *unthrottled* minimap repaint — is pure
        // per-frame waste. Only the throttled panel/minimap sync is needed on a same-tab call.
        if (ReferenceEquals(_tab, tab))
        {
            UpdatePagePanelSize(tab);
            return;
        }

        // Stop the outgoing tab driving this view: a late DPI render completing on the old tab
        // would otherwise call OnDpiRenderComplete and schedule a wasted animation frame.
        if (_tab is { } prev)
        {
            prev.OnDpiRenderComplete = null;
            prev.Viewport.RequestAnimation = null; // stop the outgoing tab waking this pane
        }
        if (_ownsImages && _images is { } owned)
            RetireOwnedImages(owned); // composition-thread dispose; UpdateLayerBindings below re-pushes
        _tab = tab;
        _viewport = tab?.Viewport;
        _images = tab?.Images;
        _ownsImages = false; // borrowing tab.Images
        UpdateLayerBindings(tab);
        UpdatePagePanelSize(tab);
        Minimap.InvalidateVisual();
    }

    /// <summary>The tab supplying this surface's model + per-tab prefs (see <see cref="IViewportSurface"/>).</summary>
    public TabViewModel? BoundTab => _tab;

    /// <summary>Re-point a SECONDARY surface's model/pref source to a sibling tab of the same document
    /// model when its original backing tab closes (the model — and this surface's own viewport —
    /// survive). Keeps this surface's own viewport / images / wake hooks; only swaps which tab supplies
    /// per-tab display prefs + model state. No-op for the primary pane, whose viewport IS the tab's own
    /// (it follows ActiveTab via <see cref="SetTab"/>, which swaps the viewport too).</summary>
    public void RebindTab(TabViewModel newTab)
    {
        if (newTab is null || ReferenceEquals(_tab, newTab)) return;
        // Only a secondary surface (its own viewport, distinct from the tab's) re-points here.
        if (_viewport is null || ReferenceEquals(_viewport, _tab?.Viewport)) return;
        _tab = newTab;
        UpdateAllLayers(); // prefs (debug overlay / line focus / highlight) re-read from the new tab
    }

    public void UpdateAnnotationCursor() => Viewport.UpdateAnnotationCursor();

    /// <summary>Move keyboard focus to the viewport so nav keys drive the page (used after a
    /// side pane navigates via a click).</summary>
    public void FocusViewport() => Viewport.Focus();

    // ── Invalidation entry points (called by MainWindow's InvalidationCallbacks) ──

    public void RenderCamera()
    {
        UpdatePagePanelSize(_tab);
        UpdateAllLayers();
    }

    public void RenderPage()
    {
        var state = BuildPageState(_tab);
        PageLayer.UpdateState(state);
        var anchorImage = _images?.CachedImage;
        if (!ReferenceEquals(anchorImage, _lastMinimapImage))
        {
            _lastMinimapImage = anchorImage;
            Minimap.InvalidateVisual();
        }
        RenderPortalMarkers();   // a rail page cross changes which page's markers apply
        RenderFreezePanes();     // a colour-effect / DPI change re-renders the page → refresh frozen tiles' effect too
        Viewport.NotifyAccessibilityStateChanged(); // page change → announce
    }

    /// <summary>Re-send the freeze-panes overlay state. Called from the camera path (UpdateAllLayers)
    /// and from RenderPage so a colour-effect change (which invalidates the page, not the camera)
    /// repaints the frozen tiles with the new effect immediately rather than on the next navigation.</summary>
    public void RenderFreezePanes()
    {
        FreezeLayer.UpdateState(BuildFreezePaneState(_tab));
        // Show the per-pane Unfreeze chip whenever THIS view is frozen. Set only on change — this runs on
        // every camera frame, and a redundant IsVisible write invalidates the chip's layout each time.
        bool chip = _shared is { } vm && _viewport is { } vp && vm.IsViewportFrozen(vp);
        if (FreezeChip.IsVisible != chip) FreezeChip.IsVisible = chip;
    }

    /// <summary>Set/clear this pane's armed freeze-mode guide line(s) at a screen-space point (or
    /// <see cref="FreezeMode.None"/> to clear), re-rendering the freeze layer only when it changes.
    /// Called by <see cref="ViewportPanel"/> as the pointer moves while a freeze mode is armed.</summary>
    public void SetFreezeGuide(FreezeMode mode, double screenX, double screenY)
    {
        var next = mode == FreezeMode.None ? ((FreezeMode, double, double)?)null : (mode, screenX, screenY);
        if (_freezeGuide == next) return; // nullable value-tuple equality — no change, no repaint
        _freezeGuide = next;
        RenderFreezePanes();
    }

    /// <summary>Re-send the portal marker overlay state (markers added/removed, accent moved, or page
    /// changed). Cheap: the page-space marker list is cached and only rebuilt when it actually changes.</summary>
    public void RenderPortalMarkers() => PortalMarkerLayer.UpdateState(BuildPortalMarkerState(_tab));

    /// <summary>Re-send just the reading-guide layer for THIS view's viewport and refresh the pointer-glyph
    /// hiding (it depends on whether the steer stick is planted). The per-frame path for the steer
    /// indicator: no line-focus page-state rebuild.</summary>
    public void RenderReadingGuideLayer()
    {
        GuideLayer.UpdateState(BuildGuideState());
        Viewport.UpdateGuideCursor();
    }

    /// <summary>Re-send the reading-guide layer and pointer-glyph hiding (the follow state can change
    /// without a pointer move — Shift down/up, mode off), and, when the line-focus dim is on, re-send the
    /// page state so the dim band tracks the guide line.</summary>
    public void RenderReadingGuide()
    {
        RenderReadingGuideLayer();
        if (_tab?.LineFocusBlur == true && _viewport is { Rail.VisualsVisible: false })
            PageLayer.UpdateState(BuildPageState(_tab));
    }

    public void RenderOverlay()
    {
        OverlayLayer.UpdateState(BuildOverlayState(_tab));
        Viewport.NotifyAccessibilityStateChanged(); // rail line / mode change → announce
    }
    public void RenderSearch() => SearchLayer.UpdateState(BuildSearchState(_tab));
    public void RenderAnnotations() => AnnotationLayer.UpdateState(BuildAnnotationState(_tab));

    /// <summary>Push-based accessibility announce (from Core's PageChanged / ReadingPositionChanged),
    /// independent of a layer repaint. Cheap no-op when no AT-SPI/UIA client is connected.</summary>
    public void NotifyAccessibility() => Viewport.NotifyAccessibilityStateChanged();

    private void OnViewportSizeChanged(object? sender, SizeChangedEventArgs e)
    {
        if (_shared is null) return;
        var (ww, wh) = (Viewport.Bounds.Width, Viewport.Bounds.Height);
        if (_viewport is { } vp)
        {
            // Per-view size → correct tick/clamp/seat + ReadingPosition.HorizontalFraction for this
            // surface. Phase 3: each viewport owns its size; there is no controller ambient size.
            vp.SetSize(ww, wh);
            if (_pendingCenter)
            {
                // First layout of a freshly-bound pane: fit/centre it now that it has bounds.
                vp.CenterPage(ww, wh);
                vp.UpdateRailZoom(ww, wh);
                _pendingCenter = false;
            }
            vp.ClampCamera(ww, wh);
            // A resize re-clamps / re-centres the live camera offsets, which would slide the body out from
            // under the frozen panes (their corner is anchored to the freeze-time offsets). The freeze
            // geometry is tied to the view size it was set at, so drop it on a genuine resize. (A freeze
            // can only exist after first layout, so _pendingCenter never coincides with one.)
            if (_shared.IsViewportFrozen(vp))
            {
                _shared.UnfreezeViewport(vp);
                _shared.ShowNotice("Panes unfrozen — the view was resized");
            }
            UpdatePagePanelSize(_tab);
            UpdateAllLayers();
        }
        // No bound viewport yet → nothing to size (Phase 3 removed the controller ambient size; the
        // primary is sized from its own bounds once a tab binds here).
    }

    private void UpdateLayerBindings(TabViewModel? tab)
    {
        if (_shared is null) return;
        UpdateAllLayers();
        if (tab is not null)
        {
            // Wire this tab's viewport wake hooks (mirrors BindViewport for split panes): a DPI
            // re-render or an off-thread analysis fan-out only repaints if the viewport can request a
            // frame. Needed for a shared-model tab shown here while focus is on another surface — its
            // rail would otherwise seat without repainting until an unrelated frame.
            tab.OnDpiRenderComplete = () => _shared.RequestAnimationFrame();
            tab.Viewport.RequestAnimation = () => _shared.RequestAnimationFrame();
        }
    }

    /// <summary>Sends fresh state to all composition layer handlers.</summary>
    private void UpdateAllLayers()
    {
        PageLayer.UpdateState(BuildPageState(_tab));
        OverlayLayer.UpdateState(BuildOverlayState(_tab));
        SearchLayer.UpdateState(BuildSearchState(_tab));
        AnnotationLayer.UpdateState(BuildAnnotationState(_tab));
        GuideLayer.UpdateState(BuildGuideState());
        RenderFreezePanes();
        PortalMarkerLayer.UpdateState(BuildPortalMarkerState(_tab));
        UpdateFreePanBanner();
    }

    private FreePanCue _freePanCue;

    // Runs on every camera frame, so it touches the controls only on a change.
    private void UpdateFreePanBanner()
    {
        var cue = _shared is { } vm && _viewport is { } vp ? vm.FreePanCueFor(vp) : FreePanCue.None;
        if (cue == _freePanCue) return;
        _freePanCue = cue;
        FreePanText.Text = cue switch
        {
            FreePanCue.Armed => "release Ctrl to stay in it",
            FreePanCue.WhileHeld => "release Ctrl to return",
            FreePanCue.Latched => "tap Ctrl to return",
            _ => "",
        };
        Avalonia.Automation.AutomationProperties.SetName(FreePanBanner, $"Free pan: {FreePanText.Text}");
        FreePanBanner.IsVisible = cue != FreePanCue.None;
    }

    /// <summary>
    /// Updates PagePanel dimensions (used by the minimap and scrollbar calculations)
    /// and conditionally invalidates the minimap when the viewport position changes
    /// enough to be visible at its small display size. The camera transform itself is
    /// applied inside each layer's Skia canvas.
    /// </summary>
    private void UpdatePagePanelSize(TabViewModel? tab)
    {
        if (_viewport is not { } vp)
        {
            PagePanel.Width = 0;
            PagePanel.Height = 0;
            return;
        }

        PagePanel.Width = vp.PageWidth;
        PagePanel.Height = vp.PageHeight;

        // The minimap is ≤200×280px — sub-pixel viewport indicator movement is
        // invisible. Use thresholds large enough to skip redraws during smooth
        // scrolling frames where the visual change is imperceptible.
        if (Math.Abs(vp.Camera.OffsetX - _lastMinimapOx) > 24.0 ||
            Math.Abs(vp.Camera.OffsetY - _lastMinimapOy) > 24.0 ||
            Math.Abs(vp.Camera.Zoom - _lastMinimapZoom) > 0.02)
        {
            _lastMinimapOx = vp.Camera.OffsetX;
            _lastMinimapOy = vp.Camera.OffsetY;
            _lastMinimapZoom = vp.Camera.Zoom;
            Minimap.InvalidateVisual();
        }
    }

    // ── State builders ──────────────────────────────────────────────────────────

    private static SKMatrix BuildCamera(CoreViewport? vp)
    {
        if (vp is null) return SKMatrix.Identity;
        float zoom = (float)vp.Camera.Zoom;
        return SKMatrix.CreateScaleTranslation(
            zoom, zoom, (float)vp.Camera.OffsetX, (float)vp.Camera.OffsetY);
    }

    /// <summary>The camera matrix for one <see cref="VisiblePage"/> entry — same zoom as the anchor
    /// (they're all views of the same viewport), page-anchored offset from <c>Viewport.PageOffset</c>
    /// (already baked into the entry by Core). Single-page mode's one entry equals <see cref="BuildCamera"/>.</summary>
    private static SKMatrix PageCamera(CoreViewport vp, VisiblePage page)
    {
        float zoom = (float)vp.Camera.Zoom;
        return SKMatrix.CreateScaleTranslation(zoom, zoom, (float)page.OffsetX, (float)page.OffsetY);
    }

    private PdfPageRenderState BuildPageState(TabViewModel? tab)
    {
        var vm = _shared!;
        float lineY = 0, lineH = 0;
        if (_viewport?.Rail is { Active: true, NavigableCount: > 0 })
        {
            var line = _viewport.Rail.CurrentLineInfo;
            lineY = line.Y;
            lineH = line.Height;
        }
        else if (tab?.LineFocusBlur == true && _viewport is { } guideVp && vm.TryGetGuide(guideVp, out var guide))
        {
            // No rail line on this view: the reading guide's line drives the dim band instead
            // (docs/reading-guide-design.md §3.4). Rail, when active, keeps precedence above.
            lineY = guide.LineRect.MidY;
            lineH = guide.LineRect.Height;
        }

        var pages = new List<PageDraw>();
        if (_viewport is { } vp)
        {
            var visible = vp.VisiblePages;

            if (_images is { } imgs)
            {
                var retiredWindow = imgs.SyncWindowImages(visible, vp.CurrentPage);
                foreach (var retired in retiredWindow)
                    if (!PageLayer.TrySendMessage(new RetireImage(retired)))
                        retired.Dispose();
            }

            foreach (var vpg in visible)
            {
                bool isAnchor = vpg.Page == vp.CurrentPage;
                SKImage? image;
                if (isAnchor)
                {
                    var (cur, retired) = _images?.GetCachedImage() ?? (null, null);
                    image = cur;
                    if (retired is not null)
                    {
                        // Send the retired image to the composition thread for safe disposal.
                        // If the layer is detached (visual gone), the message is silently dropped,
                        // so dispose immediately on the UI thread as a fallback.
                        if (!PageLayer.TrySendMessage(new RetireImage(retired)))
                            retired.Dispose();
                    }
                }
                else
                {
                    image = _images?.GetWindowImage(vpg.Page);
                }
                pages.Add(new PageDraw(vpg.Page, isAnchor, image, (float)vpg.Width, (float)vpg.Height, PageCamera(vp, vpg)));
            }
        }

        return new PdfPageRenderState(
            Pages: pages,
            Zoom: (float)(_viewport?.Camera.Zoom ?? 1.0),
            ScrollSpeed: (float)(_viewport?.Rail.ScrollSpeed ?? 0),
            ZoomSpeed: (float)(_viewport?.Camera.ZoomSpeed ?? 0),
            MotionBlur: vm.AppConfig.MotionBlur,
            MotionBlurIntensity: (float)vm.AppConfig.MotionBlurIntensity,
            // Free-pan pauses this viewport's rail (per-viewport Rail.Paused, Core 0.46.0) while
            // leaving Rail.Active true; suppress the line-focus dim so the page is clean for
            // inspecting something outside the active block. It snaps back on pan end.
            LineFocusBlur: (tab?.LineFocusBlur ?? false) && _viewport?.Rail.Paused != true,
            LineFocusIntensity: (float)vm.AppConfig.LineFocusBlurIntensity,
            LinePadding: (float)vm.AppConfig.LinePadding,
            LineY: lineY,
            LineH: lineH,
            Effect: vm.Controller.ActiveColourEffect,
            EffectIntensity: vm.Controller.ActiveColourIntensity,
            Effects: vm.ColourEffects);
    }

    /// <summary>The reading-guide layer state for this view: the parked / followed position of its own
    /// viewport (null line = draw nothing), hidden while the rail draws its own line visuals at rail zoom.
    /// Colours come from the same overlay palette + line-highlight tint/opacity the rail line uses, the word
    /// at a stronger opacity (≈2×, capped).</summary>
    /// <summary>Steer indicator colours for a colour effect: the effect's overlay accent (its block outline —
    /// blue / cyan / yellow / amber / green, each picked to stand out on that effect), pushed toward contrast
    /// with the page it is drawn on until it clears a minimum WCAG ratio (a pale accent darkens on a light
    /// page, a dark one lightens on a dark page — e.g. amber becomes a brown on the cream Amber page), over
    /// a halo of the opposite lightness (black on dark pages, white on light ones).</summary>
    internal static (SKColor Accent, SKColor Halo) SteerColours(ColourEffect effect)
    {
        // Pure function of the effect, evaluated every frame a stick is deflected: compute once per effect.
        if (s_steerColours.TryGetValue(effect, out var cached)) return cached;
        return s_steerColours[effect] = ComputeSteerColours(effect);
    }

    private static readonly Dictionary<ColourEffect, (SKColor Accent, SKColor Halo)> s_steerColours = new();

    private static (SKColor Accent, SKColor Halo) ComputeSteerColours(ColourEffect effect)
    {
        bool darkPage = AnnotationRenderer.IsDarkBackdrop(effect);
        // Conservative page colours: pure black, and a cream a little darker than white (Amber's page),
        // which gives a lower ratio than white would.
        var page = darkPage ? new SKColor(0, 0, 0) : new SKColor(255, 250, 215);
        double min = darkPage ? 7.0 : 4.5;
        var c = effect.GetOverlayPalette().BlockOutline.ToSKColor().WithAlpha(255);
        for (int i = 0; i < 12 && ContrastRatio(c, page) < min; i++)
        {
            c = darkPage
                ? new SKColor((byte)(c.Red + (255 - c.Red) * 0.2f), (byte)(c.Green + (255 - c.Green) * 0.2f),
                    (byte)(c.Blue + (255 - c.Blue) * 0.2f))
                : new SKColor((byte)(c.Red * 0.88f), (byte)(c.Green * 0.88f), (byte)(c.Blue * 0.88f));
        }
        return (c, darkPage ? SKColors.Black : SKColors.White);
    }

    /// <summary>WCAG 2 contrast ratio between two opaque colours (1…21).</summary>
    private static double ContrastRatio(SKColor a, SKColor b)
    {
        static double Lin(byte v) { double c = v / 255.0; return c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4); }
        static double Lum(SKColor k) => 0.2126 * Lin(k.Red) + 0.7152 * Lin(k.Green) + 0.0722 * Lin(k.Blue);
        double la = Lum(a), lb = Lum(b);
        return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
    }

    private ReadingGuideRenderState BuildGuideState()
    {
        var vm = _shared;
        var empty = new ReadingGuideRenderState(SKMatrix.Identity, null, null, 0f, SKColors.Transparent, SKColors.Transparent, 1f);
        if (vm is null || _viewport is not { } vp) return empty;
        // The steering indicator is screen-space and independent of where the guide / rail line is.
        var steer = vm.TryGetSteerIndicator(vp);
        var (steerAccent, steerHalo) = steer is null
            ? (empty.SteerAccent, empty.SteerHalo)
            : SteerColours(vm.Controller.ActiveColourEffect);
        empty = empty with
        {
            Steer = steer, SteerAccent = steerAccent, SteerHalo = steerHalo,
            SteerOnDarkPage = steer is not null && AnnotationRenderer.IsDarkBackdrop(vm.Controller.ActiveColourEffect),
        };
        var palette = vm.Controller.ActiveColourEffect.GetOverlayPalette();
        var tint = vm.AppConfig.LineHighlightTint;
        double opacity = vm.AppConfig.LineHighlightOpacity;
        var lineColor = palette.ResolveLineHighlight(tint, opacity).ToSKColor();
        // The word is an outline (ReadingGuideLayer), so it can be strong without touching the glyphs' contrast.
        var wordColor = palette.ResolveLineHighlight(tint, Math.Min(1.0, Math.Max(opacity * 2.0, 0.8))).ToSKColor();
        if (vp.Rail.VisualsVisible)
        {
            // Rail draws its own line; the layer contributes only the optional steering word marker (§11).
            return vm.TryGetRailWordMarker(vp, out var marker)
                ? new ReadingGuideRenderState(BuildCamera(vp), null, marker, 0f, SKColors.Transparent, wordColor, (float)vp.Camera.Zoom)
                    { Steer = empty.Steer, SteerAccent = empty.SteerAccent, SteerHalo = empty.SteerHalo, SteerOnDarkPage = empty.SteerOnDarkPage }
                : empty;
        }
        if (!vm.TryGetGuide(vp, out var pos)) return empty;
        return new ReadingGuideRenderState(
            BuildCamera(vp), pos.LineRect, vm.ReadingGuidePrefs.WordHighlight ? pos.WordRect : null,
            (float)vm.AppConfig.LinePadding, lineColor, wordColor, (float)vp.Camera.Zoom)
        { Steer = empty.Steer, SteerAccent = empty.SteerAccent, SteerHalo = empty.SteerHalo, SteerOnDarkPage = empty.SteerOnDarkPage };
    }

    private RailOverlayRenderState BuildOverlayState(TabViewModel? tab)
    {
        var vm = _shared!;
        LayoutBlock? currentBlock = null;
        LineInfo currentLine = default;
        // VisualsVisible (Core 0.46.0) = Active && !Paused && HasAnalysis — the canonical per-viewport
        // "draw rail visuals now?" predicate. Folds in the free-pan pause, so the whole rail overlay
        // (block dim + outline + line highlight) is suppressed while this viewport is being free-panned.
        if (_viewport?.Rail is { VisualsVisible: true } rail)
        {
            currentBlock = rail.CurrentNavigableBlock;
            currentLine = rail.CurrentLineInfo;
        }
        PageAnalysis? debugAnalysis = null;
        if (tab?.DebugOverlay == true && _viewport is { } dbgVp)
            tab.AnalysisCache.TryGetValue(dbgVp.CurrentPage, out debugAnalysis);

        return new RailOverlayRenderState(
            Camera: BuildCamera(_viewport),
            PageW: (float)(_viewport?.PageWidth ?? 0),
            PageH: (float)(_viewport?.PageHeight ?? 0),
            CurrentBlock: currentBlock,
            CurrentLine: currentLine,
            DebugOverlay: tab?.DebugOverlay ?? false,
            DebugAnalysis: debugAnalysis,
            DebugModelLabel: vm.DebugModelBadgeText,
            Effect: vm.Controller.ActiveColourEffect,
            LineFocusBlur: tab?.LineFocusBlur ?? false,
            LineHighlightEnabled: tab?.LineHighlightEnabled ?? true,
            LinePadding: (float)vm.AppConfig.LinePadding,
            Tint: vm.AppConfig.LineHighlightTint,
            TintOpacity: (float)vm.AppConfig.LineHighlightOpacity);
    }

    private static readonly FreezePaneRenderState EmptyFreeze =
        new(null, null, null, default, default, default, ColourEffect.None, 0f, null);

    // A page state carrying no pages: pushed to PageLayer to drop its reference to (and GPU upload of)
    // any page texture about to be freed, before the texture is retired on the composition thread
    // (railreader2#191). All other fields are inert — OnRender early-returns on an empty Pages list.
    private static readonly PdfPageRenderState BlankPage = new(
        Pages: [], Zoom: 1f,
        ScrollSpeed: 0f, ZoomSpeed: 0f, MotionBlur: false, MotionBlurIntensity: 0f,
        LineFocusBlur: false, LineFocusIntensity: 0f, LinePadding: 0f,
        LineY: 0f, LineH: 0f, Effect: ColourEffect.None, EffectIntensity: 0f, Effects: null);

    /// <summary>Builds the table freeze-panes overlay state: pulls the (lazily rendered) crop images
    /// from the VM, forwards any retired crops to the layer for composition-thread disposal, and maps
    /// the three page-space regions to screen-space destination rects (pinned to the table's top-left,
    /// clamped to the viewport; the top band tracks horizontal scroll, the left band vertical).</summary>
    private FreezePaneRenderState BuildFreezePaneState(TabViewModel? tab)
    {
        var vm = _shared!;
        if (tab is null || _viewport is not { } fvp) return EmptyFreeze;

        // Per-viewport (railreader2#180): each pane renders ITS OWN viewport's freeze, so a freeze in
        // one split/tab no longer bleeds into the others.
        var tiles = vm.GetFreezeTiles(fvp, out var retired);
        foreach (var img in retired)
            if (!FreezeLayer.TrySendMessage(new RetireImage(img)))
                img.Dispose();

        var cam = BuildCamera(_viewport);
        float ox = cam.TransX, oy = cam.TransY;   // live body pan — frozen panes track it on their free axis

        // Committed frozen crops (absent while merely previewing a pick). The panes are drawn at the
        // freeze-time zoom (z0) and anchored to the freeze-time camera: the corner is fully pinned, the
        // top band's row position is frozen but its columns track the body's live horizontal pan, the
        // left band mirrors that for vertical. So the header/labels stay aligned with the body cell being
        // read, and freezing never jumps the view (the panes overlay the live page exactly at freeze).
        SKImage? corner = null, top = null, left = null;
        SKRect cornerDst = default, topDst = default, leftDst = default;
        if (tiles is { } t)
        {
            float z0 = t.Zoom;
            corner = t.Corner; top = t.Top; left = t.Left;
            float cornerX = t.CornerBox.X * z0 + t.OffsetX;
            float cornerY = t.CornerBox.Y * z0 + t.OffsetY;
            cornerDst = Dst(t.CornerBox, z0, cornerX, cornerY);                  // fully pinned
            topDst = Dst(t.TopBox, z0, t.TopBox.X * z0 + ox, cornerY);           // tracks horizontal pan
            leftDst = Dst(t.LeftBox, z0, cornerX, t.LeftBox.Y * z0 + oy);        // tracks vertical pan
        }

        // Armed freeze-mode guide line(s) for this pane — already in screen space (they track the
        // pointer exactly, no snapping). Drawn full-length by the handler.
        // Gate on the live armed mode, not just the cached point: when a freeze is disarmed without a
        // further pointer move (Escape, tab switch, re-pressing the mode), _freezeGuide can still hold the
        // last point — only paint it while a mode is actually armed, so a stale guide never lingers.
        bool showGuide = false, guideH = false, guideV = false;
        float guideX = 0f, guideY = 0f;
        if (_freezeGuide is { } g && vm.FreezeArmMode != FreezeMode.None)
        {
            showGuide = true;
            guideH = g.Mode is FreezeMode.Rows or FreezeMode.Both;
            guideV = g.Mode is FreezeMode.Columns or FreezeMode.Both;
            guideX = (float)g.X;
            guideY = (float)g.Y;
        }

        if (corner is null && top is null && left is null && !showGuide) return EmptyFreeze;

        return new FreezePaneRenderState(
            corner, top, left, cornerDst, topDst, leftDst,
            vm.Controller.ActiveColourEffect, vm.Controller.ActiveColourIntensity, vm.ColourEffects,
            showGuide, guideH, guideV, guideX, guideY,
            (float)Viewport.Bounds.Width, (float)Viewport.Bounds.Height);

        static SKRect Dst(BBox box, float zoom, float x, float y)
            => SKRect.Create(x, y, box.W * zoom, box.H * zoom);
    }

    private AnnotationRenderState BuildAnnotationState(TabViewModel? tab)
    {
        var vm = _shared!;
        // While the view is rotated, stored annotation geometry (rotation-0 frame) would render
        // misplaced — hide annotations entirely (authoring/selection are refused too). Text-selection
        // rects stay: text geometry comes from Core's cache, which IS in the displayed frame.
        bool rotated = tab is not null && tab.State.ViewRotation != 0;

        var pages = new List<AnnotationPageState>();
        if (tab is not null && !rotated && _viewport is { } vp)
        {
            foreach (var vpg in vp.VisiblePages)
            {
                bool isAnchor = vpg.Page == vp.CurrentPage;
                tab.Annotations.Pages.TryGetValue(vpg.Page, out var pageAnnotations);

                // Pre-sort by z-order on the UI thread so the compositor doesn't need LINQ. Cache the
                // result per page: z-order only changes when the page's annotation set changes, so
                // pan/zoom frames (which re-send camera every tick) reuse it. Core mutates
                // pageAnnotations in place, so its reference survives every edit; the hit test is
                // therefore a reference-by-reference comparison against a snapshot of the members,
                // not the count — a merge of a new highlight into one existing partner (Core 0.64.0
                // auto-merge) replaces one object with another at the same count, and a count-keyed
                // cache kept drawing the removed highlight while the merged one (now the selection)
                // was never drawn. O(n) references per frame beats the sort it guards, and it needs
                // no allocation on a hit. 0 or 1 annotations need no sorting.
                List<Annotation>? sorted = pageAnnotations;
                if (pageAnnotations is { Count: > 1 })
                {
                    if (_annoSortByPage.TryGetValue(vpg.Page, out var c)
                        && ReferenceEquals(pageAnnotations, c.Source)
                        && SameMembers(pageAnnotations, c.Snapshot))
                    {
                        sorted = c.Result;
                    }
                    else
                    {
                        sorted = AnnotationRenderer.SortByZOrder(pageAnnotations);
                        _annoSortByPage[vpg.Page] = (pageAnnotations, [.. pageAnnotations], sorted);
                    }
                }

                pages.Add(new AnnotationPageState(vpg.Page, isAnchor, PageCamera(vp, vpg), sorted));
            }
        }
        PruneAnnotationSortCache(pages);

        return new AnnotationRenderState(
            Pages: pages,
            SelectedAnnotation: rotated ? null : vm.SelectedAnnotation,
            PreviewAnnotation: rotated ? null : vm.PreviewAnnotation,
            TextSelectionRects: vm.TextSelectionRects,
            // Same effect the page layer is drawn with (BuildPageState), so the highlight blend
            // always matches the backdrop actually underneath it.
            DarkBackdrop: AnnotationRenderer.IsDarkBackdrop(vm.Controller.ActiveColourEffect));
    }

    /// <summary>Same objects in the same order (reference equality) — the sort-cache hit test.</summary>
    /// <summary>Drop sort-cache entries for pages no longer drawn, so continuous scrolling through a
    /// long document doesn't retain every visited page's annotation lists. Allocation-free when
    /// nothing is stale (the common single-page case).</summary>
    private void PruneAnnotationSortCache(List<AnnotationPageState> drawn)
    {
        if (_annoSortByPage.Count == 0) return;
        foreach (var page in _annoSortByPage.Keys)
        {
            bool visible = false;
            foreach (var d in drawn)
                if (d.Page == page) { visible = true; break; }
            if (!visible) _annoSortStale.Add(page);
        }
        if (_annoSortStale.Count == 0) return;
        foreach (int page in _annoSortStale) _annoSortByPage.Remove(page);
        _annoSortStale.Clear();
    }

    private static bool SameMembers(List<Annotation> live, List<Annotation>? snapshot)
    {
        if (snapshot is null || snapshot.Count != live.Count) return false;
        for (int i = 0; i < live.Count; i++)
            if (!ReferenceEquals(live[i], snapshot[i])) return false;
        return true;
    }

    private SearchRenderState BuildSearchState(TabViewModel? tab)
    {
        var vm = _shared!;
        var pages = new List<SearchPageState>();
        if (_viewport is { } vp)
        {
            var bounds = Bounds;
            foreach (var vpg in vp.VisiblePages)
            {
                // Render THIS surface's own page matches: a split pane / tear-off can sit on a
                // different page than the focused view, so key the highlights by this viewport's
                // (visible) page (MatchesForPage) rather than the focused view's CurrentPageSearchMatches.
                var matches = vm.MatchesForPage(vpg.Page);
                int activeLocalIndex = -1;
                bool isAnchor = vpg.Page == vp.CurrentPage;
                if (matches is { Count: > 0 })
                {
                    // The active local index only changes on match navigation or page change — not
                    // while the camera moves. Cache across camera-only frames, anchor page only (the
                    // same rationale as the annotation z-order cache above).
                    if (isAnchor && ReferenceEquals(matches, _searchIdxMatches)
                        && vm.ActiveMatchIndex == _searchIdxActive
                        && vpg.Page == _searchIdxPage)
                    {
                        activeLocalIndex = _searchIdxResult;
                    }
                    else
                    {
                        activeLocalIndex = OverlayRenderer.ComputeActiveLocalIndex(
                            vm.SearchMatches, matches, vm.ActiveMatchIndex, vpg.Page);
                        if (isAnchor)
                        {
                            _searchIdxMatches = matches;
                            _searchIdxActive = vm.ActiveMatchIndex;
                            _searchIdxPage = vpg.Page;
                            _searchIdxResult = activeLocalIndex;
                        }
                    }
                }

                // Compute viewport in THIS page's space for search highlight culling.
                var camera = PageCamera(vp, vpg);
                SKRect viewportRect = SKRect.Empty;
                if (camera.TryInvert(out var inv))
                    viewportRect = inv.MapRect(new SKRect(0, 0, (float)bounds.Width, (float)bounds.Height));

                pages.Add(new SearchPageState(camera, matches, activeLocalIndex, viewportRect));
            }
        }

        return new SearchRenderState(pages);
    }

    private PortalMarkerRenderState BuildPortalMarkerState(TabViewModel? tab)
    {
        var vm = _shared!;
        int page = _viewport?.CurrentPage ?? int.MinValue;
        int count = tab?.Portals.Portals.Count ?? 0;
        string? displayed = vm.DisplayedPortalId;

        if (_markerCache is null || !ReferenceEquals(tab, _markerTab) || page != _markerPage
            || count != _markerCount || displayed != _markerDisplayed)
        {
            _markerTab = tab;
            _markerPage = page;
            _markerCount = count;
            _markerDisplayed = displayed;
            _markerCache = [];
            foreach (var m in vm.BuildPortalMarkers(_viewport))
                _markerCache.Add(new PortalMarkerInfo(
                    m.Kind == PortalMarkerKind.Source, m.PageX, m.PageY, m.IsActive, m.Count));
        }
        return new PortalMarkerRenderState(BuildCamera(_viewport), _markerCache);
    }
}
