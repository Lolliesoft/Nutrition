using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

internal sealed record ImportReviewRow(ImportedLine Line, CatalogFood? Suggestion, RecipeIngredient? Confirmed = null,
    bool Skipped = false, bool Remembered = false)
{
    public string Original => Line.Original;
    public string Description => Skipped ? "Skipped" : Confirmed is { } item
        ? $"Confirmed · {item.Name} · {item.Portion}"
        : Suggestion is { } food
            ? $"{(Remembered ? "Previously used" : "Suggested")} · {food.Name} · " + (Line.Grams(food) is double grams ? $"{grams:0.###} g" : "Enter amount")
            : "No suggestion. Search for the food or skip this line.";
    public string? Missing => Skipped ? null : Confirmed?.MissingNutrition;
    public bool ShowMissing => Missing is not null;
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
    private readonly string draftId;
    private RecipeImportDraft? resume;
    private bool configuring = true;
    private bool initialized;

    internal RecipeImportPage(DiaryStore diary, FoodCatalog catalog, RecipeImportDraft? draft = null, RecipeShare? shared = null)
    {
        this.diary = diary;
        this.catalog = catalog;
        draftId = draft?.Id ?? Guid.NewGuid().ToString("N");
        resume = draft;
        InitializeComponent();
        ProfileKeyboard.Attach(this, ImportScroll);
        BindableLayout.SetItemsSource(Rows, rows);
        Link.Text = draft?.Link ?? shared?.Link ?? "";
        Pasted.Text = draft?.Pasted ?? shared?.Ingredients ?? "";
        ShowMessage(shared?.Hint);
        Grid.SetColumnSpan(SaveDraft, 2);
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (initialized) return;
        initialized = true;
        Actions.IsEnabled = InputPanel.IsEnabled = false;
        try
        {
            var preferences = await Task.Run(diary.ReadRecipeMatches);
            Remember.IsToggled = preferences.Remember;
            if (resume is { Lines.Length: > 0 } draft)
            {
                var ids = draft.Lines.Where(row => row.SuggestionId.HasValue).Select(row => row.SuggestionId!.Value).ToHashSet();
                var foods = (await catalog.GetByIdsAsync(ids)).ToDictionary(food => food.Id);
                var restored = draft.Lines.Select(row => new ImportReviewRow(ImportedLine.Parse(row.Text),
                    foods.GetValueOrDefault(row.SuggestionId ?? 0), row.Confirmed, row.Skipped));
                ShowReview(draft.Name, draft.Servings, draft.Source, restored);
            }
            resume = null;
        }
        catch (Exception error) when (error is IOException or SqliteException or InvalidDataException)
        {
            ShowMessage("Couldn’t load saved matches. Reopen this import and try again.");
        }
        finally
        {
            configuring = false;
            Actions.IsEnabled = InputPanel.IsEnabled = true;
        }
    }

    private async void RememberChanged(object? sender, ToggledEventArgs e)
    {
        if (configuring) return;
        configuring = true;
        Actions.IsEnabled = InputPanel.IsEnabled = false;
        try
        {
            if (!e.Value && !await DisplayAlertAsync("Forget food matches?",
                "Turning this off clears remembered foods. Saved recipes and drafts stay available.", "Forget", "Cancel"))
            {
                Remember.IsToggled = true;
                return;
            }
            await Task.Run(() => diary.RememberRecipeMatches(e.Value));
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            Remember.IsToggled = !e.Value;
            ShowMessage("Couldn’t change matching preferences. Try again.");
        }
        finally
        {
            configuring = false;
            Actions.IsEnabled = InputPanel.IsEnabled = true;
        }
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
                var shared = RecipeShare.Read(text);
                Link.Text = shared.Link;
                ShowMessage(shared.Link.Length > 0 ? null : "Copy a public HTTPS recipe address first.");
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
        if (reading is not null || configuring || opening || !InputPanel.IsVisible) return;
        using var operation = new CancellationTokenSource();
        reading = operation;
        var token = operation.Token;
        ShowMessage(null);
        Actions.IsVisible = InputPanel.IsEnabled = false;
        BusyPanel.IsVisible = Spinner.IsRunning = true;
        Loading.Text = fromLink ? "Reading recipe…" : "Reading ingredients…";
        try
        {
            var link = Link.Text ?? "";
            var pasted = Pasted.Text ?? "";
            if (fromLink && !await ConfirmDuplicateAsync(link, token)) return;
            var draft = fromLink
                ? await Task.Run(() => RecipeLinkClient.Default.FetchAsync(link, token), token)
                : await Task.Run(() => ImportedRecipe.FromLines("", null, pasted), token);
            token.ThrowIfCancellationRequested();
            if (draft.Source is { } source && RecipeShare.SourceKey(source.Link) != RecipeShare.SourceKey(link) &&
                !await ConfirmDuplicateAsync(source.Link, token)) return;
            var preferences = await Task.Run(diary.ReadRecipeMatches, token);
            var suggestions = new List<ImportReviewRow>();
            var matches = new Dictionary<string, (CatalogFood? Food, bool Remembered)>(StringComparer.OrdinalIgnoreCase);
            foreach (var line in draft.Lines)
            {
                Loading.Text = $"Matching ingredient {suggestions.Count + 1} of {draft.Lines.Count}…";
                if (!matches.TryGetValue(line.Original, out var match))
                {
                    match = await preferences.SuggestAsync(line, catalog);
                    token.ThrowIfCancellationRequested();
                    matches[line.Original] = match;
                }
                suggestions.Add(new(line, match.Food, Remembered: match.Remembered));
            }
            ShowReview(draft.Name, draft.Servings?.ToString(CultureInfo.CurrentCulture), draft.Source, suggestions);
            await ImportScroll.ScrollToAsync(0, 0, false);
        }
        catch (InvalidDataException error) { ShowMessage(error.Message); }
        catch (OperationCanceledException)
        {
            ShowMessage(token.IsCancellationRequested ? "Import cancelled." : "This site took too long. Try again or paste the ingredients.");
        }
        catch (SqliteException) { ShowMessage("Couldn’t check saved recipes. Try again."); }
        catch (Exception error) when (error is HttpRequestException or IOException or RegexMatchTimeoutException or NotSupportedException or UriFormatException)
        {
            ShowMessage(fromLink
                ? "Couldn’t read that page. Check the link and connection, or paste the ingredients below."
                : "Couldn’t match the ingredients. Check the lines and try again, or save a draft.");
        }
        finally
        {
            BusyPanel.IsVisible = Spinner.IsRunning = false;
            Actions.IsVisible = InputPanel.IsEnabled = true;
            reading = null;
        }
    }

    private async Task<bool> ConfirmDuplicateAsync(string link, CancellationToken token)
    {
        var existing = await Task.Run(() => diary.FindImportedRecipe(link), token);
        token.ThrowIfCancellationRequested();
        return existing is null || await DisplayAlertAsync("Recipe already saved",
            $"“{existing.Name}” came from this page. Import another copy?", "Import copy", "Cancel");
    }

    private void ShowReview(string name, string? servings, RecipeReference? reference, IEnumerable<ImportReviewRow> suggestions)
    {
        source = reference;
        Source.Text = source is null ? "Pasted ingredients" : $"From {new Uri(source.Link).IdnHost}";
        RecipeTitle.Text = name;
        YieldInput.Text = servings;
        rows.Clear();
        foreach (var row in suggestions) rows.Add(row);
        InputPanel.IsVisible = false;
        ReviewPanel.IsVisible = NextButton.IsVisible = true;
        Grid.SetColumnSpan(SaveDraft, 1);
        UpdateReview();
    }

    private RecipeImportDraft Snapshot() => InputPanel.IsVisible
        ? new(draftId, "", "", null, [], Link.Text?.Trim() ?? "", Pasted.Text ?? "")
        : new(draftId, RecipeTitle.Text?.Trim() ?? "", YieldInput.Text?.Trim() ?? "", source,
            rows.Select(row => new RecipeDraftLine(row.Original, row.Confirmed, row.Skipped, row.Suggestion?.Id)).ToArray());

    private async void DraftClicked(object? sender, EventArgs e)
    {
        if (opening || configuring || reading is not null) return;
        var draft = Snapshot();
        if (!draft.IsValid)
        {
            ShowMessage("Enter a public HTTPS link or paste ingredients to save a draft.");
            return;
        }
        opening = true;
        Actions.IsEnabled = ImportScroll.IsEnabled = false;
        try
        {
            await Task.Run(() => diary.SaveRecipeDraft(draft));
            if (ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this))
                await Navigation.PopAsync();
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException or ArgumentException)
        {
            ShowMessage("Couldn’t save the draft. Check the ingredients and try again.");
        }
        finally
        {
            opening = false;
            Actions.IsEnabled = ImportScroll.IsEnabled = true;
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
        var draft = Snapshot();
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
        Grid.SetColumnSpan(SaveDraft, 2);
        source = null;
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
