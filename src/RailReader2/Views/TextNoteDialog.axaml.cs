using Avalonia.Controls;
using Avalonia.Interactivity;
using RailReader2.Controls;
using RailReader2.Services;

namespace RailReader2.Views;

public partial class TextNoteDialog : Window
{
    private readonly TextBoxSpellCheck _spellCheck;

    public TextNoteDialog()
    {
        InitializeComponent();
        DialogStacking.KeepAboveFullscreenOwner(this);
        _spellCheck = TextBoxSpellCheck.Attach(NoteTextBox, SpellCheckService.Shared);
        _spellCheck.Changed += UpdateSpellingStatus;
        DialogKeyboard.FocusOnOpen(this, NoteTextBox);
        // No Enter handler — the note box is multiline.
        DialogKeyboard.EnableEscEnterClose<string?>(this, cancelResult: null, confirmResult: null);
    }

    public TextNoteDialog(string existingText) : this()
    {
        NoteTextBox.Text = existingText;
    }

    // Size follows the UI font scale (420x260 at the 14-pt base), so the status line never truncates.
    protected override void OnPropertyChanged(Avalonia.AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == FontSizeProperty && change.NewValue is double fs && fs > 0)
        {
            Width = fs * 30;
            Height = fs * 18.6;
            MinWidth = fs * 21.4;
            MinHeight = fs * 12.9;
        }
    }

    private void UpdateSpellingStatus()
    {
        var service = SpellCheckService.Shared;
        string text;
        if (!service.Enabled || string.IsNullOrWhiteSpace(NoteTextBox.Text))
            text = "";
        else if (service.LoadError is not null)
            text = "Spell check unavailable (see Settings ▸ Spelling)";
        else if (!service.IsReady)
            text = "";
        else
            text = _spellCheck.Misspellings.Count switch
            {
                0 => "No spelling issues",
                1 => "1 possible misspelling · F7 to review",
                var n => $"{n} possible misspellings · F7 to review",
            };
        if (SpellingStatus.Text != text) SpellingStatus.Text = text;
    }

    private void OnOkClick(object? sender, RoutedEventArgs e) => Close(NoteTextBox.Text);

    private void OnCancelClick(object? sender, RoutedEventArgs e) => Close(null as string);
}
