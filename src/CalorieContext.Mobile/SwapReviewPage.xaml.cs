using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

public partial class SwapReviewPage : ContentPage
{
    private readonly DiaryStore diary;
    private readonly SwapContext context;
    private readonly SwapOption option;
    private readonly SwapGoal goal;
    private readonly FoodSwapPage options;
    private readonly EntryPage? editor;
    private readonly Func<RecipeIngredient, bool>? replaceIngredient;
    private ScanPortion? reviewed;
    private string? caution;
    private bool saving;
    private bool wholeDay;

    internal SwapReviewPage(DiaryStore diary, SwapContext context, SwapOption option, SwapGoal goal,
        FoodSwapPage options, EntryPage? editor, Func<RecipeIngredient, bool>? replaceIngredient)
    {
        this.diary = diary;
        this.context = context;
        this.option = option;
        this.goal = goal;
        this.options = options;
        this.editor = editor;
        this.replaceIngredient = replaceIngredient;
        InitializeComponent();
        ProfileKeyboard.Attach(this, Scroll);
        var original = context.Original;
        From.Text = $"{context.Target.Context}\nReplacing {original.Name} · {original.PortionDescription ?? "recorded portion"}";
        Replacement.Text = option.Name;
        FoodSource.Text = option.Choice.Source;
        Unit.Text = option.Portion.Unit == PortionUnit.Grams ? "g" : "servings";
        if (context.Target.Planning) Day.Text = "Projected day";
        ScopeNote.Text = context.Target.Builder != null ? "Only the unfinished meal will change."
            : context.Target.Planning ? "Only this planned portion will change. Review your shopping list separately."
            : "Only this diary entry will change. Saved meals and recipes stay the same.";
        if (context.Target.Batch != null)
        {
            Title = "Review ingredient";
            Meal.Text = "Per serving";
            Day.Text = "Whole batch";
            AmountLabel.Text = "Batch amount";
            SemanticProperties.SetDescription(Amount, "Replacement amount for the whole recipe");
            Apply.Text = "Use ingredient";
            Gaps.Text = "A dash means one or more ingredients have no reported amount.";
            ScopeNote.Text = context.Target.Batch.IsWeekPreview
                ? "Only this planned meal changes. Save the week to add individual ingredients to the draft. Your recipe stays the same."
                : "Only the open recipe will change. Review the cooked weight and directions before saving.";
        }
        Amount.Text = option.Portion.Amount.ToString("0.######");
        UpdateComparison();
    }

    private void AmountChanged(object? sender, TextChangedEventArgs e) => UpdateComparison();
    private void AmountCompleted(object? sender, EventArgs e) => Amount.Unfocus();

    private void ScopeClicked(object? sender, EventArgs e)
    {
        wholeDay = sender == Day;
        UpdateComparison();
    }

    private void UpdateComparison()
    {
        foreach (var button in new[] { Meal, Day })
        {
            bool selected = (button == Day) == wholeDay;
            button.SetDynamicResource(Button.BackgroundColorProperty, selected ? "Accent" : "AccentSurface");
            button.SetDynamicResource(Button.TextColorProperty, selected ? "AccentText" : "Accent");
        }
        reviewed = null;
        Apply.IsEnabled = Warning.IsVisible = Gaps.IsVisible = Pantry.IsVisible = false;
        var original = context.Original;
        string basis = context.Target.Planning ? "Logged + planned" : "Logged";
        if (context.Target.Builder != null) basis += " + unfinished meal";
        var batch = context.Target.Batch;
        Basis.Text = batch != null
            ? (wholeDay ? "Entire recipe" : "One serving") + $" · {Recipe.DescribeServings(batch.Servings)} in batch"
            : $"{basis} · {(wholeDay ? "all meals" : original.Meal)}";
        if (!Nutrition.TryParseAmount(Amount.Text, out double amount)
            || SwapContext.Portion(option.Choice, amount, option.Portion.Unit) is not { } portion)
        {
            Change.Text = "Enter a positive portion.";
            Checks.Text = Ingredients.Text = Serving.Text = "";
            BindableLayout.SetItemsSource(Comparison, null);
            return;
        }
        var next = portion.Entry(original.Day, original.Meal);
        Serving.Text = option.Portion.Unit == PortionUnit.Grams ? $"Serving reference · {option.Choice.Serving}"
            : $"1 serving · {option.Choice.Serving}";
        if (!option.Matched) Serving.Text += "\nNo common measurement. Check both portions.";
        if (context.Stock?.For(next, context.Rest) is { } stock)
        {
            Pantry.IsVisible = true;
            Pantry.Text = $"Pantry · {stock.Detail} · {stock.Amounts}";
        }
        var checks = context.Checks(next);
        var lines = context.Compare(next, wholeDay, goal.FillGap || goal.Personal != null ? goal.Field : null);
        BindableLayout.SetItemsSource(Comparison, lines);
        Gaps.IsVisible = lines.Any(l => l.Incomplete);
        double scale = context.Scale(wholeDay);
        var change = goal.Difference(original.Nutrition.Scale(scale), next.Nutrition.Scale(scale));
        Change.Text = goal.Field == null ? $"Replacement · {change}" : change;
        if (goal.FillGap)
        {
            var lost = NutritionQuality.Fields.Where(f => NutritionQuality.Reported(f, original.Nutrition)
                && !NutritionQuality.Reported(f, next.Nutrition)).Select(f => f.Name).ToArray();
            if (lost.Length > 0) Change.Text += "\nNo longer reported · " + string.Join(", ", lost);
        }
        if (batch != null) Change.Text += wholeDay ? " per batch" : " per serving";
        Checks.Text = batch != null
            ? "Health Advisor · One serving of the recipe\n" + (checks.Report.Length == 0
                ? "No active checks to show." : checks.Report)
            : checks.Report.Length == 0 ? "Health Advisor · No checks enabled for this food."
                : $"Health Advisor · After swap\n{checks.Report}";
        string? ingredients = NutritionDetails.NormalizeIngredients(next.Nutrition.Details.Ingredients);
        Ingredients.Text = ingredients != null ? $"Ingredients · {ingredients}"
            : "Ingredient list unavailable. Check the current package.";
        var warnings = checks.Alerts.ToList();
        if (batch == null && context.NeedsLabel(next)) warnings.Add("Ingredients unavailable. Verify the package against your label checks.");
        caution = warnings.Count == 0 ? null : string.Join("\n\n", warnings);
        if (goal.Field != null && !goal.Improves(original.Nutrition, next.Nutrition))
        {
            Warn($"This portion no longer meets “{goal.Title}”. Adjust the portion or choose Compare portions.");
            return;
        }
        if (caution != null) Warn("Health Advisor · Review before swapping");
        reviewed = portion;
        Apply.IsEnabled = !saving;
    }

    private void Warn(string message)
    {
        Warning.Text = message;
        Warning.IsVisible = true;
    }

    protected override bool OnBackButtonPressed() => saving || base.OnBackButtonPressed();

    private async void BackClicked(object? sender, EventArgs e)
    {
        if (!saving) await Navigation.PopAsync();
    }

    private async void ApplyClicked(object? sender, EventArgs e)
    {
        if (saving || reviewed is not { } portion) return;
        if (context.Target.Planning && !await PremiumAccess.RequireAsync(this, PremiumFeature.Meals)) return;
        if (context.Target.Batch != null && !await PremiumAccess.RequireAsync(this, PremiumFeature.Recipes)) return;
        saving = true;
        Apply.IsEnabled = Back.IsEnabled = Scroll.IsEnabled = false;
        try
        {
            Amount.Unfocus();
            if ((goal.FillGap || goal.Personal != null && !context.Target.Planning && context.Target.Builder == null) && !await DisplayAlertAsync("Replace this logged food?",
                $"Only replace the entry if this matches what you ate. This changes the whole food and its nutrients for {context.Original.Day:MMM d}.",
                "Replace", "Cancel")) return;
            if (caution != null && !await DisplayAlertAsync("Review this swap", caution, Apply.Text, "Cancel")) return;
            if (Navigation.NavigationStack.LastOrDefault() != this) return;
            if (context.Target.Batch != null)
            {
                var ingredient = await Task.Run(() => diary.ReviewRecipeReplacement(context, portion));
                if (Navigation.NavigationStack.LastOrDefault() != this) return;
                if (ingredient == null || replaceIngredient?.Invoke(ingredient) != true)
                {
                    reviewed = null;
                    Warn("The recipe or checks changed. Reopen the ingredient and try again.");
                    return;
                }
            }
            else if (!await Task.Run(() => diary.TrySwapFood(context, portion)))
            {
                reviewed = null;
                Warn("The food, day or settings changed. Reopen the meal to review it again.");
                return;
            }
            if (Navigation.NavigationStack.LastOrDefault() != this) return;
            Navigation.RemovePage(options);
            if (editor != null) Navigation.RemovePage(editor);
            await Navigation.PopAsync();
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            Warn("Couldn’t apply this swap. Reopen it and try again.");
        }
        finally
        {
            saving = false;
            Back.IsEnabled = Scroll.IsEnabled = true;
            Apply.IsEnabled = reviewed != null;
        }
    }
}
