using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

public partial class SavedMealsPage : ContentPage
{
    private readonly DiaryStore diary;
    private readonly FoodCatalog catalog;
    private readonly DateOnly day;
    private readonly string? preferredMeal;
    private readonly EntryDestination destination;
    private int loadVersion;
    private bool opening;

    internal SavedMealsPage(DiaryStore diary, FoodCatalog catalog, DateOnly day, string? preferredMeal = null,
        EntryDestination destination = EntryDestination.Diary)
    {
        this.diary = diary;
        this.catalog = catalog;
        this.day = day;
        this.preferredMeal = preferredMeal;
        this.destination = destination;
        InitializeComponent();
        string context = destination == EntryDestination.Draft ? "Draft" : "Diary";
        Destination.Text = preferredMeal is null ? $"{context} for {day:D}" : $"{preferredMeal} · {day:D}";
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        int request = ++loadVersion;
        try
        {
            var meals = await Task.Run(diary.ReadSavedMeals);
            if (request != loadVersion)
                return;
            Meals.ItemsSource = meals;
            Status.Text = "Tap Save beside a meal in your diary to use it again.";
            Status.IsVisible = meals.Count == 0;
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            if (request != loadVersion)
                return;
            Meals.ItemsSource = null;
            Status.Text = "Saved meals could not load. Reopen Saved meals to try again.";
            Status.IsVisible = true;
        }
    }

    protected override void OnDisappearing()
    {
        loadVersion++;
        base.OnDisappearing();
    }

    private async void MealSelected(object? sender, SelectionChangedEventArgs e)
    {
        if (opening || e.CurrentSelection.FirstOrDefault() is not SavedMeal meal)
            return;
        opening = true;
        Meals.SelectedItem = null;
        try
        {
            if (!await PremiumAccess.RequireAsync(this, PremiumFeature.Meals)) return;
            await Navigation.PushAsync(new SavedMealPage(diary, catalog, day, meal, preferredMeal, destination));
        }
        finally
        {
            opening = false;
        }
    }
}
