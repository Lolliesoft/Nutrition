using System.Windows;
using CalorieContext.Core;

namespace NutritionDiary.Wpf;

internal partial class TargetDiaryReviewWindow : Window
{
    private readonly ReviewRow[] rows;

    internal TargetDiaryReviewWindow(Window owner, IReadOnlyList<TargetDiaryChange> changes,
        IReadOnlyDictionary<DiaryTargetKind, TargetDiaryChoice>? previous)
    {
        InitializeComponent();
        Owner = owner;
        rows = changes.Select(change => new ReviewRow(change,
            previous?.GetValueOrDefault(change.Kind).UseIncoming ?? change.Local is null)).ToArray();
        Targets.ItemsSource = rows;
    }

    internal IReadOnlyDictionary<DiaryTargetKind, TargetDiaryChoice> Choices { get; private set; } =
        new Dictionary<DiaryTargetKind, TargetDiaryChoice>();

    private void Confirm_Click(object sender, RoutedEventArgs e)
    {
        Choices = rows.ToDictionary(row => row.Change.Kind, row => new TargetDiaryChoice(row.Change, row.SelectedIndex == 1));
        DialogResult = true;
    }

    private sealed class ReviewRow(TargetDiaryChange change, bool useAndroid)
    {
        internal TargetDiaryChange Change { get; } = change;
        public string Label => Change.Kind.ToString();
        public string LocalAmount => DiaryTargetTransfer.Display(Change.Kind, Change.Local);
        public string IncomingAmount => DiaryTargetTransfer.Display(Change.Kind, Change.Incoming);
        public string[] Options { get; } = ["Keep Windows", change.Incoming.HasValue ? "Use Android" : "Clear target"];
        public int SelectedIndex { get; set; } = useAndroid ? 1 : 0;
        public string ChoiceDescription => $"{Label} target to keep";
    }
}
