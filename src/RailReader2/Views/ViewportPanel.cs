using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Media;
using RailReader.Core;
using RailReader.Core.Models;
using RailReader2.Services;
using RailReader2.ViewModels;
using static RailReader.Core.Services.VlmService;
using CoreViewport = RailReader.Core.Viewport;

namespace RailReader2.Views;

public class ViewportPanel : Panel
{
    public MainWindowViewModel? ViewModel { get; set; }

    /// <summary>The DocumentView hosting this panel. Its viewport's camera is the one this panel must
    /// use for screen↔page mapping — so clicks/selection in a split pane / tear-off window map through
    /// that pane's own camera, not the document's primary. Set by <c>DocumentView.Initialize</c>.</summary>
    public DocumentView? OwnerView { get; set; }

    /// <summary>This panel's viewport camera (its DocumentView's), falling back to the active tab's
    /// primary camera before the owner is wired or when there is no document.</summary>
    private Camera? ActiveCamera => OwnerView?.SurfaceViewport?.Camera ?? ViewModel?.ActiveTab?.Camera;

    /// <summary>This panel's own Core viewport, falling back to the active tab's primary before the
    /// owner is wired. Used for continuous-scroll-aware screen↔page resolution and the wheel
    /// scroll/zoom decision (<see cref="CoreViewport.ContinuousScroll"/>).</summary>
    private CoreViewport? ActiveViewport => OwnerView?.SurfaceViewport ?? ViewModel?.ActiveTab?.Viewport;

    private bool _dragging;
    private Point _lastPos;
    private Point _pressPos;

    // Browse-mode annotation drag state
    private bool _browseAnnotationDrag;
    private int _pressClickCount;

    // The marker the gesture's own first click hit, kept across the clicks of a double-click. The
    // first click of a source-marker double-click can reveal the docked Portals pane (RevealPortalPane
    // in ActOnPortalMarker), which resizes the viewport before the second click's release arrives — a
    // fresh hit-test at that point can miss the marker entirely. See TryHandlePortalMarkerClick.
    private PortalMarker? _lastPortalMarkerHit;

    // Page-space point of the gesture's first click, kept across the clicks of a double-click. At rail
    // zoom the first click's rail snap (Core's HandleClick) scrolls the page out from under the pointer
    // before the second click's release, so a fresh hit-test there lands on the wrong spot: it would miss
    // a highlight (falling through to block framing) or frame the wrong line. Same idea as
    // _lastPortalMarkerHit. See DoubleClickPagePoint.
    private (int Page, double X, double Y, Point Screen)? _firstClickPoint;

    // Track the last tool so we only update cursor when it changes
    private AnnotationTool _lastCursorTool = AnnotationTool.None;

    // Stylus (pen) conveniences — X11-first; see docs/stylus-support.md for the Wayland/XWayland caveats.
    // Design rule: pen detection only ever ADDS behavior, it never gates the mouse paths. A pen that
    // XWayland misreports as a generic pointer therefore still behaves exactly like the mouse.
    private AnnotationTool? _eraserTipPrevTool; // non-null while an eraser-tip stroke forces the Eraser tool
    private bool _barrelPan;                     // true while a barrel-button drag is free-panning (Ctrl-equivalent)

    // Last position at which a link hover hit-test ran. Pointer moves arrive at
    // ~60–125Hz; gating the hit-test on a small movement delta avoids running it
    // (a per-page link scan) on every event without a perceptible cursor lag.
    private Point _lastLinkHitTestPos = new(double.NegativeInfinity, double.NegativeInfinity);
    private bool _lastLinkHitTestCtrl;
    private const double LinkHitTestMinMoveSq = 9.0; // 3px squared

    // The page the current annotation/browse gesture is pinned to, set by ScreenToPage at press
    // time and reused (without re-anchoring) by every move/release event of that same gesture — see
    // ScreenToGesturePage. Per the continuous-scroll host contract: "a drag that crosses a page
    // boundary stays on its start page."
    private int? _gesturePage;

    public ViewportPanel()
    {
        ClipToBounds = true;
        Focusable = true;
        Background = new SolidColorBrush(Color.FromRgb(128, 128, 128));
    }

    // Expose the viewport's live state (page / zoom / rail mode / current line text) to the platform
    // accessibility tree, since the page itself is a GPU canvas the a11y stack can't otherwise see.
    private DocumentViewportAutomationPeer? _automationPeer;

    protected override Avalonia.Automation.Peers.AutomationPeer OnCreateAutomationPeer()
        => _automationPeer = new DocumentViewportAutomationPeer(this);

    /// <summary>Tell the accessibility peer (if an AT-SPI/UIA client is connected) to re-evaluate the
    /// document state and announce page / rail-line / mode changes. No-op when nothing is listening, so
    /// it is cheap to call from the render path.</summary>
    public void NotifyAccessibilityStateChanged() => _automationPeer?.NotifyStateChanged();

    /// <summary>
    /// Update the cursor to reflect the active annotation tool.
    /// Called when the ActiveTool property changes.
    /// </summary>
    public void UpdateAnnotationCursor()
    {
        var tool = ViewModel?.ActiveTool ?? AnnotationTool.None;
        if (tool == _lastCursorTool) return;
        _lastCursorTool = tool;
        _showingLinkCursor = false;

        Cursor = tool switch
        {
            AnnotationTool.Highlight or AnnotationTool.Pen
                or AnnotationTool.Rectangle or AnnotationTool.TextNote
                => s_crossCursor,
            AnnotationTool.Eraser => s_noCursor,
            AnnotationTool.TextSelect => s_ibeamCursor,
            _ => null, // inherit default from parent
        };
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        if (ViewModel is null) return;
        ViewModel.OnCtrlChorded(); // a Ctrl+wheel zoom is not a lone Ctrl hold

        double scrollY = e.Delta.Y * 30.0;
        var pos = e.GetPosition(this);
        bool ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control);

        // Continuous scrolling: plain wheel scrolls the document (the usual convention for a
        // continuous viewer), Ctrl+wheel still zooms. This only applies in BROWSE mode — rail mode
        // already owns its own reading-position navigation and, at rail zoom, the reader still wants
        // plain wheel to zoom (rail's line advance is keyboard/auto-scroll driven, not wheel-driven).
        // Outside continuous mode, in rail mode, or in a confined view (portal / FocusBlock, where
        // Viewport.ContinuousScroll is always false) — wheel always zooms, unchanged.
        if (!ctrl && ActiveViewport is { ContinuousScroll: true, Rail.Active: false })
        {
            ViewModel.HandlePan(0, scrollY);
            e.Handled = true;
            return;
        }

        ViewModel.HandleZoom(scrollY, pos.X, pos.Y, ctrl);
        e.Handled = true;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        Focus();
        ViewModel?.OnCtrlChorded(); // a Ctrl+drag / Ctrl+click is not a lone Ctrl hold

        var point = e.GetCurrentPoint(this);

        // Mouse side buttons: Back / Forward through this view's history (the press already focused it).
        if (point.Properties.IsXButton1Pressed || point.Properties.IsXButton2Pressed)
        {
            if (point.Properties.IsXButton1Pressed) ViewModel?.NavigateBack();
            else ViewModel?.NavigateForward();
            e.Handled = true;
            return;
        }

        // Right-click: text-selection menu, cancel an in-progress tool, or the
        // viewport context menu (block actions + Annotation Mode toggle).
        if (point.Properties.IsRightButtonPressed && ViewModel is { } vm)
        {
            if (vm.FreezeArmMode != FreezeMode.None)
            {
                vm.FreezeArmMode = FreezeMode.None;
                ClearFreezeGuide();
            }
            else if (vm.ActiveTool == AnnotationTool.TextSelect && vm.SelectedText is not null)
            {
                ShowTextSelectionContextMenu();
            }
            else if (vm.IsAnnotating)
            {
                vm.CancelAnnotationTool();
            }
            else
            {
                var (pageX, pageY) = ScreenToPage(e.GetPosition(this));
                ShowViewportContextMenu(vm, pageX, pageY);
            }
            e.Handled = true;
            return;
        }

        if (point.Properties.IsLeftButtonPressed)
        {
            _pressPos = e.GetPosition(this);
            _lastPos = _pressPos;
            _dragging = true;
            _browseAnnotationDrag = false;
            _pressClickCount = e.ClickCount;
            if (_pressClickCount <= 1)
            {
                _lastPortalMarkerHit = null;   // fresh gesture: drop any stale caches
                _firstClickPoint = null;
            }
            e.Handled = true;

            bool isPen = e.Pointer.Type == PointerType.Pen;

            // Barrel button → free-pan/inspect (mirrors Ctrl+drag), even inside annotation mode, so the
            // pen can reposition the page without inking. If XWayland doesn't surface the barrel state
            // this is simply never true and the pen drags like the mouse.
            _barrelPan = isPen && point.Properties.IsBarrelButtonPressed;
            if (_barrelPan)
                return; // the move handler pans; don't begin an annotation/browse stroke

            // While a freeze placement is armed, a left click drops the split (committed on release as a
            // click). Don't begin a browse/annotation stroke here — grabbing an annotation would set
            // _browseAnnotationDrag and make the release take the browse branch, swallowing the freeze.
            if (ViewModel!.FreezeArmMode != FreezeMode.None)
                return;

            var (pageX, pageY) = ScreenToPage(_pressPos);
            if (ViewModel!.IsAnnotating)
            {
                // Eraser tip → Eraser tool for the duration of this stroke; the original tool is
                // restored on pointer-up. Flip-to-erase, the most intuitive stylus gesture.
                if (isPen && point.Properties.IsEraser && ViewModel.ActiveTool != AnnotationTool.Eraser)
                {
                    _eraserTipPrevTool = ViewModel.ActiveTool;
                    ViewModel.SetAnnotationTool(AnnotationTool.Eraser);
                }
                ViewModel.HandleAnnotationPointerDown(pageX, pageY);
            }
            else
            {
                if (ViewModel.HandleBrowsePointerDown((float)pageX, (float)pageY))
                    _browseAnnotationDrag = true;
            }
        }
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (ViewModel is null) return;

        if (!_dragging)
        {
            // Freeze placement armed: the pointer IS the guide line(s) for the chosen mode (horizontal
            // for rows, vertical for columns, both for a cross). Push the screen-space guide to this
            // pane and show a crosshair; clear it once disarmed.
            if (ViewModel.FreezeArmMode != FreezeMode.None)
            {
                var p = e.GetPosition(this);
                OwnerView?.SetFreezeGuide(ViewModel.FreezeArmMode, p.X, p.Y);
                Cursor = s_crossCursor;
                _freezeGuidePushed = true;
                return;
            }
            ClearFreezeGuide(); // the link/annotation cursor logic re-applies on the next move, below

            // Reading guide mode: every move over this pane is recorded on ITS viewport (so a Shift press
            // with a still pointer resolves at once); the VM resolves it only while following. Hover
            // resolution is the non-anchoring kind — mere movement never re-anchors a continuous view.
            if (ViewModel.IsReadingGuideMode)
            {
                var gpos = e.GetPosition(this);
                if (OwnerView?.SurfaceViewport is { } guideVp && ResolveHoverPoint(gpos) is { } gp)
                    ViewModel.TrackGuidePointer(guideVp, gp.PageX, gp.PageY, gpos.X, gpos.Y);
                UpdateGuideCursor();
                return;
            }

            // Not dragging — update cursor for link hover (only in browse mode)
            if (!ViewModel.IsAnnotating)
            {
                var pos = e.GetPosition(this);
                bool ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control);
                double mdx = pos.X - _lastLinkHitTestPos.X;
                double mdy = pos.Y - _lastLinkHitTestPos.Y;
                // Re-test on a Ctrl change too: with Ctrl+click links the hand only shows while Ctrl is held.
                if (mdx * mdx + mdy * mdy >= LinkHitTestMinMoveSq || ctrl != _lastLinkHitTestCtrl)
                {
                    _lastLinkHitTestPos = pos;
                    _lastLinkHitTestCtrl = ctrl;
                    bool overLink = ResolveHoverPoint(pos) is { } p && ViewModel.IsOverLink(p.PageX, p.PageY, ctrl);
                    UpdateLinkCursor(overLink);
                }
            }
            return;
        }

        // Left button released outside the viewport (e.g. over the toolbar) so OnPointerReleased never
        // fired — tear down via the same path as a normal release, so an eraser-tip swap is restored
        // and a barrel free-pan resumes the rail. Otherwise the Eraser tool stays stuck / rail paused.
        var point = e.GetCurrentPoint(this);
        if (!point.Properties.IsLeftButtonPressed)
        {
            EndGesture();
            return;
        }

        var dragPos = e.GetPosition(this);

        if (ViewModel.IsAnnotating && !_barrelPan)
        {
            var (pageX, pageY) = ScreenToGesturePage(dragPos);
            bool shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
            ViewModel.HandleAnnotationPointerMove(pageX, pageY, shift);
        }
        else if (_browseAnnotationDrag)
        {
            var (pageX, pageY) = ScreenToGesturePage(dragPos);
            ViewModel.HandleBrowsePointerMove((float)pageX, (float)pageY);
        }
        else
        {
            // Plain drag-pan, or a barrel-button free-pan — barrel forces Ctrl-style free-pan/inspect
            // (rail pauses) even inside annotation mode, so the pen repositions the page without inking.
            double dx = dragPos.X - _lastPos.X;
            double dy = dragPos.Y - _lastPos.Y;
            bool ctrl = _barrelPan || e.KeyModifiers.HasFlag(KeyModifiers.Control);
            ViewModel.HandlePan(dx, dy, ctrl);
        }

        _lastPos = dragPos;
        e.Handled = true;
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        // Pointer left this pane: drop its armed guide line so it doesn't stay painted here while the
        // pointer (and a fresh guide) moves onto a different split pane. The move handler re-pushes it on
        // re-entry. (OnPointerMoved only clears the guide once disarmed, never on a plain cross-pane exit.)
        ClearFreezeGuide();
        if (ViewModel is { IsReadingGuideMode: true } gvm && OwnerView?.SurfaceViewport is { } guideVp)
            gvm.GuidePointerExited(guideVp);
        UpdateGuideCursor(); // IsPointerOver is false now → the glyph comes back
    }

    private bool _showingLinkCursor;
    // True while this pane hides the pointer glyph for the reading guide (the highlight IS the cursor).
    private bool _guideCursorHidden;
    private static readonly Cursor s_hiddenCursor = new(StandardCursorType.None);

    /// <summary>Hide the pointer glyph while the reading guide follows under a held Shift, restore it
    /// otherwise. Called on pointer moves in guide mode and from <see cref="DocumentView.RenderReadingGuide"/>
    /// when the follow state changes without a move (Shift down/up, chord cancel, mode off). Restored on
    /// every exit path because it keys on <see cref="InputElement.IsPointerOver"/> too.</summary>
    public void UpdateGuideCursor()
    {
        bool hide = ViewModel?.IsGuideCursorHiddenOver(OwnerView?.SurfaceViewport) == true && IsPointerOver;
        if (hide == _guideCursorHidden) return;
        _guideCursorHidden = hide;
        _showingLinkCursor = false;
        Cursor = hide ? s_hiddenCursor : null;
    }
    // True while this pane is pushing a freeze-mode guide line, so it can be cleared once disarmed.
    private bool SeatGuideAtClick(Point pos)
    {
        var (pageX, pageY) = ScreenToPage(pos);
        return ViewModel!.SeatGuideAt(OwnerView?.SurfaceViewport, pageX, pageY, pos.X, pos.Y);
    }

    private bool _freezeGuidePushed;
    private static readonly Cursor s_crossCursor = new(StandardCursorType.Cross);
    private static readonly Cursor s_noCursor = new(StandardCursorType.No);
    private static readonly Cursor s_ibeamCursor = new(StandardCursorType.Ibeam);
    private static readonly Cursor s_handCursor = new(StandardCursorType.Hand);

    /// <summary>Drop this pane's armed freeze-mode guide line and restore the normal cursor. No-op
    /// unless a guide is currently pushed. Shared by every place a freeze placement gets cancelled or
    /// committed: pointer-move disarm, pointer-exit, right-click cancel, and commit-on-click.</summary>
    private void ClearFreezeGuide()
    {
        if (!_freezeGuidePushed) return;
        OwnerView?.SetFreezeGuide(FreezeMode.None, 0, 0);
        Cursor = Cursor.Default;
        _freezeGuidePushed = false;
    }

    private void UpdateLinkCursor(bool overLink)
    {
        if (overLink == _showingLinkCursor) return;
        _showingLinkCursor = overLink;

        // Only override cursor when no annotation tool is active
        if (_lastCursorTool != AnnotationTool.None) return;

        Cursor = overLink ? s_handCursor : null;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        // A barrel free-pan only repositions the page, so skip the click/annotation handling here;
        // EndGesture() resumes the rail it paused.
        if (_dragging && ViewModel is not null && !_barrelPan)
        {
            var pos = e.GetPosition(this);
            bool isClick = IsClick(pos);

            if (ViewModel.IsAnnotating)
            {
                var (pageX, pageY) = ScreenToGesturePage(pos);
                ViewModel.HandleAnnotationPointerUp(pageX, pageY);
            }
            else if (_browseAnnotationDrag)
            {
                var (pageX, pageY) = ScreenToGesturePage(pos);
                if (isClick)
                    ViewModel.HandleBrowseClick((float)pageX, (float)pageY, _pressClickCount >= 2);
                else
                    ViewModel.HandleBrowsePointerUp((float)pageX, (float)pageY);
            }
            // Freeze placement: when armed, a click drops the page-wide split at the pointer (rows
            // above / columns left pin, per mode), on THIS pane's viewport. Free — no boundary snapping.
            else if (isClick && ViewModel.FreezeArmMode != FreezeMode.None)
            {
                var (pageX, pageY) = ScreenToPage(pos);
                ViewModel.PlaceFreeze(OwnerView?.SurfaceViewport, pageX, pageY);
                ClearFreezeGuide(); // commit clears the guide; link/annotation cursor re-applies on the next move
            }
            // "Start rail here": when armed, a single click force-activates rail at the click point
            // (any zoom). Checked before markers/block-framing so it wins regardless of what's under it.
            else if (isClick && ViewModel.ArmActivateRailClick)
            {
                ViewModel.ActivateRailAtClick(pos.X, pos.Y);
            }
            else if (isClick && ViewModel.IsReadingGuideMode && SeatGuideAtClick(pos))
            {
                // Guide mode: a click seats the guide on the word under it (the jump gesture of steer
                // mode, where the pointer's position otherwise means nothing). Takes precedence over
                // links / block framing — this is a reading mode; leave it (K) to click links. At rail
                // zoom SeatGuideAt declines (false) and the click falls through to the rail's own seat.
            }
            // Markers are tested before markup comments and block framing so a double-click on a
            // source pin opens the detached window rather than opening a comment or zooming into
            // the block under it — a marker is a small, deliberate target.
            else if (isClick && TryHandlePortalMarkerClick(pos, popOut: _pressClickCount >= 2))
            {
                // Clicked a portal marker: showed its target (double-click: in the pop-out window),
                // jumped to its source, or opened a chooser.
            }
            // Browse-mode double-click on text markup → its comment dialog (Core 0.64.0). Core's
            // pointer-down deliberately returns false for markup (the camera must still pan from a
            // press on it), so _browseAnnotationDrag is never set for it and the gesture would fall
            // through to the block framing below. Tested before framing so a highlight on a
            // detected block takes precedence — the user aimed at the highlight.
            else if (isClick && _pressClickCount >= 2 && TryEditMarkupCommentAt(pos))
            {
            }
            else if (isClick && _pressClickCount >= 2 && TryFrameBlockAt(pos))
            {
                // Double-click on a detected block → smooth zoom into rail mode at the clicked point
                // (already in rail mode: no zoom change — see TryFrameBlockAt).
            }
            else if (isClick)
            {
                // Remember where the first click landed BEFORE HandleClick: at rail zoom it snaps the camera.
                if (_pressClickCount <= 1 && ActiveViewport is { } clickVp)
                {
                    var (cx, cy) = ScreenToGesturePage(pos);
                    _firstClickPoint = (_gesturePage ?? clickVp.CurrentPage, cx, cy, pos);
                }
                var peekBefore = ViewModel.OpenLinkPeek;
                ViewModel.HandleClick(pos.X, pos.Y, e.KeyModifiers.HasFlag(KeyModifiers.Control));
                if (ViewModel.OpenLinkPeek is { } peek && !ReferenceEquals(peek, peekBefore))
                    ShowLinkPeek(peek);
            }
        }

        EndGesture();
        e.Handled = true;
    }

    /// <summary>Tear down a pointer gesture, mirroring cleanup across BOTH exit paths — a normal
    /// OnPointerReleased and the OnPointerMoved fallback when a release is missed. Restores any
    /// eraser-tip tool swap, resumes the rail if a barrel free-pan paused it, and clears the
    /// per-gesture flags. Keeping this in one place is what stops the two paths from drifting apart
    /// (a stuck Eraser tool or a rail left paused).</summary>
    private void EndGesture()
    {
        if (_eraserTipPrevTool is { } prevTool)
        {
            ViewModel?.SetAnnotationTool(prevTool);
            _eraserTipPrevTool = null;
        }

        if (_barrelPan && ViewModel is { RailPaused: true } vm)
            vm.ResumeRailFromPause();

        _dragging = false;
        _browseAnnotationDrag = false;
        _barrelPan = false;
        _gesturePage = null;
    }

    // Context menus are popups in their own visual root, so they don't inherit the window's UiFontScale
    // — set it explicitly (like the app's dialogs do) when building any viewport menu.
    private static ContextMenu ScaledContextMenu(MainWindowViewModel vm)
        => new() { FontSize = vm.CurrentFontSize };

    /// <summary>"Colour" submenu for the annotation under the pointer: one entry per palette colour
    /// with a swatch, the annotation's current colour checked. Recolours the selection (the context menu
    /// has just selected it) as one undo step.</summary>
    internal static MenuItem BuildAnnotationColourMenu(MainWindowViewModel vm, Annotation? current)
    {
        var colourMenu = new MenuItem { Header = "Colour" };
        FillAnnotationColourItems(colourMenu, vm, current);
        return colourMenu;
    }

    /// <summary>Fills <paramref name="target"/> (replacing its items) with the palette entries — used both for the
    /// right-click submenu and, on open, for the Edit menu's live item.</summary>
    internal static void FillAnnotationColourItems(MenuItem target, MainWindowViewModel vm, Annotation? current)
    {
        target.Items.Clear();
        var palette = AnnotationInteractionHandler.AnnotationColors;
        for (int i = 0; i < palette.Length; i++)
        {
            int idx = i;
            var item = new MenuItem
            {
                Header = new StackPanel
                {
                    Orientation = Avalonia.Layout.Orientation.Horizontal,
                    Spacing = 8,
                    Children =
                    {
                        new Border
                        {
                            Width = 14, Height = 14,
                            CornerRadius = new CornerRadius(3),
                            Background = new SolidColorBrush(Color.Parse(palette[i])),
                            BorderBrush = Brushes.Gray, BorderThickness = new Thickness(1),
                        },
                        new TextBlock { Text = vm.ColourLabel(i) },
                    },
                },
                ToggleType = MenuItemToggleType.Radio,
                IsChecked = current is not null && string.Equals(current.Color, palette[i], StringComparison.OrdinalIgnoreCase),
            };
            item.Click += (_, _) => vm.RecolorSelectedAnnotation(idx);
            target.Items.Add(item);
        }
    }

    private static string Capitalise(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];

    private void ShowViewportContextMenu(MainWindowViewModel vm, double pageX, double pageY)
    {
        var menu = ScaledContextMenu(vm);

        // Annotation actions for the annotation under the pointer (selected, so its chrome shows which
        // one the menu acts on). Text markup is select/delete only, so it offers its text instead.
        if (vm.FindAnnotationAt(pageX, pageY) is { } ann)
        {
            vm.SelectAnnotation(ann);
            // Comment on anything but a text box (its body IS its visible text); notes say "note".
            if (MainWindowViewModel.CanEditComment(ann))
            {
                bool hasBody = !string.IsNullOrWhiteSpace(ann.EffectiveContents);
                var commentItem = new MenuItem
                {
                    Header = ann is TextNoteAnnotation ? "Edit Note..."
                        : hasBody ? "Edit Comment..." : "Add Comment...",
                };
                commentItem.Click += (_, _) => vm.EditSelectedAnnotationComment();
                menu.Items.Add(commentItem);
            }
            // Any annotation can be replied to (a text box has no editable comment, but takes replies).
            var replyItem = new MenuItem { Header = "Reply...", IsEnabled = !vm.IsViewRotated };
            replyItem.Click += (_, _) => vm.ReplyToSelectedAnnotation();
            menu.Items.Add(replyItem);
            if (ann is TextMarkupAnnotation markup)
            {
                var copyTextItem = new MenuItem { Header = "Copy Highlighted Text", InputGesture = new KeyGesture(Key.C, KeyModifiers.Control) };
                copyTextItem.Click += (_, _) => vm.CopySelectedAnnotation();
                menu.Items.Add(copyTextItem);
                // Only offered when there is actually something to merge with; the Edit menu's
                // copy is always there and explains itself with a toast.
                if (vm.HasMergePartner(markup))
                {
                    var mergeItem = new MenuItem { Header = $"Merge Overlapping {Capitalise(MainWindowViewModel.MarkupNoun(markup))}s" };
                    ToolTip.SetTip(mergeItem, "Combine this with every overlapping one of the same kind and colour into a single annotation.");
                    mergeItem.Click += (_, _) => vm.MergeSelectedTextMarkup();
                    menu.Items.Add(mergeItem);
                }
            }
            else if (Annotation.IsCopyable(ann))
            {
                var copyAnnItem = new MenuItem { Header = "Copy Annotation", InputGesture = new KeyGesture(Key.C, KeyModifiers.Control) };
                copyAnnItem.Click += (_, _) => vm.CopySelectedAnnotation();
                menu.Items.Add(copyAnnItem);
                var cutAnnItem = new MenuItem { Header = "Cut Annotation", InputGesture = new KeyGesture(Key.X, KeyModifiers.Control) };
                cutAnnItem.Click += (_, _) => vm.CutSelectedAnnotation();
                menu.Items.Add(cutAnnItem);
            }
            if (MainWindowViewModel.HasColour(ann)) menu.Items.Add(BuildAnnotationColourMenu(vm, ann));
            var deleteAnnItem = new MenuItem
            {
                Header = ann is TextMarkupAnnotation ? "Delete Highlight" : "Delete Annotation",
                InputGesture = new KeyGesture(Key.Delete),
            };
            deleteAnnItem.Click += (_, _) => vm.DeleteSelectedAnnotation();
            menu.Items.Add(deleteAnnItem);
        }
        var pasteItem = new MenuItem { Header = "Paste Here", IsEnabled = !vm.IsViewRotated };
        pasteItem.Click += (_, _) => vm.FireAndForget(vm.PasteAsync(pageX, pageY), nameof(vm.PasteAsync));
        menu.Items.Add(pasteItem);
        menu.Items.Add(new Separator());

        // Block actions (Copy as LaTeX / Markdown / Description / Image) when over a detected block.
        if (vm.FindBlockAt(pageX, pageY) is { } hit)
        {
            var (blockIndex, block) = hit;
            var latexItem = new MenuItem { Header = "Copy as LaTeX" };
            latexItem.Click += (_, _) => vm.FireAndForget(vm.CopyBlockWithAction(block, BlockAction.LaTeX), nameof(vm.CopyBlockWithAction));
            menu.Items.Add(latexItem);

            var markdownItem = new MenuItem { Header = "Copy as Markdown" };
            markdownItem.Click += (_, _) => vm.FireAndForget(vm.CopyBlockWithAction(block, BlockAction.Markdown), nameof(vm.CopyBlockWithAction));
            menu.Items.Add(markdownItem);

            var descItem = new MenuItem { Header = "Copy Description" };
            descItem.Click += (_, _) => vm.FireAndForget(vm.CopyBlockWithAction(block, BlockAction.Description), nameof(vm.CopyBlockWithAction));
            menu.Items.Add(descItem);

            var imageItem = new MenuItem { Header = "Copy Image" };
            imageItem.Click += (_, _) => vm.FireAndForget(vm.CopyBlockAsImage(block), nameof(vm.CopyBlockAsImage));
            menu.Items.Add(imageItem);

            // Portals authoring path B: link this detected block to a reading position. The block is
            // on the current page; FindBlockAt's index is in analysis.Blocks' index space. Actions that
            // capture the current reading position are disabled (with an explanatory tooltip) unless
            // rail mode is active, since there is no reading position outside it.
            menu.Items.Add(new Separator());
            // The clicked pane is focused (PointerPressed → FocusSurface), so the focused viewport's
            // page matches FindBlockAt's lookup — a split pane / tear-off on a different page than the
            // primary anchors its portal on its OWN page, not the primary's.
            int curPage = vm.Controller.FocusedViewport?.CurrentPage ?? 0;
            bool canCapture = vm.CanCaptureReadingPosition;
            const string railHint = "Rail-read (zoom in) the text that refers to this block first — "
                + "the portal keeps this block in view while you read that paragraph.";

            // Quick peek: show this block in the floating pop-out window now, no saved link, no rail
            // mode needed. It leaves the docked Portals preview free to keep tracking saved portals.
            var peekItem = new MenuItem { Header = "Open in Portal (Temporary)" };
            ToolTip.SetTip(peekItem, "Show this block in the floating portal window now, without "
                + "creating a saved link. It closes (or reverts to tracking) once you read on.");
            peekItem.Click += (_, _) => vm.ShowBlockInPortal(curPage, blockIndex);
            menu.Items.Add(peekItem);

            // Primary one-shot: you're reading the referencing paragraph, right-click the figure.
            var keepInViewItem = new MenuItem
            {
                Header = "Create Portal — Keep This Block In View While Reading",
                IsEnabled = canCapture,
            };
            ToolTip.SetTip(keepInViewItem, canCapture
                ? "Link the paragraph you're rail-reading to this block, so it stays visible in the "
                  + "Portals panel as you read."
                : railHint);
            keepInViewItem.Click += (_, _) => vm.CreatePortal(curPage, blockIndex);
            menu.Items.Add(keepInViewItem);

            // Two-step alternative: stash this block as the target now, link the source later.
            var setTargetItem = new MenuItem { Header = "Set as Portal Target (link later)" };
            ToolTip.SetTip(setTargetItem,
                "Remember this block as a portal target. Then rail-read the text that refers to it and "
                + "choose “Link target to current paragraph”.");
            setTargetItem.Click += (_, _) => vm.SetPortalTarget(curPage, blockIndex);
            menu.Items.Add(setTargetItem);

            var linkFromPosItem = new MenuItem
            {
                Header = "Link Target to Current Paragraph",
                IsEnabled = canCapture && vm.HasPendingPortalTarget,
            };
            ToolTip.SetTip(linkFromPosItem, !vm.HasPendingPortalTarget
                ? "First choose “Set as Portal Target (link later)” on the block you want to keep in view."
                : canCapture
                    ? "Create a portal from the block you marked as target to the paragraph you're now reading."
                    : railHint);
            linkFromPosItem.Click += (_, _) => vm.LinkFromCurrentPosition();
            menu.Items.Add(linkFromPosItem);

            menu.Items.Add(new Separator());
        }

        var annModeItem = new MenuItem
        {
            Header = vm.IsAnnotationMode ? "Exit Annotation Mode" : "Annotation Mode",
        };
        annModeItem.Click += (_, _) => vm.ToggleAnnotationMode();
        menu.Items.Add(annModeItem);

        // Rotates the whole page (document-level), not the clicked block — unconditional on FindBlockAt.
        var rotateMenu = new MenuItem { Header = "Rotate" };
        var rotateCwItem = new MenuItem { Header = "Rotate Clockwise", InputGesture = new KeyGesture(Key.R, KeyModifiers.Control) };
        rotateCwItem.Click += (_, _) => vm.RotateViewClockwise();
        rotateMenu.Items.Add(rotateCwItem);
        var rotateCcwItem = new MenuItem { Header = "Rotate Counter-clockwise", InputGesture = new KeyGesture(Key.R, KeyModifiers.Control | KeyModifiers.Shift) };
        rotateCcwItem.Click += (_, _) => vm.RotateViewCounterClockwise();
        rotateMenu.Items.Add(rotateCcwItem);
        rotateMenu.Items.Add(new Separator());
        var resetRotationItem = new MenuItem { Header = "Reset Rotation", IsEnabled = vm.IsViewRotated };
        resetRotationItem.Click += (_, _) => vm.ResetViewRotation();
        rotateMenu.Items.Add(resetRotationItem);
        menu.Items.Add(rotateMenu);

        menu.Open(this);
    }

    private void ShowTextSelectionContextMenu()
    {
        if (ViewModel is not { } vm || vm.SelectedText is null) return;

        var menu = ScaledContextMenu(vm);

        var copyItem = new MenuItem { Header = "Copy", InputGesture = new KeyGesture(Key.C, KeyModifiers.Control) };
        copyItem.Click += (_, _) => vm.CopySelectedText();
        menu.Items.Add(copyItem);

        var searchItem = new MenuItem { Header = "Search for Selection" };
        searchItem.Click += (_, _) => vm.SearchForSelectedText();
        menu.Items.Add(searchItem);

        menu.Open(this);
    }

    private const double ClickThresholdSq = 25.0; // 5px squared

    // Double-click frame zoom duration (ms) — gentler than the native 180ms zoom.
    private const double FrameZoomDurationMs = 320.0;

    /// <summary>Double-click target: the comment dialog of the text markup under
    /// <paramref name="screenPos"/>, via the VM's browse-click handler (which also selects it).
    /// Returns false when nothing there is text markup, so the chain can go on to block framing.
    /// Notes under the point are handled earlier, by the browse-drag branch. Browse mode only —
    /// the release chain's annotation-mode branch runs before this is reached.</summary>
    private bool TryEditMarkupCommentAt(Point screenPos)
    {
        if (ViewModel is not { } vm) return false;
        var (pageX, pageY) = DoubleClickPagePoint(screenPos);
        if (vm.FindAnnotationAt(pageX, pageY) is not TextMarkupAnnotation) return false;
        return vm.HandleBrowseClick((float)pageX, (float)pageY, isDoubleClick: true).Handled;
    }

    /// <summary>Page-space point a double-click's second click aims at: the first click's remembered
    /// point (the camera may have moved since — see <see cref="_firstClickPoint"/>), or a fresh
    /// hit-test when the page changed or the second click landed elsewhere.</summary>
    private (double PageX, double PageY) DoubleClickPagePoint(Point screenPos)
    {
        if (_firstClickPoint is { } first && ActiveViewport?.CurrentPage == first.Page
            && (screenPos - first.Screen).X is var fx && (screenPos - first.Screen).Y is var fy
            && fx * fx + fy * fy <= 100.0)   // the second click must be where the first was (≈10 px)
            return (first.X, first.Y);
        return ScreenToGesturePage(screenPos);
    }

    private bool IsClick(Point pos)
    {
        double dx = pos.X - _pressPos.X;
        double dy = pos.Y - _pressPos.Y;
        return dx * dx + dy * dy < ClickThresholdSq;
    }

    /// <summary>Double-click target: smoothly zoom into rail mode at the point under
    /// <paramref name="screenPos"/> of the detected block there (a centred frame for non-navigable figures/tables — the
    /// fallback in <c>SmoothlyFrameBlock</c>). The mouse-driven way to zoom onto a specific block,
    /// which has no keyboard equivalent. While the rail is already drawing, a double-click on a
    /// navigable block is swallowed without changing the zoom (the first click seated the rail).
    /// Returns false (so the normal click handler runs) when no block is there.</summary>
    private bool TryFrameBlockAt(Point screenPos)
    {
        if (ViewModel is not { } vm) return false;
        // Everything below must describe ONE view: the block lookup and Core's SmoothlyFrameBlock act
        // on the controller's focused viewport (Core has no per-viewport framing overload), and the
        // page point / rail check come from this pane's own. The press already focused this pane
        // (DocumentView.OnViewportPressedForFocus, a tunnel handler), so they normally agree; if focus
        // moved between press and release, do nothing (true: consumed) rather than frame or seat a
        // block of another view — falling through to HandleClick would act on that view too.
        var vp = vm.Controller.FocusedViewport;
        if (vp is null) return false;
        if (!ReferenceEquals(ActiveViewport, vp)) return true;
        // Release-time hit-test for the SAME press/release gesture ScreenToPage pinned at press —
        // stay on that page rather than re-resolving (and potentially re-anchoring) at release.
        var (pageX, pageY) = DoubleClickPagePoint(screenPos);
        // Prefer a text block over a figure/table whose box overlaps it: in rail mode the first click
        // seated the rail on that text, and framing the figure instead would zoom (see below).
        if (vm.FindBlockAt(pageX, pageY, preferNavigable: true) is not { } hit) return false;
        var (index, block) = hit;
        // Already reading on the rail (at any zoom, incl. a "start rail here" below the threshold):
        // a double-click on text must not change the magnification. The first click has already
        // seated the rail on the clicked block/line (Core's HandleClick), so nothing more is needed —
        // swallow the second click rather than let it fall through to HandleClick, whose fresh
        // hit-test would land elsewhere now the camera has snapped. A figure/table (which the rail
        // can't seat) still gets the centred fit-to-block framing below.
        if (vp.Rail.VisualsVisible && vm.IsNavigableBlock(block))
            return true;
        // A gentler ease than the native 180ms zoom — a double-click is a deliberate framing
        // gesture, so it reads as intentional rather than a snap.
        // The clicked line, and on a line wider than the window the clicked x stays in view rather than
        // the landing snapping back to the line start.
        return vm.SmoothlyFrameBlock(index, durationMs: FrameZoomDurationMs,
            line: RailReader.Core.Services.RailNav.FindNearestLine(block, pageY), focusPageX: pageX);
    }

    /// <summary>Resolves a screen point to page-local coordinates for an actual interaction dispatch
    /// (click, drag, freeze placement, context menu, block framing) — NOT for passive hover, which
    /// uses <see cref="ResolveHoverPoint"/> instead so mere mouse movement never re-anchors. In
    /// continuous mode the point may resolve to a neighbouring page (<c>Viewport.ResolvePoint</c>);
    /// when it does, this re-anchors the focused viewport there first (Core's
    /// <see cref="DocumentController.AnchorToPage"/>) so the annotation/browse/freeze/click handlers
    /// that follow — all page-local by construction — act on the right page, and remembers the
    /// resolved page as <see cref="_gesturePage"/> for any move/release events of the SAME gesture
    /// (see <see cref="ScreenToGesturePage"/>) to reuse. Safe to call from every gesture-START dispatch
    /// site: by the time any of them runs, a prior PointerPressed tunnel
    /// (<c>DocumentView.OnViewportPressedForFocus</c>) has already focused this pane, so
    /// <c>Controller.FocusedViewport</c> is this panel's own viewport.</summary>
    private (double PageX, double PageY) ScreenToPage(Point screenPos)
    {
        if (ActiveViewport is { } vp)
        {
            var (page, pageX, pageY) = vp.ResolvePoint(screenPos.X, screenPos.Y);
            if (page != vp.CurrentPage)
            {
                ViewModel?.Controller.AnchorToPage(page);
                // AnchorToPage silently no-ops on a render failure (mirrors GoToPage's own contract —
                // the same guard Core's own HandleClick/ActivateRailAt apply internally). When the
                // anchor didn't actually move, resolve against the page that IS current instead of
                // trusting `page`'s now-mismatched coordinates.
                if (vp.CurrentPage != page)
                {
                    _gesturePage = vp.CurrentPage;
                    return ScreenToPageOnPage(screenPos, vp, vp.CurrentPage);
                }
            }
            _gesturePage = page;
            return (pageX, pageY);
        }
        if (ActiveCamera is not { } cam)
            return (screenPos.X, screenPos.Y);
        double legacyX = (screenPos.X - cam.OffsetX) / cam.Zoom;
        double legacyY = (screenPos.Y - cam.OffsetY) / cam.Zoom;
        return (legacyX, legacyY);
    }

    /// <summary>Where a drop landed, on the page it landed on (made the current one). No gesture follows.</summary>
    internal (double PageX, double PageY) PagePointForDrop(Point screenPos)
    {
        var point = ScreenToPage(screenPos);
        _gesturePage = null;
        return point;
    }

    /// <summary>Resolves a screen point against the page the CURRENT gesture is pinned to
    /// (<see cref="_gesturePage"/>, set by <see cref="ScreenToPage"/> at press time) — never
    /// re-anchors mid-gesture. Per the continuous-scroll host contract: "a drag that crosses a page
    /// boundary stays on its start page" — a highlight/freehand stroke or a browse drag must resolve
    /// every one of its points in the SAME page's coordinate frame it started in, even if the pointer
    /// strays over a neighbouring page. Falls back to <see cref="ScreenToPage"/> (defensive — every
    /// real move/release call site is preceded by a press that sets <see cref="_gesturePage"/>).</summary>
    private (double PageX, double PageY) ScreenToGesturePage(Point screenPos)
    {
        if (ActiveViewport is { } vp && _gesturePage is { } page)
            return ScreenToPageOnPage(screenPos, vp, page);
        return ScreenToPage(screenPos);
    }

    private static (double PageX, double PageY) ScreenToPageOnPage(Point screenPos, CoreViewport vp, int page)
    {
        var (offsetX, offsetY) = vp.PageOffset(page);
        double zoom = vp.Camera.Zoom;
        return ((screenPos.X - offsetX) / zoom, (screenPos.Y - offsetY) / zoom);
    }

    /// <summary>Resolves a screen point to page-local coordinates for a passive hover check (link
    /// cursor) — never anchors. In continuous mode a point over a neighbouring page reports "no page"
    /// (the caller should treat it as no link there); the link cursor catches up once the reader
    /// scrolls that page into anchor position, matching the "scrolling drives the anchor, not hover"
    /// rule the click/drag paths follow.</summary>
    private (double PageX, double PageY)? ResolveHoverPoint(Point screenPos)
    {
        if (ActiveViewport is { } vp)
        {
            var (page, pageX, pageY) = vp.ResolvePoint(screenPos.X, screenPos.Y);
            return page == vp.CurrentPage ? (pageX, pageY) : null;
        }
        if (ActiveCamera is not { } cam) return (screenPos.X, screenPos.Y);
        return ((screenPos.X - cam.OffsetX) / cam.Zoom, (screenPos.Y - cam.OffsetY) / cam.Zoom);
    }

    /// <summary>Hit-test the always-on portal markers (screen-space, fixed pixel radius). Returns true if
    /// a marker was clicked and acted on, so the normal click handler is skipped.</summary>
    private bool TryHandlePortalMarkerClick(Point screenPos, bool popOut)
    {
        if (ViewModel is not { } vm || vm.ActiveTab is null || ActiveCamera is not { } cam) return false;
        var markers = vm.BuildPortalMarkers(OwnerView?.SurfaceViewport);

        PortalMarker? hit = null;
        if (markers.Count > 0)
        {
            double zoom = cam.Zoom, ox = cam.OffsetX, oy = cam.OffsetY;
            const double maxSq = PortalMarkerGeometry.HitRadius * PortalMarkerGeometry.HitRadius;
            double bestSq = maxSq;
            foreach (var m in markers)
            {
                if (m.Portals.Count == 0) continue;   // defensive: a marker with no backing portal is inert
                var (cx, cy) = PortalMarkerGeometry.ScreenCentre(
                    m.Kind == PortalMarkerKind.Source, m.PageX, m.PageY, zoom, ox, oy);
                double dx = screenPos.X - cx, dy = screenPos.Y - cy;
                double dsq = dx * dx + dy * dy;
                if (dsq <= bestSq) { bestSq = dsq; hit = m; }
            }
        }

        // The second click of a double-click can land after the first click's own action shifted the
        // viewport layout (a single click on an already-pinned source marker reveals the docked
        // Portals pane), so a fresh hit-test at the new position can miss the marker the gesture is
        // actually aimed at. Falling back to what THIS gesture's first click hit keeps the pop-out
        // working instead of silently degrading to a normal click/frame-zoom. Restricted to Source
        // markers: popOut only changes InvokePortal's behaviour for that kind, and a Target marker's
        // first click already navigates (GoToPortalSource) — reusing a stale Target hit here would
        // silently re-navigate mid-animation on the second click instead of leaving it to a fresh hit.
        if (hit is null && popOut && _lastPortalMarkerHit is { Kind: PortalMarkerKind.Source })
            hit = _lastPortalMarkerHit;
        if (hit is null)
        {
            _lastPortalMarkerHit = null;
            return false;
        }

        _lastPortalMarkerHit = hit;
        ActOnPortalMarker(vm, hit, popOut);
        return true;
    }

    /// <summary>Single portal → act directly (show target / go to source); several → a chooser flyout.
    /// <paramref name="popOut"/> (double-click) shows a source pin's target in the detached window.</summary>
    private void ActOnPortalMarker(MainWindowViewModel vm, PortalMarker marker, bool popOut)
    {
        if (marker.Portals.Count == 1)
        {
            InvokePortal(vm, marker.Kind, marker.Portals[0], popOut);
            return;
        }

        var menu = ScaledContextMenu(vm);
        foreach (var portal in marker.Portals)
        {
            string header = marker.Kind == PortalMarkerKind.Source
                ? portal.Label   // pick which target to show
                : $"{portal.Label}  —  from p.{portal.Source.Page + 1}"
                  + (portal.Source.Line >= 0 ? $", line {portal.Source.Line + 1}" : "");
            var item = new MenuItem { Header = header };
            var captured = portal;
            item.Click += (_, _) => InvokePortal(vm, marker.Kind, captured, popOut);
            menu.Items.Add(item);
        }
        menu.Open(this);
    }

    private static void InvokePortal(MainWindowViewModel vm, PortalMarkerKind kind, Portal portal, bool popOut)
    {
        if (kind == PortalMarkerKind.Source)
        {
            // A double-click arrives as two click pairs, so the first release has already pinned the
            // target (and opened the pane); the second release only needs to detach. Pop out before
            // any pin so a fresh pin doesn't flip the pane open first, and skip the re-pin (and its
            // expensive crop render) when this portal is already the one shown.
            if (popOut) vm.PopOutPortal();
            if (vm.DisplayedPortalId != portal.Id)
                vm.ShowPortalTarget(portal);
            else if (!popOut)
                // Already pinned (e.g. an auto pin, whose Id always equals the displayed id): a single
                // click still surfaces the docked pane so the gesture isn't a silent no-op.
                vm.RevealPortalPane();
        }
        else
        {
            vm.GoToPortalSource(portal);
        }
    }

    // --- Link peek popup (LinkClickAction.Peek) ---

    private Popup? _linkPeekPopup;

    /// <summary>Show <paramref name="peek"/> in a light-dismiss popup at the pointer. The popup owns the
    /// preview bitmap; it closes on a click outside, Escape (MainWindow → <c>CloseLinkPeek</c>), its
    /// close button, Go, or a newer peek, and clears the VM's <c>OpenLinkPeek</c> when it does.</summary>
    private void ShowLinkPeek(LinkPeek peek)
    {
        _linkPeekPopup?.Close();
        if (ViewModel is not { } vm) return;

        double scaling = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1.0;
        var image = new Image
        {
            Source = peek.Image,
            Stretch = Stretch.Uniform,
            MaxWidth = Math.Min(peek.Image.PixelSize.Width / scaling, Bounds.Width * 0.8),
            MaxHeight = Math.Max(120, Bounds.Height * 0.5),
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left,
        };
        Avalonia.Automation.AutomationProperties.SetName(image, $"Preview of page {peek.Page + 1}");

        var go = new Button { Content = $"Go to page {peek.Page + 1}" };
        go.Click += (_, _) => vm.FollowPeekedLink();
        var close = new Button
        {
            Content = new RailReader2.Controls.Icon
            {
                Data = Application.Current?.TryGetResource("IconClose", null, out var g) == true ? g as Geometry : null,
            },
            Background = Brushes.Transparent,
            Padding = new Thickness(6),
        };
        ToolTip.SetTip(close, "Close (Escape)");
        Avalonia.Automation.AutomationProperties.SetName(close, "Close preview");
        close.Click += (_, _) => vm.CloseLinkPeek();

        var header = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(close, Avalonia.Controls.Dock.Right);
        DockPanel.SetDock(go, Avalonia.Controls.Dock.Right);
        header.Children.Add(close);
        header.Children.Add(go);
        header.Children.Add(new TextBlock
        {
            Text = $"Link to page {peek.Page + 1}",
            FontWeight = FontWeight.Bold,
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 12, 0),
        });

        var border = new Border
        {
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(8),
            Child = new StackPanel { Spacing = 6, Children = { header, image } },
        };
        // Escape reaches MainWindow only while it has focus; once a popup button does, close from here.
        border.KeyDown += (_, args) =>
        {
            if (args.Key != Key.Escape) return;
            vm.CloseLinkPeek();
            args.Handled = true;
        };
        border.Bind(Border.BackgroundProperty, border.GetResourceObservable("SystemControlBackgroundChromeMediumLowBrush"));
        border.Bind(Border.BorderBrushProperty, border.GetResourceObservable("SystemControlForegroundBaseMediumLowBrush"));

        var popup = new Popup
        {
            PlacementTarget = this,
            Placement = Avalonia.Controls.PlacementMode.Pointer,
            IsLightDismissEnabled = true,
            // The dismissing click goes on to the page, so the second click of a double-click still
            // reaches it (block framing, markup comments) rather than only closing the preview.
            OverlayDismissEventPassThrough = true,
            Child = border,
        };
        // The pane may be torn down (closed, torn off, rebuilt) with the preview open.
        void OnDetached(object? sender, VisualTreeAttachmentEventArgs args) => popup.Close();
        DetachedFromVisualTree += OnDetached;

        void OnVmChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
        {
            if (args.PropertyName == nameof(MainWindowViewModel.OpenLinkPeek) && !ReferenceEquals(vm.OpenLinkPeek, peek))
                popup.Close();
        }
        vm.PropertyChanged += OnVmChanged;
        popup.Closed += (_, _) =>
        {
            vm.PropertyChanged -= OnVmChanged;
            DetachedFromVisualTree -= OnDetached;
            if (ReferenceEquals(vm.OpenLinkPeek, peek)) vm.CloseLinkPeek();
            Children.Remove(popup);
            if (ReferenceEquals(_linkPeekPopup, popup)) _linkPeekPopup = null;
            // Off-screen now; dispose after this frame so nothing is still drawing it.
            Avalonia.Threading.Dispatcher.UIThread.Post(peek.Image.Dispose, Avalonia.Threading.DispatcherPriority.Background);
        };

        _linkPeekPopup = popup;
        Children.Add(popup); // logical parent, so the popup inherits the theme and resources
        popup.Open();
    }
}
