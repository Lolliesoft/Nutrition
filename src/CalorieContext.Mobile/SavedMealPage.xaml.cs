using CalorieContext.Core;
using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

public partial class SavedMealPage : ContentPage
{
    private readonly DiaryStore diary;
    private readonly FoodCatalog catalog;
    private readonly DateOnly day;
    private readonly SavedMeal saved;
    private readonly string preferredMeal;
    private readonly EntryDestination destination;
    private IReadOnlyList<DiaryEntry> dayEntries = [];
    private NutrientCheckView? carbCheck;
    private double? portionCarbs;
    private bool working;
    private bool loaded;

    internal SavedMealPage(DiaryStore diary, FoodCatalog catalog, DateOnly day, SavedMeal saved, string? preferredMeal, EntryDestination destination)
    {
        this.diary = diary;
        this.catalog = catalog;
        this.day = day;
        this.saved = saved;
        this.preferredMeal = preferredMeal ?? saved.SourceMeal;
        this.destination = destination;
        InitializeComponent();
        MealName.Text = saved.Name;
        DiaryDate.Text = day.ToString("D");
        if (destination == EntryDestination.Draft)
        {
            DiaryDate.Text = $"Draft for {DiaryDate.Text}";
            AddButton.Text = "Add meal to draft";
        }
    }

    private async void EditClicked(object? sender, EventArgs e)
    {
        if (working) return;
        working = true;
        try
        {
            string? choice = await DisplayActionSheetAsync(saved.Name, "Cancel", null, "Edit meal", "Duplicate and rename", "Create recipe");
            if (choice is not ("Edit meal" or "Duplicate and rename" or "Create recipe")) return;
            await ScanMealPage.OpenAsync(this, diary, catalog, day, saved.SourceMeal, destination,
                saved: saved, edit: choice == "Edit meal", recipe: choice == "Create recipe", duplicate: choice == "Duplicate and rename");
        }
        finally { working = false; }
    }

    private bool IsTopPage => ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this);

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (loaded)
            return;
        loaded = true;

        try
        {
            var snapshot = await Task.Run(() => (Foods: diary.ReadSavedMealEntries(saved, day),
                Entries: diary.ReadEntryContext(day, destination), Advisor: diary.ReadHealthAdvisorSettings()));
            if (!IsTopPage)
                return;
            if (snapshot.Foods.Count == 0)
            {
                ShowStatus("This saved meal is no longer available.");
                return;
            }

            dayEntries = snapshot.Entries;
            MealPicker.ItemsSource = DiaryEntry.MealChoices(dayEntries, preferredMeal, saved.SourceMeal);
            MealPicker.SelectedItem = preferredMeal;
            var calories = LoggedNutrient.ForDay(snapshot.Foods, nutrition => nutrition.Calories);
            TotalCalories.Text = calories.Subtotal is double total
                ? Nutrition.FormatCalories(total) + (calories.IsComplete ? "" : " known")
                : "Calories unavailable";
            BindableLayout.SetItemsSource(Foods, snapshot.Foods);
            if (snapshot.Advisor.MealCarbs is { Enabled: true } check)
                SetUpCarbCheck(snapshot.Foods, check.Target);
            AddCareChecks(snapshot.Advisor, snapshot.Foods);
            DestinationCard.IsVisible = true;
            AddButton.IsEnabled = true;
            Status.IsVisible = false;
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            ShowStatus("This saved meal could not load. Open it again to retry.");
        }
    }

    private void AddCareChecks(HealthAdvisorSettings settings, IReadOnlyList<DiaryEntry> foods)
    {
        foreach (var (nutrient, maximum) in settings.Kidney.Nutrients)
        {
            var logged = LoggedNutrient.ForDay(dayEntries, nutrient);
            var meal = LoggedNutrient.ForDay(foods, nutrient);
            var view = new NutrientCheckView(nutrient, logged, maximum, day,
                includesDraft: destination == EntryDestination.Draft, reference: HealthAdvisor.KidneySource);
            view.ShowPortionAmount(meal.IsComplete ? meal.Subtotal : null);
            AdvisorRows.Add(view);
        }
        int extraChecks = 0;
        if (settings.Labels.Enabled || settings.Care.Conditions != CareCondition.None || settings.Care.Safety.Enabled)
        {
            var logged = LoggedNutrient.ForDay(dayEntries, AdvisorNutrient.SaturatedFat);
            foreach (var food in foods)
            {
                var review = PackageLabelReview.Create(settings, food.Name, food.Nutrition, food.FoodId.HasValue,
                    logged.IsComplete ? logged.Subtotal : null);
                foreach (var check in review.Checks)
                    AdvisorRows.Add(new PackageLabelCheckView(review, check, food.Name));
                extraChecks += review.Checks.Count;
            }
        }
        AdvisorCard.IsVisible = AdvisorCard.IsVisible || settings.Kidney.Enabled || extraChecks > 0;
    }

    private void SetUpCarbCheck(IReadOnlyList<DiaryEntry> foods, double? target)
    {
        var carbs = LoggedNutrient.ForDay(foods, AdvisorNutrient.MealCarbs);
        portionCarbs = carbs.IsComplete ? carbs.Subtotal : null;
        carbCheck = new NutrientCheckView(AdvisorNutrient.MealCarbs, null, target, day, includesDraft: destination == EntryDestination.Draft);
        AdvisorRows.Insert(1, carbCheck);
        CarbCoverage.Text = $"{carbs.KnownEntries:N0} of {carbs.EntryCount:N0} foods in this saved meal have carb values.";
        CarbCoverage.IsVisible = !carbs.IsComplete;
        AdvisorCard.IsVisible = true;
        ShowCarbCheck();
    }

    private void MealChanged(object? sender, EventArgs e) => ShowCarbCheck();

    private void ShowCarbCheck()
    {
        if (carbCheck is not null && MealPicker.SelectedItem is string meal)
            carbCheck.ShowForMeal(meal, LoggedNutrient.ForMealCarbs(dayEntries, meal), portionCarbs);
    }

    private async void AddClicked(object? sender, EventArgs e)
    {
        if (working || !AddButton.IsEnabled || MealPicker.SelectedItem is not string meal)
            return;
        working = true;
        AddButton.IsEnabled = false;
        bool retry = true;
        try
        {
            await Task.Run(() => diary.AddSavedMeal(saved.Id, day, meal, destination));
            retry = false;
            if (IsTopPage)
                await EntryPage.ReturnToDestinationAsync(Navigation, destination);
        }
        catch (InvalidOperationException error)
        {
            retry = false;
            ShowStatus(error.Message);
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            ShowStatus("The saved meal could not be added. Try again.");
        }
        finally
        {
            working = false;
            AddButton.IsEnabled = retry;
        }
    }

    private async void RemoveClicked(object? sender, EventArgs e)
    {
        if (working)
            return;
        working = true;
        try
        {
            if (!await DisplayAlertAsync("Remove this saved meal?", saved.Name, "Remove", "Cancel"))
                return;
            await Task.Run(() => diary.DeleteSavedMeal(saved.Id));
            if (IsTopPage)
                await Navigation.PopAsync();
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            ShowStatus("The saved meal could not be removed. Try again.");
        }
        finally
        {
            working = false;
        }
    }

    private void ShowStatus(string text)
    {
        Status.Text = text;
        Status.IsVisible = true;
        SemanticScreenReader.Default.Announce(text);
    }
}
