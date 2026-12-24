using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

public partial class ScanMealPage : ContentPage
{
    private readonly DiaryStore diary;
    private readonly FoodCatalog catalog;
    private readonly ScanMeal list;
    internal PremiumFeature? RequiredAccess => list.Editing != null
        ? PremiumFeature.Meals : PremiumFeatures.ScanDestination(list.Destination);
    private ScanReview? review;
    private bool saving;
    private bool editing;
    private int version;

    internal static async Task OpenAsync(ContentPage host, DiaryStore diary, FoodCatalog catalog, DateOnly day,
        string? meal = null, EntryDestination destination = EntryDestination.Diary, bool resume = false,
        SavedMeal? saved = null, bool edit = false, bool recipe = false, bool duplicate = false)
    {
        // A diary reminder can belong to "Scan several". Starting Meal Builder,
        // opening a saved meal or resuming a meal plan still needs meal access.
        if (PremiumFeatures.OpenMeal(destination, resume, saved != null) is { } required &&
            !await PremiumAccess.RequireAsync(host, required)) return;
        try
        {
            var list = await Task.Run(() => diary.ReadScanner(destination).Pending);
            if (resume && list == null)
            {
                await host.DisplayAlertAsync("Nothing to resume", "This list has already been finished or cleared.", "OK");
                return;
            }
            if (list != null && !resume)
            {
                var message = $"{list.Meal} · {list.Day:MMM d} · {list.Items.Count} foods. Finish or clear this meal before starting another.";
                if (!await host.DisplayAlertAsync("Resume unfinished meal?", message, "Resume", "Cancel")) return;
                saved = null;
            }
            list ??= new(day, meal, destination);
            if (saved != null)
            {
                var portions = diary.SavedPortions(saved, day);
                if (edit) list.Editing = MealEdit.Capture(saved, portions);
                diary.UpdateScans(list, portions);
            }
            var page = new ScanMealPage(diary, catalog, list);
            await host.Navigation.PushAsync(page);
            if (saved != null && (recipe || duplicate))
            {
                await page.RefreshAsync();
                if (recipe) page.RecipeClicked(null, EventArgs.Empty);
                else await page.SaveMealAsync(saved.Name);
            }
        }
        catch (Exception ex) when (ex is SqliteException or InvalidDataException)
        {
            await host.DisplayAlertAsync("Meal Builder", "Couldn’t open this meal. Reopen Foods and try again.", "OK");
        }
    }

    internal ScanMealPage(DiaryStore diary, FoodCatalog catalog, ScanMeal list)
    {
        this.diary = diary;
        this.catalog = catalog;
        this.list = list;
        InitializeComponent();
        ScanDay.Date = list.Day.ToDateTime(TimeOnly.MinValue);
        ScanDay.DateSelected += async (_, _) =>
        {
            if (!saving && ScanDay.Date is DateTime date && DateOnly.FromDateTime(date) != list.Day)
                await UpdateListAsync([.. list.Items], day: DateOnly.FromDateTime(date));
        };
        if (list.Editing != null) KeepMeal.Text = "Save changes";
        if (list.Destination == EntryDestination.Draft)
        {
            Save.Text = "Add to meal plan";
            Alternate.Text = "Add to diary";
        }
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
        Actions.IsEnabled = Check.IsVisible = Extras.IsVisible = false;
        review = null;
        Status.Text = notice;
        Status.IsVisible = notice != null;
        var entries = list.Entries();
        SwapMessage.Show(diary, undo => undo.Matches(list), () => RefreshAsync(), list);
        ClearAction.IsEnabled = entries.Length > 0 && !saving;
        var token = list.Token;
        BindableLayout.SetItemsSource(Items, list.Items.ToArray());
        Count.Text = list.Editing?.Name ?? (entries.Length == 1 ? "1 food" : $"{entries.Length} foods");
        var total = Nutrition.Total(entries);
        Energy.Text = Nutrition.FormatCalories(total.Calories);
        Macros.Text = $"Protein {Nutrition.FormatGrams(total.Protein)}  ·  Carbs {Nutrition.FormatGrams(total.Carbs)}  ·  Fat {Nutrition.FormatGrams(total.Fat)}";
        Projection.Text = entries.Length == 0 ? "Choose foods below. Your unfinished meal is saved automatically." : "Checking totals…";
        if (entries.Length == 0) { Macros.Text = "Start with a food or reuse a saved meal."; return; }
        try
        {
            var result = await Task.Run(() => diary.ReviewScans(entries, list.Destination));
            if (request != version) return;
            review = result with { ScanToken = token };
            Projection.Text = (list.Destination == EntryDestination.Draft ? "Projected day" : "Day after adding")
                + " · " + review.ProjectedEnergy;
            Extras.Text = review.Nutrients;
            Extras.IsVisible = Extras.Text.Length > 0;
            Check.IsVisible = true;
            Check.Text = review.Checks.Alerts.Count > 0 ? $"Meal impact · {review.Checks.Alerts.Count} to review  ›" : "Meal impact & Health Advisor  ›";
            Actions.IsEnabled = !saving;
        }
        catch (Exception ex) when (ex is SqliteException or InvalidDataException)
        {
            if (request == version) Projection.Text = "Couldn’t load the diary. Reopen Meal Builder to try again.";
        }
    }

    private async void MealChanged(object? sender, EventArgs e)
    {
        if (saving || Meal.SelectedItem is not string selected || selected == list.Meal) return;
        await UpdateListAsync([.. list.Items], selected);
    }

    private async Task UpdateListAsync(ScanPortion[] items, string? meal = null, DateOnly? day = null)
    {
        if (RequiredAccess is { } feature && !await PremiumAccess.RequireAsync(this, feature)) return;
        try
        {
            diary.UpdateScans(list, items, meal, day);
            await RefreshAsync();
        }
        catch (Exception ex) when (ex is SqliteException or InvalidDataException)
        {
            ScanDay.Date = list.Day.ToDateTime(TimeOnly.MinValue);
            Meal.SelectedItem = list.Meal;
            await RefreshAsync("Couldn’t update the list. Reopen Meal Builder and try again.");
        }
    }

    private async void ClearClicked(object? sender, EventArgs e)
    {
        if (saving || editing || list.Items.Count == 0) return;
        if (!await DisplayAlertAsync("Clear unfinished meal?", "Saved meals, diary and plans will stay unchanged.", "Clear", "Keep")) return;
        await UpdateListAsync([]);
        if (list.Items.Count == 0)
        {
            list.Editing = null;
            KeepMeal.Text = "Save as meal";
            await RefreshAsync();
        }
    }

    private async void RemoveClicked(object? sender, EventArgs e)
    {
        if (saving || sender is not Button { CommandParameter: ScanPortion portion }) return;
        await UpdateListAsync(list.Items.Where(item => !ReferenceEquals(item, portion)).ToArray());
    }

    private async void SwapClicked(object? sender, EventArgs e)
    {
        if (sender is not Button { CommandParameter: ScanPortion portion }) return;
        int row = list.Items.FindIndex(item => ReferenceEquals(item, portion));
        if (row >= 0)
            await OpenEditorAsync(() => new FoodSwapPage(diary, catalog, SwapTarget.ForBuilder(list, row)));
    }

    private async void EditClicked(object? sender, EventArgs e)
    {
        if (saving || editing || sender is not Button { CommandParameter: ScanPortion portion }) return;
        int row = list.Items.FindIndex(p => ReferenceEquals(p, portion));
        if (row < 0) return;
        editing = true;
        try
        {
            if (portion.Food is { } food)
            {
                await Navigation.PushAsync(new RecipeIngredientPage(food, edited =>
                {
                    var items = list.Items.ToList();
                    if (edited == null) items.RemoveAt(row);
                    else items[row] = new(edited);
                    diary.UpdateScans(list, items.ToArray());
                }, editing: true, scanPicker: true));
                return;
            }
            await Navigation.PushAsync(new EntryPage(diary, list.Day, meal: list.Meal, product: portion.Product,
                destination: list.Destination, scans: list, editingScan: portion, scanPortion: edited =>
                {
                    var items = list.Items.ToArray();
                    items[row] = edited;
                    diary.UpdateScans(list, items);
                }));
        }
        finally { editing = false; }
    }

    private async void ChecksClicked(object? sender, EventArgs e)
    {
        if (review is { } current) await OpenEditorAsync(() => new MealImpactPage([current.Impact], preview: true));
    }

    private async void MoreClicked(object? sender, EventArgs e)
    {
        if (saving || editing) return;
        if (PremiumFeatures.ScanDestination(list.Destination) is { } feature &&
            !await PremiumAccess.RequireAsync(this, feature)) return;
        if (Navigation.NavigationStack.Count > 1 && Navigation.NavigationStack[^2] is BarcodePage)
            await Navigation.PopAsync();
        else
            await OpenEditorAsync(() => new BarcodePage(diary, catalog, list.Day, list.Meal, list.Destination, builder: list));
    }

    private async Task OpenEditorAsync(Func<ContentPage> createPage)
    {
        if (saving || editing) return;
        editing = true;
        try { await Navigation.PushAsync(createPage()); }
        finally { editing = false; }
    }

    private void Append(ScanPortion portion) => diary.UpdateScans(list, [.. list.Items, portion]);

    private async void FindClicked(object? sender, EventArgs e) =>
        await OpenEditorAsync(() => new FoodSearchPage(diary, catalog, list.Day, list.Meal,
            list.Destination, builder: list));

    private async void SavedClicked(object? sender, EventArgs e)
    {
        if (saving || editing || !await PremiumAccess.RequireAsync(this, PremiumFeature.Meals)) return;
        editing = true;
        try
        {
            var saved = await Task.Run(diary.ReadSavedMeals);
            if (saved.Count == 0)
            {
                await DisplayAlertAsync("Saved meals", "Build a meal and choose Save as meal to reuse its portions here.", "OK");
                return;
            }
            var choice = await DisplayActionSheetAsync("Add saved portions", "Cancel", null, saved.Select(m => m.Name).ToArray());
            var selected = saved.FirstOrDefault(m => m.Name == choice);
            if (selected != null) await UpdateListAsync([.. list.Items, .. diary.SavedPortions(selected, list.Day)]);
        }
        catch (Exception ex) when (ex is SqliteException or InvalidDataException)
        {
            await RefreshAsync("Couldn’t open the saved meal. Please try again.");
        }
        finally { editing = false; }
    }

    private async void ManualClicked(object? sender, EventArgs e) =>
        await OpenEditorAsync(() => new EntryPage(diary, list.Day, meal: list.Meal, customEditor: true,
            scanPortion: Append, scans: list));

    private async void RecipeClicked(object? sender, EventArgs e)
    {
        if (!saving && !editing && review is { } snapshot &&
            await PremiumAccess.RequireAsync(this, PremiumFeature.Recipes))
            await OpenEditorAsync(() => new RecipeEditorPage(diary, catalog, scans: snapshot));
    }

    private void SetSaving(bool value)
    {
        saving = value;
        NavigationPage.SetHasBackButton(this, !value);
        Contents.IsEnabled = !value;
        ClearAction.IsEnabled = !value && list.Items.Count > 0;
        Actions.IsEnabled = !value && review != null;
    }

    private void Finish()
    {
        review = null;
        list.Token = null;
        list.Items.Clear();
    }

    private async void SaveMealClicked(object? sender, EventArgs e) => await SaveMealAsync();

    private async Task SaveMealAsync(string? copy = null)
    {
        if (saving || editing || review is not { } pending ||
            !await PremiumAccess.RequireAsync(this, PremiumFeature.Meals)) return;
        SetSaving(true);
        try
        {
            var editingMeal = list.Editing;
            if (editingMeal != null)
            {
                string? action = await DisplayActionSheetAsync(editingMeal.Name, "Cancel", null, "Update saved meal", "Save a copy");
                if (action is not ("Update saved meal" or "Save a copy")) return;
                if (action == "Save a copy") { copy = editingMeal.Name; editingMeal = null; }
            }
            string? name = await DisplayPromptAsync(editingMeal != null ? "Update saved meal" : "Save as meal",
                "Keep these portions in Saved meals. Past diary entries stay unchanged.",
                "Save", "Cancel", "Meal name", maxLength: SavedMeal.MaxNameLength,
                initialValue: editingMeal?.Name ?? (copy == null ? "" : $"{copy} copy"));
            if (name == null) return;
            if (string.IsNullOrWhiteSpace(name))
            {
                await RefreshAsync("Enter a name to save this meal.");
                return;
            }
            if (!await PremiumAccess.RequireAsync(this, PremiumFeature.Meals)) return;
            await Task.Run(() => diary.SaveScannedMeal(pending, name, editingMeal));
            Finish();
            await DisplayAlertAsync("Meal saved", $"Find {name.Trim()} in Saved meals. No foods were logged.", "Done");
            await Navigation.PopToRootAsync();
        }
        catch (InvalidOperationException ex) { await RefreshAsync(ex.Message); }
        catch (Exception ex) when (ex is SqliteException or InvalidDataException)
        {
            await RefreshAsync("Couldn’t save the meal. Reopen Meal Builder and try again.");
        }
        finally { SetSaving(false); }
    }

    private async void SaveClicked(object? sender, EventArgs e)
    {
        if (saving || editing || review is not { } pending) return;
        var destination = sender != Alternate ? list.Destination :
            list.Destination == EntryDestination.Diary ? EntryDestination.Draft : EntryDestination.Diary;
        // Ask before mutating or consuming the pending list. Back returns to this review.
        if (PremiumFeatures.ScanDestination(destination) is { } feature &&
            !await PremiumAccess.RequireAsync(this, feature)) return;
        SetSaving(true);
        try
        {
            if (sender == Alternate)
            {
                // The plan already includes other draft foods. Check the selected destination before confirming.
                var alternate = await Task.Run(() => diary.ReviewScans(pending.Entries, destination));
                pending = alternate with { ScanToken = pending.ScanToken, Origin = list.Destination };
            }
            bool planning = pending.Destination == EntryDestination.Draft;
            var title = planning ? "Add to meal plan?" : "Add to diary?";
            var projection = planning ? "Projected day" : "Day after adding";
            string undo = planning ? "Undo in the meal planner’s Barcode lookup." : "Undo in Barcode lookup.";
            string message = $"{pending.Meal} · {pending.Day:ddd, MMM d, yyyy}\n{Count.Text} · {Energy.Text}\n{projection} · {pending.ProjectedEnergy}";
            if (!await DisplayAlertAsync(title, message + pending.Checks.BeforeLogging + "\n\n" + undo, "Confirm", "Cancel")) return;
            if (RequiredAccess is { } access && !await PremiumAccess.RequireAsync(this, access)) return;
            if (planning && !await PremiumAccess.RequireAsync(this, PremiumFeature.Meals)) return;
            if (!await Task.Run(() => diary.TrySaveScans(pending)))
            {
                await RefreshAsync("Your diary, meal or checks changed. Review again before saving.");
                return;
            }
            Finish();
            if (planning && !Navigation.NavigationStack.Any(page => page is MealPlanPage))
            {
                await DisplayAlertAsync("Added to meal plan", $"{pending.Meal} · {pending.Day:ddd, MMM d, yyyy}\nNo foods were logged.", "Done");
                await Navigation.PopToRootAsync();
                return;
            }
            await EntryPage.ReturnToDestinationAsync(Navigation, pending.Destination);
        }
        catch (Exception ex) when (ex is SqliteException or InvalidDataException)
        {
            Status.Text = "Could not save the meal. Your meal is still here.";
            Status.IsVisible = true;
        }
        finally { SetSaving(false); }
    }
}
