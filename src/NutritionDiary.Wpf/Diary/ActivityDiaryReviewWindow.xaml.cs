using System.Windows;
using CalorieContext.Core;

namespace NutritionDiary.Wpf;

internal partial class ActivityDiaryReviewWindow : Window
{
    private readonly ReviewRow[] rows;

    internal ActivityDiaryReviewWindow(Window? owner, IReadOnlyList<ActivityDiaryChange> changes,
        IReadOnlyDictionary<Guid, ActivityDiaryChoice>? previous)
    {
        InitializeComponent();
        Owner = owner;
        rows = changes.Select(change => new ReviewRow(change,
            previous?.GetValueOrDefault(change.Incoming.Id)?.UseIncoming ?? change.Local is null)).ToArray();
        foreach (var row in rows) row.Changed = UpdateSummary;
        Sessions.ItemsSource = rows;
        UpdateSummary();
    }

    private void UpdateSummary()
    {
        var chosen = rows.Where(r => r.SelectedIndex == 1).Select(r => r.Change).ToArray();
        int added = chosen.Count(c => c.Local?.Value == null && c.Incoming.Value != null);
        int removed = chosen.Count(c => c.Incoming.Value == null && c.Local?.Value != null);
        int replaced = chosen.Count(c => c.Incoming.Value != null && c.Local?.Value != null);
        int dates = chosen.SelectMany(c => c.Local?.Value != null ? new[] { c.Local.Day, c.Day } : new[] { c.Day }).Distinct().Count();
        var sessions = chosen.Select(c => c.Incoming.Value).OfType<DiaryActivity>().ToArray();
        var energy = sessions.Select(s => s.Energy).OfType<DiaryActivityEnergy>().ToArray();
        string calories = energy.Length == 0 ? "—" : $"{energy.Sum(e => e.Calories):N0}";
        Impact.Text = $"{dates} dates · {added} added · {replaced} replaced · {removed} removed · {rows.Length - chosen.Length} kept on Windows";
        if (sessions.Length > 0)
            Impact.Text += $"\nIncoming sessions · {sessions.Sum(s => s.Minutes):N0} min · {calories} kcal ({energy.Length}/{sessions.Length} with energy)";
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
        private int selected = useAndroid ? 1 : 0;
        internal Action? Changed { get; set; }
        public int SelectedIndex
        {
            get => selected;
            set
            {
                if (value is not (0 or 1) || value == selected) return;
                selected = value;
                Changed?.Invoke();
            }
        }
        public string ChoiceDescription => $"Version of {Change.Incoming.Value?.Name ?? Change.Local?.Value?.Name ?? "this activity"} for {Date}";
    }
}
