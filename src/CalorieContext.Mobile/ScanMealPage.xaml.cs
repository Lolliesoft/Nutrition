using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

public partial class ScanMealPage : ContentPage
{
    private readonly DiaryStore diary;
    private readonly ScanMeal list;
    private ScanReview? review;
    private bool saving;
    private bool editing;
    private int version;

    internal ScanMealPage(DiaryStore diary, ScanMeal list)
    {
        this.diary = diary;
        this.list = list;
        InitializeComponent();
        ScanDay.Text = list.Day.ToString("ddd, MMM d");
        Save.Text = list.Destination == EntryDestination.Draft ? "Add to draft" : "Add to diary";
        Meal.ItemsSource = DiaryEntry.MealChoices(null, list.Meal);
        Meal.SelectedItem = list.Meal;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await RefreshAsync();
    }

    protected override void OnDisappearing()
    {
        version++;
        base.OnDisappearing();
    }

    protected override bool OnBackButtonPressed() => saving || base.OnBackButtonPressed();

    private async Task RefreshAsync(string? notice = null)
    {
        int request = ++version;
        Save.IsEnabled = Check.IsVisible = false;
        review = null;
        Status.Text = notice;
        Status.IsVisible = notice != null;
        var entries = list.Entries();
        BindableLayout.SetItemsSource(Items, list.Items.ToArray());
        Count.Text = entries.Length == 1 ? "1 food" : $"{entries.Length} foods";
        var total = Nutrition.Total(entries);
        Energy.Text = Nutrition.FormatCalories(total.Calories);
        Macros.Text = $"Protein {Nutrition.FormatGrams(total.Protein)}  ·  Carbs {Nutrition.FormatGrams(total.Carbs)}  ·  Fat {Nutrition.FormatGrams(total.Fat)}";
        Projection.Text = entries.Length == 0 ? "Scan another food to continue." : "Checking totals…";
        if (entries.Length == 0) return;
        try
        {
            var result = await Task.Run(() => diary.ReviewScans(entries, list.Destination));
            if (request != version) return;
            review = result;
            Projection.Text = (list.Destination == EntryDestination.Draft ? "Projected day" : "Day after adding")
                + " · " + review.ProjectedEnergy;
            Check.IsVisible = review.Checks.Report.Length > 0;
            Check.Text = review.Checks.Heading;
            Save.IsEnabled = true;
        }
        catch (Exception ex) when (ex is SqliteException or InvalidDataException)
        {
            if (request == version) Projection.Text = "Couldn’t load the diary. Return to the scanner and reopen Review.";
        }
    }

    private async void MealChanged(object? sender, EventArgs e)
    {
        if (saving || Meal.SelectedItem is not string selected || selected == list.Meal) return;
        list.Meal = selected;
        await RefreshAsync();
    }

    private async void RemoveClicked(object? sender, EventArgs e)
    {
        if (saving || sender is not Button { CommandParameter: ScanPortion portion }) return;
        list.Items.RemoveAll(item => ReferenceEquals(item, portion));
        await RefreshAsync();
    }

    private async void EditClicked(object? sender, EventArgs e)
    {
        if (saving || editing || sender is not Button { CommandParameter: ScanPortion portion }) return;
        int row = list.Items.FindIndex(p => ReferenceEquals(p, portion));
        if (row < 0) return;
        editing = true;
        try
        {
            await Navigation.PushAsync(new EntryPage(diary, list.Day, meal: list.Meal, product: portion.Product,
                destination: list.Destination, scans: list, editingScan: portion, scanPortion: edited => list.Items[row] = edited));
        }
        finally { editing = false; }
    }

    private async void ChecksClicked(object? sender, EventArgs e)
    {
        if (review != null) await DisplayAlertAsync("Health Advisor", review.Checks.Report, "Close");
    }

    private async void MoreClicked(object? sender, EventArgs e)
    {
        if (!saving && !editing) await Navigation.PopAsync();
    }

    private async void SaveClicked(object? sender, EventArgs e)
    {
        if (saving || editing || review is not { } pending) return;
        saving = true;
        NavigationPage.SetHasBackButton(this, false);
        Contents.IsEnabled = Save.IsEnabled = More.IsEnabled = false;
        try
        {
            if (!await DisplayAlertAsync(Save.Text + "?", $"{Count.Text} · {pending.Meal} · {list.Day:D}\n{Energy.Text}"
                + pending.Checks.BeforeLogging, "Confirm", "Cancel")) return;
            if (!await Task.Run(() => diary.TrySaveScans(pending)))
            {
                await RefreshAsync("Your diary or checks changed. Review again before saving.");
                return;
            }
            review = null;
            list.Items.Clear();
            await EntryPage.ReturnToDestinationAsync(Navigation, list.Destination);
        }
        catch (Exception ex) when (ex is SqliteException or InvalidDataException)
        {
            Status.Text = "Could not save the meal. Your scan list is still here.";
            Status.IsVisible = true;
        }
        finally
        {
            saving = false;
            NavigationPage.SetHasBackButton(this, true);
            Contents.IsEnabled = More.IsEnabled = true;
            Save.IsEnabled = review != null;
        }
    }
}
