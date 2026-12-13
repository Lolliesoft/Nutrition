using CalorieContext.Core;

namespace CalorieContext.Mobile;

internal sealed class WeightDiaryReviewRow(WeightDiaryChange change, bool useWindows)
{
    private static readonly string[] Choices = ["Keep Android", "Use Windows"];

    internal WeightDiaryChange Change { get; } = change;
    public string Date => Change.Day.ToString("D");
    public string LocalAmount => WeightDiaryTransfer.Display(Change.Local);
    public string IncomingAmount => WeightDiaryTransfer.Display(Change.Incoming);
    public string[] Options => Choices;
    public int SelectedIndex { get; set; } = useWindows ? 1 : 0;
    public string ChoiceDescription => $"Weight check-in to keep for {Change.Day:d}";
}

public partial class WeightDiaryReviewPage : ContentPage
{
    private readonly Action<IReadOnlyDictionary<DateOnly, WeightDiaryChoice>> confirm;
    private readonly WeightDiaryReviewRow[] rows;
    private bool closing;

    internal WeightDiaryReviewPage(IReadOnlyList<WeightDiaryChange> changes,
        IReadOnlyDictionary<DateOnly, WeightDiaryChoice>? previous, Action<IReadOnlyDictionary<DateOnly, WeightDiaryChoice>> confirm)
    {
        this.confirm = confirm;
        InitializeComponent();
        rows = changes.Select(change => new WeightDiaryReviewRow(change,
            previous?.GetValueOrDefault(change.Day).UseIncoming ?? change.Local is null)).ToArray();
        Days.ItemsSource = rows;
    }

    private async void ConfirmClicked(object? sender, EventArgs e)
    {
        if (closing)
            return;
        closing = true;
        try
        {
            confirm(rows.ToDictionary(row => row.Change.Day, row => new WeightDiaryChoice(row.Change, row.SelectedIndex == 1)));
            await Navigation.PopAsync();
        }
        finally { closing = false; }
    }
}
