using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.VisualTree;
using RailReader2.Controls;
using RailReader2.ViewModels;
using RailReader2.Views;

namespace RailReader2.UiTests;

/// <summary>The side panel at normal and at the largest text size, down to a short window.</summary>
public class SidePanelLayoutTests
{
    public static TheoryData<double, float> Sizes => new()
    {
        { 500, 1f }, { 500, 2f }, { 900, 1f }, { 900, 2f },
    };

    [Theory, MemberData(nameof(Sizes))]
    public void The_open_section_is_in_view_with_room_for_content(double height, float scale) => UiThread.Run(() =>
    {
        using var app = new AppSession(1000, height, scale);
        app.Open(app.WritePdf());
        var panel = app.Find<OutlinePanel>();

        foreach (var pane in Enum.GetValues<SidePane>())
        {
            app.Vm.ShowPane(pane);
            UiThread.Pump();
            var section = panel.GetVisualDescendants().OfType<Expander>().Single(e => e.IsExpanded);
            var place = section.BoundsIn(panel);
            Assert.True(place.Top >= -1 && place.Bottom <= panel.Bounds.Height + 2,
                $"{pane} is at {place.Top:F0}..{place.Bottom:F0} in a panel {panel.Bounds.Height:F0} high.");
            var content = (Control)section.Content!;
            Assert.True(content.Bounds.Height >= 100 * scale, $"{pane} has only {content.Bounds.Height:F0} px for its content.");
        }
    });

    [Theory, MemberData(nameof(Sizes))]
    public void Portals_checkboxes_do_not_overlap(double height, float scale) => UiThread.Run(() =>
    {
        using var app = new AppSession(1000, height, scale);
        app.Open(app.WritePdf());
        app.Vm.ShowPane(SidePane.Portals);
        UiThread.Pump();

        var view = app.Find<PortalsView>();
        var boxes = view.GetVisualDescendants().OfType<CheckBox>().ToList();
        Assert.Equal(4, boxes.Count);
        var places = boxes.Select(b => b.BoundsIn(view)).OrderBy(b => b.Top).ToList();
        for (int i = 1; i < places.Count; i++)
            Assert.True(places[i].Top >= places[i - 1].Bottom, $"Checkbox {i + 1} starts at {places[i].Top:F0}, above {places[i - 1].Bottom:F0}.");
    });

    [Theory]
    [InlineData(1f)]
    [InlineData(2f)]
    public void Buttons_are_as_large_as_their_labels(float scale) => UiThread.Run(() =>
    {
        using var app = new AppSession(1000, 900, scale);
        app.Open(app.WritePdf());

        app.Vm.ShowPane(SidePane.Index);
        UiThread.Pump();
        AssertNotClipped(app.Find<Button>("ScanAllButton"));

        app.Vm.ShowPane(SidePane.Portals);
        UiThread.Pump();
        AssertNotClipped(app.Find<Button>("PopOutButton"));

        app.Vm.ShowPane(SidePane.Search);
        UiThread.Pump();
        var search = app.Find<SearchView>();
        search.FindIn<TextBlock>("SearchMatchCount").Text = "7 of 97";
        UiThread.Pump();
        foreach (var name in new[] { "CaseSensitiveToggle", "RegexToggle", "PrevMatchBtn", "NextMatchBtn" })
        {
            var button = search.FindIn<Button>(name);
            AssertNotClipped(button);
            Assert.True(button.BoundsIn(search).Right <= search.Bounds.Width, $"{name} runs off the panel.");
        }
    });

    private static void AssertNotClipped(Button button)
    {
        var presenter = button.FindIn<ContentPresenter>();
        var label = presenter.GetVisualDescendants().OfType<Control>().First(c => c is TextBlock or Icon);
        var needed = label is TextBlock text
            ? new Size(text.TextLayout.Width, text.TextLayout.Height)
            : new Size(label.Width, label.Height);
        Assert.True(button.Bounds.Width >= needed.Width && button.Bounds.Height >= needed.Height,
            $"{button.Name} is {button.Bounds.Size} but its label needs {needed}.");
    }
}
