using RailReader.Core;
using RailReader.Core.Models;
using RailReader2.Services;

namespace RailReader2.ViewModels;

// View rotation (Core 0.47.0): quarter-turn rotation for sideways scans/tables,
// rotate-to-read for sideways blocks, per-document persistence, annotation lockout.
public sealed partial class MainWindowViewModel
{
    /// <summary>True while the focused document's view is rotated. Annotation authoring is refused by
    /// Core while rotated (stored geometry is the rotation-0 frame), and the shell additionally hides
    /// annotation display + disables the tools — see <see cref="SetAnnotationTool"/> and
    /// <see cref="Views.DocumentView"/>'s annotation state build.</summary>
    public bool IsViewRotated => (_controller.FocusedViewport?.Owner.ViewRotation ?? 0) != 0;

    /// <summary>The focused document's view rotation in clockwise degrees (0/90/180/270), for display.</summary>
    public int ViewRotationDegrees => (_controller.FocusedViewport?.Owner.ViewRotation ?? 0) * 90;

    public void RotateViewClockwise()
    {
        if (_controller.FocusedViewport?.Owner is { } doc)
            SetViewRotation(doc.ViewRotation + 1);
    }

    public void RotateViewCounterClockwise()
    {
        if (_controller.FocusedViewport?.Owner is { } doc)
            SetViewRotation(doc.ViewRotation - 1);
    }

    public void ResetViewRotation() => SetViewRotation(0);

    /// <summary>
    /// Rotate-to-read: when the current rail block is sideways
    /// (<see cref="RailReader.Core.DocumentController.CurrentBlockUprightTurns"/>), rotates the whole
    /// view so it reads upright — analysis re-runs in the new frame, giving the block real per-line
    /// detection. Pressing again once the block is upright (or with no sideways block) resets a
    /// rotated view back to 0, so the key toggles in and out.
    /// </summary>
    public void RotateToReadBlock()
    {
        if (_controller.FocusedViewport?.Owner is not { } doc) return;

        if (_controller.CurrentBlockUprightTurns != 0)
        {
            PrepareForRotation();
            if (_controller.RotateViewToReadBlock())
                OnViewRotationApplied(doc, "Rotated to read — press U to reset");
        }
        else if (doc.ViewRotation != 0)
        {
            SetViewRotation(0);
        }
        else
        {
            ShowStatusToast("No sideways block at the reading position");
        }
    }

    /// <summary>Sets the focused document's view rotation (absolute clockwise quarter-turns; Core
    /// normalises). Central chokepoint: exits annotation mode / freeze first, persists, invalidates.</summary>
    public void SetViewRotation(int quarterTurns)
    {
        if (_controller.FocusedViewport?.Owner is not { } doc) return;
        if (ViewRotationMath.Normalize(quarterTurns) == doc.ViewRotation) return;

        PrepareForRotation();
        _controller.SetViewRotation(quarterTurns);
        OnViewRotationApplied(doc,
            doc.ViewRotation == 0 ? "Rotation reset" : $"View rotated {doc.ViewRotation * 90}°");
    }

    /// <summary>Rotation invalidates every displayed frame the current gestures assume: leave
    /// annotation mode (authoring is refused while rotated, and display geometry is the old frame)
    /// and release any freeze (its crops + split are old-frame screen geometry).</summary>
    private void PrepareForRotation()
    {
        if (IsAnnotationMode) IsAnnotationMode = false;
        SelectedAnnotation = null;
        OnPropertyChanged(nameof(SelectedAnnotation));
        if (IsFrozen) Unfreeze();
    }

    private void OnViewRotationApplied(DocumentModel doc, string toast)
    {
        ViewRotationStore.Save(doc.FilePath, doc.ViewRotation);
        NotifyViewRotationChanged();
        ShowStatusToast(toast);
        OnPropertyChanged(nameof(ActiveTab));
        InvalidateAll();
        RequestAnimationFrame();
    }

    internal void NotifyViewRotationChanged()
    {
        OnPropertyChanged(nameof(IsViewRotated));
        OnPropertyChanged(nameof(ViewRotationDegrees));
    }

    // --- "Sideways text" rotate-to-read affordance ---

    private (int Page, int Block)? _lastSidewaysHint;

    /// <summary>Called from the reading-context convergence point: when rail reading lands on a block
    /// that Core says is sideways, surface the rotate-to-read affordance once per block (a toast; the
    /// status bar separately shows a persistent badge while actually rotated).</summary>
    private void MaybeHintSidewaysBlock()
    {
        // Only while actually rail-reading: CurrentBlockUprightTurns reads the seated analysis'
        // current block even when rail is idle, and the hint is about the reading position.
        if (_controller.FocusedViewport is not { } vp || !vp.Rail.Active
            || _controller.CurrentBlockUprightTurns == 0)
        {
            _lastSidewaysHint = null;
            return;
        }
        var key = (vp.CurrentPage, vp.Rail.CurrentBlock);
        if (_lastSidewaysHint == key) return;
        _lastSidewaysHint = key;
        ShowStatusToast("Sideways text — press U to rotate to read");
    }

    // --- Page-level sideways cue (#324, Core 0.101.0) ---

    /// <summary>Pages already offered a rotation this session, per document, so the cue shows once
    /// per page and never comes back after the reader dismissed or undid it.</summary>
    private readonly HashSet<(DocumentModel Doc, int Page)> _sidewaysPagesHinted = [];

    /// <summary>
    /// Offers to rotate the view when the layout model reads the focused view's page as turned on its
    /// side, without waiting for rail to reach a sideways block. Only PP-DocLayoutV4 predicts page
    /// geometry (<see cref="PageAnalysis.Geometry"/>); it is measured in the analysed — already
    /// view-rotated — frame, so its quarter turns are the turns still needed, and a view rotated to
    /// match reads 0 after the re-analysis. Shown only when the page's blocks agree (Core seeds them
    /// from the geometry unless the page's own glyphs read another way), so a born-digital page whose
    /// text layer is upright is never offered a turn. Called wherever the current page or its analysis
    /// changes; cheap when nothing changed (a dictionary lookup and a set check).
    /// </summary>
    private void MaybeHintSidewaysPage()
    {
        if (_controller.FocusedViewport is not { } vp || vp.Rail.Active) return; // rail has its own block cue
        var doc = vp.Owner;
        var key = (doc, vp.CurrentPage);
        if (_sidewaysPagesHinted.Contains(key)) return;
        if (!doc.TryGetAnalysis(vp.CurrentPage, vp.AnalysisParams, out var analysis)) return;
        if (SidewaysPageTurns(analysis) is not { } turns) return;
        // Never replace a toast that asks the reader something; the cue comes back on the next drain.
        if (StatusToastButtons.Count > 0) return;

        _sidewaysPagesHinted.Add(key);
        _logger.Info($"[Rotation] Page {vp.CurrentPage + 1} reads as turned (layout model geometry) — offering to rotate the view {turns * 90}° clockwise.");
        string direction = turns switch { 1 => "90° clockwise", 3 => "90° counter-clockwise", _ => "180°" };
        ShowStatusToast("This page looks turned on its side —",
            [new ToastButton($"rotate the view {direction}", () =>
            {
                // The reader may have moved on before clicking: rotate the document the cue was for.
                if (_controller.FocusedViewport?.Owner == doc) SetViewRotation(doc.ViewRotation + turns);
            })],
            ToastDurationMs * 2);
    }

    /// <summary>The clockwise quarter turns that would read <paramref name="analysis"/>'s page upright,
    /// or null when the model isn't confident, the page is upright, or most of its blocks don't agree.</summary>
    internal static int? SidewaysPageTurns(PageAnalysis analysis)
    {
        if (analysis.Geometry?.ConfidentQuarterTurns() is not { } turns || turns == 0) return null;
        int agree = 0;
        foreach (var b in analysis.Blocks)
            if (b.UprightTurns == turns) agree++;
        return agree * 2 > analysis.Blocks.Count ? turns : null;
    }

    /// <summary>Forgets a closed document's cues (its model is not reused).</summary>
    private void ForgetSidewaysHints(DocumentModel doc) => _sidewaysPagesHinted.RemoveWhere(k => k.Doc == doc);
}
