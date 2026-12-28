using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using RailReader.Core.Services;
using RailReader2.ViewModels;
using RailReader2.Views;
using SkiaSharp;

namespace RailReader2.UiTests;

/// <summary>The real main window and view model with a fresh configuration, driven by key presses and
/// pointer input. Create and use it only inside <see cref="UiThread.Run"/>.</summary>
internal sealed class AppSession : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("railreader2-ui-pdf-").FullName;

    public MainWindowViewModel Vm { get; }
    public MainWindow Window { get; }

    public AppSession(double width = 1100, double height = 800, float fontScale = 1f)
    {
        // Each session starts like a first run: no recent files, saved positions or preferences.
        foreach (var file in Directory.GetFiles(UiThread.ConfigDir, "*.json")) File.Delete(file);
        Vm = new MainWindowViewModel(new AppConfig { UiFontScale = fontScale });
        Window = new MainWindow { DataContext = Vm, Width = width, Height = height };
        Vm.SetWindow(Window);
        Window.Show();
        UiThread.Pump();
    }

    public TabViewModel Tab => Vm.ActiveTab ?? throw new InvalidOperationException("No document is open.");

    public void Open(string path)
    {
        UiThread.Wait(Vm.OpenDocument(path), "the document to open");
        UiThread.Pump();
        LogState($"opened {Path.GetFileName(path)} ({new FileInfo(path).Length} bytes)");
    }

    /// <summary>Writes a one-page PDF with a single line of 12 pt text, its baseline at (72, 100).</summary>
    public string WriteLinePdf(string text)
    {
        var path = Path.Combine(_folder, $"{Guid.NewGuid():N}.pdf");
        using var document = SKDocument.CreatePdf(path);
        using var font = new SKFont(SKTypeface.Default, 12);
        using var paint = new SKPaint { Color = SKColors.Black };
        document.BeginPage(612, 792).DrawText(text, 72, 100, font, paint);
        document.EndPage();
        document.Close();
        return path;
    }

    /// <summary>Writes a PDF whose pages are plain paragraphs of text.</summary>
    public string WritePdf(int pages = 3)
    {
        var path = Path.Combine(_folder, $"{Guid.NewGuid():N}.pdf");
        using var document = SKDocument.CreatePdf(path);
        using var font = new SKFont(SKTypeface.Default, 12);
        using var paint = new SKPaint { Color = SKColors.Black };
        for (int page = 1; page <= pages; page++)
        {
            var canvas = document.BeginPage(612, 792);
            for (int paragraph = 0; paragraph < 4; paragraph++)
                for (int line = 0; line < 6; line++)
                    canvas.DrawText($"Page {page} paragraph {paragraph + 1} line {line + 1}: some ordinary words to read along.",
                        72, 90 + paragraph * 150 + line * 16, font, paint);
            document.EndPage();
        }
        document.Close();
        return path;
    }

    public void Press(PhysicalKey key, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        Window.KeyPressQwerty(key, modifiers);
        Window.KeyReleaseQwerty(key, modifiers);
        UiThread.Pump();
        LogState($"pressed {modifiers} {key}");
    }

    /// <summary>Drags with the left button between two points given in page coordinates.</summary>
    public void DragOnPage(Point from, Point to)
    {
        var view = Find<ViewportPanel>("Viewport");
        Point ToWindow(Point p) => view.TranslatePoint(
            new Point(p.X * Tab.Camera.Zoom + Tab.Camera.OffsetX, p.Y * Tab.Camera.Zoom + Tab.Camera.OffsetY), Window)!.Value;
        Window.MouseMove(ToWindow(from));
        Window.MouseDown(ToWindow(from), MouseButton.Left);
        Window.MouseMove(ToWindow(new Point((from.X + to.X) / 2, (from.Y + to.Y) / 2)), RawInputModifiers.LeftMouseButton);
        Window.MouseMove(ToWindow(to), RawInputModifiers.LeftMouseButton);
        Window.MouseUp(ToWindow(to), MouseButton.Left);
        UiThread.Pump();
        LogState($"dragged {from} to {to}");
    }

    private void LogState(string action)
    {
        var state = Vm.ActiveTab is { } tab
            ? $"page {tab.CurrentPage}, zoom {tab.Camera.Zoom:F2}, rail {tab.Rail.Active}, tool {Vm.ActiveTool}, "
              + $"{tab.Annotations.Pages.Values.Sum(l => l.Count)} annotations"
            : "no document";
        UiThread.Log.Test($"{action} -> {state}; toast: {Vm.StatusToast ?? "none"}");
    }

    public T Find<T>(string? name = null) where T : Control => Window.FindIn<T>(name);

    public void Dispose()
    {
        Window.Close();
        Vm.Dispose();
        UiThread.Pump(3);
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}

internal static class VisualTree
{
    public static T FindIn<T>(this Visual root, string? name = null) where T : Control
        => root.GetVisualDescendants().OfType<T>().First(c => name is null || c.Name == name);

    public static Button FindButton(this Visual root, string text)
        => root.GetVisualDescendants().OfType<Button>().First(b => b.Content as string == text);

    /// <summary>Where the control sits, in <paramref name="ancestor"/>'s coordinates.</summary>
    public static Rect BoundsIn(this Control control, Visual ancestor)
        => new(control.TranslatePoint(default, ancestor)!.Value, control.Bounds.Size);
}
