using System.Windows;
using CalorieContext.Core;

namespace NutritionDiary.Wpf;

internal partial class WaterDiaryReviewWindow : Window
{
    private readonly ReviewRow[] rows;

    internal WaterDiaryReviewWindow(Window owner, IReadOnlyList<WaterDiaryChange> changes,
        IReadOnlyDictionary<DateOnly, WaterDiaryChoice>? previous)
    {
        InitializeComponent();
        Owner = owner;
        rows = changes.Select(change => new ReviewRow(change,
            previous?.GetValueOrDefault(change.Day).UseIncoming ?? change.LocalMillilitres is null)).ToArray();
        Days.ItemsSource = rows;
    }

    internal IReadOnlyDictionary<DateOnly, WaterDiaryChoice> Choices { get; private set; } =
        new Dictionary<DateOnly, WaterDiaryChoice>();

    private void Confirm_Click(object sender, RoutedEventArgs e)
    {
        Choices = rows.ToDictionary(row => row.Change.Day, row => new WaterDiaryChoice(row.Change, row.SelectedIndex == 1));
        DialogResult = true;
    }

    private sealed class ReviewRow(WaterDiaryChange change, bool useAndroid)
    {
        private static readonly string[] Versions = ["Keep Windows", "Use Android"];

        internal WaterDiaryChange Change { get; } = change;
        public string Date => Change.Day.ToString("d");
        public string LocalAmount => Change.LocalMillilitres is long total ? DiaryWaterStorage.Format(total) : "None logged";
        public string IncomingAmount => DiaryWaterStorage.Format(Change.IncomingMillilitres);
        public string[] Options => Versions;
        public int SelectedIndex { get; set; } = useAndroid ? 1 : 0;
        public string ChoiceDescription => $"Water total to keep for {Date}";
    }
}
