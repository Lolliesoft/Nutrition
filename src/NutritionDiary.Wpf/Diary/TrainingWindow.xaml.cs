using CalorieContext.Core;
using Microsoft.Data.Sqlite;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace NutritionDiary.Wpf;

internal partial class TrainingWindow : Window
{
    private readonly Store store;
    private TrainingReport report = null!;
    internal DateOnly? OpenDate { get; private set; }

    internal TrainingWindow(Window? owner, Store store, DateOnly end)
    {
        this.store = store;
        InitializeComponent();
        Owner = owner;
        Ending.SelectedDate = end.ToDateTime(TimeOnly.MinValue);
        Ending.DisplayDateEnd = Ending.SelectedDate > DateTime.Today ? Ending.SelectedDate : DateTime.Today;
        Reload();
        Week.Checked += (_, _) => Reload();
        Month.Checked += (_, _) => Reload();
        Ending.SelectedDateChanged += (_, _) => Reload();
        Kind.SelectionChanged += (_, _) => Render();
    }

    internal static TrainingReport Read(SqliteConnection db, DateOnly end, int length)
    {
        var first = TrainingReport.Earliest(end, length);
        using var tx = db.BeginTransaction(deferred: true);
        var water = DiaryWaterStorage.ReadRange(tx, first, end).ToDictionary(w => w.Day, w => (long)w.Millilitres);
        var workouts = new List<(DateOnly, TrainingSession)>();
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = $"""
            SELECT day,{ActivityDiaryStorage.ActivityColumns} FROM exercises
            WHERE day BETWEEN $start AND $end ORDER BY day,id;
            """;
        cmd.Parameters.AddWithValue("$start", first.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        cmd.Parameters.AddWithValue("$end", end.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        using (var row = cmd.ExecuteReader())
        {
            while (row.Read())
            {
                var day = DateOnly.ParseExact(row.GetString(0), "yyyy-MM-dd", CultureInfo.InvariantCulture);
                var session = ActivityDiaryStorage.ReadActivity(row, 1);
                workouts.Add((day, new(session.Name, session.Minutes, session.Energy?.Calories, "Diary")));
            }
        }
        return MonthlyFoodStorage.ReadTraining(tx, end, length, water, workouts);
    }

    private void Reload()
    {
        var selected = Kind.SelectedIndex > 0 ? Kind.SelectedItem as string : null;
        if (Ending.SelectedDate is not DateTime end)
        {
            Ending.SelectedDate = report.Days[^1].Date.ToDateTime(TimeOnly.MinValue);
            return;
        }
        try
        {
            report = Read(store.TargetDatabase, DateOnly.FromDateTime(end), Month.IsChecked == true ? 30 : 7);
            Kind.ItemsSource = new[] { "All workout types" }.Concat(report.Activities).ToArray();
            Kind.SelectedIndex = selected == null ? 0 : Array.IndexOf(report.Activities, selected) + 1;
            Render();
        }
        catch (Exception ex) when (ex is SqliteException or IOException or InvalidDataException or FormatException)
        {
            MessageBox.Show("This activity period could not be read. Check the diary and try again.", "Workout vs. rest");
            if (IsLoaded) Close();
            else throw;
        }
    }

    private void Render()
    {
        if (Kind.SelectedIndex < 0) return;
        string? activity = Kind.SelectedIndex == 0 ? null : Kind.SelectedItem as string;
        var current = report.Current(activity);
        var previous = report.Previous(activity);
        Dates.Text = current.Range;
        Summary.Text = current.SessionText;
        Coverage.Text = current.Coverage;
        Averages.ItemsSource = current.Nutrition();
        Activity.Text = Describe("Current", current) + (previous == null ? "" : "\n" + Describe("Previous", previous));
        Weeks.Text = string.Join("\n\n", report.Weeks(activity).Select(week =>
            week.Range + (week.Days.Length < 7 ? " · Partial" : "") + "\n" + week.Recap));
        DatesList.ItemsSource = current.Included.Where(d => d.HasData).Reverse().ToArray();
        DatesList.SelectedIndex = 0;
        ShowDay();

        static string Describe(string label, TrainingPeriod period) =>
            $"{label} · {period.Range}\n{period.Minutes:N0} min · {TrainingStat.Number(period.Energy.Value)} kcal " +
            $"({period.Energy.Count}/{period.Sessions.Length} sessions) · {TrainingStat.Number(period.Rate.Value, "0.##")} kcal/min";
    }

    private void DateChanged(object sender, SelectionChangedEventArgs e) => ShowDay();

    private void ShowDay()
    {
        Open.IsEnabled = DatesList.SelectedItem != null;
        Detail.Text = DatesList.SelectedItem is TrainingDay day
            ? $"{day.Date:D}\n{day.Food}\nWater · {TrainingStat.Number(day.WaterMl)} mL" +
              string.Concat(day.Sessions.Select(s => "\n" + s.Description))
            : "No matching diary dates. Try a different period or workout type.";
    }

    private void Open_Click(object sender, RoutedEventArgs e)
    {
        if (DatesList.SelectedItem is not TrainingDay day) return;
        OpenDate = day.Date;
        Close();
    }
}
