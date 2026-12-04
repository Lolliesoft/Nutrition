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
        try
        {
            entries = diary.ReadDay(Day);
            DiaryStatus.Text = "No foods logged for this day.";
        }
        catch (SqliteException)
        {
            DiaryStatus.Text = "The diary could not load. Reopen CalorieContext and try again.";
        }

        DiaryStatus.IsVisible = entries.Count == 0;
        BindableLayout.SetItemsSource(Entries, entries);
        var total = Nutrition.Total(entries);
        CaloriesTotal.Text = $"{total.Calories:0.#} kcal";
        ProteinTotal.Text = Nutrition.FormatGrams(total.Protein);
        CarbsTotal.Text = Nutrition.FormatGrams(total.Carbs);
        FatTotal.Text = Nutrition.FormatGrams(total.Fat);
    }

    private void TodayClicked(object? sender, EventArgs e) => DayPicker.Date = DateTime.Today;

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
