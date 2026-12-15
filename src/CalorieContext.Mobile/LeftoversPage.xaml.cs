using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

internal sealed record LeftoverRow(LeftoverBatch? Batch, Recipe? Recipe)
{
    public string Name => Batch?.Name ?? Recipe!.Name;
    public string Quantity => Batch is { PlanCount: > 0 } ? Batch.AvailableLabel : Batch?.Quantity ?? Recipe!.Yield;
    public bool HasPlans => Batch?.PlanCount > 0;
    public string? Planned => Batch?.ReservedLabel;
    public string Energy => Batch?.Energy ?? Recipe!.EnergyPerServing;
    public string? Storage => Batch?.Storage;
    public bool HasStorage => Batch is not null;
    public string? DateLabel => Batch?.DateLabel;
    public bool HasDate => Batch?.HasDate == true;
}

public partial class LeftoversPage : ContentPage
{
    private readonly DiaryStore diary;
    private DateOnly day;
    private readonly string? meal;
    private readonly EntryDestination destination;
    private readonly Action<DateOnly>? selectDay;
    private LeftoverRow[] rows = [];
    private bool choosing;
    private bool busy;
    private string? feedback;

    internal LeftoversPage(DiaryStore diary, DateOnly day, string? meal = null,
        EntryDestination destination = EntryDestination.Diary, Action<DateOnly>? selectDay = null)
    {
        this.diary = diary;
        this.day = day;
        this.meal = meal;
        this.destination = destination;
        this.selectDay = selectDay;
        InitializeComponent();
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await LoadAsync(false);
    }

    private async Task LoadAsync(bool pickRecipe)
    {
        if (busy)
            return;
        busy = true;
        try
        {
            if (choosing != pickRecipe || feedback is not null)
                Search.Text = "";
            choosing = pickRecipe;
            Add.Text = choosing ? "Back to leftovers" : "+ Add batch";
            Search.Placeholder = choosing ? "Find a saved recipe" : "Find a batch";
            Heading.Text = choosing ? "Choose a recipe" : "Prepared meals";
            rows = await Task.Run(() => choosing
                ? diary.ReadRecipes().Select(recipe => new LeftoverRow(null, recipe)).ToArray()
                : diary.ReadLeftovers().OrderBy(batch => batch.Available == 0)
                    .Select(batch => new LeftoverRow(batch, null)).ToArray());
            Heading.Text = choosing ? "Choose a recipe" : rows.Length switch
            {
                0 => "No leftovers yet",
                1 => "1 prepared batch",
                _ => $"{rows.Length} prepared batches"
            };
            Summary.Text = feedback ?? (choosing ? "Save an already prepared meal. Pantry ingredients start unchecked."
                : rows.Length == 0 ? "Save portions when you cook or add a batch from a saved recipe."
                : destination == EntryDestination.Draft ? $"Choose a portion for {day:ddd, MMM d, yyyy}. It stays in the batch until you log the plan."
                : "Choose a batch to log a portion, plan ahead or update storage.");
            feedback = null;
            ShowRows();
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            rows = [];
            Items.ItemsSource = null;
            Empty.IsVisible = false;
            Summary.Text = "Couldn’t load these meals. Reopen Leftovers to try again.";
        }
        finally { busy = false; }
    }

    private void ShowRows()
    {
        string query = Search.Text?.Trim() ?? "";
        var matches = rows.Where(row => row.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase)
            || row.Storage?.Contains(query, StringComparison.CurrentCultureIgnoreCase) == true).ToArray();
        Items.ItemsSource = matches;
        Empty.IsVisible = matches.Length == 0;
        Empty.Text = rows.Length != 0 ? "No matches." : choosing
            ? "Create a recipe in Foods → Recipes first." : "Tap + Add batch to get started.";
    }

    private void SearchChanged(object? sender, TextChangedEventArgs e)
    {
        if (!busy)
            ShowRows();
    }

    private async void AddClicked(object? sender, EventArgs e)
    {
        Search.Unfocus();
        await LoadAsync(!choosing);
    }

    private async void ItemSelected(object? sender, SelectionChangedEventArgs e)
    {
        if (e.CurrentSelection.FirstOrDefault() is not LeftoverRow row)
            return;
        Items.SelectedItem = null;
        if (busy)
            return;
        busy = true;
        Search.Unfocus();
        try
        {
            if (row.Recipe is { } recipe)
                await Navigation.PushAsync(new CookRecipePage(diary, recipe.Id, recipe.Servings, alreadyCooked: true));
            else if (row.Batch is { } batch)
                await Navigation.PushAsync(new LeftoverPage(diary, batch, day, meal, message => feedback = message,
                    destination, selectDay: date =>
                    {
                        day = date;
                        selectDay?.Invoke(date);
                    }));
        }
        finally { busy = false; }
    }
}
