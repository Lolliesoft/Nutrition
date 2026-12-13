using System.Windows;
using CalorieContext.Core;

namespace NutritionDiary.Wpf;

internal partial class WeightDiaryReviewWindow : Window
{
    private readonly ReviewRow[] rows;

    internal WeightDiaryReviewWindow(Window owner, IReadOnlyList<WeightDiaryChange> changes,
        IReadOnlyDictionary<DateOnly, WeightDiaryChoice>? previous)
    {
        InitializeComponent();
        Owner = owner;
        rows = changes.Select(change => new ReviewRow(change,
            previous?.GetValueOrDefault(change.Day).UseIncoming ?? change.Local is null)).ToArray();
        Days.ItemsSource = rows;
    }

    internal IReadOnlyDictionary<DateOnly, WeightDiaryChoice> Choices { get; private set; } =
        new Dictionary<DateOnly, WeightDiaryChoice>();

    private void Confirm_Click(object sender, RoutedEventArgs e)
    {
        Choices = rows.ToDictionary(row => row.Change.Day, row => new WeightDiaryChoice(row.Change, row.SelectedIndex == 1));
        DialogResult = true;
    }

    private sealed class ReviewRow(WeightDiaryChange change, bool useAndroid)
    {
        private static readonly string[] Versions = ["Keep Windows", "Use Android"];

        internal WeightDiaryChange Change { get; } = change;
        public string Date => Change.Day.ToString("d");
        public string LocalAmount => WeightDiaryTransfer.Display(Change.Local);
        public string IncomingAmount => WeightDiaryTransfer.Display(Change.Incoming);
        public string[] Options => Versions;
        public int SelectedIndex { get; set; } = useAndroid ? 1 : 0;
        public string ChoiceDescription => $"Weight check-in to keep for {Date}";
    }
}
