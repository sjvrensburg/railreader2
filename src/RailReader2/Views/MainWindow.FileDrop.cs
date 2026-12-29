using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Platform.Storage;
using RailReader2.Services;

namespace RailReader2.Views;

/// <summary>
/// Dropping PDFs (or reading packages) from a file manager onto the window opens them, as File ▸ Open
/// would: each through <c>OpenPath</c>, so a file already open gets its own tab on the shared document
/// and an encrypted one prompts for its password. Only local files with a .pdf or .railreading extension
/// are accepted, so the pointer says "no" for anything else. Adapted from Rail-Narrator's drop.
/// A picture (image files, or a bitmap from another app) dropped on a page is placed there as an
/// annotation, in a split pane or tear-off window too.
/// </summary>
public partial class MainWindow
{
    private void SetUpFileDrop()
    {
        AcceptDrops(this);
        AddHandler(DragDrop.DragLeaveEvent, (_, _) => DropHint.IsVisible = false);
    }

    /// <summary>Takes drops on this window, or on a tear-off one.</summary>
    private void AcceptDrops(Window window)
    {
        DragDrop.SetAllowDrop(window, true);
        window.AddHandler(DragDrop.DragEnterEvent, OnFileDragOver);
        window.AddHandler(DragDrop.DragOverEvent, OnFileDragOver);
        window.AddHandler(DragDrop.DropEvent, OnFileDrop);
    }

    private static readonly string[] ImageExtensions = [".png", ".jpg", ".jpeg", ".webp", ".bmp", ".gif"];

    private static bool IsImagePath(string path) => ImageExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

    /// <summary>The image files among the dragged items.</summary>
    private static List<string> DraggedImagePaths(DragEventArgs e) => e.DataTransfer.TryGetFiles()?
        .Select(f => f.TryGetLocalPath()).OfType<string>().Where(p => IsImagePath(p) && File.Exists(p)).ToList() ?? [];

    /// <summary>The view of a page under the pointer, in the window the drag is over.</summary>
    private DocumentView? PageViewUnder(object? window, DragEventArgs e)
        => (window is DocumentWindow { HostedView: { } torn } ? [torn] : (IEnumerable<DocumentView>)_panes)
            .FirstOrDefault(v => v.IsUnder(e));

    /// <summary>The local PDFs and reading packages among the dragged items, in drag order.</summary>
    private static List<string> DraggedOpenablePaths(DragEventArgs e)
    {
        var result = new List<string>();
        if (e.DataTransfer.TryGetFiles() is not { } files) return result;
        foreach (var file in files)
        {
            if (file.TryGetLocalPath() is { } path && IsOpenable(path) && File.Exists(path))
                result.Add(path);
        }
        return result;
    }

    private static bool IsOpenable(string path) =>
        string.Equals(Path.GetExtension(path), ".pdf", StringComparison.OrdinalIgnoreCase)
        || ReadingPackage.IsPackagePath(path);

    /// <summary>Whether the window can take a drop now: not behind the scan-all overlay.</summary>
    private bool CanAcceptFileDrop => Vm is { IsScanAllActive: false };

    private void OnFileDragOver(object? sender, DragEventArgs e)
    {
        e.Handled = true;
        var paths = CanAcceptFileDrop ? DraggedOpenablePaths(e) : [];
        string? hint = paths.Count switch
        {
            0 => null,
            1 => $"Drop to open {Path.GetFileName(paths[0])}",
            _ => $"Drop to open {paths.Count} files",
        };
        bool place = false;
        if (hint is null && CanAcceptFileDrop && PageViewUnder(sender, e) is not null)
        {
            var images = DraggedImagePaths(e);
            hint = images.Count switch
            {
                // The picture itself is read on the drop: doing it at every move would stall the drag.
                0 => e.DataTransfer.Contains(DataFormat.Bitmap) ? "Drop to place the image here" : null,
                1 => $"Drop to place {Path.GetFileName(images[0])} here",
                _ => $"Drop to place {images.Count} images here",
            };
            place = hint is not null;
        }
        e.DragEffects = hint is null ? DragDropEffects.None : DragDropEffects.Copy;
        DropHintText.Text = hint ?? "";
        // Placing needs a view of the page: no dimming, and the card out of the way at the bottom.
        DropHint.Classes.Set("place", place);
        DropHintIcon.IsVisible = !place;
        DropHint.IsVisible = hint is not null && ReferenceEquals(sender, this);
    }

    private void OnFileDrop(object? sender, DragEventArgs e)
    {
        DropHint.IsVisible = false;
        e.Handled = true;
        if (Vm is not { } vm || !CanAcceptFileDrop) return;

        var paths = DraggedOpenablePaths(e);
        if (paths.Count == 0)
        {
            var view = PageViewUnder(sender, e);
            var pictures = DraggedPictures(e);
            if (view is null || pictures.Count == 0)
            {
                vm.ShowNotice(pictures.Count > 0 ? "Drop an image on a page to place it there"
                    : "Only PDFs, reading packages and images on this computer can be dropped here");
                return;
            }
            (sender as Window)?.Activate();
            var (pageX, pageY) = view.TakeDropAt(e);
            vm.FireAndForget(vm.PlaceDroppedImagesAsync(pictures, pageX, pageY), nameof(vm.PlaceDroppedImagesAsync));
            return;
        }
        Activate();
        vm.FireAndForget(OpenDroppedAsync(vm, paths), "OpenDroppedFiles");
    }

    /// <summary>The pictures dropped: image files, else the image itself. What isn't a file has to be read
    /// here, because the drag's data is gone once the drop returns.</summary>
    private static List<ViewModels.DroppedImage> DraggedPictures(DragEventArgs e)
    {
        var files = DraggedImagePaths(e);
        if (files.Count > 0)
            return files.ConvertAll(p => new ViewModels.DroppedImage(Path.GetFileName(p), () => File.ReadAllBytesAsync(p)));
        if (e.DataTransfer.TryGetBitmap() is not { } bitmap) return [];
        return [new ViewModels.DroppedImage("the image", () => EncodeAndDispose(bitmap))];
    }

    /// <summary>One at a time: each open may prompt (a password, a package import), and the
    /// prompts must not stack.</summary>
    private static async Task OpenDroppedAsync(ViewModels.MainWindowViewModel vm, IReadOnlyList<string> paths)
    {
        foreach (var path in paths.Distinct(StringComparer.Ordinal))
            await vm.OpenPath(path);
    }
}
