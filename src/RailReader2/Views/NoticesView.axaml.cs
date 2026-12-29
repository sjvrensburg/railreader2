using System.Collections.Specialized;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using RailReader2.ViewModels;

namespace RailReader2.Views;

/// <summary>Shows <see cref="MainWindowViewModel.Notices"/> as cards, and the status toast as one more card
/// while the status bar that normally shows it is hidden (fullscreen).</summary>
public partial class NoticesView : UserControl
{
    // At the default text size; it grows with the reader's, or large text would get two words a line.
    private const double CardWidthInEms = 26;

    private readonly Dictionary<Notice, Control> _cards = [];
    private MainWindowViewModel? _vm;
    private Control? _toastCard;

    public NoticesView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => Attach(DataContext as MainWindowViewModel);
    }

    private void Attach(MainWindowViewModel? vm)
    {
        if (ReferenceEquals(vm, _vm)) return;
        if (_vm is not null)
        {
            _vm.Notices.CollectionChanged -= OnNoticesChanged;
            _vm.PropertyChanged -= OnVmPropertyChanged;
        }
        _vm = vm;
        if (vm is not null)
        {
            vm.Notices.CollectionChanged += OnNoticesChanged;
            vm.PropertyChanged += OnVmPropertyChanged;
        }
        Sync();
        SyncToast();
    }

    /// <summary>Hidden while empty, or its margins would swallow clicks in the page's corner.</summary>
    private void ShowIfAny()
    {
        Scroller.IsVisible = Cards.Children.Count > 0;
        Scroller.ScrollToEnd();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == FontSizeProperty)
            foreach (var card in Cards.Children) card.MaxWidth = FontSize * CardWidthInEms;
    }

    private void OnNoticesChanged(object? sender, NotifyCollectionChangedEventArgs e) => Sync();

    private void OnVmPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(MainWindowViewModel.StatusToast) or nameof(MainWindowViewModel.StatusToastButtons)
            or nameof(MainWindowViewModel.IsStatusBarVisible))
            SyncToast();
    }

    private void Sync()
    {
        foreach (var (notice, card) in _cards.ToList())
        {
            if (_vm?.Notices.Contains(notice) == true) continue;
            RemoveCard(card);
            _cards.Remove(notice);
        }
        if (_vm is not { } vm) { ShowIfAny(); return; }
        foreach (var notice in vm.Notices)
        {
            if (_cards.ContainsKey(notice)) continue;
            var card = BuildCard(notice.Message, notice.Kind, notice.Buttons,
                button => vm.InvokeNoticeAction(notice, button), () => vm.DismissNotice(notice));
            card.PointerEntered += (_, _) => vm.HoldNotice(notice);
            card.PointerExited += (_, _) => vm.ResumeNoticeTimer(notice);
            _cards[notice] = card;
            Cards.Children.Insert(_toastCard is null ? Cards.Children.Count : Cards.Children.Count - 1, card);
        }
        ShowIfAny();
    }

    private void SyncToast()
    {
        if (_toastCard is { } old) RemoveCard(old);
        _toastCard = null;
        if (_vm is { IsStatusBarVisible: false, StatusToast: { Length: > 0 } message } vm)
        {
            _toastCard = BuildCard(message, NoticeKind.Info, vm.StatusToastButtons, vm.InvokeStatusToastAction, close: null);
            Cards.Children.Add(_toastCard);
        }
        ShowIfAny();
    }

    /// <summary>A closed card must not take the keyboard with it: the rail keys would stop working.</summary>
    private void RemoveCard(Control card)
    {
        bool hadFocus = card.IsKeyboardFocusWithin;
        Cards.Children.Remove(card);
        if (hadFocus && TopLevel.GetTopLevel(this) is MainWindow window) window.OnViewportFocusRequested();
    }

    private Border BuildCard(string message, NoticeKind kind, IReadOnlyList<MainWindowViewModel.ToastButton> buttons,
        Action<MainWindowViewModel.ToastButton> run, Action? close)
    {
        var text = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        var content = new StackPanel { Spacing = 6, Margin = new Thickness(12, 10) };
        content.Children.Add(text);
        if (buttons.Count > 0)
        {
            var actions = new WrapPanel { ItemSpacing = 16, LineSpacing = 4 };
            foreach (var button in buttons)
            {
                // A Button styled as a link, so it is keyboard- and AT-SPI/UIA-actionable.
                var link = new Button
                {
                    Content = new TextBlock { Text = button.Label, TextDecorations = TextDecorations.Underline },
                };
                link.Classes.Add("link");
                link.Bind(ForegroundProperty, link.GetResourceObservable("SystemControlForegroundAccentBrush"));
                AutomationProperties.SetName(link, button.Label);
                link.Click += (_, _) => run(button);
                actions.Children.Add(link);
            }
            content.Children.Add(actions);
        }

        // The stripe carries the kind for the eye, the name carries it for a screen reader.
        var stripe = new Border
        {
            Width = 5,
            CornerRadius = new CornerRadius(5, 0, 0, 5),
            Background = new SolidColorBrush(kind switch
            {
                NoticeKind.Error => Color.FromRgb(214, 60, 60),
                NoticeKind.Attention => Color.FromRgb(230, 150, 0),
                _ => Color.FromRgb(66, 133, 244),
            }),
        };
        var row = new DockPanel();
        DockPanel.SetDock(stripe, Dock.Left);
        row.Children.Add(stripe);
        if (close is not null)
        {
            var x = new Button
            {
                Content = new RailReader2.Controls.Icon { Data = Application.Current?.FindResource("IconClose") as Geometry },
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 4, 4, 0),
                BorderThickness = default,
            };
            x.Classes.Add("toolBtn");
            ToolTip.SetTip(x, "Close");
            AutomationProperties.SetName(x, "Close message");
            x.Click += (_, _) => close();
            DockPanel.SetDock(x, Dock.Right);
            row.Children.Add(x);
        }
        row.Children.Add(content);

        var card = new Border { Child = row, MaxWidth = FontSize * CardWidthInEms, HorizontalAlignment = HorizontalAlignment.Left };
        card.Classes.Add("notice");
        AutomationProperties.SetName(card, kind == NoticeKind.Error ? $"Error: {message}" : message);
        AutomationProperties.SetLiveSetting(card, kind == NoticeKind.Error ? AutomationLiveSetting.Assertive : AutomationLiveSetting.Polite);
        return card;
    }
}
