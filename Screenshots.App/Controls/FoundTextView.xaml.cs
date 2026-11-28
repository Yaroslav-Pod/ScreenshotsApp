using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Screenshots.App.ViewModels;

namespace Screenshots.App.Controls;

/// <summary>
/// Shows a <see cref="DisplayedText"/>: the text, and the places in it to mark. The text and the marks are set together,
/// so the marks never refer to another text. The marks are ranges of the one <see cref="TextHighlighter"/> of the text block.
/// </summary>
public sealed partial class FoundTextView : UserControl
{
    public static readonly DependencyProperty DisplayedProperty = DependencyProperty.Register(
        nameof(Displayed),
        typeof(DisplayedText),
        typeof(FoundTextView),
        new PropertyMetadata(DisplayedText.Empty, (d, _) => ((FoundTextView)d).Show()));

    public FoundTextView()
    {
        InitializeComponent();
    }

    public DisplayedText Displayed
    {
        get => (DisplayedText)GetValue(DisplayedProperty);
        set => SetValue(DisplayedProperty, value);
    }

    /// <summary>The text the user has selected, or empty. A page checks it before it takes Ctrl+C for "copy all".</summary>
    public string SelectedText => Block.SelectedText;

    // The old marks go first: a mark that is longer than the new text would be an error.
    private void Show()
    {
        var shown = Displayed ?? DisplayedText.Empty;
        Highlighter.Ranges.Clear();
        Block.Text = shown.Text;
        foreach (var range in shown.Ranges)
        {
            if (range.Start >= 0 && range.Length > 0 && range.Start + range.Length <= shown.Text.Length)
            {
                Highlighter.Ranges.Add(new TextRange { StartIndex = range.Start, Length = range.Length });
            }
        }
    }
}
