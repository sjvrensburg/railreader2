using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Input;
using Avalonia.Platform.Storage;
using RailReader2.Services;

namespace RailReader2.Views;

/// <summary>
/// Dropping PDFs (or reading packages) from a file manager onto the window opens them, as File ▸ Open
/// would: each through <c>OpenPath</c>, so a file already open gets its own tab on the shared document
/// and an encrypted one prompts for its password. Only local files with a .pdf or .railreading extension
/// are accepted, so the pointer says "no" for anything else. Adapted from Rail-Narrator's drop.
/// </summary>
public partial class MainWindow
{
    private void SetUpFileDrop()
    {
        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DragEnterEvent, OnFileDragOver);
        AddHandler(DragDrop.DragOverEvent, OnFileDragOver);
        AddHandler(DragDrop.DragLeaveEvent, (_, _) => DropHint.IsVisible = false);
        AddHandler(DragDrop.DropEvent, OnFileDrop);
    }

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
        var paths = CanAcceptFileDrop ? DraggedOpenablePaths(e) : [];
        e.DragEffects = paths.Count == 0 ? DragDropEffects.None : DragDropEffects.Copy;
        DropHintText.Text = paths.Count switch
        {
            0 => "",
            1 => $"Drop to open {Path.GetFileName(paths[0])}",
            _ => $"Drop to open {paths.Count} files",
        };
        DropHint.IsVisible = paths.Count > 0;
        e.Handled = true;
    }

    private void OnFileDrop(object? sender, DragEventArgs e)
    {
        DropHint.IsVisible = false;
        e.Handled = true;
        if (Vm is not { } vm || !CanAcceptFileDrop) return;

        var paths = DraggedOpenablePaths(e);
        if (paths.Count == 0)
        {
            vm.ShowStatusToast("Only PDFs and reading packages on this computer can be opened.");
            return;
        }
        Activate();
        vm.FireAndForget(OpenDroppedAsync(vm, paths), "OpenDroppedFiles");
    }

    /// <summary>One at a time: each open may prompt (a password, a package import), and the
    /// prompts must not stack.</summary>
    private static async Task OpenDroppedAsync(ViewModels.MainWindowViewModel vm, IReadOnlyList<string> paths)
    {
        foreach (var path in paths.Distinct(StringComparer.Ordinal))
            await vm.OpenPath(path);
    }
}
