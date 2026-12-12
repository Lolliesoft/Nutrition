using CalorieContext.Core;

namespace CalorieContext.Mobile;

internal sealed class WaterDiaryReviewRow(WaterDiaryChange change, bool useWindows)
{
    private static readonly string[] Choices = ["Keep Android", "Use Windows"];

    internal WaterDiaryChange Change { get; } = change;
    public string Date => Change.Day.ToString("D");
    public string LocalAmount => Change.LocalMillilitres is long total ? WaterEntry.Format(total) : "None logged";
    public string IncomingAmount => WaterEntry.Format(Change.IncomingMillilitres);
    public string[] Options => Choices;
    public int SelectedIndex { get; set; } = useWindows ? 1 : 0;
    public string ChoiceDescription => $"Water total to keep for {Change.Day:d}";
}

public partial class WaterDiaryReviewPage : ContentPage
{
    private readonly Action<IReadOnlyDictionary<DateOnly, WaterDiaryChoice>> confirm;
    private readonly WaterDiaryReviewRow[] rows;
    private bool closing;

    internal WaterDiaryReviewPage(IReadOnlyList<WaterDiaryChange> changes,
        IReadOnlyDictionary<DateOnly, WaterDiaryChoice>? previous, Action<IReadOnlyDictionary<DateOnly, WaterDiaryChoice>> confirm)
    {
        this.confirm = confirm;
        InitializeComponent();
        rows = changes.Select(change => new WaterDiaryReviewRow(change,
            previous?.GetValueOrDefault(change.Day).UseIncoming ?? change.LocalMillilitres is null)).ToArray();
        Days.ItemsSource = rows;
    }

    private async void ConfirmClicked(object? sender, EventArgs e)
    {
        if (closing)
            return;
        closing = true;
        try
        {
            confirm(rows.ToDictionary(row => row.Change.Day, row => new WaterDiaryChoice(row.Change, row.SelectedIndex == 1)));
            await Navigation.PopAsync();
        }
        finally { closing = false; }
    }
}
