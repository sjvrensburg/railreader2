using System.Collections.ObjectModel;
using RailReader2.Services;

namespace RailReader2.ViewModels;

/// <summary>How much a <see cref="Notice"/> matters, which decides its look and how long it stays.</summary>
public enum NoticeKind
{
    /// <summary>Something finished, or an action couldn't be done and why. Goes away by itself.</summary>
    Info,
    /// <summary>Something to decide or to know about. Stays until the reader answers or closes it.</summary>
    Attention,
    /// <summary>Something failed. Stays until the reader closes it.</summary>
    Error,
}

/// <summary>A message card in the corner of the reading area (<see cref="Views.NoticesView"/>).</summary>
public sealed class Notice(string message, NoticeKind kind, IReadOnlyList<MainWindowViewModel.ToastButton> buttons)
{
    public string Message { get; } = message;
    public NoticeKind Kind { get; } = kind;
    public IReadOnlyList<MainWindowViewModel.ToastButton> Buttons { get; } = buttons;

    internal UiDelay? Timer;
}

public sealed partial class MainWindowViewModel
{
    // Two ways to tell the reader something:
    //  - ShowStatusToast: one line in the status bar for a few seconds. For feedback nobody needs to see: the
    //    result is on the page anyway ("Colour: Sepia"), or it is a hint about what the pointer is over.
    //  - ShowNotice: a card over the corner of the page. For everything the reader would be worse off for
    //    missing: failures, questions, finished jobs, and why the thing they just asked for didn't happen.

    /// <summary>The cards on screen, oldest first.</summary>
    public ObservableCollection<Notice> Notices { get; } = [];

    /// <summary>More would cover the page; the oldest passing one makes room.</summary>
    public const int MaxNotices = 4;

    /// <summary>How long an <see cref="NoticeKind.Info"/> card stays; restarted when the pointer leaves it.</summary>
    public static TimeSpan InfoNoticeDuration { get; set; } = TimeSpan.FromSeconds(8);

    /// <summary>Shows a card with <paramref name="message"/> and link-style <paramref name="buttons"/>, each of
    /// which also closes it. The same message again replaces the shown card, so its buttons and time are new.
    /// UI thread only.</summary>
    public void ShowNotice(string message, NoticeKind kind = NoticeKind.Info, params ToastButton[] buttons)
    {
        if (_disposed) return;
        if (Notices.FirstOrDefault(n => n.Message == message) is { } same)
        {
            // Repeated on every wheel notch, some of these: only start its time again, don't rebuild the card.
            if (same.Kind == kind && buttons.Length == 0 && same.Buttons.Count == 0)
            {
                same.Timer?.Restart();
                return;
            }
            DismissNotice(same);
        }
        while (Notices.Count >= MaxNotices)
            DismissNotice(Notices.FirstOrDefault(n => n.Kind == NoticeKind.Info)
                ?? Notices.FirstOrDefault(n => n.Kind == NoticeKind.Attention) ?? Notices[0]);
        var notice = new Notice(message, kind, buttons);
        Notices.Add(notice);
        ResumeNoticeTimer(notice);
    }

    public void DismissNotice(Notice notice)
    {
        HoldNotice(notice);
        Notices.Remove(notice);
    }

    /// <summary>Closes every card, e.g. for a screenshot.</summary>
    public void DismissAllNotices()
    {
        foreach (var notice in Notices.ToList()) DismissNotice(notice);
    }

    /// <summary>Keeps a card on screen while the reader points at it.</summary>
    internal void HoldNotice(Notice notice)
    {
        notice.Timer?.Dispose();
        notice.Timer = null;
    }

    internal void ResumeNoticeTimer(Notice notice)
    {
        if (notice.Kind != NoticeKind.Info || notice.Timer is not null || !Notices.Contains(notice)) return;
        notice.Timer = new UiDelay(InfoNoticeDuration, () =>
        {
            // While the reader is in another program the card waits: a finished export is news on return.
            if (IsAppInFront()) DismissNotice(notice);
            else notice.Timer?.Restart();
        });
    }

    private static bool IsAppInFront()
        => Avalonia.Application.Current?.ApplicationLifetime is not Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime app
           || app.Windows.Any(w => w.IsActive);

    /// <summary>Closes the card and runs the action the reader chose.</summary>
    internal void InvokeNoticeAction(Notice notice, ToastButton button)
    {
        if (!Notices.Contains(notice)) return;
        DismissNotice(notice);
        button.Run();
    }

    /// <summary>The controller's own passing messages. Free pan has a banner on the page instead
    /// (<see cref="FreePanCueFor"/>), and the empty message it ends with would blank the status bar.</summary>
    private void OnControllerStatusMessage(string message)
    {
        if (message.Length == 0 || message.StartsWith("Free pan", StringComparison.Ordinal)) return;
        // Core reports a page it couldn't draw the same way as passing news; that one the reader must see.
        if (message.Contains("could not be rendered", StringComparison.Ordinal)) ShowNotice(message, NoticeKind.Attention);
        else ShowStatusToast(message);
    }
}
