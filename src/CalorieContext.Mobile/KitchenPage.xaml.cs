using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

internal sealed record KitchenRow(string Name, string Badge, string Detail, string? Note, KitchenDate? Date, MealIdea? Idea)
{
    public bool HasNote => Note is not null;
}

public partial class KitchenPage : ContentPage
{
    private readonly DiaryStore diary;
    private readonly FoodCatalog catalog;
    private readonly DateOnly day;
    private bool dates;
    private bool opening;
    private int version;
    private MealIdea[] ideas = [];

    internal KitchenPage(DiaryStore diary, FoodCatalog catalog, DateOnly day, bool dates)
    {
        this.diary = diary;
        this.catalog = catalog;
        this.day = day;
        this.dates = dates;
        InitializeComponent();
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await ReloadAsync();
    }

    protected override void OnDisappearing()
    {
        version++;
        base.OnDisappearing();
    }

    internal Task ShowDatesAsync()
    {
        dates = true;
        return ReloadAsync();
    }

    private async void ModeClicked(object? sender, EventArgs e)
    {
        if (opening || dates == (sender == Dates)) return;
        dates = sender == Dates;
        await ReloadAsync();
    }

    private async Task ReloadAsync()
    {
        var today = DailyNavigation.Today;
        int request = ++version;
        foreach (var button in new[] { Dates, Ideas })
        {
            bool selected = (button == Dates) == dates;
            button.SetDynamicResource(BackgroundColorProperty, selected ? "Accent" : "AccentSurface");
            button.SetDynamicResource(Button.TextColorProperty, selected ? "AccentText" : "Accent");
            SemanticProperties.SetDescription(button, selected ? button.Text + ", selected" : button.Text);
        }
        Rows.ItemsSource = null;
        ideas = [];
        Heading.Text = dates ? "Best-before dates" : $"Plan for {day:ddd, MMM d}";
        Status.Text = "Checking available food…";
        ContextLabel.Text = null;
        Reminder.IsVisible = dates;
        Filters.IsVisible = false;
        UpdateReminder();
        try
        {
            if (dates)
            {
                var review = await Task.Run(() => diary.ReadKitchenDates(today));
                if (request != version) return;
                int past = review.Count(r => r.Date < today);
                ContextLabel.Text = $"{review.Count - past} due today or in the next 7 days · {past} past date";
                Status.Text = review.Count == 0 ? "No pantry or leftover batches to review. Set a best-before date on a batch to see it here."
                    : "Open a batch to review its date or amount. Past dates are excluded from meal ideas.";
                Rows.ItemsSource = review.Select(r => new KitchenRow(r.Name, r.Label(today), r.Detail,
                    r.Batch?.PlanCount > 0 ? r.Batch.Schedule : null, r, null)).ToArray();
            }
            else
            {
                var result = await Task.Run(() => diary.ReadMealIdeas(today, day));
                if (request != version) return;
                ideas = result.Ideas;
                var balance = PlanMetric.Calories.BalanceText(result.Calories);
                ContextLabel.Text = "Logged + planned · " + (balance ?? (result.Calories.HasTarget ? "Partial calorie data" : "No calorie target"));
                Fits.IsEnabled = balance is not null;
                if (!Fits.IsEnabled) Fits.IsChecked = false;
                Filters.IsVisible = ideas.Length > 0;
                Filter();
            }
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            if (request == version) Status.Text = "Reopen Pantry to check these batches again.";
        }
    }

    private void FilterChanged(object? sender, CheckedChangedEventArgs e)
    {
        if (!dates && ideas.Length > 0) Filter();
    }

    private void Filter()
    {
        var matches = ideas.Where(i => (!Ready.IsChecked || i.Ready) && (!Fits.IsChecked || i.Preview.FitsCalories))
            .Select(i => new KitchenRow(i.Name, (i.Batch is not null ? "Prepared" : i.Ready ? "Ready to cook" : "1 ingredient short")
                + " · " + i.Portion, i.Reason, $"{i.Preview.Description}\nIf planned · {i.EnergyAfter}", null, i)).ToArray();
        Rows.ItemsSource = matches;
        Status.Text = ideas.Length == 0 ? "Save leftovers or stock ingredients for a saved recipe to get ideas."
            : matches.Length == 0 ? "No matches. Clear a filter to see more ideas."
            : "Soonest dates first among ready options. Tap a portion to review it before planning. Each idea uses the current stock independently.";
    }

    private void UpdateReminder() => Reminder.Text = !PantryReminders.Enabled ? "Turn on date reminders"
        : PantryReminders.Allowed ? "Date reminders on · 9 AM" : "Date reminders blocked";

    private async void ReminderClicked(object? sender, EventArgs e)
    {
        if (opening) return;
        opening = true;
        try
        {
            bool enable = !PantryReminders.Enabled;
            if (!await DisplayAlertAsync("Pantry date reminders",
                "One local reminder around 9 AM when a pantry item or prepared batch is dated today or in the next three days. Only this device is affected.",
                enable ? "Turn on" : "Turn off", "Cancel")) return;
            if (enable && (!await HealthReminders.RequestAppAccessAsync() || !PantryReminders.Allowed))
            {
                if (await DisplayAlertAsync("Notifications off", "Enable pantry notifications in Android Settings.", "Settings", "Cancel"))
                    AppInfo.Current.ShowSettingsUI();
                return;
            }
            await PantryReminders.SetAsync(enable);
            UpdateReminder();
        }
        finally { opening = false; }
    }

    private async void OpenSelected(object? sender, SelectionChangedEventArgs e)
    {
        if (opening || e.CurrentSelection.FirstOrDefault() is not KitchenRow row) return;
        Rows.SelectedItem = null;
        opening = true;
        try
        {
            ContentPage page = row switch
            {
                { Date.Item: { } item } => new PantryItemPage(diary, MealPlanWeek.Containing(day), item),
                { Idea.Match: { } match } => new PantryRecipePage(diary, catalog, day, null, EntryDestination.Draft, match),
                { Idea.Batch: { } batch } => new LeftoverPage(diary, batch, day, null, destination: EntryDestination.Draft),
                _ => new LeftoverPage(diary, row.Date!.Batch!, day, null)
            };
            await Navigation.PushAsync(page);
        }
        finally { opening = false; }
    }
}
