using Avalonia.Controls;
using Avalonia.VisualTree;
using RailReader2.Views;
using Xunit;

namespace RailReader2.UiTests;

public class SettingsWindowTests
{
    [Fact]
    public void EveryPageOpens() => UiThread.Run(() =>
    {
        using var app = new AppSession();
        var settings = new SettingsWindow { DataContext = app.Vm, FontSize = app.Vm.CurrentFontSize };
        settings.Show();
        try
        {
            UiThread.Pump();
            var tabs = settings.GetVisualDescendants().OfType<TabControl>().First(t => t.Name == "MainTabControl");
            Assert.True(tabs.ItemCount > 5);
            foreach (var page in tabs.Items.OfType<TabItem>())
            {
                settings.SelectTab((string)page.Header!); // reveals the advanced pages
                UiThread.Pump(3);
                var content = Assert.IsAssignableFrom<Control>(page.Content);
                Assert.Same(page, tabs.SelectedItem);
                Assert.True(content.Bounds.Height > 0, $"The page '{page.Header}' is empty.");
            }
        }
        finally { settings.Close(); }
    });
}
