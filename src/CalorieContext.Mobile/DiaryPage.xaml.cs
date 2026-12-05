using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

public partial class DiaryPage : ContentPage
{
    private readonly DiaryStore diary;
    private readonly FoodCatalog catalog;
    private bool opening;

    internal DiaryPage(DiaryStore diary, FoodCatalog catalog)
    {
        InitializeComponent();
        this.diary = diary;
        this.catalog = catalog;
        DayPicker.Date = DateTime.Today;
        DayPicker.DateSelected += (_, _) => RefreshDiary();
    }

    private DateOnly Day => DateOnly.FromDateTime(DayPicker.Date ?? DateTime.Today);

    protected override void OnAppearing()
    {
        base.OnAppearing();
        RefreshDiary();
    }

    private void RefreshDiary()
    {
        IReadOnlyList<DiaryEntry> entries = [];
        DiaryTargets targets = default;
        Nutrition total = default;
        try
        {
            entries = diary.ReadDay(Day);
            targets = diary.ReadTargets();
            total = Nutrition.Total(entries);
            DiaryStatus.Text = "No foods logged for this day.";
        }
        catch (InvalidDataException error)
        {
            DiaryStatus.Text = error.Message;
        }
        catch (SqliteException)
        {
            entries = [];
            DiaryStatus.Text = "The diary could not load. Reopen CalorieContext and try again.";
        }

        DiaryStatus.IsVisible = entries.Count == 0;
        BindableLayout.SetItemsSource(Entries, entries);
        CaloriesTotal.Text = Nutrition.FormatCalories(total.Calories);
        ProteinTotal.Text = Nutrition.FormatGrams(total.Protein);
        CarbsTotal.Text = Nutrition.FormatGrams(total.Carbs);
        FatTotal.Text = Nutrition.FormatGrams(total.Fat);
        ShowTarget(CaloriesTarget, targets.Calories, "kcal");
        ShowTarget(ProteinTarget, targets.Protein, "g");
        ShowTarget(CarbsTarget, targets.Carbs, "g");
        ShowTarget(FatTarget, targets.Fat, "g");
    }

    private static void ShowTarget(Label label, double? target, string unit)
    {
        label.IsVisible = target.HasValue;
        label.Text = target is double amount ? $"Target {DiaryTargets.Format(amount, unit)}" : "";
    }

    private void TodayClicked(object? sender, EventArgs e) => DayPicker.Date = DateTime.Today;

    private async void ProfileClicked(object? sender, EventArgs e)
    {
        if (opening)
            return;
        opening = true;
        try
        {
            await Navigation.PushAsync(new ProfilePage(diary));
        }
        finally
        {
            opening = false;
        }
    }

    private async void ImportBackupClicked(object? sender, EventArgs e)
    {
        if (opening)
            return;
        opening = true;
        try
        {
            await Navigation.PushAsync(new BackupImportPage(diary, SelectImportedDay));
        }
        finally
        {
            opening = false;
        }
    }

    private async void HealthAdvisorClicked(object? sender, EventArgs e)
    {
        if (opening)
            return;
        opening = true;
        try
        {
            var settings = diary.ReadHealthAdvisorSettings();
            await Navigation.PushAsync(new HealthAdvisorPage(diary, settings));
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            await DisplayAlertAsync("Health Advisor unavailable", "The settings could not be loaded. Try again.", "OK");
        }
        finally
        {
            opening = false;
        }
    }

    private void SelectImportedDay(DateOnly importedDay)
    {
        var date = importedDay.ToDateTime(TimeOnly.MinValue);
        if (date < DayPicker.MinimumDate)
            DayPicker.MinimumDate = date;
        if (date > DayPicker.MaximumDate)
            DayPicker.MaximumDate = date;
        DayPicker.Date = date;
    }

    private async void AddFoodClicked(object? sender, EventArgs e)
    {
        if (opening)
            return;
        opening = true;
        try
        {
            await Navigation.PushAsync(new FoodSearchPage(diary, catalog, Day));
        }
        finally
        {
            opening = false;
        }
    }

    private async void EditTapped(object? sender, TappedEventArgs e)
    {
        if (opening || sender is not BindableObject { BindingContext: DiaryEntry entry })
            return;

        opening = true;
        try
        {
            CatalogFood? food = null;
            if (entry.FoodId is int id)
                food = await catalog.GetAsync(id);
            await Navigation.PushAsync(new EntryPage(diary, entry.Day, food, entry));
        }
        catch (IOException)
        {
            await DisplayAlertAsync("Food catalog unavailable", "Reopen CalorieContext and try again.", "OK");
        }
        finally
        {
            opening = false;
        }
    }
}
