using System.Globalization;
using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

public partial class LeftoverPage : ContentPage
{
    private readonly DiaryStore diary;
    private readonly LeftoverBatch batch;
    private readonly Action<string>? onSaved;
    private readonly Action<DateOnly>? selectDay;
    private readonly DiaryEntry? draft;
    private bool planning;
    private double Free => batch.FreeFor(draft);
    private PortionUnit unit;
    private double? generatedAmount;
    private bool busy;
    private bool IsTop => Navigation.NavigationStack.LastOrDefault() == this;

    internal LeftoverPage(DiaryStore diary, LeftoverBatch batch, DateOnly day, string? meal, Action<string>? onSaved = null,
        EntryDestination destination = EntryDestination.Diary, DiaryEntry? editing = null, Action<DateOnly>? selectDay = null)
    {
        this.diary = diary;
        this.batch = batch;
        this.onSaved = onSaved;
        this.selectDay = selectDay;
        draft = editing;
        planning = destination == EntryDestination.Draft;
        InitializeComponent();
        BatchName.Text = batch.Name;
        Cooked.Text = batch.Storage;
        DateLabel.Text = batch.DateLabel;
        DateLabel.IsVisible = batch.HasDate;
        Mode.IsVisible = !planning;
        Available.Text = draft is not null ? $"Up to {batch.Describe(Free)} for this meal"
            : batch.PlanCount > 0 ? batch.AvailableLabel : batch.Quantity;
        Planned.Text = batch.ReservedLabel;
        Schedule.Text = batch.Schedule;
        All.Text = batch.PlanCount == 0 ? "All left" : "Max";
        Storage.SetStorage(batch.Cooked, batch.Location, batch.BestBefore);
        Day.Date = day.ToDateTime(TimeOnly.MinValue);
        string initialMeal = meal ?? DiaryEntry.Meals[0];
        Meal.ItemsSource = DiaryEntry.MealChoices(null, initialMeal);
        Meal.SelectedItem = initialMeal;
        Day.DateSelected += async (_, _) =>
        {
            ShowDateNotice();
            await LoadMealsAsync();
        };

        Unit.Items.Add("Servings");
        if (batch.Measurements.Weight.HasValue)
            Unit.Items.Add("Grams");
        unit = editing?.Grams is null ? PortionUnit.Servings : PortionUnit.Grams;
        Unit.SelectedIndex = (int)unit;
        Unit.IsEnabled = Unit.Items.Count > 1;
        Unit.SelectedIndexChanged += UnitChanged;
        Amount.TextChanged += (_, _) => UpdatePreview();
        SetAmount(editing?.Grams ?? editing?.Quantity ?? Math.Min(1, Free));
        SetEditing(false);
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await LoadMealsAsync();
    }

    private async Task LoadMealsAsync()
    {
        if (Day.Date is not DateTime date)
            return;
        try
        {
            var destination = planning ? EntryDestination.Draft : EntryDestination.Diary;
            var entries = await Task.Run(() => diary.ReadEntryContext(DateOnly.FromDateTime(date), destination));
            if (date != Day.Date || !IsTop || busy || planning != (destination == EntryDestination.Draft))
                return;
            string selected = Meal.SelectedItem as string ?? DiaryEntry.Meals[0];
            Meal.ItemsSource = DiaryEntry.MealChoices(entries, selected);
            Meal.SelectedItem = selected;
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            // Standard meals remain available when custom meal names cannot be read.
        }
    }

    private double? ReadAmount() =>
        ServingMeasurements.TryReadAmount(Amount.Text, generatedAmount, out var amount) ? amount : null;

    private void SetAmount(double? amount)
    {
        generatedAmount = amount;
        string value = amount?.ToString(CultureInfo.CurrentCulture) ?? "";
        Amount.MaxLength = Math.Max(value.Length, Amount.MaxLength);
        Amount.Text = value;
        UpdatePreview();
    }

    private void UnitChanged(object? sender, EventArgs e)
    {
        var next = Unit.SelectedIndex == 1 ? PortionUnit.Grams : PortionUnit.Servings;
        double? converted = ReadAmount() is double value ? batch.Measurements.Convert(value, unit, next) : null;
        unit = next;
        SetAmount(converted);
    }

    private void AllClicked(object? sender, EventArgs e) =>
        SetAmount(batch.Measurements.Convert(Free, PortionUnit.Servings, unit));

    private void UpdatePreview()
    {
        var portion = ReadAmount() is double value ? batch.FreePortion(value, unit, draft) : null;
        NutritionCard.IsVisible = portion is not null;
        Apply.IsEnabled = Storage.IsVisible || portion is not null;
        Remove.IsEnabled = planning || Apply.IsEnabled;
        if (portion is null)
        {
            After.Text = $"Enter more than zero and up to {batch.Describe(Free)}.";
            return;
        }
        After.Text = planning || batch.PlanCount > 0
            ? portion.Remaining == 0 ? "No unreserved portions will remain." : $"{batch.Describe(portion.Remaining)} still available"
            : portion.Remaining == 0 ? "This finishes the batch." : $"After use · {batch.Describe(portion.Remaining)} left";
        Calories.Text = Nutrition.FormatCalories(portion.Nutrition.Calories);
        Protein.Text = Nutrition.FormatGrams(portion.Nutrition.Protein);
        Carbs.Text = Nutrition.FormatGrams(portion.Nutrition.Carbs);
        Fat.Text = Nutrition.FormatGrams(portion.Nutrition.Fat);
    }

    private void EditClicked(object? sender, EventArgs e) => SetEditing(true);

    private async void ModeClicked(object? sender, EventArgs e)
    {
        if (busy || planning == (sender == Later))
            return;
        planning = sender == Later;
        SetEditing(false);
        await LoadMealsAsync();
    }

    private void ShowDateNotice()
    {
        var selected = DateOnly.FromDateTime(Day.Date ?? DateTime.Today);
        DateNotice.Text = selected < batch.Cooked ? $"This date is before the cooking date, {batch.Cooked:MMM d, yyyy}."
            : selected > batch.BestBefore ? $"This date is after your best-before date, {batch.BestBefore:MMM d, yyyy}." : null;
        DateNotice.IsVisible = DateNotice.Text is not null;
    }

    private void SetEditing(bool editing)
    {
        Amount.Unfocus();
        Title = editing ? "Edit storage" : draft is not null ? "Edit reservation" : planning ? "Plan leftovers" : "Use leftovers";
        Edit.IsVisible = !editing && draft is null;
        Use.IsVisible = !editing && Free > 0;
        Actions.IsVisible = editing || Use.IsVisible;
        Reservations.IsVisible = !editing && draft is null && batch.PlanCount > 0;
        Storage.IsVisible = editing;
        Now.SetDynamicResource(BackgroundColorProperty, planning ? "AccentSurface" : "Accent");
        Now.SetDynamicResource(Button.TextColorProperty, planning ? "Accent" : "AccentText");
        Later.SetDynamicResource(BackgroundColorProperty, planning ? "Accent" : "AccentSurface");
        Later.SetDynamicResource(Button.TextColorProperty, planning ? "AccentText" : "Accent");
        DateHeading.Text = planning ? "Plan date" : "Diary date";
        SemanticProperties.SetDescription(Day, DateHeading.Text);
        Remove.Text = editing ? "Cancel" : draft is not null ? "Release portion" : planning ? "Cancel" : "Remove portion";
        Apply.Text = editing ? "Save storage" : draft is not null ? "Save plan" : planning ? "Add to plan" : "Log portion";
        Instructions.Text = planning ? "Reserve this portion for a meal. It stays off the shopping list and is used when you log the plan."
            : "Log a portion, or remove it if it was shared or discarded. Reserved portions stay in the batch.";
        ShowDateNotice();
        UpdatePreview();
    }

    private async void RemoveClicked(object? sender, EventArgs e)
    {
        if (busy || !IsTop)
            return;
        if (Storage.IsVisible)
        {
            Storage.SetStorage(batch.Cooked, batch.Location, batch.BestBefore);
            SetEditing(false);
        }
        else if (planning && draft is null)
            await Navigation.PopAsync();
        else
            await SaveAsync(log: false);
    }

    private async void ApplyClicked(object? sender, EventArgs e) => await SaveAsync(log: true);

    private async Task SaveAsync(bool log)
    {
        if (busy || !IsTop)
            return;
        busy = true;
        Amount.Unfocus();
        Content.IsEnabled = false;
        try
        {
            bool saved;
            string feedback;
            if (Storage.IsVisible)
            {
                var location = Storage.Location;
                var date = Storage.Date;
                saved = await Task.Run(() => diary.TryMoveLeftovers(batch, location, date));
                feedback = $"{batch.Name} · Storage updated.";
            }
            else if (planning && !log && draft is not null)
            {
                if (!await DisplayAlertAsync("Release this portion?",
                    $"Remove {draft.Name} from {draft.Meal} on {draft.Day:MMM d, yyyy}? The portion will be available again.",
                    "Release", "Cancel") || !IsTop)
                    return;
                saved = await Task.Run(() => diary.TryReleaseLeftovers(draft));
                feedback = "Portion released.";
            }
            else
            {
                if (ReadAmount() is not double value || batch.FreePortion(value, unit, draft) is not { } portion)
                    return;
                (DateOnly Day, string Meal)? target = null;
                if (log)
                {
                    if (Day.Date is not DateTime date || Meal.SelectedItem is not string meal)
                        return;
                    target = (DateOnly.FromDateTime(date), meal);
                }
                string amount = unit == PortionUnit.Grams ? Nutrition.FormatGrams(portion.Amount) : Recipe.DescribeServings(portion.Amount);
                string action = target is { } destination ? $"{destination.Meal} · {destination.Day:MMM d, yyyy}" :
                    "For food shared, used elsewhere or discarded. Nothing will be added to your diary.";
                string notice = log && DateNotice.IsVisible ? $"\n{DateNotice.Text}" : "";
                string consequence = planning ? "Your diary and pantry stock stay unchanged." : "Using a portion ends undo for this cook.";
                string message = $"{batch.Name} · {amount}\n{action}{notice}\n\n{After.Text}\n{consequence}";
                if (!await DisplayAlertAsync(planning ? "Reserve this portion?" : log ? "Log this portion?" : "Remove without logging?",
                    message, planning ? "Reserve" : log ? "Log" : "Remove", "Cancel") || !IsTop)
                    return;
                if (planning && target is { } planned)
                {
                    saved = await Task.Run(() => diary.TryPlanLeftovers(batch, value, unit, planned.Day, planned.Meal, draft));
                    if (saved)
                        selectDay?.Invoke(planned.Day);
                    feedback = $"Reserved {amount} · {action}";
                }
                else
                {
                    saved = await Task.Run(() => diary.TryUseLeftovers(batch, value, unit, target));
                    feedback = log ? $"Logged {amount} · {action}" : $"Removed {amount} without logging.";
                }
            }

            if (!IsTop)
                return;
            if (saved)
                onSaved?.Invoke(feedback);
            else
                await DisplayAlertAsync("Review batch", "The batch changed. No portion was used. Reopen it to review.", "OK");
            if (IsTop)
                await Navigation.PopAsync();
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            await DisplayAlertAsync("Couldn’t save", "No changes were made. Reopen Leftovers and try again.", "OK");
        }
        finally
        {
            busy = false;
            Content.IsEnabled = true;
        }
    }

    protected override bool OnBackButtonPressed() => busy || base.OnBackButtonPressed();
}
