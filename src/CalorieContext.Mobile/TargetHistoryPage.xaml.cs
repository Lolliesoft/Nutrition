using System.Collections.ObjectModel;
using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

internal sealed record PlanHistoryRow(DatedPlan Item, WaterUnit Water, WeightUnit Weight, bool Latest)
{
    private DayPlan Plan => Item.Plan;
    public string Reason => Plan.Reason.Label();
    public bool HasReason => Plan.Reason != TargetChange.Earlier;
    public string Date => (Latest ? Item.Start > DailyNavigation.Today ? "Scheduled · " : "Current · " : "") +
        (Item.Start == DateOnly.MinValue ? "Earlier plan" : Item.Start.ToString("MMM d, yyyy"));
    public string Energy => Plan.Targets.Calories is double amount ? DiaryTargets.Format(amount, "kcal") : "No calorie target";
    public string Macros => $"Protein {Grams(Plan.Targets.Protein)} · Carbs {Grams(Plan.Targets.Carbs)} · Fat {Grams(Plan.Targets.Fat)}";
    public string? Ratio => Plan.Split?.Summary;
    public bool Linked => Plan.Split.HasValue;
    public string Goals => string.Join("  ·  ", new[]
    {
        Plan.Water is int ml ? $"Water {Water.Format(ml)}" : "No water goal",
        Plan.Goal is { } goal ? PersonalGoals.Label(goal) : null,
        Plan.WeightKg is double kg ? $"Target {new WeightCheckIn(default, kg, WeightUnit.Kilograms).Format(Weight)}" : null
    }.OfType<string>());
    private static string Grams(double? grams) => grams is double value ? DiaryTargets.Format(value, "g") : "—";
}

public partial class TargetHistoryPage : ContentPage
{
    private readonly DiaryStore diary;
    private readonly ObservableCollection<PlanHistoryRow> rows = [];
    private bool loading;

    internal TargetHistoryPage(DiaryStore diary)
    {
        this.diary = diary;
        InitializeComponent();
        Plans.ItemsSource = rows;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (rows.Count == 0) await LoadAsync();
    }

    private async void LoadOlder(object? sender, EventArgs e) => await LoadAsync();

    private async Task LoadAsync()
    {
        if (loading) return;
        loading = true;
        Older.IsEnabled = false;
        try
        {
            DateOnly? before = rows.Count > 0 ? rows[^1].Item.Start : null;
            var (items, (settings, body)) = await Task.Run(() => (diary.ReadPlanHistory(before), diary.ReadProfile()));
            var water = settings.Unit;
            var weight = body.Unit;
            foreach (var item in items.Take(30))
            {
                bool latest = rows.Count == 0 || rows[^1].Item.Start > DailyNavigation.Today;
                rows.Add(new(item, water, weight, latest));
            }
            Older.IsVisible = items.Count > 30;
            Status.Text = "Save targets in Profile to start your history.";
            Status.IsVisible = rows.Count == 0;
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            Status.Text = "Could not load these plans. Reopen Target history to try again.";
            Status.IsVisible = true;
        }
        finally { loading = false; Older.IsEnabled = true; }
    }
}
