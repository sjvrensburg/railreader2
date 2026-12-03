using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using RailReader2.ViewModels;

namespace RailReader2.Views;

/// <summary>Shows a <see cref="TaskCard"/>; see that class. One instance lives in MainWindow and is
/// shown while <see cref="MainWindowViewModel.ActiveTaskCard"/> is set.</summary>
public partial class TaskCardView : UserControl
{
    private TaskCard? _card;
    private MainWindowViewModel? _vm;
    private readonly List<RadioButton> _choiceButtons = [];

    public TaskCardView()
    {
        InitializeComponent();
        InputBox.TextChanged += (_, _) =>
        {
            if (_card is null) return;
            _card.InputText = InputBox.Text;
            Refresh();
        };
    }

    /// <summary>Shows <paramref name="card"/> (null hides the view).</summary>
    public void Show(TaskCard? card, MainWindowViewModel vm)
    {
        if (_card is not null) _card.Changed -= OnCardChanged;
        _card = card;
        _vm = vm;
        IsVisible = card is not null;
        // A hidden card's buttons must not keep answering Enter (IsDefault hooks the window's keys).
        PrimaryButton.IsDefault = card is not null;
        if (card is null)
        {
            PrimaryButton.IsVisible = RestartButton.IsVisible = false;
            return;
        }
        card.Changed += OnCardChanged;

        TitleText.Text = card.Title;
        Avalonia.Automation.AutomationProperties.SetName(this, card.Title);

        ChoicesPanel.Children.Clear();
        _choiceButtons.Clear();
        for (int i = 0; i < card.Choices.Count; i++)
        {
            var choice = card.Choices[i];
            var content = new StackPanel { Spacing = 1 };
            content.Children.Add(new TextBlock { Text = choice.Label, TextWrapping = Avalonia.Media.TextWrapping.Wrap });
            if (choice.Detail is { } detail)
                content.Children.Add(new TextBlock { Text = detail, Opacity = 0.7, TextWrapping = Avalonia.Media.TextWrapping.Wrap });
            int index = i;
            var radio = new RadioButton
            {
                Content = content,
                GroupName = "TaskCardChoice",
                IsEnabled = choice.Enabled,
                IsChecked = i == card.SelectedChoice,
            };
            Avalonia.Automation.AutomationProperties.SetName(radio, choice.Label);
            radio.IsCheckedChanged += (_, _) =>
            {
                if (radio.IsChecked != true || _card is null) return;
                _card.SelectedChoice = index;
                Refresh();
            };
            _choiceButtons.Add(radio);
            ChoicesPanel.Children.Add(radio);
        }
        ChoicesPanel.IsVisible = card.Choices.Count > 0;

        InputPanel.IsVisible = card.InputLabel is not null;
        InputLabelText.Text = card.InputLabel;
        InputBox.PlaceholderText = card.InputPlaceholder;
        InputBox.Text = card.InputText;
        Avalonia.Automation.AutomationProperties.SetName(InputBox, card.InputLabel ?? "");

        Refresh();
        // Keyboard and screen-reader users land in the card, not behind it.
        Dispatcher.UIThread.Post(() =>
        {
            if (InputPanel.IsVisible) InputBox.Focus();
            else if (PrimaryButton.IsVisible) PrimaryButton.Focus();
            else CloseButton.Focus();
        }, DispatcherPriority.Loaded);
    }

    private void OnCardChanged() => Dispatcher.UIThread.Post(Refresh);

    private void Refresh()
    {
        if (_card is not { } card) return;
        BodyText.Text = card.Body;
        BodyText.IsVisible = card.Body.Length > 0;

        var primary = card.Done ? null : card.PrimaryLabel(card);
        PrimaryButton.IsVisible = primary is not null;
        PrimaryButton.Content = primary;
        PrimaryButton.IsEnabled = !card.IsBusy;
        foreach (var radio in _choiceButtons) radio.IsEnabled = !card.IsBusy && card.Choices[_choiceButtons.IndexOf(radio)].Enabled;
        InputBox.IsEnabled = !card.IsBusy;

        Progress.IsVisible = card.Progress is not null;
        Progress.Value = card.Progress ?? 0;
        StatusText.IsVisible = card.Status is not null;
        StatusText.Text = card.Status;

        RestartButton.IsVisible = card.OfferRestart && !card.IsBusy;
        // While busy, Close cancels the download first (MainWindowViewModel.CloseTaskCard).
        CloseButton.Content = card.IsBusy ? "Cancel" : "Close";
        if (card.OfferRestart && !card.IsBusy && RestartButton.IsVisible && !PrimaryButton.IsVisible)
            Dispatcher.UIThread.Post(() => RestartButton.Focus(), DispatcherPriority.Loaded);
    }

    private void OnPrimary(object? sender, RoutedEventArgs e) => _vm?.RunTaskCardPrimary();

    private void OnRestart(object? sender, RoutedEventArgs e) => _vm?.RestartApp();

    private void OnClose(object? sender, RoutedEventArgs e) => _vm?.CloseTaskCard();
}
