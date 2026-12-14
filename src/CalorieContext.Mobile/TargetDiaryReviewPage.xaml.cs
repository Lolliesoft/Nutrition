using CalorieContext.Core;

namespace CalorieContext.Mobile;

internal sealed class TargetDiaryReviewRow(TargetDiaryChange change, bool useWindows)
{
    internal TargetDiaryChange Change { get; } = change;
    public string Label => Change.Kind.ToString();
    public string LocalAmount => DiaryTargetTransfer.Display(Change.Kind, Change.Local);
    public string IncomingAmount => DiaryTargetTransfer.Display(Change.Kind, Change.Incoming);
    public string[] Options { get; } = ["Keep Android", change.Incoming.HasValue ? "Use Windows" : "Clear target"];
    public int SelectedIndex { get; set; } = useWindows ? 1 : 0;
    public string ChoiceDescription => $"{Label} target to keep";
}

public partial class TargetDiaryReviewPage : ContentPage
{
    private readonly Action<IReadOnlyDictionary<DiaryTargetKind, TargetDiaryChoice>> confirm;
    private readonly TargetDiaryReviewRow[] rows;
    private bool closing;

    internal TargetDiaryReviewPage(IReadOnlyList<TargetDiaryChange> changes,
        IReadOnlyDictionary<DiaryTargetKind, TargetDiaryChoice>? previous,
        Action<IReadOnlyDictionary<DiaryTargetKind, TargetDiaryChoice>> confirm)
    {
        this.confirm = confirm;
        InitializeComponent();
        rows = changes.Select(change => new TargetDiaryReviewRow(change,
            previous?.GetValueOrDefault(change.Kind).UseIncoming ?? change.Local is null)).ToArray();
        Targets.ItemsSource = rows;
    }

    private async void ConfirmClicked(object? sender, EventArgs e)
    {
        if (closing)
            return;
        closing = true;
        try
        {
            confirm(rows.ToDictionary(row => row.Change.Kind, row => new TargetDiaryChoice(row.Change, row.SelectedIndex == 1)));
            await Navigation.PopAsync();
        }
        finally { closing = false; }
    }
}
