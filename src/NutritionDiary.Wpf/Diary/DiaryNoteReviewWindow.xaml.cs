using System.Windows;
using CalorieContext.Core;

namespace NutritionDiary.Wpf;

internal partial class DiaryNoteReviewWindow : Window
{
    private readonly ReviewRow[] rows;

    internal DiaryNoteReviewWindow(Window owner, IReadOnlyList<DiaryNoteChange> changes,
        IReadOnlyDictionary<DateOnly, DiaryNoteChoice>? previous)
    {
        InitializeComponent();
        Owner = owner;
        rows = changes.Select(change => new ReviewRow(change,
            previous?.GetValueOrDefault(change.Day).UseIncoming ?? change.LocalText is null)).ToArray();
        ReviewDates.ItemsSource = rows;
        ReviewDates.SelectedIndex = 0;
    }

    internal IReadOnlyDictionary<DateOnly, DiaryNoteChoice> Choices { get; private set; } =
        new Dictionary<DateOnly, DiaryNoteChoice>();

    private void Confirm_Click(object sender, RoutedEventArgs e)
    {
        Choices = rows.ToDictionary(row => row.Change.Day, row => new DiaryNoteChoice(row.Change, row.SelectedIndex == 1));
        DialogResult = true;
    }

    private sealed class ReviewRow(DiaryNoteChange change, bool useAndroid)
    {
        private static readonly string[] Versions = ["Keep Windows", "Use Android"];

        internal DiaryNoteChange Change { get; } = change;
        public string Date => Change.Day.ToString("d");
        public string Heading => Change.Day.ToString("D");
        public string LocalText => Change.LocalText switch { null => "No note", "" => "Note cleared", var text => text };
        public string IncomingText => Change.IncomingText.Length == 0 ? "Note cleared" : Change.IncomingText;
        public string[] Options => Versions;
        public int SelectedIndex { get; set; } = useAndroid ? 1 : 0;
    }
}
