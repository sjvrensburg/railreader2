using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Styling;
using Avalonia.Threading;
using RailReader.Core;
using RailReader.Core.Models;
using RailReader.Core.Services;
using RailReader2.ViewModels;
using RailReader2.Views;

namespace RailReader2;

public partial class App : Application
{
    /// <summary>The desktop ships <see cref="RenderQuality.High"/> as its baseline, overriding Core's
    /// <see cref="RenderQuality.Quality"/> default. Kept in sync with the Reset-to-Defaults path in
    /// <see cref="Views.SettingsWindow"/>.</summary>
    internal const RenderQuality DefaultRenderQuality = RenderQuality.High;

    /// <summary>True only on a genuine first run — when no config file exists yet. On that first run
    /// the desktop seeds <see cref="DefaultRenderQuality"/> so the user gets High rather than Core's
    /// Quality. Any existing config is left untouched (pre-0.24.0 configs simply fall through to Core's
    /// Quality), so an explicit selection is never clobbered. Keyed on file existence rather than the
    /// serialized field, so it can't silently re-seed if Core ever renames the persisted property.</summary>
    /// <summary>The first non-flag argument that names an existing file. Failing that, the non-flag
    /// arguments joined by spaces: an unquoted path with spaces ("Teaching 2026/…") reaches us split into
    /// several arguments, none of which exists.</summary>
    internal static string? FindStartupDocument(string[]? args) => FindStartupDocuments(args) is [var first, ..] ? first : null;

    /// <summary>The documents to open at startup, in order: every existing <c>--open &lt;path&gt;</c>
    /// (what "Restart now" passes, one per open tab) or, without that flag, the single positional
    /// document <see cref="FindPositionalDocument"/> finds.</summary>
    internal static IReadOnlyList<string> FindStartupDocuments(string[]? args)
    {
        if (args is null) return [];
        var opened = new List<string>();
        bool hasOpenFlag = false;
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] != Services.AppRestart.OpenFlag) continue;
            hasOpenFlag = true;
            if (i + 1 < args.Length && File.Exists(args[i + 1])) opened.Add(args[i + 1]);
            i++;
        }
        if (hasOpenFlag) return opened;
        return FindPositionalDocument(args) is { } path ? [path] : [];
    }

    private static string? FindPositionalDocument(string[]? args)
    {
        if (args is null) return null;
        var plain = args.Where(a => !a.StartsWith("--")).ToList();
        if (plain.FirstOrDefault(File.Exists) is { } path) return path;
        // Flag values (--page 3) are not part of a path: try each run of words between flags' values too.
        for (int start = 0; start < plain.Count; start++)
            for (int end = plain.Count; end > start + 1; end--)
            {
                var joined = string.Join(' ', plain.Skip(start).Take(end - start));
                if (File.Exists(joined)) return joined;
            }
        return null;
    }

    private static bool IsFirstRun()
    {
        try { return !System.IO.File.Exists(AppConfig.ConfigPath); }
        catch { return false; } // unreadable path → treat as existing, never re-seed over a possible config
    }

    public override void Initialize()
    {
        // The accessibility/automation backends surface this as the application's name on the bus
        // (AT-SPI on Linux); without it the app registers as the generic "Avalonia Application", which an
        // agent/screen reader can't identify. The window frame is named separately (via the window title).
        Name = "RailReader2";
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var splash = new SplashWindow();
            desktop.MainWindow = splash;
            splash.Show();

            // Defer heavy initialization so the event loop can pump and
            // the splash window actually renders before we block the UI
            // thread with config loading, cleanup, and ONNX model init.
            var args = desktop.Args;
            Dispatcher.UIThread.Post(async () =>
            {
                try
                {
                    await BootstrapAsync(desktop, splash, args);
                }
                catch (Exception ex)
                {
                    // Any fault here (corrupt config, ONNX init failure, cleanup IO error) would otherwise
                    // strand the app on a frozen splash with no error UI — this is the only user-facing
                    // surface for a startup crash. async void: must not let the exception escape.
                    RailReaderLogging.Logger.Error("[FATAL] Startup bootstrap failed", ex);
                    splash.Close();
                    var errorWindow = new StartupErrorWindow(ex.Message);
                    desktop.MainWindow = errorWindow;
                    // Closing (not Closed) + Environment.Exit: guarantees exit code 1 regardless of how
                    // the window closes (Quit button, Alt+F4, taskbar) and sidesteps a race with
                    // Avalonia's own ShutdownMode.OnLastWindowClose handling, which could otherwise call
                    // the lifetime's Shutdown() with its own (0) exit code first.
                    errorWindow.Closing += (_, _) => Environment.Exit(1);
                    errorWindow.Show();
                }
            }, DispatcherPriority.Background);
        }

        base.OnFrameworkInitializationCompleted();
    }

    private static async System.Threading.Tasks.Task BootstrapAsync(
        IClassicDesktopStyleApplicationLifetime desktop, SplashWindow splash, string[]? args)
    {
        // Yield once to let the splash paint
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);

        // Decide BEFORE Load (which may persist a fresh default file), so we only seed
        // the desktop render-quality default on a true first run (no config yet).
        bool seedRenderQuality = IsFirstRun();
        var config = AppConfig.Load();
        bool configDirty = false;
        if (seedRenderQuality)
        {
            config.RenderQuality = DefaultRenderQuality;
            configDirty = true;
        }
        if (configDirty) config.Save();
        Application.Current!.RequestedThemeVariant =
            config.DarkMode ? ThemeVariant.Dark : ThemeVariant.Light;
        CleanupService.RunCleanup();

        var vm = new MainWindowViewModel(config);
        try
        {
            var window = new MainWindow { DataContext = vm };
            vm.SetWindow(window);

            window.Opened += (_, _) => splash.Close();
            window.Opened += (_, _) => vm.FireAndForget(vm.RunStartupUpdateCheckAsync(), nameof(vm.RunStartupUpdateCheckAsync));
            window.Opened += (_, _) => vm.StartLibraryBackfill();
            window.Closing += (_, _) => vm.Dispose();
            desktop.MainWindow = window;

            // First non-flag argument that names an existing file is the PDF (or reading package) to open.
            var docPaths = FindStartupDocuments(args);
            if (docPaths.Count > 0)
            {
                // Optional known-state startup flags (for agents / scripted launches):
                //   --page <n> (1-based)   --zoom <percent, e.g. 300>   --rail
                // Several documents (a restart) open one after another, each at its saved position;
                // the flags apply only to a single document.
                var (startPage, startZoom, startRail) = ParseStartupFlags(args!);
                window.Opened += (_, _) => vm.FireAndForget(OpenStartupDocuments(), nameof(vm.OpenPath));

                async System.Threading.Tasks.Task OpenStartupDocuments()
                {
                    try
                    {
                        foreach (var docPath in docPaths)
                            await vm.OpenPath(docPath);
                    }
                    finally
                    {
                        // After the documents, so a toast from opening one doesn't replace it.
                        vm.ShowStartupAdvisory();
                    }
                    if (docPaths.Count != 1) return;
                    // A reading package brings its own position.
                    if (Services.ReadingPackage.IsPackagePath(docPaths[0])) return;
                    if (startPage is not null || startZoom is not null || startRail)
                        vm.ApplyStartupView(startPage, startZoom, startRail);
                }
            }

            else
            {
                window.Opened += (_, _) => vm.ShowStartupAdvisory();
            }

            window.Show();
        }
        catch
        {
            // vm.Dispose() is normally wired to window.Closing, but a fault here (e.g. window.Show()
            // itself throwing) means that window is never shown and never receives Closing — dispose
            // directly so the DocumentController/PDFium handles aren't leaked for the process lifetime
            // while the caller's StartupErrorWindow is up. Dispose() is idempotent, so this can't
            // double-dispose if Closing somehow still fires on the orphaned window.
            vm.Dispose();
            throw;
        }
    }

    /// <summary>Parse the optional known-state startup flags: <c>--page &lt;n&gt;</c> (1-based),
    /// <c>--zoom &lt;percent&gt;</c> (e.g. 300 for 300%), and <c>--rail</c>. Unknown/malformed values are
    /// ignored; the PDF path is a separate positional argument.</summary>
    private static (int? Page, double? Zoom, bool Rail) ParseStartupFlags(string[] args)
    {
        int? page = null;
        double? zoom = null;
        bool rail = false;
        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--page" when i + 1 < args.Length && int.TryParse(
                        args[i + 1], System.Globalization.NumberStyles.Integer,
                        System.Globalization.CultureInfo.InvariantCulture, out var p):
                    page = p; i++; break;
                case "--zoom" when i + 1 < args.Length && double.TryParse(
                        args[i + 1], System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out var z):
                    zoom = z; i++; break;
                case "--rail":
                    rail = true; break;
            }
        }
        return (page, zoom, rail);
    }
}
