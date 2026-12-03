namespace RailReader2.ViewModels;

/// <summary>One option of a <see cref="TaskCard"/> (shown as a radio button).</summary>
public sealed record TaskCardChoice(string Label, string? Detail = null, bool Enabled = true);

/// <summary>
/// A small, focused task shown over the main window (<see cref="Views.TaskCardView"/>) — what a toast's
/// action opens instead of a page of Settings: just the one choice or input the toast was about, a
/// determinate progress bar for anything it downloads, and a Restart now button when the change needs
/// a restart. Built by the factories in <c>MainWindowViewModel.TaskCards.cs</c>; the view re-reads it
/// on <see cref="Changed"/>.
/// </summary>
public sealed class TaskCard
{
    public required string Title { get; init; }

    /// <summary>The explanation under the title. Can change (e.g. after a choice).</summary>
    public string Body { get; set; } = "";

    public IReadOnlyList<TaskCardChoice> Choices { get; init; } = [];

    /// <summary>Index into <see cref="Choices"/>, or -1.</summary>
    public int SelectedChoice { get; set; } = -1;

    /// <summary>When set, the card shows a text box with this label.</summary>
    public string? InputLabel { get; init; }
    public string? InputPlaceholder { get; init; }
    public string? InputText { get; set; }

    /// <summary>The primary button's label for the current state (it may depend on the selected
    /// choice), or null for no primary button.</summary>
    public Func<TaskCard, string?> PrimaryLabel { get; init; } = static _ => null;

    /// <summary>Runs the primary action. It reports through <see cref="Report"/>; when it returns the
    /// card is <see cref="Done"/>. Runs on the UI thread (await downloads inside it).</summary>
    public Func<TaskCard, CancellationToken, Task>? Primary { get; init; }

    /// <summary>Close the card as soon as the primary action succeeds (settings that apply at once).</summary>
    public bool CloseWhenDone { get; init; }

    // --- Live state, written by the primary action through Report ---

    public string? Status { get; private set; }

    /// <summary>0..1 while downloading; null hides the bar.</summary>
    public double? Progress { get; private set; }

    public bool IsBusy { get; internal set; }

    /// <summary>The primary action finished; the primary button is hidden.</summary>
    public bool Done { get; internal set; }

    /// <summary>Show Restart now — the change takes effect after a restart.</summary>
    public bool OfferRestart { get; private set; }

    /// <summary>Raised on the UI thread whenever the card's state changes.</summary>
    public event Action? Changed;

    public void Report(string? status = null, double? progress = null, bool offerRestart = false)
    {
        Status = status;
        Progress = progress;
        OfferRestart = offerRestart;
        Changed?.Invoke();
    }

    internal void RaiseChanged() => Changed?.Invoke();

    internal CancellationTokenSource? Cts { get; set; }
}
