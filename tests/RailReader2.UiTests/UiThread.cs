using System.Collections.Concurrent;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.ExceptionServices;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Threading;
using RailReader.Core;
using RailReader.Core.Services;
using RailReader2;

// One Avalonia application per process, with one UI thread.
[assembly: Xunit.CollectionBehavior(DisableTestParallelization = true)]

namespace RailReader2.UiTests;

/// <summary>The thread that owns the headless Avalonia application. Every test body runs on it through
/// <see cref="Run"/>, and moves time forward itself with <see cref="Pump"/> or <see cref="WaitFor"/>.</summary>
internal static class UiThread
{
    private static readonly BlockingCollection<Action> s_jobs = new();

    public static RecentLog Log { get; } = new();

    /// <summary>The app's config folder during the tests: a fresh temporary one, never the developer's.</summary>
    public static string ConfigDir { get; } = Directory.CreateTempSubdirectory("railreader2-ui-tests-").FullName;

    // Not a static constructor: the new thread uses this class, and would wait for a constructor that is
    // itself waiting for the thread.
    private static readonly Lazy<bool> s_started = new(Start);

    private static bool Start()
    {
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try { StartApp(); ready.SetResult(); }
            catch (Exception ex) { ready.SetException(ex); return; }
            foreach (var job in s_jobs.GetConsumingEnumerable()) job();
        }) { IsBackground = true, Name = "Avalonia UI (tests)" };
        if (OperatingSystem.IsWindows()) thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        ready.Task.GetAwaiter().GetResult();
        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            try { Directory.Delete(ConfigDir, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        };
        return true;
    }

    private static void StartApp()
    {
        // The app has no setting for its config folder (it ignores XDG_CONFIG_HOME), so use Core's own test
        // hook, which is internal. Without this the tests would write to the developer's real settings and
        // annotations, so refuse to start if it stops working.
        typeof(AppConfig).GetMethod("OverrideConfigDirForTesting", BindingFlags.Static | BindingFlags.NonPublic)
            ?.Invoke(null, [ConfigDir]);
        if (AppConfig.ConfigDir != ConfigDir)
            throw new InvalidOperationException("Could not redirect AppConfig.ConfigDir; not running UI tests against the real one.");

        Environment.SetEnvironmentVariable("RR_DISABLE_LIBRARY_INDEX", "1");
        Environment.SetEnvironmentVariable("RR_DISABLE_UPDATES", "1");
        RailReaderLogging.Logger = Log;
        PdfiumResolver.Initialize();
        AppBuilder.Configure<App>()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
            .UseSkia()
            .WithInterFont()
            .SetupWithoutStarting();
        SynchronizationContext.SetSynchronizationContext(new AvaloniaSynchronizationContext());
    }

    /// <summary>Runs <paramref name="body"/> on the UI thread and rethrows whatever it throws, after
    /// printing the recent log.</summary>
    public static void Run(Action body)
    {
        _ = s_started.Value;
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        s_jobs.Add(() =>
        {
            Log.Clear();
            try { body(); done.SetResult(); }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"UI test failed: {ex}{Environment.NewLine}Recent log:{Environment.NewLine}{Log}");
                done.SetException(ex);
            }
        });
        try { done.Task.GetAwaiter().GetResult(); }
        catch (Exception ex) { ExceptionDispatchInfo.Capture(ex).Throw(); }
    }

    /// <summary>Runs queued work and draws <paramref name="frames"/> frames.</summary>
    public static void Pump(int frames = 10)
    {
        for (int i = 0; i < frames; i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            Thread.Sleep(5);
        }
    }

    /// <summary>Pumps until <paramref name="condition"/> holds; fails the test if it never does.</summary>
    public static void WaitFor(Func<bool> condition, string what, int seconds = 30)
    {
        var clock = Stopwatch.StartNew();
        while (!condition())
        {
            if (clock.Elapsed.TotalSeconds > seconds) Assert.Fail($"Timed out after {seconds} s waiting for {what}.");
            Pump(1);
        }
    }

    /// <summary>Pumps until the task ends, and rethrows its exception.</summary>
    public static void Wait(Task task, string what)
    {
        WaitFor(() => task.IsCompleted, what);
        task.GetAwaiter().GetResult();
    }
}
