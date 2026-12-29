using Avalonia.Platform.Storage;
using CommunityToolkit.Mvvm.Input;
using RailReader.Core;
using RailReader.Core.Models;
using RailReader.Core.Services;
using RailReader.Renderer.Skia;
using RailReader2.Services;
using RailReader2.Views;

namespace RailReader2.ViewModels;

// Annotations: mode, tools, markup, pointer handlers, browse mode, undo/redo, review state, export/import
public sealed partial class MainWindowViewModel
{
    // Tabs with an annotated-PDF export running on a background thread (see ExportAnnotated);
    // CloseTab refuses to dispose a model (and its PDF) out from under one.
    private readonly HashSet<TabViewModel> _exportingTabs = [];

    public void ToggleAnnotationMode()
    {
        // Core refuses annotation authoring while the view is rotated (stored geometry is the
        // rotation-0 frame — Core 0.47.0), and the shell hides annotation display too. Refuse the
        // mode up front with an explanation instead of offering tools that can't work.
        if (!IsAnnotationMode && IsViewRotated)
        {
            ShowNotice("Annotations are unavailable while the view is rotated");
            return;
        }
        IsAnnotationMode = !IsAnnotationMode;
    }

    public void SetAnnotationTool(AnnotationTool tool)
    {
        // As in ToggleAnnotationMode: no annotation tools while the view is rotated.
        if (tool is not AnnotationTool.None and not AnnotationTool.TextSelect && IsViewRotated)
        {
            ShowNotice("Annotations are unavailable while the view is rotated");
            return;
        }

        // Any tool other than Browse displaces the reading guide (it is a pointer mode too).
        if (tool != AnnotationTool.None && IsReadingGuideMode) IsReadingGuideMode = false;

        // Picking a real annotation tool implies annotation mode; Browse/TextSelect do not.
        if (tool is not AnnotationTool.None and not AnnotationTool.TextSelect)
            IsAnnotationMode = true;

        _controller.Annotations.SetAnnotationTool(tool);

        if (tool != AnnotationTool.TextSelect)
        {
            OnPropertyChanged(nameof(SelectedText));
            OnPropertyChanged(nameof(TextSelectionRects));
            InvalidateAnnotations();
        }

        OnPropertyChanged(nameof(IsAnnotating));
        OnPropertyChanged(nameof(ActiveTool));
    }

    /// <summary>Sets a comment's review state (Accepted/Rejected/etc.) as an undoable
    /// edit. Core writes /State to the PDF on save; the undo action is railreader2-side.</summary>
    public void SetReviewState(Annotation ann, ReviewState newState)
    {
        if (_controller.FocusedViewport?.Owner is not { } doc) return;
        if (ann.State == newState) return;

        var action = new ChangeReviewStateAction(ann, ann.State, newState);
        ann.State = newState;
        ann.ModifiedUtc = DateTimeOffset.UtcNow;
        doc.PushUndoAction(action);

        OnPropertyChanged(nameof(SelectedAnnotation));
        NotifyAnnotationsMutated();
        InvalidateAnnotations();
    }

    /// <summary>Display names for <see cref="AnnotationInteractionHandler.AnnotationColors"/>, same order.</summary>
    public static readonly string[] AnnotationColourNames = ["Yellow", "Green", "Red", "Blue", "Black"];

    /// <summary>False for a pasted image, whose <see cref="Annotation.Color"/> is never shown.</summary>
    public static bool HasColour(Annotation ann) => ann is not ImageAnnotation;

    /// <summary>Recolours the selected annotation to a palette entry as one undo step — the colour
    /// picker for an annotation that already exists (the toolbar's flyout only sets the colour the
    /// NEXT stroke is drawn with). Opacity is kept, so a highlight stays translucent.</summary>
    public void RecolorSelectedAnnotation(int paletteIndex)
    {
        if (IsViewRotated)
        {
            ShowNotice("Annotations are unavailable while the view is rotated");
            return;
        }
        var palette = AnnotationInteractionHandler.AnnotationColors;
        if (paletteIndex < 0 || paletteIndex >= palette.Length) return;
        if (SelectedAnnotation is not { } ann || !IsOnFocusedPage(ann))
        {
            ShowNotice("Select an annotation on this page first — click a highlight or note in browse mode");
            return;
        }
        if (!HasColour(ann))
        {
            ShowNotice("An image has no colour to change");
            return;
        }
        if (_controller.FocusedViewport?.Owner is not { } doc) return;
        if (string.Equals(ann.Color, palette[paletteIndex], StringComparison.OrdinalIgnoreCase)) return;

        var action = new ChangeColorAction(ann, ann.Color, ann.ColorComponents, palette[paletteIndex]);
        action.Redo(doc.Annotations);
        ann.ModifiedUtc = DateTimeOffset.UtcNow;
        doc.PushUndoAction(action);

        OnPropertyChanged(nameof(SelectedAnnotation));
        NotifyAnnotationsMutated();
        InvalidateAnnotations();
    }

    /// <summary>Navigate to a comment: jump to its page, select it, and recenter on it.</summary>
    public void NavigateToAnnotation(int page, Annotation ann)
    {
        if (IsScanAllActive) return;
        GoToPage(page);
        SelectedAnnotation = ann;
        ScrollToAnnotation(ann);
        OnPropertyChanged(nameof(SelectedAnnotation));
        InvalidateAnnotations();
    }

    /// <summary>Center the view on an annotation. In rail mode the rail owns the camera,
    /// so drive the rail to the block and snap horizontally (mirrors search navigation);
    /// otherwise recenter the camera directly.</summary>
    public void ScrollToAnnotation(Annotation ann)
    {
        if (_controller.FocusedViewport?.Owner is not { } doc) return;
        if (AnnotationGeometry.GetAnnotationBounds(ann) is not { } b) return;

        var (ww, wh) = FocusedViewportSize();
        double centerX = (b.Left + b.Right) / 2.0;
        double centerY = (b.Top + b.Bottom) / 2.0;

        if (doc.Rail.Active && doc.Rail.HasAnalysis)
        {
            doc.Rail.FindBlockNearPoint(centerX, centerY);
            doc.Rail.StartSnapToPoint(doc.Camera.OffsetX, doc.Camera.OffsetY, doc.Camera.Zoom, ww, wh, centerX);
            RequestAnimationFrame();
        }
        else
        {
            doc.Camera.OffsetX = ww / 2.0 - centerX * doc.Camera.Zoom;
            doc.Camera.OffsetY = wh / 2.0 - centerY * doc.Camera.Zoom;
            doc.ClampCamera(ww, wh);
        }
        InvalidateCameraAndTab();
    }

    public void CancelAnnotationTool()
    {
        _controller.Annotations.CancelAnnotationTool();
        OnPropertyChanged(nameof(SelectedText));
        OnPropertyChanged(nameof(IsAnnotating));
        OnPropertyChanged(nameof(ActiveTool));
        InvalidateAnnotations();
    }

    public void HandleAnnotationPointerDown(double pageX, double pageY)
    {
        // Belt-and-braces: annotation mode can't be entered while rotated, and rotating exits it,
        // but Core would also refuse the resulting AddAnnotation — don't start a doomed gesture.
        if (IsViewRotated) return;

        // The drag-over-text markup tools (Highlight/Underline/StrikeOut/Squiggly) hit-test against
        // the page's extracted characters and are a silent no-op when there are none (a scanned page
        // with OCR off or in Lines-only mode) — Core has no text to anchor to, so it never builds a
        // preview annotation and the drag produces nothing, with no error. Catch it here so the user
        // gets an explanation instead of a tool that looks broken; Pen/Rectangle/TextNote/FreeText/
        // Eraser don't need a text layer and are unaffected.
        if (_controller.FocusedViewport is { } vp &&
            AnnotationInteractionHandler.IsTextMarkupTool(ActiveTool) &&
            vp.Owner.GetOrExtractText(vp.CurrentPage).CharBoxes.Count == 0)
        {
            ShowNotice(
                "There is no selectable text on this page. Use the pen or rectangle, or add a text layer.", NoticeKind.Info,
                new ToastButton("Add a text layer…", () => FireAndForget(AddTextLayer(), nameof(AddTextLayer))));
            return;
        }

        var (needsDialog, isEdit, existingNote, px, py) = _controller.Annotations.HandleAnnotationPointerDown(_controller.FocusedViewport, pageX, pageY);

        if (needsDialog)
        {
            if (isEdit && existingNote is not null)
                FireAndForget(EditAnnotationComment(existingNote), nameof(EditAnnotationComment));
            else
                FireAndForget(CreateTextNote(px, py), nameof(CreateTextNote));
        }
        else
        {
            OnPropertyChanged(nameof(SelectedText));
            InvalidateAnnotations();
        }
    }

    public void HandleAnnotationPointerMove(double pageX, double pageY, bool shiftHeld = false)
    {
        if (_controller.Annotations.HandleAnnotationPointerMove(_controller.FocusedViewport, pageX, pageY, shiftHeld))
        {
            OnPropertyChanged(nameof(SelectedText));
            InvalidateAnnotations();
        }
    }

    public void HandleAnnotationPointerUp(double pageX, double pageY)
    {
        _controller.Annotations.AutoMergeTextMarkup = CanAutoMergePreview();
        if (_controller.Annotations.HandleAnnotationPointerUp(_controller.FocusedViewport, pageX, pageY))
        {
            InvalidateAnnotations();
            NotifyAnnotationsMutated();
        }

        // FreeText tool: Core finalised a box and is waiting for the UI to supply its text.
        if (_controller.Annotations.PendingFreeText is not null)
            FireAndForget(CompletePendingFreeText(), nameof(CompletePendingFreeText));
    }

    private async Task CompletePendingFreeText()
    {
        if (DialogOwner is not { } owner) { _controller.Annotations.CancelPendingFreeText(); return; }

        var dialog = new TextNoteDialog { FontSize = CurrentFontSize };
        var result = await dialog.ShowDialog<string?>(owner);
        if (string.IsNullOrEmpty(result))
        {
            _controller.Annotations.CancelPendingFreeText();
        }
        else
        {
            _controller.Annotations.CommitPendingFreeText(_controller.FocusedViewport, result);
            NotifyAnnotationsMutated();
        }
        InvalidateAnnotations();
    }

    private async Task CreateTextNote(float pageX, float pageY)
    {
        if (DialogOwner is not { } owner) return;
        var dialog = new TextNoteDialog { FontSize = CurrentFontSize };
        var result = await dialog.ShowDialog<string?>(owner);
        if (string.IsNullOrEmpty(result)) return;

        _controller.Annotations.CompleteTextNote(_controller.FocusedViewport, pageX, pageY, result);
        InvalidateAnnotations();
        NotifyAnnotationsMutated();
    }

    /// <summary>Edit the text of a sticky note, or the comment attached to any other annotation
    /// (a highlight's comment is what this feature is for; rectangles and pen strokes take one too).
    /// Same dialog as a new note; Cancel leaves the annotation untouched, an emptied box clears the
    /// comment. One undo step in Core (<c>EditContentsAction</c>).</summary>
    private async Task EditAnnotationComment(Annotation ann)
    {
        if (DialogOwner is not { } owner) return;
        var dialog = new TextNoteDialog(ann.EffectiveContents ?? "")
        {
            FontSize = CurrentFontSize,
            Title = CommentDialogTitle(ann),
        };
        var result = await dialog.ShowDialog<string?>(owner);
        if (result is null) return;

        _controller.Annotations.CompleteCommentEdit(_controller.FocusedViewport, ann, result);
        InvalidateAnnotations();
        NotifyAnnotationsMutated();
    }

    private static string CommentDialogTitle(Annotation ann) => ann switch
    {
        TextNoteAnnotation => "Text Note",
        FreeTextAnnotation => "Text Box",
        ImageAnnotation => "Comment on image",
        TextMarkupAnnotation m => $"Comment on {MarkupNoun(m)}",
        _ => "Comment",
    };

    /// <summary>What the UI calls a text-markup annotation of this kind, lower case.</summary>
    public static string MarkupNoun(TextMarkupAnnotation m) => m switch
    {
        UnderlineAnnotation => "underline",
        StrikeOutAnnotation => "strikethrough",
        SquigglyAnnotation => "squiggle",
        _ => "highlight",
    };

    /// <summary>True when the annotation's comment can be edited from the menus: everything but a
    /// text box, whose body is its visible text and has no edit path yet.</summary>
    public static bool CanEditComment(Annotation ann) => ann is not FreeTextAnnotation;

    /// <summary>Menu/double-click entry: edit the selected annotation's note or comment.</summary>
    public void EditSelectedAnnotationComment()
    {
        if (IsViewRotated)
        {
            ShowNotice("Annotations are unavailable while the view is rotated");
            return;
        }
        if (SelectedAnnotation is not { } ann)
        {
            ShowNotice("Select an annotation first — click a highlight or note in browse mode");
            return;
        }
        // The handler's selection is shared across pages, tabs and documents and isn't cleared on
        // a page change, so it can point at an annotation that isn't on the focused view's page.
        // Editing it through this view would push the undo step onto (and dirty) the wrong
        // document, so the edit is never saved where it belongs.
        if (!IsOnFocusedPage(ann))
        {
            ShowNotice("Select an annotation on this page first — click a highlight or note in browse mode");
            return;
        }
        if (!CanEditComment(ann))
        {
            ShowNotice("Text boxes can't take a comment");
            return;
        }
        FireAndForget(EditAnnotationComment(ann), nameof(EditAnnotationComment));
    }

    // --- Browse-mode annotation interaction ---

    /// <summary>
    /// Handle browse-mode pointer down. Returns true if an annotation was hit
    /// (caller should not start camera pan).
    /// </summary>
    public bool HandleBrowsePointerDown(float pageX, float pageY)
    {
        // Annotations are hidden while the view is rotated (their stored geometry is the rotation-0
        // frame) — don't let clicks select/move what isn't drawn.
        if (IsViewRotated) return false;
        bool hit = _controller.Annotations.HandleBrowsePointerDown(_controller.FocusedViewport, pageX, pageY);
        OnPropertyChanged(nameof(SelectedAnnotation));
        InvalidateAnnotations();
        return hit;
    }

    public bool HandleBrowsePointerMove(float pageX, float pageY)
    {
        if (_controller.Annotations.HandleBrowsePointerMove(pageX, pageY))
        {
            InvalidateAnnotations();
            return true;
        }
        return false;
    }

    public bool HandleBrowsePointerUp(float pageX, float pageY)
    {
        if (_controller.Annotations.HandleBrowsePointerUp(_controller.FocusedViewport, pageX, pageY))
        {
            InvalidateAnnotations();
            return true;
        }
        return false;
    }

    /// <summary>Browse-mode click on an annotation: a note toggles open/closed (double-click edits
    /// it); a double-click on text markup selects it and opens its comment (Core 0.64.0). The
    /// returned <c>Edit</c> is the annotation whose dialog was opened, if any.</summary>
    public (bool Handled, Annotation? Edit) HandleBrowseClick(float pageX, float pageY, bool isDoubleClick = false)
    {
        if (IsViewRotated) return (false, null); // annotations are hidden while rotated
        var result = _controller.Annotations.HandleBrowseClick(_controller.FocusedViewport, pageX, pageY, isDoubleClick);
        if (result.Handled)
        {
            OnPropertyChanged(nameof(SelectedAnnotation));
            InvalidateAnnotations();
        }
        if (result.Edit is not null)
            FireAndForget(EditAnnotationComment(result.Edit), nameof(EditAnnotationComment));
        return result;
    }

    public void CopySelectedText()
    {
        _controller.Annotations.CopySelectedText();
    }

    public void DeleteSelectedAnnotation()
    {
        // Core removes a comment's replies with it; count them first so the toast can say so.
        int replies = 0;
        if (SelectedAnnotation is { } sel && _controller.FocusedViewport?.Owner is { } doc)
            replies = doc.GetThreads().FirstOrDefault(t => ReferenceEquals(t.Root, sel))?.Replies.Count ?? 0;

        if (_controller.Annotations.DeleteSelectedAnnotation(_controller.FocusedViewport))
        {
            OnPropertyChanged(nameof(SelectedAnnotation));
            InvalidateAnnotations();
            NotifyAnnotationsMutated();
            if (replies > 0)
                ShowNotice(replies == 1
                    ? "Deleted the comment and its reply — Ctrl+Z to undo"
                    : $"Deleted the comment and its {replies} replies — Ctrl+Z to undo");
        }
    }

    // --- Copy / cut / paste (Core 0.63.0) ---
    // Notes, text boxes, rectangles, pen strokes and images are copyable, within and across documents (the
    // clipboard lives in the shared AnnotationInteractionHandler). Text markup is not: it only means
    // something over the text it was made on, so "copying" one copies that text instead.

    public bool HasAnnotationClipboard => _controller.Annotations.HasAnnotationClipboard;

    /// <summary>The topmost annotation under a page point on the focused view's page, or null.
    /// Mirrors Core's browse hit-test priority: a movable annotation wins over an image, which is drawn
    /// beneath the rest, and that over text markup, whose union bounds can cover a note or box drawn
    /// earlier.</summary>
    public Annotation? FindAnnotationAt(double pageX, double pageY)
    {
        if (IsViewRotated || _controller.FocusedViewport is not { } vp) return null;
        if (AnnotationInteractionHandler.GetCurrentPageAnnotations(vp) is not { } list) return null;
        Annotation? image = null, markup = null;
        for (int i = list.Count - 1; i >= 0; i--)
        {
            if (!AnnotationGeometry.HitTest(list[i], (float)pageX, (float)pageY)) continue;
            if (list[i] is ImageAnnotation) image ??= list[i];
            else if (list[i] is TextMarkupAnnotation) markup ??= list[i];
            else return list[i];
        }
        return image ?? markup;
    }

    /// <summary>Select an annotation (e.g. the one under a right-click) so its chrome shows and the
    /// copy/cut/delete actions target it.</summary>
    public void SelectAnnotation(Annotation ann)
    {
        SelectedAnnotation = ann;
        OnPropertyChanged(nameof(SelectedAnnotation));
        InvalidateAnnotations();
    }

    /// <summary>Ctrl+C: selected text first, then the selected annotation.</summary>
    public void CopySelection()
    {
        if (SelectedText is not null)
            CopySelectedText();
        else if (SelectedAnnotation is not null)
            CopySelectedAnnotation();
    }

    public void CopySelectedAnnotation()
    {
        if (IsViewRotated || SelectedAnnotation is not { } ann) return;

        if (ann is TextMarkupAnnotation markup)
        {
            if (MarkupText(markup) is { } text)
            {
                CopyToClipboard?.Invoke(text);
                ShowStatusToast("Copied the highlighted text");
            }
            else
            {
                ShowNotice("No text under this highlight to copy");
            }
            return;
        }

        if (!_controller.Annotations.CopySelectedAnnotation(_controller.FocusedViewport))
        {
            ShowNotice("This annotation can't be copied");
            return;
        }
        // A note's or text box's body also goes to the system clipboard, so it can be pasted
        // into other apps; Ctrl+V inside railreader2 still pastes the annotation itself.
        if (ann is TextNoteAnnotation or FreeTextAnnotation && !string.IsNullOrWhiteSpace(ann.EffectiveContents))
            CopyToClipboard?.Invoke(ann.EffectiveContents);
        OnAnnotationCopied(ann);
        OnPropertyChanged(nameof(HasAnnotationClipboard));
        ShowStatusToast("Annotation copied — Ctrl+V to paste");
    }

    public void CutSelectedAnnotation()
    {
        if (IsViewRotated || SelectedAnnotation is not { } ann) return;
        if (ann is TextMarkupAnnotation)
        {
            ShowNotice("Highlights can't be cut — press Delete to remove one");
            return;
        }
        if (!_controller.Annotations.CutSelectedAnnotation(_controller.FocusedViewport))
        {
            ShowNotice("This annotation can't be cut");
            return;
        }
        OnAnnotationCopied(ann);
        OnPropertyChanged(nameof(HasAnnotationClipboard));
        OnPropertyChanged(nameof(SelectedAnnotation));
        InvalidateAnnotations();
        NotifyAnnotationsMutated();
    }

    /// <summary>Paste the copied annotation onto the focused view's current page — at its original
    /// position (nudged when pasting back onto the source page), or with its top-left at the given
    /// page point (context menu "Paste Here"). Reached through <see cref="PasteAsync"/>.</summary>
    private void PasteAnnotation(double? pageX = null, double? pageY = null)
    {
        if (!HasAnnotationClipboard || _controller.FocusedViewport is not { } vp) return;
        if (AnnotationInteractionHandler.IsPasteBlockedByRotation(vp))
        {
            ShowNotice("Annotations are unavailable while the view is rotated");
            return;
        }
        var pasted = _controller.Annotations.PasteAnnotation(vp, (float?)pageX, (float?)pageY);
        if (pasted is null)
        {
            ShowNotice("Couldn't paste the annotation here");
            return;
        }
        OnPropertyChanged(nameof(SelectedAnnotation));
        InvalidateAnnotations();
        NotifyAnnotationsMutated();
    }

    /// <summary>The text under a markup annotation on the focused view's page, line by line
    /// (same per-quad extraction as the Markdown export), or null when there is none.</summary>
    private string? MarkupText(TextMarkupAnnotation markup)
        => _controller.FocusedViewport is { } vp ? MarkupTextOn(vp.Owner, vp.CurrentPage, markup) : null;

    /// <summary>The text under a markup annotation on <paramref name="page"/> of <paramref name="doc"/>, or null.
    /// The text layer and the stored rects are both in the page's own (rotation-0) frame.</summary>
    internal static string? MarkupTextOn(DocumentModel doc, int page, TextMarkupAnnotation markup)
    {
        var pageText = doc.GetOrExtractText(page);
        var parts = new List<string>();
        foreach (var r in markup.Rects)
            if (pageText.ExtractTextInRect(r.X, r.Y, r.X + r.W, r.Y + r.H) is { Length: > 0 } t)
                parts.Add(t);
        return parts.Count > 0 ? string.Join(" ", parts) : null;
    }

    /// <summary>Comments pane ▸ Copy Notes for AI (roadmap M8): <paramref name="notes"/> as Markdown on the
    /// clipboard, with the text each highlight marks, for an AI chat when no MCP client is connected.
    /// The notes and the already-extracted page text (OCR included) are snapshotted here on the UI thread; pages
    /// not yet extracted are read on the thread pool (Core's text service takes the PDFium gate), so a long book
    /// with highlights on hundreds of pages doesn't freeze the window.</summary>
    public async void CopyNotesAsMarkdown(IReadOnlyList<(Annotation Note, int Page, bool IsReply, bool IsReviewer, string? Category)> notes)
    {
        if (ActiveTab is not { } tab) return;
        var doc = tab.State;
        string title = tab.Title;
        var rows = notes.Select(n => (
            n.Page, Kind: KindLabel(n.Note),
            Rects: n.Note is TextMarkupAnnotation m ? m.Rects.Select(r => (r.X, r.Y, r.W, r.H)).ToList() : null,
            Comment: string.IsNullOrWhiteSpace(n.Note.EffectiveContents) ? null : n.Note.EffectiveContents,
            n.Note.Author, n.IsReviewer, n.Category, n.IsReply,
            Date: (n.Note.ModifiedUtc ?? n.Note.CreatedUtc)?.UtcDateTime)).ToList();
        var text = new Dictionary<int, PageText>();
        var missing = new List<int>();
        foreach (int p in rows.Where(r => r.Rects is not null).Select(r => r.Page).Distinct())
        {
            if (doc.TextCache.TryGetValue(p, out var cached)) text[p] = cached;
            else missing.Add(p);
        }
        byte[] bytes = doc.Pdf.PdfBytes;
        string? password = doc.Pdf.Password;

        string markdown;
        try
        {
            markdown = await Task.Run(() =>
            {
                if (missing.Count > 0)
                {
                    var service = new RailReader.Renderer.Skia.SkiaPdfServiceFactory().CreatePdfTextService();
                    foreach (int p in missing)
                    {
                        try { text[p] = service.ExtractPageText(bytes, p, password); }
                        catch (Exception ex) { _logger.Warn($"[Copy Notes] page {p + 1}: {ex.Message}"); }
                    }
                }
                var export = rows.Select(r => new RailReader2.Library.NoteForExport(
                    r.Page, r.Kind,
                    r.Rects is { } rects && text.TryGetValue(r.Page, out var pt) ? TextUnder(pt, rects) : null,
                    r.Comment, r.Author, r.IsReviewer, r.Category, r.IsReply, r.Date)).ToList();
                return RailReader2.Library.NotesMarkdown.Build(title, export);
            });
        }
        catch (Exception ex)
        {
            _logger.Error("[Copy Notes] failed", ex);
            ShowNotice("Couldn't copy the notes — see the log for details", NoticeKind.Error);
            return;
        }
        CopyToClipboard?.Invoke(markdown);
        int threads = rows.Count(r => !r.IsReply);
        ShowStatusToast(threads == 1 ? "Copied 1 note as Markdown" : $"Copied {threads} notes as Markdown");

        static string? TextUnder(PageText pageText, IEnumerable<(float X, float Y, float W, float H)> rects)
        {
            var parts = new List<string>();
            foreach (var (x, y, w, h) in rects)
                if (pageText.ExtractTextInRect(x, y, x + w, y + h) is { Length: > 0 } t) parts.Add(t);
            return parts.Count > 0 ? string.Join(" ", parts) : null;
        }
    }

    internal static string KindLabel(Annotation a) => a switch
    {
        HighlightAnnotation => "Highlight",
        UnderlineAnnotation => "Underline",
        StrikeOutAnnotation => "Strike-out",
        SquigglyAnnotation => "Squiggly",
        TextNoteAnnotation => "Note",
        RectAnnotation => "Box",
        FreehandAnnotation => "Drawing",
        CaretAnnotation => "Caret",
        FreeTextAnnotation => "Text box",
        ImageAnnotation => "Image",
        _ => "Annotation",
    };

    // --- Merging overlapping text markup (Core 0.64.0) ---
    // Two highlights of the same kind and colour whose line bands overlap become one, keeping the
    // single comment between them (Core refuses when both carry different comments, or when one
    // is part of a reply thread). The result is a fresh RailReader-authored annotation; the sources
    // are deleted from the PDF on save by their /NM — which is exactly what can't happen on a
    // read-only or signed PDF, hence IsAnnotationStorageInPdf below (the store's own verdict).

    private readonly AnnotationPreferences _annotationPrefs = AnnotationPreferences.Load();

    /// <summary>Merge a new highlight into any same-style highlight it overlaps as it is drawn
    /// (Edit ▸ Merge Overlapping Highlights ▸ Automatically When Drawing). Persisted app-side.</summary>
    public bool AutoMergeTextMarkup
    {
        get => _annotationPrefs.AutoMergeTextMarkup;
        set
        {
            if (_annotationPrefs.AutoMergeTextMarkup == value) return;
            _annotationPrefs.AutoMergeTextMarkup = value;
            _annotationPrefs.Save();
            OnPropertyChanged();
        }
    }

    /// <summary>Whether the highlight being finished should be merged into the ones it overlaps. Decided per
    /// gesture, from the highlights this one touches:
    /// <list type="bullet">
    /// <item>never someone else's: the merge deletes the originals from the PDF, and with them who made them;</item>
    /// <item>one in the PDF only when the PDF can be written, or it would come back from there on the next
    /// open, beside the merged copy. That check opens the file, so it comes last.</item>
    /// </list></summary>
    private bool CanAutoMergePreview()
    {
        if (!AutoMergeTextMarkup || !AnnotationInteractionHandler.IsTextMarkupTool(ActiveTool)) return false;
        if (_controller.Annotations.PreviewAnnotation is not TextMarkupAnnotation preview) return false;
        if (_controller.FocusedViewport is not { } vp
            || AnnotationInteractionHandler.GetCurrentPageAnnotations(vp) is not { } list) return false;
        var cluster = TextMarkupMerge.FindCluster(list, preview);
        return cluster.Count > 1
            && !cluster.Any(m => RailReader2.Library.NoteOwnership.IsReviewer(
                m.Source == AnnotationSource.InPdf, m.WrittenByRailReader, m.Author, AnnotationAuthorName))
            && !IsMergeBlockedByStorage(vp, cluster);
    }

    /// <summary>Raised after a palette colour is named or renamed, so open views can relabel.</summary>
    public event Action? ColourNamesChanged;

    /// <summary>The reader's name for an annotation colour (Settings ▸ Reading ▸ Annotations), or null.</summary>
    public string? CategoryOf(Annotation ann) => HasColour(ann) ? ColourName(ann.Color) : null;

    public string? ColourName(string? hexColour) => _annotationPrefs.NameFor(hexColour);

    /// <summary>Palette entry <paramref name="index"/> as shown to the reader: its built-in colour name,
    /// followed by their own category name when they gave it one ("Yellow — Definition").</summary>
    public string ColourLabel(int index)
    {
        string builtIn = AnnotationColourNames[index];
        return ColourName(AnnotationInteractionHandler.AnnotationColors[index]) is { } own ? $"{builtIn} — {own}" : builtIn;
    }

    public void SetColourName(string hexColour, string? name)
    {
        if (string.Equals(ColourName(hexColour), string.IsNullOrWhiteSpace(name) ? null : name.Trim(), StringComparison.Ordinal)) return;
        _annotationPrefs.SetName(hexColour, name);
        _annotationPrefs.Save();
        LibraryCategoryRenamed(hexColour);
        ColourNamesChanged?.Invoke();
    }

    /// <summary>The reader's name, stamped by Core onto every annotation and reply they author
    /// (<c>AppConfig.AnnotationAuthor</c>, Settings ▸ Reading ▸ Annotations). Null/blank = unnamed; the
    /// Comments pane then shows "You".</summary>
    public string? AnnotationAuthorName
    {
        get => string.IsNullOrWhiteSpace(_appConfig.AnnotationAuthor) ? null : _appConfig.AnnotationAuthor;
        set
        {
            value = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
            if (AnnotationAuthorName == value) return;
            _appConfig.AnnotationAuthor = value;
            OnConfigChanged(); // saves, and pushes the author to Core's annotation handler
            OnPropertyChanged();
            NotifyAnnotationsMutated();
        }
    }

    // --- Author name prompt ---
    // The author is written into every annotation saved into a PDF, so it travels with the file: never set it
    // from the OS silently. While no name is set, offer the account's name once per session when the reader
    // starts annotating (entering annotation mode, or a reply), before anything is signed. "Stay unnamed"
    // is remembered (AnnotationPreferences.AuthorNameDeclined); closing the card asks next session.

    private bool _authorPromptShown;

    /// <summary>The name to suggest as the author: the OS account's (see <see cref="AccountNameDetector"/>).</summary>
    public string? SuggestedAuthorName => AccountNameDetector.Detect();

    private void OfferAuthorName()
    {
        if (_authorPromptShown || AnnotationAuthorName is not null || _annotationPrefs.AuthorNameDeclined) return;
        _authorPromptShown = true;
        var buttons = new List<ToastButton>();
        string message;
        if (SuggestedAuthorName is { } name)
        {
            message = $"Sign your notes as \u201c{name}\u201d? The name is saved with them, also in PDFs you share.";
            buttons.Add(new ToastButton($"Use \u201c{name}\u201d", () => AnnotationAuthorName = name));
            buttons.Add(new ToastButton("Another name\u2026", ShowAuthorNameCard));
        }
        else
        {
            message = "Sign your notes with your name? It is saved with them, also in PDFs you share.";
            buttons.Add(new ToastButton("Set a name\u2026", ShowAuthorNameCard));
        }
        buttons.Add(new ToastButton("Stay unnamed", () =>
        {
            _annotationPrefs.AuthorNameDeclined = true;
            _annotationPrefs.Save();
        }));
        ShowNotice(message, NoticeKind.Attention, [.. buttons]);
    }

    // --- Reply threads (Core 0.71.0) ---
    // Threads are flat: a reply to a reply attaches to the thread's root (DocumentModel.AddReply).
    // Deleting a comment deletes its replies with it (one undo step), as Acrobat does.

    /// <summary>Reply to <paramref name="parent"/> in the active document (the Comments pane, or the
    /// selected annotation via the menus). Cancel or an empty reply adds nothing.</summary>
    public async Task ReplyToAnnotation(Annotation parent, DocumentModel? doc = null)
    {
        if (DialogOwner is not { } owner) return;
        if (IsViewRotated)
        {
            ShowNotice("Annotations are unavailable while the view is rotated");
            return;
        }
        doc ??= _controller.FocusedViewport?.Owner ?? ActiveTab?.State;
        if (doc is null) return;

        OfferAuthorName();
        string who = string.IsNullOrWhiteSpace(parent.Author) ? "comment" : parent.Author!;
        var dialog = new TextNoteDialog("")
        {
            FontSize = CurrentFontSize,
            Title = $"Reply to {who}",
        };
        var text = await dialog.ShowDialog<string?>(owner);
        if (string.IsNullOrWhiteSpace(text)) return;

        if (doc.AddReply(parent, text, AnnotationAuthorName) is null)
        {
            ShowNotice("Couldn't add the reply — the comment is no longer in the document", NoticeKind.Error);
            return;
        }
        InvalidateAnnotations();
        NotifyAnnotationsMutated();
    }

    /// <summary>Menu/context entry: reply to the selected annotation.</summary>
    public void ReplyToSelectedAnnotation()
    {
        if (SelectedAnnotation is not { } ann)
        {
            ShowNotice("Select an annotation first — click a highlight or note in browse mode");
            return;
        }
        // The shared selection outlives page and tab changes: don't collect a reply for a stale target.
        if (!IsOnFocusedPage(ann))
        {
            ShowNotice("Select an annotation on this page first — click a highlight or note in browse mode");
            return;
        }
        FireAndForget(ReplyToAnnotation(ann), nameof(ReplyToAnnotation));
    }

    /// <summary>Comments-pane Edit: go to the annotation (Core edits against the focused view's page),
    /// then edit its text.</summary>
    public void EditCommentFromPane(int page, Annotation ann)
    {
        if (!TryNavigateForPaneAction(page, ann)) return;
        FireAndForget(EditAnnotationComment(ann), nameof(EditAnnotationComment));
    }

    /// <summary>Comments-pane Delete: go to the annotation, then delete it like the Delete key would.</summary>
    public void DeleteCommentFromPane(int page, Annotation ann)
    {
        if (!TryNavigateForPaneAction(page, ann)) return;
        DeleteSelectedAnnotation();
    }

    /// <summary>Go to <paramref name="ann"/> and confirm it is now the selection, so a pane action can
    /// never fall through to a different, previously selected annotation (navigation is refused while
    /// a scan-all is running, and annotations are locked while the view is rotated).</summary>
    private bool TryNavigateForPaneAction(int page, Annotation ann)
    {
        if (IsViewRotated)
        {
            ShowNotice("Annotations are unavailable while the view is rotated");
            return false;
        }
        NavigateToAnnotation(page, ann);
        // Selected AND on the focused view's page: with split panes the focused viewport can belong to
        // a different document than the Comments pane's, and Core edits/deletes against the focused view.
        if (ReferenceEquals(SelectedAnnotation, ann) && IsOnFocusedPage(ann)) return true;
        ShowNotice("Couldn't go to that comment — try again in a moment");
        return false;
    }

    /// <summary>True when <paramref name="ann"/> is on the focused view's current page — the only
    /// place a selection-driven edit or merge may act, since the shared selection outlives page
    /// and tab changes (Core's <c>DeleteSelectedAnnotation</c> makes the same check).</summary>
    private bool IsOnFocusedPage(Annotation ann)
        => _controller.FocusedViewport is { } vp
           && AnnotationInteractionHandler.GetCurrentPageAnnotations(vp) is { } list
           && list.Contains(ann);

    /// <summary>Whether this document's annotations are reconciled into the PDF on save, so that
    /// deleting an in-PDF annotation (as a merge does to its sources) sticks. The store's own
    /// verdict (Core 0.64.1): writable on disk and unsigned. It probes the file, so this is a
    /// per-decision call, never a per-frame one.</summary>
    private static bool IsAnnotationStorageInPdf(DocumentModel doc)
        => CompositeAnnotationStore.Default.GetSidecarFallbackReason(doc.FilePath, doc.Pdf.Password) is null;

    /// <summary>True when the selected text markup overlaps at least one it could merge with —
    /// gates the context-menu item so it isn't offered for a lone highlight.</summary>
    public bool HasMergePartner(TextMarkupAnnotation markup)
    {
        if (_controller.FocusedViewport is not { } vp) return false;
        if (AnnotationInteractionHandler.GetCurrentPageAnnotations(vp) is not { } list) return false;
        return TextMarkupMerge.FindCluster(list, markup).Count > 1;
    }

    /// <summary>A cluster that includes a reviewer's in-PDF highlight can't be merged on a PDF the
    /// store won't write back into (see <see cref="IsAnnotationStorageInPdf"/>): the sources would
    /// return from the PDF on reload, beside the merged copy.</summary>
    private bool IsMergeBlockedByStorage(Viewport vp, IReadOnlyList<TextMarkupAnnotation> cluster)
        => cluster.Count > 1
           && cluster.Any(m => m.Source == AnnotationSource.InPdf)
           && !IsAnnotationStorageInPdf(vp.Owner);

    private const string MergeBlockedMessage =
        "Can't merge a reviewer's highlight here — this PDF is read-only or signed, so it can't be changed";

    /// <summary>Merge the selected highlight with every same-style highlight it overlaps.</summary>
    public void MergeSelectedTextMarkup()
    {
        if (_controller.FocusedViewport is not { } vp) return;
        if (IsViewRotated)
        {
            ShowNotice("Annotations are unavailable while the view is rotated");
            return;
        }
        if (SelectedAnnotation is not TextMarkupAnnotation markup)
        {
            ShowNotice("Select a highlight first — click it in browse mode");
            return;
        }
        // Core's merge accepts a seed that isn't in the page list (for a not-yet-added preview), so
        // a selection left over from another page or document would be merged INTO this page by
        // whatever its old geometry happens to overlap here. Refuse it, as Delete does.
        if (AnnotationInteractionHandler.GetCurrentPageAnnotations(vp) is not { } list || !list.Contains(markup))
        {
            ShowNotice("Select a highlight on this page first — click it in browse mode");
            return;
        }
        if (IsMergeBlockedByStorage(vp, TextMarkupMerge.FindCluster(list, markup)))
        {
            ShowNotice(MergeBlockedMessage);
            return;
        }

        var merged = _controller.Annotations.MergeSelectedTextMarkup(vp, out var refusal);
        if (merged is null)
        {
            ShowNotice(MergeRefusalMessage(refusal, markup));
            return;
        }
        OnPropertyChanged(nameof(SelectedAnnotation));
        InvalidateAnnotations();
        NotifyAnnotationsMutated();
        ShowStatusToast($"Merged overlapping {MarkupNoun(merged)}s — Ctrl+Z to undo");
    }

    /// <summary>Merge every cluster of overlapping same-style highlights on the focused view's page
    /// (one undo step per cluster; clusters Core refuses are left alone).</summary>
    public void MergePageTextMarkup()
    {
        if (_controller.FocusedViewport is not { } vp) return;
        if (IsViewRotated)
        {
            ShowNotice("Annotations are unavailable while the view is rotated");
            return;
        }
        if (AnnotationInteractionHandler.GetCurrentPageAnnotations(vp) is not { } list)
        {
            ShowNotice("No highlights on this page");
            return;
        }
        // Refuse the whole sweep rather than silently skipping the protected clusters: the user
        // asked for the page, and a partial result with no explanation reads as a bug. The storage
        // verdict is per-document (it opens the file), so it is taken once, and only when an in-PDF
        // markup actually has a partner.
        bool? storageInPdf = null;
        foreach (var ann in list)
        {
            if (ann is not TextMarkupAnnotation { Source: AnnotationSource.InPdf } m) continue;
            if (TextMarkupMerge.FindCluster(list, m).Count < 2) continue;
            storageInPdf ??= IsAnnotationStorageInPdf(vp.Owner);
            if (storageInPdf.Value) break; // writable: no cluster on this page can be blocked
            ShowNotice(MergeBlockedMessage);
            return;
        }

        int removed = vp.Owner.MergeOverlappingTextMarkup(vp.CurrentPage);
        if (removed == 0)
        {
            ShowNotice("No overlapping highlights of the same colour on this page");
            return;
        }
        // The selection may have been one of the merged-away sources.
        if (SelectedAnnotation is { } sel && !list.Contains(sel))
            SelectedAnnotation = null;
        OnPropertyChanged(nameof(SelectedAnnotation));
        InvalidateAnnotations();
        NotifyAnnotationsMutated();
        ShowStatusToast(removed == 1
            ? "Merged 2 overlapping highlights into one — Ctrl+Z to undo"
            : $"Merged overlapping highlights — {removed} fewer on this page — Ctrl+Z to undo");
    }

    private static string MergeRefusalMessage(TextMarkupMerge.Refusal refusal, TextMarkupAnnotation markup) => refusal switch
    {
        TextMarkupMerge.Refusal.ConflictingComments =>
            "These highlights have different comments — edit one to match (or clear it) before merging",
        TextMarkupMerge.Refusal.Threaded =>
            "One of these highlights is a reply — a reply can't be merged into another annotation",
        _ => $"Nothing to merge — no other {MarkupNoun(markup)} of the same colour overlaps this one",
    };

    public void UndoAnnotation()
    {
        _controller.Annotations.UndoAnnotation(_controller.FocusedViewport);
        InvalidateAnnotations();
        NotifyAnnotationsMutated();
    }

    public void RedoAnnotation()
    {
        _controller.Annotations.RedoAnnotation(_controller.FocusedViewport);
        InvalidateAnnotations();
        NotifyAnnotationsMutated();
    }

    [RelayCommand]
    public async Task ExportAnnotated()
    {
        if (_window is null || ActiveTab is not { } tab) return;
        if (_exportingTabs.Contains(tab))
        {
            ShowNotice("An annotated export of this tab is already running.");
            return;
        }

        var file = await _window.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Export with Annotations",
            DefaultExtension = "pdf",
            FileTypeChoices = [new FilePickerFileType("PDF Files") { Patterns = ["*.pdf"] }],
            SuggestedFileName = Path.GetFileNameWithoutExtension(tab.FilePath) + "_annotated.pdf",
        });
        if (file is null) return;

        var outputPath = file.TryGetLocalPath() ?? file.Path.LocalPath;
        if (outputPath is null) return;

        // A flattened export builds a brand-new PDF that cannot carry the source's encryption.
        // Core refuses rather than silently emit a plaintext copy of a confidential document;
        // catch it here and explain — the annotations are already saved inside the encrypted PDF.
        if (!string.IsNullOrEmpty(tab.Pdf.Password))
        {
            ShowNotice("This PDF is password-protected — a flattened export would remove its password, so it's blocked. Your annotations are already saved inside the encrypted PDF.", NoticeKind.Attention);
            return;
        }

        // The export runs on a background thread (Core serialises its PDFium calls on PdfiumGate),
        // and closing the tab would dispose tab.Pdf under it. CloseTab refuses while a tab is in
        // this set. A set, not a count: refuse a second concurrent export, whose `finally` would
        // otherwise drop the guard while the first is still running.
        if (!_exportingTabs.Add(tab))
        {
            ShowNotice("An annotated export of this tab is already running.");
            return;
        }
        try
        {
            // The reader can keep annotating while the export runs, so it gets a copy taken here on
            // the UI thread rather than the live lists, which it would otherwise walk mid-edit.
            var annotations = SnapshotForExport(tab.Annotations);
            await Task.Run(() =>
            {
                AnnotationExportService.Export(tab.Pdf, annotations, outputPath,
                    onProgress: (page, total) =>
                        _logger.Debug($"[Export] Page {page + 1} of {total}..."));
            });
            _logger.Info($"[Export] Saved to {outputPath}");
        }
        catch (InvalidOperationException ex)
        {
            // Backstop in case Core refuses for a reason the pre-check above missed.
            _logger.Error("[Export] Refused", ex);
            ShowNotice("This PDF can't be exported to a flattened copy. Your annotations are saved inside the original PDF.", NoticeKind.Error);
        }
        catch (Exception ex)
        {
            _logger.Error("[Export] Failed", ex);
            ShowNotice("Annotated export failed — see the log for details. Your annotations are saved inside the original PDF.", NoticeKind.Error);
        }
        finally
        {
            _exportingTabs.Remove(tab);
        }
    }

    /// <summary>Deep copy of a document's annotations for a background export. Each annotation goes
    /// through Core's polymorphic clone, then gets back the identity and provenance that
    /// <see cref="Annotation.CloneForPaste"/> resets for a paste — the export needs them (it skips
    /// <see cref="AnnotationSource.InPdf"/> annotations, which arrive with the imported pages).</summary>
    private static AnnotationFile SnapshotForExport(AnnotationFile live)
    {
        var snapshot = new AnnotationFile
        {
            Version = live.Version,
            SourcePdf = live.SourcePdf,
            SourcePdfPath = live.SourcePdfPath,
        };
        foreach (var (page, anns) in live.Pages)
        {
            var copies = new List<Annotation>(anns.Count);
            foreach (var a in anns)
            {
                var copy = Annotation.CloneForPaste(a);
                copy.NativeId = a.NativeId;
                copy.Source = a.Source;
                copy.InReplyTo = a.InReplyTo;
                copy.CreatedUtc = a.CreatedUtc;
                copy.ModifiedUtc = a.ModifiedUtc;
                copies.Add(copy);
            }
            snapshot.Pages[page] = copies;
        }
        return snapshot;
    }

    [RelayCommand]
    public async Task ExportAnnotationsJson()
    {
        if (_window is null || ActiveTab is not { } tab) return;

        var file = await _window.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Export Annotations as JSON",
            DefaultExtension = "json",
            FileTypeChoices = [new FilePickerFileType("JSON Files") { Patterns = ["*.json"] }],
            SuggestedFileName = Path.GetFileNameWithoutExtension(tab.FilePath) + "_annotations.json",
        });
        if (file is null) return;

        var outputPath = file.TryGetLocalPath() ?? file.Path.LocalPath;
        if (outputPath is null) return;

        try
        {
            AnnotationService.ExportJson(tab.Annotations, outputPath);
            ShowNotice($"Annotations exported to {Path.GetFileName(outputPath)}");
        }
        catch (Exception ex)
        {
            _logger.Error("[Export JSON] Failed", ex);
            ShowNotice("Couldn't export the annotations — see the log for details.", NoticeKind.Error);
        }
    }

    /// <summary>After merging into a document's annotations (JSON import, reading package): save, redraw,
    /// and refresh the panes.</summary>
    private void ApplyMergedAnnotations(TabViewModel tab)
    {
        tab.State.MarkAnnotationsDirty();
        InvalidateAnnotations();
        NotifyAnnotationsMutated();
        // MergeInto also appends imported bookmarks; the Bookmarks pane only listens to
        // BookmarksChanged, so signal it explicitly or imported bookmarks won't appear.
        NotifyBookmarksChanged();
    }

    [RelayCommand]
    public async Task ImportAnnotationsJson()
    {
        if (_window is null || ActiveTab is not { } tab) return;

        var files = await _window.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Import Annotations",
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType("JSON Files") { Patterns = ["*.json"] }],
        });
        if (files is not { Count: > 0 }) return;

        var inputPath = files[0].TryGetLocalPath() ?? files[0].Path.LocalPath;
        if (inputPath is null) return;

        try
        {
            var imported = AnnotationService.ImportJson(inputPath);
            if (imported is null)
            {
                ShowNotice("Failed to read annotation file", NoticeKind.Error);
                return;
            }

            int added = AnnotationService.MergeInto(tab.State.Annotations, imported);
            ApplyMergedAnnotations(tab);
            ShowNotice(added > 0
                ? $"Imported {added} annotation(s) from {Path.GetFileName(inputPath)}"
                : "No new annotations found in file");
        }
        catch (Exception ex)
        {
            _logger.Error("[Import JSON] Failed", ex);
            ShowNotice("Failed to import annotations", NoticeKind.Error);
        }
    }

    [RelayCommand]
    public async Task ExportDiagnosticLog()
    {
        if (_window is null || LogFilePath is null || !File.Exists(LogFilePath)) return;

        var file = await _window.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Export Diagnostic Log",
            DefaultExtension = "log",
            FileTypeChoices = [new FilePickerFileType("Log Files") { Patterns = ["*.log", "*.txt"] }],
            SuggestedFileName = $"railreader2-log-{DateTime.Now:yyyyMMdd-HHmmss}.log",
        });
        if (file is null) return;

        var outputPath = file.TryGetLocalPath() ?? file.Path.LocalPath;
        if (outputPath is null) return;

        try
        {
            using var output = File.Create(outputPath);
            using var writer = new StreamWriter(output);

            // Include previous session log if available (may contain crash info)
            if (_logger.PreviousLogFilePath is { } prevPath && File.Exists(prevPath))
            {
                writer.WriteLine("=== Previous session ===");
                writer.Flush();
                using (var prev = File.OpenRead(prevPath)) prev.CopyTo(output);
                writer.WriteLine();
                writer.WriteLine("=== Current session ===");
                writer.Flush();
            }

            using (var current = File.OpenRead(LogFilePath)) current.CopyTo(output);
            ShowNotice($"Log exported to {Path.GetFileName(outputPath)}");
        }
        catch (Exception ex)
        {
            _logger.Error("[Export Log] Failed", ex);
            ShowNotice($"Couldn't export the log: {ex.Message}", NoticeKind.Error);
        }
    }
}
