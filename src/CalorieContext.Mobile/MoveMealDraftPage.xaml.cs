using System.Globalization;
using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

public partial class MoveMealDraftPage : ContentPage
{
    private readonly DiaryStore diary;
    private readonly DiaryEntry draft;
    private readonly IReadOnlyList<DiaryEntry>? wholeMeal;
    private readonly Action<DateOnly> selectPlanDay;
    private DateOnly day;
    private bool opening;
    private bool moving;
    private bool draftChanged;

    internal MoveMealDraftPage(DiaryStore diary, IReadOnlyList<DiaryEntry> reviewed, Action<DateOnly> selectPlanDay)
        : this(diary, reviewed[0], selectPlanDay)
    {
        wholeMeal = reviewed;
        Title = "Move planned meal";
        FoodName.Text = $"{draft.Meal} · {draft.Day:ddd, MMM d}";
        CurrentPortion.Text = string.Join("\n", reviewed.Select(food =>
            food.HasPortion ? $"{food.Name} · {food.PortionDescription}" : food.Name));
        MoveButton.Text = "Move meal";
    }

    internal MoveMealDraftPage(DiaryStore diary, DiaryEntry draft, Action<DateOnly> selectPlanDay)
    {
        this.diary = diary;
        this.draft = draft;
        this.selectPlanDay = selectPlanDay;
        day = draft.Day;
        InitializeComponent();
        FoodName.Text = draft.Name;
        CurrentPortion.Text = $"{draft.Day:ddd, MMM d} · {draft.Description}";
        MealPicker.ItemsSource = DiaryEntry.MealChoices(null, draft.Meal);
        MealPicker.SelectedItem = draft.Meal;
        SelectDay(draft.Day);
    }

    private bool IsTopPage => ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this);

    private void SelectDay(DateOnly date)
    {
        day = date;
        DateButton.Text = date.ToString("ddd, MMM d, yyyy", CultureInfo.CurrentCulture) + "  ▾";
        SemanticProperties.SetDescription(DateButton, $"Choose destination date, {date:D}");
        UpdateActions();
    }

    private void StepClicked(object? sender, EventArgs e)
    {
        if (!moving && !opening && IsTopPage && sender is Button { IsEnabled: true })
            SelectDay(day.AddDays(sender == Earlier ? -1 : 1));
    }

    private async void CalendarClicked(object? sender, EventArgs e)
    {
        if (moving || opening || !IsTopPage)
            return;
        opening = true;
        try { await Navigation.PushAsync(new DiaryCalendarPage(diary, day, SelectDay, CalendarMode.Plan)); }
        finally { opening = false; }
    }

    private void MealChanged(object? sender, EventArgs e) => UpdateActions();

    private async void MoveClicked(object? sender, EventArgs e)
    {
        if (opening || moving || draftChanged || !IsTopPage || MealPicker.SelectedItem is not string meal)
            return;
        var selected = day;
        if (selected == draft.Day && meal == draft.Meal)
            return;
        moving = true;
        UpdateActions();
        ShowStatus(null);
        try
        {
            if (!await Task.Run(() => wholeMeal is null ? diary.TryMoveMealDraft(draft, selected, meal)
                : diary.TryMovePlannedMeal(wholeMeal, selected, meal)))
            {
                draftChanged = true;
                ShowStatus("This draft changed. Go back and reopen it.");
                return;
            }
            if (IsTopPage)
            {
                selectPlanDay(selected);
                await Navigation.PopAsync();
            }
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            ShowStatus("This draft could not be moved. Try again.");
        }
        finally
        {
            moving = false;
            UpdateActions();
        }
    }

    private void UpdateActions()
    {
        DateButton.IsEnabled = MealPicker.IsEnabled = !moving;
        Earlier.IsEnabled = !moving && day > DateOnly.MinValue;
        Later.IsEnabled = !moving && day < DateOnly.MaxValue;
        MoveButton.IsEnabled = !moving && !draftChanged && MealPicker.SelectedItem is string meal
            && (day != draft.Day || meal != draft.Meal);
    }

    private void ShowStatus(string? message)
    {
        Status.Text = message;
        Status.IsVisible = message is not null;
    }
}
