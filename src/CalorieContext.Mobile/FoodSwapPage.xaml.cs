using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

public partial class FoodSwapPage : ContentPage
{
    private readonly DiaryStore diary;
    private readonly FoodCatalog catalog;
    private readonly SwapTarget target;
    private readonly EntryPage? editor;
    private readonly Func<RecipeIngredient, bool>? replaceIngredient;
    private SwapContext? context;
    private CancellationTokenSource? search;
    private Button source;
    private bool opening;
    private string seed;
    private SwapGoal[] goals;
    private readonly int? focus;
    private SwapGoal FocusGoal => goals[Math.Max(0, Goal.SelectedIndex)];

    internal FoodSwapPage(DiaryStore diary, FoodCatalog catalog, SwapTarget target, EntryPage? editor = null,
        Func<RecipeIngredient, bool>? replaceIngredient = null, DiaryNutrient? missing = null, int? focus = null)
    {
        this.diary = diary;
        this.catalog = catalog;
        this.target = target;
        this.editor = editor;
        this.focus = focus;
        this.replaceIngredient = replaceIngredient;
        InitializeComponent();
        if (target.Batch != null) Title = "Swap ingredient";
        source = Similar;
        LocationLabel.Text = target.Context;
        CurrentFood.Text = target.Original.Name;
        seed = SwapContext.Seed(target.Original.Name);
        goals = missing == null ? SwapGoal.All : [SwapGoal.ForGap(missing), .. SwapGoal.All];
        Goal.ItemsSource = goals.Select(g => g.Title).ToArray();
        var value = target.Original.Nutrition;
        Goal.SelectedIndex = Array.FindIndex(goals, g => g.FillGap || g.Field == null || g.Read(value) > 0 || g.Higher && g.Read(value) == 0);
        ShowSource();
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (context != null) return;
        Status.Text = target.Batch == null ? "Checking your meal…" : "Checking the recipe and pantry…";
        try
        {
            var snapshot = await Task.Run(() => diary.ReadSwap(target));
            if (Navigation.NavigationStack.LastOrDefault() != this) return;
            if (snapshot == null)
            {
                Status.Text = "This food changed. Reopen it to review alternatives.";
                return;
            }
            var choices = SwapGoal.PersonalChoices(snapshot);
            if (choices.Length > 0)
            {
                var previous = FocusGoal;
                goals = [.. choices, .. goals.Where(g => g.Personal == null)];
                Goal.ItemsSource = goals.Select(g => g.Title).ToArray();
                int initial = focus.HasValue ? Array.FindIndex(goals, g => g.Personal?.Balance.Field.Index == focus.Value) : -1;
                Goal.SelectedIndex = initial >= 0 ? initial : Array.IndexOf(goals, previous);
            }
            context = snapshot;
            await SearchAsync();
        }
        catch (Exception ex) when (ex is SqliteException or InvalidDataException)
        {
            Status.Text = "Couldn’t read the meal. Reopen it to try again.";
        }
    }

    protected override void OnDisappearing()
    {
        search?.Cancel();
        base.OnDisappearing();
    }

    private void ShowSource()
    {
        foreach (var b in new[] { Similar, Mine, Branded })
        {
            b.SetDynamicResource(Button.BackgroundColorProperty, b == source ? "Accent" : "AccentSurface");
            b.SetDynamicResource(Button.TextColorProperty, b == source ? "AccentText" : "Accent");
        }
        Query.Placeholder = source == Mine ? "Favorites, custom foods and labels"
            : source == Branded ? "Search USDA Branded offline" : "Search for another food";
    }

    private async void SourceChanged(object? sender, EventArgs e)
    {
        if (sender is not Button selected || source == selected) return;
        source = selected;
        ShowSource();
        await SearchAsync();
    }

    private async void GoalChanged(object? sender, EventArgs e)
    {
        if (Goal.SelectedIndex >= 0) await SearchAsync();
    }

    private async void QueryChanged(object? sender, TextChangedEventArgs e) => await SearchAsync(delay: true);

    private async void SearchPressed(object? sender, EventArgs e)
    {
        Query.Unfocus();
        await SearchAsync();
    }

    private async Task SearchAsync(bool delay = false)
    {
        if (context is not { } snapshot) return;
        search?.Cancel();
        using var request = new CancellationTokenSource();
        search = request;
        var token = request.Token;
        var goal = FocusGoal;
        string term = Query.Text?.Trim() ?? "";
        bool library = source == Mine;
        bool branded = source == Branded;
        if (term.Length == 0 && !library) term = seed;
        var old = snapshot.Original;
        var metric = goal.Field == null ? old.Energy : (goal.Read(old.Nutrition) is double n
            ? $"{goal.Field.Name} {DiaryTargets.Format(n, goal.Field.Unit)}" : $"{goal.Field.Name} unavailable");
        CurrentPortion.Text = $"{old.PortionDescription ?? "Recorded portion"}  ·  {metric}";
        Results.ItemsSource = null;
        Loading.IsRunning = Loading.IsVisible = true;
        try
        {
            if (!goal.FillGap && goal.Field != null && goal.Read(old.Nutrition) == null)
            {
                Status.Text = "This amount is missing from the original. Choose Compare portions to see other values.";
                return;
            }
            if (goal.Personal != null)
            {
                var current = goal.Personal.Including(old.Nutrition).After;
                CurrentPortion.Text += $"\nDay before swap · {current.ProgressText}";
                if (current.Met != false)
                {
                    Status.Text = current.Complete ? "Already within this target. Choose a different goal to compare." :
                        "The day is incomplete for this nutrient. Choose another comparison or correct missing data.";
                    return;
                }
            }
            if (!library && term.Length < 2)
            {
                Status.Text = "Enter at least two letters to search on this device.";
                return;
            }
            var labels = new LabelSearch(term);
            if (labels.Barcode != null && !PremiumAccess.Allows(PremiumFeature.Barcode))
            {
                Status.Text = "Barcode lookup requires Premium. Search by name or brand.";
                return;
            }
            Status.Text = branded ? "Looking through offline labels…" : "Finding alternatives…";
            if (delay) await Task.Delay(320, token);
            var options = await Task.Run(async () =>
            {
                var favorites = diary.ReadFoodFavorites();
                var foods = new List<FoodChoice>();
                var words = FoodCatalog.SearchWords(term);
                if (branded)
                {
                    var packed = await DeviceBranded.OpenAsync(token);
                    foreach (var hit in labels.Find(packed, token).Take(24))
                    {
                        token.ThrowIfCancellationRequested();
                        // Get the ingredient evidence before evaluating any label.
                        var version = packed.Versions(hit, token).FirstOrDefault(v => !v.Product.Provenance.Discontinued);
                        if (version != null) foods.Add(new FoodChoice(packed.Load(version)));
                    }
                }
                else
                {
                    foods.AddRange(diary.ReadCustomFoods().Where(f => FoodCatalog.MatchesWords(f.Name, words)).Select(f => new FoodChoice(f)));
                    foods.AddRange(diary.ReadProducts().Where(labels.Matches).Select(p => new FoodChoice(p)));
                    var ids = favorites.Where(f => f.Source == FavoriteSource.Usda && int.TryParse(f.Key, out _))
                        .Select(f => int.Parse(f.Key, System.Globalization.CultureInfo.InvariantCulture)).ToHashSet();
                    foods.AddRange((await catalog.GetByIdsAsync(ids, token)).Where(f => FoodCatalog.MatchesWords(f.Name, words))
                        .Select(f => new FoodChoice(f)));
                    if (!library)
                        foods.AddRange((await catalog.SearchAsync(term, token: token)).Select(f => new FoodChoice(f)));
                }
                return snapshot.Rank(foods, goal, favorites, token);
            }, token);
            token.ThrowIfCancellationRequested();
            Results.ItemsSource = options;
            string scope = term.Length == 0 ? "My foods" : $"“{term}”";
            Status.Text = options.Length == 0
                ? goal.Personal != null
                    ? "No closer matches with enough data to check your limits. Try another food or source."
                    : $"No matches for {scope}. Try another food, source or goal."
                : scope + (options.All(o => o.Matched) ? " · Same weight or volume" : " · Check serving sizes before swapping");
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex) when (ex is IOException or SqliteException or InvalidDataException or UnauthorizedAccessException)
        {
            if (!token.IsCancellationRequested) Status.Text = "Couldn’t read these foods. Try another source or search again.";
        }
        finally
        {
            if (search == request)
            {
                Loading.IsRunning = Loading.IsVisible = false;
                search = null;
            }
        }
    }

    private async void OptionTapped(object? sender, TappedEventArgs e) => await ReviewAsync(e.Parameter as SwapOption);
    private async void ReviewClicked(object? sender, EventArgs e) => await ReviewAsync((sender as Button)?.CommandParameter as SwapOption);

    private async Task ReviewAsync(SwapOption? option)
    {
        if (opening || context == null || option == null || Results.ItemsSource is not SwapOption[] current
            || !current.Contains(option)) return;
        opening = true;
        try
        {
            Query.Unfocus();
            await Navigation.PushAsync(new SwapReviewPage(diary, context, option, FocusGoal, this, editor, replaceIngredient));
        }
        finally { opening = false; }
    }
}
