using System.Globalization;
using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

internal sealed class CookingRow : BindableObject
{
    private readonly Action? changed;
    private readonly string status;
    private bool selected;

    internal CookingRow(CookingIngredient ingredient, Action changed, bool preselect)
    {
        this.changed = changed;
        var check = ingredient.Check;
        Name = check.Name;
        Amounts = check.Amounts;
        CanUse = ingredient.CanUse;
        selected = preselect && CanUse && check.Ready;
        status = !CanUse ? check.Review ?? (check.Ready ? "Check quantity" : "No matching stock")
            : check.Ready ? $"Use {new ShoppingQuantity(check.Required!.Value, check.Unit).Display}"
            : $"{check.Detail} · Use available stock only";
        Batches = string.Join("\n\n", ingredient.Uses.Select(use => use.Description));
    }

    internal CookingRow(PantryUse use)
    {
        Name = use.Before.Name;
        Amounts = use.Batch;
        status = use.Change + (use.Warning is null ? "" : $" · {use.Warning}");
    }

    public string Name { get; }
    public string Amounts { get; }
    public string SelectionLabel => $"Use {Name} from pantry, {Amounts}";
    public bool CanUse { get; }
    public string? Batches { get; }
    public bool ShowBatches => Selected && CanUse;
    public string Status => changed is null || Selected ? status : $"Skipped · {status}";
    public bool Selected
    {
        get => selected;
        set
        {
            if (!CanUse || value == selected)
                return;
            selected = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(Status));
            OnPropertyChanged(nameof(ShowBatches));
            changed?.Invoke();
        }
    }
}

public partial class CookRecipePage : ContentPage
{
    private readonly DiaryStore diary;
    private readonly string? recipeId;
    private readonly double? initialAmount;
    private readonly PortionUnit initialUnit;
    private readonly bool alreadyCooked;
    private Recipe? recipe;
    private PantryRecipeIndex? stock;
    private PantryCookPreview? preview;
    private PantryCookReceipt? receipt;
    private CookingRow[] rows = [];
    private DateOnly today;
    private bool busy;
    private bool IsTop => Navigation.NavigationStack.LastOrDefault() == this;

    internal CookRecipePage(DiaryStore diary, string recipeId, double? amount, PortionUnit unit = PortionUnit.Servings,
        bool alreadyCooked = false)
    {
        this.diary = diary;
        this.recipeId = recipeId;
        initialAmount = amount;
        initialUnit = unit;
        this.alreadyCooked = alreadyCooked;
        InitializeComponent();
        Keep.Toggled += (_, e) =>
        {
            LeftoverFields.IsVisible = e.Value;
            UpdateSummary();
        };
        if (alreadyCooked)
        {
            Title = "Save leftovers";
            Keep.IsToggled = true;
        }
        ToSave.TextChanged += (_, _) => UpdateSummary();
        Amount.TextChanged += (_, _) => UpdatePortion();
    }

    internal CookRecipePage(DiaryStore diary, PantryCookReceipt receipt)
    {
        this.diary = diary;
        InitializeComponent();
        ShowReceipt(receipt);
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (receipt is null && !busy)
            await LoadAsync();
    }

    private async Task LoadAsync()
    {
        Apply.IsEnabled = Quantity.IsVisible = false;
        Summary.Text = "Checking pantry…";
        preview = null;
        stock = null;
        BindableLayout.SetItemsSource(Ingredients, null);
        today = DateOnly.FromDateTime(DateTime.Today);
        try
        {
            var snapshot = await Task.Run(() => diary.ReadPantryRecipes(today));
            if (!IsTop)
                return;
            var current = snapshot.Recipes.FirstOrDefault(r => r.Id == recipeId);
            if (current is null)
            {
                Summary.Text = "This saved recipe is no longer available.";
                return;
            }
            if (recipe is null)
            {
                var servings = initialAmount is double value
                    ? new ServingMeasurements(current.GramsPerServing, null).Convert(value, initialUnit, PortionUnit.Servings)
                    : null;
                if (servings.HasValue)
                    SetAmount(servings.Value);
            }
            recipe = current;
            stock = snapshot.Stock;
            RecipeName.Text = recipe.Name;
            Basis.Text = $"Current recipe · {recipe.Yield}";
            Quantity.IsVisible = true;
            Heading.Text = "Choose ingredients to use";
            Hint.Text = alreadyCooked ? "Select an ingredient only if it still needs to come out of your pantry."
                : "Earliest best-before dates first. Past dates are excluded. Short ingredients start unchecked.";
            UpdatePortion();
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            Summary.Text = "Couldn’t read this recipe or pantry. Reopen to try again.";
        }
    }

    private void SetAmount(double servings)
    {
        string value = servings.ToString(CultureInfo.CurrentCulture);
        Amount.MaxLength = Math.Max(Amount.MaxLength, value.Length);
        Amount.Text = value;
    }

    private void SingleClicked(object? sender, EventArgs e) => SetAmount(1);
    private void BatchClicked(object? sender, EventArgs e)
    {
        if (recipe is not null)
            SetAmount(recipe.Servings);
    }

    private void UpdatePortion()
    {
        if (recipe is null || stock is null || receipt is not null)
            return;
        if (!ServingMeasurements.TryReadAmount(Amount.Text, recipe.Servings, out var count)
            || count is not double servings || recipe.ScaleToServings(servings) is null)
        {
            preview = null;
            Apply.IsEnabled = false;
            Summary.Text = "Enter a valid number of servings above zero.";
            BindableLayout.SetItemsSource(Ingredients, null);
            return;
        }
        preview = PantryCookPreview.Create(recipe, servings, today, stock);
        ToSave.Placeholder = $"All {Recipe.DescribeServings(servings)}";
        rows = preview.Ingredients.Select(item => new CookingRow(item, UpdateSummary, !alreadyCooked)).ToArray();
        BindableLayout.SetItemsSource(Ingredients, rows);
        UpdateSummary();
    }

    private bool TryReadSavedAmount(out double servings)
    {
        servings = 0;
        if (preview is null || !ServingMeasurements.TryReadAmount(ToSave.Text, preview.Servings, out var value))
            return false;
        servings = value ?? preview.Servings;
        return servings <= preview.Servings;
    }

    private void UpdateSummary()
    {
        if (preview is null || receipt is not null)
            return;
        int count = rows.Count(item => item.Selected);
        Apply.Text = !Keep.IsToggled ? "Update pantry" : count == 0 ? "Save leftovers" : "Update pantry & save";
        if (Keep.IsToggled)
        {
            Apply.IsEnabled = TryReadSavedAmount(out double servings);
            Summary.Text = !Apply.IsEnabled ? $"Enter more than zero and up to {Recipe.DescribeServings(preview.Servings)}."
                : $"{Recipe.DescribeServings(servings)} to save · " +
                    (count == 0 ? "No pantry deduction" : $"{count} of {rows.Length} ingredients selected");
            return;
        }
        Apply.IsEnabled = count > 0;
        Summary.Text = !rows.Any(item => item.CanUse) ? "No usable stock. Check quantities, units and dates in Pantry."
            : count == 0 ? "Select ingredients to deduct from your pantry."
            : $"{count} of {rows.Length} selected · Your diary and plans stay unchanged.";
    }

    private async void ApplyClicked(object? sender, EventArgs e)
    {
        if (busy || preview is not { } reviewed || receipt is not null)
            return;
        int[] selected = Enumerable.Range(0, rows.Length).Where(i => rows[i].Selected).ToArray();
        LeftoverRequest? keep = null;
        if (Keep.IsToggled && TryReadSavedAmount(out double servings))
            keep = new(servings, Storage.Location, Storage.Date);
        if (Keep.IsToggled != (keep is not null) || (selected.Length == 0 && keep is null))
            return;
        busy = true;
        Amount.Unfocus();
        ToSave.Unfocus();
        Content.IsEnabled = false;
        try
        {
            int partial = selected.Count(i => !reviewed.Ingredients[i].Check.Ready);
            string note = partial == 0 ? "" : $"\nUsing only available stock for {partial} short.";
            string action = selected.Length > 0 ? $"{selected.Length} selected · {rows.Length - selected.Length} skipped{note}"
                : "No pantry stock will change.";
            string detail = keep is null ? "Only pantry stock will change. You can undo the latest cook from Pantry."
                : $"Save {Recipe.DescribeServings(keep.Servings)} · {keep.Location}" +
                    (keep.BestBefore is DateOnly date ? $" · Best before {date:MMM d, yyyy}" : "") +
                    "\nNothing will be logged in your diary.";
            string message = $"{reviewed.Recipe.Name} · {Recipe.DescribeServings(reviewed.Servings)}\n{action}\n\n{detail}";
            if (!await DisplayAlertAsync(keep is null ? "Use these ingredients?" : "Save leftovers?", message,
                selected.Length == 0 ? "Save" : keep is null ? "Use stock" : "Use stock & save", "Cancel") || !IsTop)
                return;
            var saved = await Task.Run(() => diary.TryCookRecipe(reviewed, selected, DateOnly.FromDateTime(DateTime.Today), keep));
            if (!IsTop)
                return;
            if (saved is null)
            {
                await LoadAsync();
                await DisplayAlertAsync("Review again", "Stock, recipe or date changed. Nothing was deducted.", "OK");
                return;
            }
            ShowReceipt(saved);
            await ReviewScroll.ScrollToAsync(0, 0, false);
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            await DisplayAlertAsync("Couldn’t update pantry", "No ingredients were deducted. Review your pantry and try again.", "OK");
        }
        finally
        {
            busy = false;
            Content.IsEnabled = true;
        }
    }

    private void ShowReceipt(PantryCookReceipt saved)
    {
        receipt = saved;
        bool deducted = saved.Uses.Length > 0;
        Title = deducted ? "Last cook" : "Prepared meal";
        RecipeName.Text = saved.RecipeName;
        Basis.Text = $"{saved.Day:MMM d, yyyy} · {Recipe.DescribeServings(saved.Servings)}";
        Quantity.IsVisible = Apply.IsVisible = false;
        if (saved.Leftovers is { } batch)
        {
            SavedBatch.IsVisible = true;
            BatchSummary.Text = $"{batch.Describe(batch.Saved)} · {batch.Location}\n{batch.Energy}";
        }
        Heading.Text = deducted ? "Pantry updated" : "Pantry unchanged";
        Hint.Text = (deducted ? "Amounts before and after cooking. " : "") +
            "Your diary, meal plans and shopping list haven’t changed.";
        BindableLayout.SetItemsSource(Ingredients, saved.Uses.Select(use => new CookingRow(use)).ToArray());
        Summary.Text = saved.Leftovers is null ? "Undo is available until the next cook or a change to these batches."
            : "Undo restores stock and removes these leftovers. Using any portion ends undo.";
        if (!deducted)
            HideUndo();
        if (saved.UndoBlocked)
        {
            HideUndo();
            Summary.IsVisible = true;
            Summary.Text = "Remove the reserved portions from your meal plans before undoing this cook.";
        }
        ResultActions.IsVisible = true;
    }

    private void HideUndo()
    {
        Undo.IsVisible = Summary.IsVisible = false;
        Grid.SetColumn(Done, 0);
        Grid.SetColumnSpan(Done, 2);
    }

    private async void LeftoversClicked(object? sender, EventArgs e)
    {
        if (busy || !IsTop)
            return;
        busy = true;
        try
        {
            if (Navigation.NavigationStack.SkipLast(1).LastOrDefault() is LeftoversPage)
                await Navigation.PopAsync();
            else
            {
                await Navigation.PushAsync(new LeftoversPage(diary, DateOnly.FromDateTime(DateTime.Today)));
                Navigation.RemovePage(this);
            }
        }
        finally { busy = false; }
    }

    private async void UndoClicked(object? sender, EventArgs e)
    {
        if (busy || receipt is not { } saved)
            return;
        busy = true;
        Content.IsEnabled = false;
        try
        {
            string remove = saved.Leftovers is null ? "" : $"\nThis also removes {saved.Leftovers.Quantity} in Leftovers.";
            if (!await DisplayAlertAsync("Undo last cook?", $"Restore pantry amounts from before cooking {saved.RecipeName}?{remove}",
                "Restore stock", "Cancel") || !IsTop)
                return;
            bool restored = await Task.Run(() => diary.TryUndoCook(saved));
            if (!IsTop)
                return;
            HideUndo();
            SavedBatch.IsVisible = false;
            BindableLayout.SetItemsSource(Ingredients, null);
            Heading.Text = restored ? "Pantry restored" : "Undo unavailable";
            Hint.Text = restored ? "The previous amounts are back in your pantry."
                : "The pantry or last cook changed. No quantities were restored.";
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            await DisplayAlertAsync("Couldn’t undo", "No stock was changed. Reopen the pantry to try again.", "OK");
        }
        finally
        {
            busy = false;
            Content.IsEnabled = true;
        }
    }

    private async void DoneClicked(object? sender, EventArgs e)
    {
        if (!busy && IsTop)
            await Navigation.PopAsync();
    }

    protected override bool OnBackButtonPressed() => busy || base.OnBackButtonPressed();
}
