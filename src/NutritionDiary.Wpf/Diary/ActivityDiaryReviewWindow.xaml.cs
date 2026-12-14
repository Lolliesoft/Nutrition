using System.Windows;
using CalorieContext.Core;

namespace NutritionDiary.Wpf;

internal partial class ActivityDiaryReviewWindow : Window
{
    private readonly ReviewRow[] rows;

    internal ActivityDiaryReviewWindow(Window owner, IReadOnlyList<ActivityDiaryChange> changes,
        IReadOnlyDictionary<Guid, ActivityDiaryChoice>? previous)
    {
        InitializeComponent();
        Owner = owner;
        rows = changes.Select(change => new ReviewRow(change,
            previous?.GetValueOrDefault(change.Incoming.Id)?.UseIncoming ?? change.Local is null)).ToArray();
        Sessions.ItemsSource = rows;
    }

    internal IReadOnlyDictionary<Guid, ActivityDiaryChoice> Choices { get; private set; } =
        new Dictionary<Guid, ActivityDiaryChoice>();

    private void Confirm_Click(object sender, RoutedEventArgs e)
    {
        Choices = rows.ToDictionary(row => row.Change.Incoming.Id, row => new ActivityDiaryChoice(row.Change, row.SelectedIndex == 1));
        DialogResult = true;
    }

    private sealed class ReviewRow(ActivityDiaryChange change, bool useAndroid)
    {
        private static readonly string[] Versions = ["Keep Windows", "Use Android"];

        internal ActivityDiaryChange Change { get; } = change;
        public string Date => Change.Day.ToString("d");
        public string LocalActivity => ActivityDiaryTransfer.Display(Change.Local, Change.Day);
        public string IncomingActivity => ActivityDiaryTransfer.Display(Change.Incoming, Change.Day);
        public string[] Options => Versions;
        public int SelectedIndex { get; set; } = useAndroid ? 1 : 0;
        public string ChoiceDescription => $"Version of {Change.Incoming.Value?.Name ?? Change.Local?.Value?.Name ?? "this activity"} for {Date}";
    }
}
