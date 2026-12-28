using Avalonia.Controls;
using Avalonia.Interactivity;
using RailReader.Core.Services;
using RailReader2.Views;

namespace RailReader2.UiTests;

public class SettingsTests
{
    private static SettingsWindow OpenSettings(AppSession app)
    {
        var settings = new SettingsWindow { DataContext = app.Vm };
        settings.Show(app.Window);
        UiThread.Pump();
        return settings;
    }

    [Theory]
    [InlineData(false, 5)]
    [InlineData(true, 12)]
    public void Every_page_opens(bool advanced, int expectedPages) => UiThread.Run(() =>
    {
        using var app = new AppSession();
        var settings = OpenSettings(app);
        settings.FindIn<ToggleSwitch>("AdvancedToggle").IsChecked = advanced;
        UiThread.Pump();

        var tabs = settings.FindIn<TabControl>("MainTabControl");
        var pages = tabs.Items.OfType<TabItem>().Where(t => t.IsVisible).ToList();
        Assert.Equal(expectedPages, pages.Count);
        foreach (var page in pages)
        {
            settings.SelectTab((string)page.Header!);
            UiThread.Pump(4);
            Assert.Same(page, tabs.SelectedItem);
            var content = Assert.IsAssignableFrom<Control>(page.Content);
            Assert.True(content.IsEffectivelyVisible && content.Bounds.Height > 0, $"{page.Header} shows nothing.");
        }
        settings.Close();
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Reset_changes_settings_only_when_confirmed(bool confirm) => UiThread.Run(() =>
    {
        using var app = new AppSession();
        var defaults = new AppConfig();
        app.Vm.AppConfig.RailZoomThreshold = defaults.RailZoomThreshold + 2;
        app.Vm.AppConfig.UiFontScale = 1.5f;
        var settings = OpenSettings(app);

        Click(settings.FindButton("Reset All to Defaults"));
        var dialog = Assert.IsType<ConfirmDialog>(Assert.Single(settings.OwnedWindows));
        Click(dialog.FindButton(confirm ? "Reset All" : "Cancel"));

        Assert.Empty(settings.OwnedWindows);
        Assert.Equal(confirm ? defaults.RailZoomThreshold : defaults.RailZoomThreshold + 2, app.Vm.AppConfig.RailZoomThreshold);
        Assert.Equal(confirm ? defaults.UiFontScale : 1.5f, app.Vm.AppConfig.UiFontScale);
        settings.Close();
    });

    private static void Click(Button button)
    {
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        UiThread.Pump();
    }
}
