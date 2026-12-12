using CalorieContext.Core;

namespace CalorieContext.Mobile;

internal sealed class DiaryNoteReviewRow(DiaryNoteChange change, bool useWindows)
{
    private static readonly string[] Choices = ["Keep Android", "Use Windows"];

    internal DiaryNoteChange Change { get; } = change;
    public string Date => Change.Day.ToString("D");
    public string LocalText => Change.LocalText switch { null => "No note", "" => "Note cleared", var text => text };
    public string IncomingText => Change.IncomingText.Length == 0 ? "Note cleared" : Change.IncomingText;
    public string[] Options => Choices;
    public int SelectedIndex { get; set; } = useWindows ? 1 : 0;
    public string ChoiceDescription => $"Note to keep for {Change.Day:d}";
}

public partial class DiaryNoteReviewPage : ContentPage
{
    private readonly Action<IReadOnlyDictionary<DateOnly, DiaryNoteChoice>> confirm;
    private readonly DiaryNoteReviewRow[] rows;
    private bool closing;

    internal DiaryNoteReviewPage(IReadOnlyList<DiaryNoteChange> changes,
        IReadOnlyDictionary<DateOnly, DiaryNoteChoice>? previous, Action<IReadOnlyDictionary<DateOnly, DiaryNoteChoice>> confirm)
    {
        this.confirm = confirm;
        InitializeComponent();
        rows = changes.Select(change => new DiaryNoteReviewRow(change,
            previous?.GetValueOrDefault(change.Day).UseIncoming ?? change.LocalText is null)).ToArray();
        Days.ItemsSource = rows;
    }

    private async void ConfirmClicked(object? sender, EventArgs e)
    {
        if (closing)
            return;
        closing = true;
        try
        {
            confirm(rows.ToDictionary(row => row.Change.Day, row => new DiaryNoteChoice(row.Change, row.SelectedIndex == 1)));
            await Navigation.PopAsync();
        }
        finally { closing = false; }
    }
}
