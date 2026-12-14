using CalorieContext.Core;

namespace CalorieContext.Mobile;

internal sealed class ActivityDiaryReviewRow(ActivityDiaryChange change, bool useWindows)
{
    private static readonly string[] Choices = ["Keep Android", "Use Windows"];

    internal ActivityDiaryChange Change { get; } = change;
    public string Date => Change.Day.ToString("D");
    public string LocalActivity => ActivityDiaryTransfer.Display(Change.Local, Change.Day);
    public string IncomingActivity => ActivityDiaryTransfer.Display(Change.Incoming, Change.Day);
    public string[] Options => Choices;
    public int SelectedIndex { get; set; } = useWindows ? 1 : 0;
    public string ChoiceDescription => $"Version of {Change.Incoming.Value?.Name ?? Change.Local?.Value?.Name ?? "this activity"} for {Change.Day:d}";
}

public partial class ActivityDiaryReviewPage : ContentPage
{
    private readonly Action<IReadOnlyDictionary<Guid, ActivityDiaryChoice>> confirm;
    private readonly ActivityDiaryReviewRow[] rows;
    private bool closing;

    internal ActivityDiaryReviewPage(IReadOnlyList<ActivityDiaryChange> changes,
        IReadOnlyDictionary<Guid, ActivityDiaryChoice>? previous, Action<IReadOnlyDictionary<Guid, ActivityDiaryChoice>> confirm)
    {
        this.confirm = confirm;
        InitializeComponent();
        rows = changes.Select(change => new ActivityDiaryReviewRow(change,
            previous?.GetValueOrDefault(change.Incoming.Id)?.UseIncoming ?? change.Local is null)).ToArray();
        Sessions.ItemsSource = rows;
    }

    private async void ConfirmClicked(object? sender, EventArgs e)
    {
        if (closing)
            return;
        closing = true;
        try
        {
            confirm(rows.ToDictionary(row => row.Change.Incoming.Id, row => new ActivityDiaryChoice(row.Change, row.SelectedIndex == 1)));
            await Navigation.PopAsync();
        }
        finally { closing = false; }
    }
}
