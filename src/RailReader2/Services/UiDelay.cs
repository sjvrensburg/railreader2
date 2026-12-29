using Avalonia.Threading;

namespace RailReader2.Services;

/// <summary>Runs an action once on the UI thread after a delay, unless disposed first (on the UI thread).
/// A thread-pool timer that posts, rather than a <see cref="DispatcherTimer"/>, whose every tick costs the
/// UI thread many milliseconds on X11.</summary>
internal sealed class UiDelay : IDisposable
{
    private readonly Timer _timer;
    private readonly TimeSpan _delay;
    private int _run; // a restart or disposal outdates a tick already posted

    public UiDelay(TimeSpan delay, Action action)
    {
        _delay = delay;
        _timer = new Timer(_ =>
        {
            int run = Volatile.Read(ref _run);
            Dispatcher.UIThread.Post(() => { if (run == _run) action(); });
        });
        Restart();
    }

    public void Restart()
    {
        Interlocked.Increment(ref _run);
        _timer.Change(_delay, Timeout.InfiniteTimeSpan);
    }

    public void Dispose()
    {
        Interlocked.Increment(ref _run);
        _timer.Dispose();
    }
}
