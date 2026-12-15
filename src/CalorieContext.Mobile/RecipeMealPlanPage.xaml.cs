using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

public partial class RecipeMealPlanPage : ContentPage
{
    private readonly DiaryStore diary;
    private readonly Recipe recipe;
    private readonly Nutrition batch;
    private readonly DateOnly firstDay;
    private readonly string firstMeal;
    private readonly double firstServings;
    private readonly string[] meals;
    private readonly Action? onSaved;
    private int nextNumber = 1;
    private bool openingDate;
    private bool saving;
    private bool saved;

    internal RecipeMealPlanPage(DiaryStore diary, Recipe recipe, DateOnly day, string meal, double servings, Action? onSaved = null)
    {
        this.diary = diary;
        this.recipe = recipe;
        batch = recipe.BatchNutrition;
        firstDay = day;
        firstMeal = meal;
        firstServings = servings;
        meals = DiaryEntry.MealChoices(null, meal);
        this.onSaved = onSaved;
        InitializeComponent();
        RecipeName.Text = recipe.Name;
        AddMeal(firstDay, firstMeal, firstServings);
    }

    private IEnumerable<RecipeMealPortionView> Rows => PortionRows.Children.OfType<RecipeMealPortionView>();
    private bool IsTopPage => ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this);

    private RecipeMealPortionView AddMeal(DateOnly day, string meal, double servings)
    {
        var row = new RecipeMealPortionView(recipe, batch, day, meals, meal, servings, nextNumber++);
        row.DateRequested += OpenCalendar;
        row.RemoveRequested += RemoveMeal;
        row.PortionChanged += UpdateAssignment;
        PortionRows.Children.Add(row);
        UpdateAssignment();
        return row;
    }

    private async void AddMealClicked(object? sender, EventArgs e)
    {
        if (saving || saved || openingDate)
            return;

        var last = Rows.LastOrDefault();
        var day = last?.Day ?? firstDay;
        if (last is not null && day < DateOnly.MaxValue)
            day = day.AddDays(1);
        var row = AddMeal(day, last?.Meal ?? firstMeal, last?.Draft?.Quantity ?? firstServings);
        await MealScroll.ScrollToAsync(row, ScrollToPosition.MakeVisible, animated: true);
    }

    private void RemoveMeal(RecipeMealPortionView row)
    {
        if (openingDate || saving || saved)
            return;
        row.PortionChanged -= UpdateAssignment;
        row.DateRequested -= OpenCalendar;
        row.RemoveRequested -= RemoveMeal;
        PortionRows.Children.Remove(row);
        UpdateAssignment();
    }

    private async void OpenCalendar(RecipeMealPortionView row)
    {
        if (openingDate || saving || saved || !IsTopPage)
            return;
        openingDate = true;
        try { await Navigation.PushAsync(new DiaryCalendarPage(diary, row.Day, row.SelectDay, CalendarMode.Plan)); }
        finally { openingDate = false; }
    }

    private void UpdateAssignment()
    {
        double assigned = Rows.Sum(row => row.Draft?.Quantity ?? 0);
        Assignment.Text = $"{NutritionFact.FormatNumber(assigned)} of {Recipe.DescribeServings(recipe.Servings)} planned";
        UpdateActions();
    }

    private void UpdateActions()
    {
        PortionRows.IsEnabled = AddMealButton.IsEnabled = !saving && !saved;
        AddMealButton.IsVisible = !saved;
        SaveButton.IsEnabled = !saving && (saved || (PortionRows.Children.Count > 0 && Rows.All(row => row.Draft is not null)));
    }

    private async void SaveClicked(object? sender, EventArgs e)
    {
        if (openingDate || saving || !IsTopPage)
            return;
        if (saved)
        {
            SaveButton.IsEnabled = false;
            await Navigation.PopAsync();
            return;
        }

        var drafts = Rows.Select(row => row.Draft).OfType<DiaryEntry>().ToArray();
        if (drafts.Length == 0 || drafts.Length != PortionRows.Children.Count)
            return;
        saving = true;
        UpdateActions();
        ShowStatus(null);
        try
        {
            await Task.Run(() => diary.AppendMealDrafts(drafts));
            saved = true;
            if (!IsTopPage)
                return;
            SaveButton.Text = "Done";
            string portions = drafts.Length == 1 ? "1 portion" : $"{drafts.Length:N0} portions";
            ShowStatus($"{portions} saved to Meal Planner.");
            onSaved?.Invoke();
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            if (IsTopPage)
                ShowStatus("The meals could not be saved. Try again.");
        }
        finally
        {
            saving = false;
            UpdateActions();
        }
    }

    private void ShowStatus(string? text)
    {
        Status.Text = text;
        Status.IsVisible = text is not null;
        if (text is not null)
            SemanticScreenReader.Default.Announce(text);
    }
}
