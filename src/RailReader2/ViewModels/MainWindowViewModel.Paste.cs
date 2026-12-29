using System.Security.Cryptography;
using RailReader.Core;
using RailReader.Core.Models;
using RailReader.Renderer.Skia;
using RailReader2.Services;

namespace RailReader2.ViewModels;

/// <summary>A picture dropped on a page: what to call it in a message, and how to get its file's bytes.</summary>
public sealed record DroppedImage(string Name, Func<Task<byte[]>> Read);

public sealed partial class MainWindowViewModel
{
    // Ctrl+V has two sources: an annotation copied here (Core's in-process clipboard) and a picture on the
    // system clipboard. The one copied last wins, and nothing says when the system clipboard was filled, so
    // copying an annotation notes which picture was there: a different one since then is the newer.
    private Task<byte[]?>? _clipboardImageAtCopy;

    /// <summary>How much of the view a pasted picture may take, so its handles are in reach.</summary>
    private const double PastedImageShare = 0.7;

    /// <summary>The picture on the system clipboard as an encoded file, or null. Set by the window.</summary>
    public Func<Task<byte[]?>>? ReadClipboardImage { get; set; }

    /// <summary>After an annotation is copied: a picture also goes to the system clipboard, for other
    /// programs, and what is there now counts as older than the copy.</summary>
    private void OnAnnotationCopied(Annotation copied)
    {
        _clipboardImageAtCopy = SetAndHash();
        FireAndForget(_clipboardImageAtCopy, nameof(OnAnnotationCopied));

        async Task<byte[]?> SetAndHash()
        {
            if (copied is ImageAnnotation { Data.Length: > 0 } image && CopyImageToClipboard is not null)
                await CopyImageToClipboard(image.Data);
            return Hash(await ClipboardImage());
        }
    }

    private static byte[]? Hash(byte[]? image) => image is null ? null : SHA256.HashData(image);

    private async Task<byte[]?> ClipboardImage()
    {
        if (ReadClipboardImage is null) return null;
        try
        {
            return await ReadClipboardImage();
        }
        catch (Exception ex)
        {
            // Another program holds the clipboard, or offers something that isn't the picture it says it is.
            _logger.Warn($"[Paste] Could not read an image from the clipboard: {ex.Message}");
            return null;
        }
    }

    /// <summary>
    /// Ctrl+V: puts the copied annotation, or the picture on the system clipboard, on the focused view's
    /// current page, whichever was copied last. At the given page point (context menu "Paste Here"), else an
    /// annotation goes where it was and a picture to the middle of the view.
    /// </summary>
    public async Task PasteAsync(double? pageX = null, double? pageY = null)
    {
        if (_controller.FocusedViewport is not { } vp) return;
        if (AnnotationInteractionHandler.IsPasteBlockedByRotation(vp))
        {
            ShowNotice("Annotations are unavailable while the view is rotated");
            return;
        }
        int page = vp.CurrentPage;
        var picture = await ClipboardImage();
        if (picture is not null && HasAnnotationClipboard && _clipboardImageAtCopy is { } atCopy)
        {
            byte[]? before = null;
            try { before = await atCopy; }
            catch (Exception) { /* logged by OnAnnotationCopied; the picture then counts as new */ }
            if (before is not null && before.AsSpan().SequenceEqual(Hash(picture))) picture = null;
        }
        var image = picture is null ? null : await Task.Run(() => AnnotationImage.Create(picture));

        // The reader may have moved on while a large picture was read.
        if (!ReferenceEquals(_controller.FocusedViewport, vp) || vp.CurrentPage != page) return;
        if (image is not null) PlaceImage(vp, image, pageX, pageY);
        else if (HasAnnotationClipboard) PasteAnnotation(pageX, pageY);
        else ShowNotice("Nothing to paste — copy an image, or an annotation, first");
    }

    /// <summary>
    /// Pictures dropped on the focused view's current page, centred on the point they were dropped at; more
    /// than one are fanned out so each can be reached. Each is its own undo step.
    /// </summary>
    public async Task PlaceDroppedImagesAsync(IReadOnlyList<DroppedImage> pictures, double pageX, double pageY)
    {
        if (_controller.FocusedViewport is not { } vp) return;
        if (AnnotationInteractionHandler.IsPasteBlockedByRotation(vp))
        {
            ShowNotice("Annotations are unavailable while the view is rotated");
            return;
        }
        int page = vp.CurrentPage, placed = 0;
        foreach (var picture in pictures)
        {
            ImageAnnotation? image = null;
            try
            {
                var bytes = await picture.Read();
                image = await Task.Run(() => AnnotationImage.Create(bytes));
            }
            catch (Exception ex)
            {
                _logger.Warn($"[Drop] Could not read {picture.Name}: {ex.Message}");
            }
            if (!ReferenceEquals(_controller.FocusedViewport, vp) || vp.CurrentPage != page)
            {
                ShowNotice("The page changed before the image was read — drop it again");
                return;
            }
            if (image is null)
            {
                ShowNotice($"Couldn't read {picture.Name} as an image", NoticeKind.Error);
                continue;
            }
            double step = DroppedImageStep / Math.Max(vp.Camera.Zoom, 0.01) * placed;
            if (PlaceImage(vp, image, pageX + step, pageY + step)) placed++;
        }
        if (placed > 1) ShowStatusToast($"{placed} images added — drag to move, drag a corner to resize");
    }

    /// <summary>How far apart, on screen, several pictures dropped together land.</summary>
    private const double DroppedImageStep = 24;

    private bool PlaceImage(Viewport vp, ImageAnnotation image, double? pageX, double? pageY)
    {
        double zoom = Math.Max(vp.Camera.Zoom, 0.01);
        // The part of the page in view, in page points.
        double left = Math.Clamp(-vp.Camera.OffsetX / zoom, 0, vp.PageWidth), top = Math.Clamp(-vp.Camera.OffsetY / zoom, 0, vp.PageHeight);
        double right = Math.Clamp((vp.Width - vp.Camera.OffsetX) / zoom, left, vp.PageWidth);
        double bottom = Math.Clamp((vp.Height - vp.Camera.OffsetY) / zoom, top, vp.PageHeight);
        if (right - left < 1 || bottom - top < 1) (left, top, right, bottom) = (0, 0, vp.PageWidth, vp.PageHeight);

        if (!_controller.Annotations.AddImage(vp, image,
                (float)(pageX ?? (left + right) / 2), (float)(pageY ?? (top + bottom) / 2),
                (float)((right - left) * PastedImageShare), (float)((bottom - top) * PastedImageShare)))
        {
            ShowNotice("Couldn't place the image here");
            return false;
        }
        // Dragging it should move it, not draw on it.
        if (_controller.Annotations.IsAnnotating)
        {
            CancelAnnotationTool();
            _controller.Annotations.SelectedAnnotation = image;
        }
        OnPropertyChanged(nameof(SelectedAnnotation));
        InvalidateAnnotations();
        NotifyAnnotationsMutated();
        ShowStatusToast("Image added — drag to move, drag a corner to resize");
        return true;
    }
}
