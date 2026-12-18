using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

public partial class BatchFoodsPage : ContentPage
{
    private readonly DiaryStore diary;
    private readonly Action<BatchReceipt> saved;
    private readonly List<(CheckBox Check, DiaryEntry Food)> items = [];
    private bool busy;
    private DiaryEntry[] Selected => items.Where(x => x.Check.IsChecked).Select(x => x.Food).ToArray();

    internal BatchFoodsPage(DiaryStore diary, DateOnly day, IReadOnlyList<DiaryEntry> foods, string? selectMeal,
        Action<BatchReceipt> saved)
    {
        InitializeComponent();
        this.diary = diary;
        this.saved = saved;
        SourceDate.Text = day.ToString("ddd, MMM d, yyyy");
        Target.Date = day.ToDateTime(TimeOnly.MinValue);
        var meals = DiaryEntry.MealChoices(foods);
        Meal.ItemsSource = meals;
        Meal.SelectedItem = selectMeal ?? foods[0].Meal;
        foreach (var meal in meals)
        {
            var group = foods.Where(f => f.Meal == meal).ToArray();
            if (group.Length == 0) continue;
            var heading = new Label { Text = meal, FontAttributes = FontAttributes.Bold, Margin = new Thickness(0, 6) };
            heading.SetDynamicResource(Label.TextColorProperty, "Accent");
            Rows.Add(heading);
            foreach (var food in group)
            {
                var check = new CheckBox { IsChecked = meal == selectMeal, MinimumHeightRequest = 48 };
                SemanticProperties.SetDescription(check, $"Select {meal}, {food.Name}, {food.PortionDescription}");
                var name = new Label { Text = food.Name + "\n" + (food.PortionDescription is { } p ? p + " · " : "") + food.Energy,
                    VerticalOptions = LayoutOptions.Center, FontSize = 15 };
                name.GestureRecognizers.Add(new TapGestureRecognizer { Command = new Command(() => check.IsChecked = !check.IsChecked) });
                var row = new Grid { ColumnDefinitions = [new(GridLength.Auto), new(GridLength.Star)], ColumnSpacing = 6 };
                row.Add(check);
                row.Add(name, 1);
                Rows.Add(row);
                items.Add((check, food));
                check.CheckedChanged += (_, _) => { if (!busy) Refresh(); };
            }
        }
        Refresh();
    }

    private void Refresh()
    {
        var selected = Selected;
        Actions.IsEnabled = selected.Length > 0;
        All.Text = selected.Length == items.Count ? "Clear" : "Select all";
        Amount.Text = $"{selected.Length} selected · {Nutrition.FormatCalories(Nutrition.Total(selected).Calories)}";
    }

    private void SelectClicked(object? sender, EventArgs e)
    {
        if (busy) return;
        busy = true;
        bool all = Selected.Length != items.Count;
        foreach (var (check, _) in items) check.IsChecked = all;
        busy = false;
        Refresh();
    }

    private async void ApplyClicked(object? sender, EventArgs e)
    {
        if (busy || Selected is not { Length: > 0 } selected || Target.Date is not DateTime date || Meal.SelectedItem is not string meal) return;
        var action = sender == Move ? BatchAction.Move : sender == Copy ? BatchAction.Copy : BatchAction.Delete;
        busy = true;
        Content.IsEnabled = false;
        try
        {
            var review = await Task.Run(() => diary.ReviewBatch(selected, action, DateOnly.FromDateTime(date), meal));
            if (Navigation.NavigationStack.LastOrDefault() != this) return;
            if (review != null)
            {
                var warning = review.Duplicate ? "\nA matching food is already in the destination." : "";
                string names = string.Join("\n", selected.Take(5).Select(f => $"{f.Meal} · {f.Name}"));
                if (selected.Length > 5) names += $"\n+ {selected.Length - 5} more";
                if (!await DisplayAlertAsync($"{action} {review.Description}?", names + warning + review.Checks.BeforeLogging +
                    "\n\nUndo is available on the Dashboard for the latest change in this session.", action.ToString(), "Cancel")) return;
                if (await Task.Run(() => diary.ApplyBatch(review)) is { } result)
                {
                    saved(result);
                    if (Navigation.NavigationStack.LastOrDefault() == this) await Navigation.PopAsync();
                    return;
                }
            }
            await DisplayAlertAsync("Diary changed", "Reopen Manage foods to review the latest entries. Nothing was changed.", "OK");
        }
        catch (InvalidDataException ex) { await DisplayAlertAsync("Review selection", ex.Message, "OK"); }
        catch (SqliteException) { await DisplayAlertAsync("Could not save", "The selected foods were left unchanged.", "OK"); }
        finally { busy = false; Content.IsEnabled = true; }
    }
}
