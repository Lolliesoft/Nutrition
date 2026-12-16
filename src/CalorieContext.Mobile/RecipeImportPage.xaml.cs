using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.RegularExpressions;

namespace CalorieContext.Mobile;

internal sealed record ImportReviewRow(ImportedLine Line, CatalogFood? Suggestion, RecipeIngredient? Confirmed = null, bool Skipped = false)
{
    public string Original => Line.Original;
    public string Description => Skipped ? "Skipped" : Confirmed is { } item
        ? $"Confirmed · {item.Name} · {item.Portion}"
        : Suggestion is { } food
            ? $"Suggested · {food.Name} · " + (Line.Grams(food) is double grams ? $"{grams:0.###} g" : "Enter amount")
            : "No suggestion. Search for the food or skip this line.";
    public string ReviewText => Confirmed is null ? "Review" : "Edit";
    public bool CanReview => !Skipped && (Suggestion is not null || Confirmed is not null);
    public string SkipText => Skipped ? "Restore" : "Skip";
}

public partial class RecipeImportPage : ContentPage
{
    private readonly DiaryStore diary;
    private readonly FoodCatalog catalog;
    private readonly ObservableCollection<ImportReviewRow> rows = [];
    private RecipeReference? source;
    private CancellationTokenSource? reading;
    private bool opening;

    internal RecipeImportPage(DiaryStore diary, FoodCatalog catalog)
    {
        this.diary = diary;
        this.catalog = catalog;
        InitializeComponent();
        ProfileKeyboard.Attach(this, ImportScroll);
        BindableLayout.SetItemsSource(Rows, rows);
    }

    protected override void OnDisappearing()
    {
        reading?.Cancel();
        base.OnDisappearing();
    }

    private async void PasteClicked(object? sender, EventArgs e)
    {
        try
        {
            var text = await Clipboard.Default.GetTextAsync();
            if (string.IsNullOrWhiteSpace(text) || text.Length > 4096)
                ShowMessage("Copy a recipe link first, then tap Paste.");
            else
            {
                Link.Text = text.Trim();
                ShowMessage(null);
            }
        }
        catch (Exception error) when (error is FeatureNotSupportedException or InvalidOperationException)
        {
            ShowMessage("Paste the link directly into the address field.");
        }
    }

    private async void FetchClicked(object? sender, EventArgs e) => await ReadAsync(fromLink: true);
    private async void LinesClicked(object? sender, EventArgs e) => await ReadAsync(fromLink: false);
    private void CancelClicked(object? sender, EventArgs e) => reading?.Cancel();

    private async Task ReadAsync(bool fromLink)
    {
        if (reading is not null || !InputPanel.IsVisible) return;
        using var operation = new CancellationTokenSource();
        reading = operation;
        var token = operation.Token;
        ShowMessage(null);
        InputPanel.IsEnabled = false;
        BusyPanel.IsVisible = Spinner.IsRunning = true;
        Loading.Text = fromLink ? "Reading recipe…" : "Reading ingredients…";
        try
        {
            var link = Link.Text ?? "";
            var pasted = Pasted.Text ?? "";
            var draft = fromLink
                ? await Task.Run(() => RecipeLinkClient.Default.FetchAsync(link, token), token)
                : ImportedRecipe.FromLines("", null, pasted);
            token.ThrowIfCancellationRequested();
            var suggestions = new List<ImportReviewRow>();
            var matches = new Dictionary<string, CatalogFood?>(StringComparer.OrdinalIgnoreCase);
            foreach (var line in draft.Lines)
            {
                Loading.Text = $"Matching ingredient {suggestions.Count + 1} of {draft.Lines.Count}…";
                if (!matches.TryGetValue(line.Query, out var match) && FoodCatalog.SearchWords(line.Query).Length > 0)
                {
                    var results = await catalog.SearchAsync(line.Query);
                    token.ThrowIfCancellationRequested();
                    // Prefer a food with an exact household measure when the page gives a volume.
                    match = results.Take(8).FirstOrDefault(food => line.Grams(food) is > 0) ?? results.FirstOrDefault();
                    matches[line.Query] = match;
                }
                suggestions.Add(new(line, match));
            }
            source = draft.Source;
            Source.Text = source is null ? "Pasted ingredients" : $"From {new Uri(source.Link).IdnHost}";
            RecipeTitle.Text = draft.Name;
            YieldInput.Text = draft.Servings?.ToString(CultureInfo.CurrentCulture);
            rows.Clear();
            foreach (var suggestion in suggestions) rows.Add(suggestion);
            InputPanel.IsVisible = false;
            ReviewPanel.IsVisible = NextButton.IsVisible = true;
            UpdateReview();
            await ImportScroll.ScrollToAsync(0, 0, false);
        }
        catch (InvalidDataException error) { ShowMessage(error.Message); }
        catch (OperationCanceledException)
        {
            ShowMessage(token.IsCancellationRequested ? "Import cancelled." : "This site took too long. Try again or paste the ingredients.");
        }
        catch (Exception error) when (error is HttpRequestException or IOException or RegexMatchTimeoutException or NotSupportedException or UriFormatException)
        {
            ShowMessage("Couldn’t read that page. Check the link and connection, or paste the ingredients below.");
        }
        finally
        {
            BusyPanel.IsVisible = Spinner.IsRunning = false;
            InputPanel.IsEnabled = true;
            reading = null;
        }
    }

    private void UpdateReview()
    {
        int count = rows.Count(item => item.Confirmed is not null && !item.Skipped);
        int left = rows.Count(item => item.Confirmed is null && !item.Skipped);
        int skipped = rows.Count - count - left;
        NextButton.IsEnabled = count > 0 && left == 0;
        ShowMessage($"{count} confirmed · {left} to review · {skipped} skipped");
    }

    // A recipe can include the same ingredient twice, e.g. once for the topping.
    private int IndexOf(ImportReviewRow row)
    {
        for (int i = 0; i < rows.Count; i++)
            if (ReferenceEquals(rows[i], row)) return i;
        return -1;
    }

    private void Replace(ImportReviewRow row, RecipeIngredient? selection)
    {
        int index = IndexOf(row);
        if (index >= 0) rows[index] = row with { Confirmed = selection, Skipped = false };
        UpdateReview();
    }

    private async void SearchLine(object? sender, EventArgs e)
    {
        if (sender is not Button { BindingContext: ImportReviewRow row }) return;
        await OpenAsync(() => new FoodSearchPage(diary, catalog, DailyNavigation.Today,
            ingredientSelected: item => Replace(row, item), importedLine: row.Line));
    }

    private async void ReviewLine(object? sender, EventArgs e)
    {
        if (sender is not Button { BindingContext: ImportReviewRow row } || !row.CanReview) return;
        if (row.Confirmed is { } confirmed)
            await OpenAsync(() => new RecipeIngredientPage(confirmed, item => Replace(row, item), editing: true));
        else if (row.Suggestion is { } food)
            await OpenAsync(() => new RecipeIngredientPage(new(food.Name, 100, null, food.Id, food.Per100Grams),
                item => Replace(row, item), importedLine: row.Line, catalogFood: food));
    }

    private void SkipLine(object? sender, EventArgs e)
    {
        if (opening || sender is not Button { BindingContext: ImportReviewRow row }) return;
        int index = IndexOf(row);
        if (index >= 0) rows[index] = row with { Skipped = !row.Skipped };
        UpdateReview();
    }

    private async void NextClicked(object? sender, EventArgs e)
    {
        if (!NextButton.IsEnabled || opening) return;
        if (string.IsNullOrWhiteSpace(RecipeTitle.Text))
        {
            ShowMessage("Enter a recipe name.");
            await ImportScroll.ScrollToAsync(0, 0, true);
            RecipeTitle.Focus();
            return;
        }
        if (!Nutrition.TryParseOptionalAmount(YieldInput.Text, null, out var servings) || servings is not > 0)
        {
            ShowMessage("Enter the number of servings in this batch.");
            await ImportScroll.ScrollToAsync(0, 0, true);
            YieldInput.Focus();
            return;
        }
        var draft = new Recipe(Guid.NewGuid().ToString("N"), RecipeTitle.Text.Trim(), servings.Value, null,
            rows.Where(row => !row.Skipped).Select(row => row.Confirmed!).ToArray()) { Reference = source };
        await OpenAsync(() => new RecipeEditorPage(diary, catalog, detailsPage: this, imported: draft));
    }

    private async Task OpenAsync(Func<ContentPage> create)
    {
        if (opening) return;
        opening = true;
        try { await Navigation.PushAsync(create()); }
        finally { opening = false; }
    }

    private async void StartOver(object? sender, EventArgs e)
    {
        if (opening || !await DisplayAlertAsync("Start over?", "This will clear your ingredient matches.", "Start over", "Cancel")) return;
        ReviewPanel.IsVisible = NextButton.IsVisible = false;
        InputPanel.IsVisible = true;
        rows.Clear();
        ShowMessage(null);
        await ImportScroll.ScrollToAsync(0, 0, false);
    }

    private void ShowMessage(string? message)
    {
        Message.Text = message;
        Message.IsVisible = message is not null;
    }
}
