using System.Reflection;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using RailReader2.Services;

namespace RailReader2.Views;

public partial class AboutDialog : Window
{
    private string? _logFilePath;

    public AboutDialog()
    {
        InitializeComponent();
        DialogStacking.KeepAboveFullscreenOwner(this);
        var version = Assembly.GetExecutingAssembly()
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            ?? Assembly.GetExecutingAssembly().GetName().Version?.ToString()
            ?? "unknown";
        VersionText.Text = $"Version {version}";
    }

    /// <summary>
    /// Sets the layout-detection model name displayed in the dialog. Call before ShowDialog.
    /// </summary>
    public void SetActiveLayoutModel(string? name)
    {
        ActiveModelText.Text = $"Layout detection: {name ?? "unknown"}";
    }

    /// <summary>
    /// Sets the log file path displayed in the dialog. Call before ShowDialog.
    /// </summary>
    public void SetLogFilePath(string? path)
    {
        _logFilePath = path;
        if (path is not null)
        {
            LogPathPanel.IsVisible = true;
            LogPathText.Text = path;
        }
    }

    private void OnCopyLogPath(object? sender, RoutedEventArgs e) => UiTask.Run("About: Copy log path", async () =>
    {
        if (_logFilePath is null) return;
        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
        if (clipboard is not null)
        {
            await clipboard.SetTextAsync(_logFilePath);
            if (sender is Button btn && btn.Content is TextBlock tb)
            {
                tb.Opacity = 1.0;
                await Task.Delay(500);
                tb.Opacity = 0.5;
            }
        }
    });
}
