namespace CalorieContext.Mobile;

public partial class DiaryProgressView : ContentView
{
    private readonly ProgressRing ring = new();
    private bool showNutrients;
    private bool showProjection;
    private DailyOverview? overview;
    internal event EventHandler? ProfileRequested;
    internal event EventHandler? WaterRequested;
    internal event EventHandler? NutrientsRequested;
    internal event EventHandler<DiaryNutrient>? InspectNutrient;
    internal event EventHandler<bool>? NutritionModeChanged;
    internal event EventHandler<PlanReview?>? ReviewChanged;
    internal bool Projected => showProjection;
    private int? extraKcal;

    internal void SetExtra(int? extra)
    {
        if (extraKcal == extra) return;
        extraKcal = extra;
        if (overview != null) RefreshMode();
    }

    public DiaryProgressView()
    {
        InitializeComponent();
        RingCanvas.Drawable = ring;
        AdditionalTotals.OpenNutrient += (_, nutrient) => InspectNutrient?.Invoke(this, nutrient);
        SummaryWater.Requested += (_, e) => WaterRequested?.Invoke(this, e);
    }

    internal void ShowDashboard(DailyOverview? summary, bool nutrients)
    {
        overview = summary;
        showNutrients = nutrients;
        bool compact = summary?.Dashboard.CompactSummary == true;
        DayModes.IsVisible = !compact || summary?.CanProject == true;
        SummaryContent.Spacing = compact ? 3 : 7;
        SummaryWater.IsVisible = summary?.Dashboard.ShowWaterByCalories == true;
        SummaryWater.Show(summary?.Water);
        CalorieRing.WidthRequest = CalorieRing.HeightRequest = compact && summary?.Food.Calories.HasTarget == true ? 80 : 86;
        RefreshMode();
    }

    private void ConsumedClicked(object? sender, EventArgs e) { showProjection = false; RefreshMode(); }
    private void ProjectedClicked(object? sender, EventArgs e)
    {
        if (overview?.CanProject != true) return;
        showProjection = true;
        RefreshMode();
    }

    private async void ExplainModesClicked(object? sender, EventArgs e)
    {
        if (Window?.Page is not { } page) return;
        const string body = "Consumed shows the calories, macros and nutrients in foods you’ve logged for the selected day.\n\n" +
            "Projected adds the remaining foods in that day’s meal plan. It lets you preview your totals without logging anything.";
        await page.DisplayAlertAsync("Consumed and Projected", body + (overview?.CanProject == true
            ? "\n\nWhen you log a planned meal, it moves to Consumed and counts only once."
            : "\n\nProjected is gray because there are no meals left to log from your plan. Add a meal in Meal plan to enable it."), "Got it");
    }

    internal static void StyleUnavailableProjection(Button button)
    {
        button.SetDynamicResource(BackgroundColorProperty, "InactiveTab");
        button.SetDynamicResource(Button.TextColorProperty, "InactiveTabText");
        SemanticProperties.SetDescription(button, "Projected, no remaining planned foods");
    }

    private void RefreshMode()
    {
        ProjectedButton.IsEnabled = overview?.CanProject == true;
        showProjection &= ProjectedButton.IsEnabled;
        SetSelected(ConsumedButton, !showProjection);
        SetSelected(ProjectedButton, showProjection);
        if (!ProjectedButton.IsEnabled) StyleUnavailableProjection(ProjectedButton);
        var selected = showProjection ? overview?.Projection ?? overview?.Food : overview?.Food;
        var original = selected?.Calories.Target;
        if (selected != null) selected = ActivityAllowance.Apply(selected, extraKcal);
        Show(selected, showProjection);
        if (selected?.Calories.HasTarget == true && extraKcal is int extra)
            CaloriesTarget.Text = $"{original:N0} base + {extra:N0} active = {selected.Calories.Target:N0} kcal";
        FocusSummary.Text = overview is null || selected is null ? null :
            TargetComparison.FocusText(overview.Dashboard.Focus, selected, overview.Water, showProjection);
        FocusStrip.IsVisible = FocusSummary.Text is not null;
        CaloriesRemaining.FontSize = 17;
        CaloriesTotal.FontSize = CaloriesTotal.Text.Length > 10 ? 21 : 27;
        var planned = overview?.PlannedEnergy;
        PlanNote.IsVisible = planned is not null;
        PlanNote.Text = planned is not null
            ? $"{(showProjection ? "Includes" : "+")} {planned} planned"
            : null;
        ReviewChanged?.Invoke(this, showProjection ? overview?.ProjectedReview : overview?.ConsumedReview);
    }

    internal void Show(DiaryDaySummary? day, bool projected = false)
    {
        var calories = day?.Calories;
        bool partial = calories is { Logged.IsComplete: false };
        CaloriesCaption.Text = (projected, partial) switch
        {
            (true, true) => "Known projected calories",
            (true, false) => "Projected calories",
            (false, true) => "Known calories",
            _ => "Calories logged"
        };
        CaloriesTotal.Text = projected && calories?.Logged.Subtotal is double total
            ? PlanMetric.Calories.Format(total) : Nutrition.FormatCalories(calories?.Logged.Subtotal);
        if (projected)
        {
            CaloriesTotal.FontSize = CaloriesTotal.Text.Length > 10 ? 23 : 26;
            CaloriesRemaining.FontSize = 18;
            Macros.ColumnSpacing = 8;
        }
        SetNote(CaloriesTarget, TargetNote(calories?.Target, "kcal"));
        SetNote(CaloriesCoverage, CoverageNote(calories));
        var balance = calories is { } progress && projected ? PlanMetric.Balance(progress) : calories?.Remaining;
        CalorieRing.IsVisible = calories.HasValue;
        SetTargetButton.IsVisible = !projected && calories is { HasTarget: false } && ProfileRequested is not null;
        RingLabels.IsVisible = !SetTargetButton.IsVisible;
        CaloriesRemaining.IsVisible = balance.HasValue;
        CaloriesRemaining.Text = balance is double remaining
            ? Math.Abs(remaining).ToString(projected ? "0.##" : "0.#") : null;
        RemainingCaption.Text = balance switch
        {
            < 0 => "kcal over",
            not null => "kcal left",
            _ when calories is { HasTarget: true } => "Partial data",
            _ => "No target"
        };
        ring.Fraction = calories?.Fraction ?? 0;
        ring.OverTarget = balance < 0;
        RingCanvas.Invalidate();

        ShowMacro(ProteinTotal, ProteinNote, ProteinBar, ProteinFill, day?.Protein, projected ? PlanMetric.Protein : null);
        ShowMacro(CarbsTotal, CarbsNote, CarbsBar, CarbsFill, day?.Carbs, projected ? PlanMetric.Carbs : null);
        ShowMacro(FatTotal, FatNote, FatBar, FatFill, day?.Fat, projected ? PlanMetric.Fat : null);
        NutritionTabs.IsVisible = day is not null && NutrientsRequested is not null;
        SummaryDivider.IsVisible = !NutritionTabs.IsVisible;
        AdditionalTotals.Totals = day?.ExtraNutrients;
        EmptyNutrients.IsVisible = day?.ExtraNutrients.Count == 0;
        UpdateNutritionMode();
    }

    private void SetTargetClicked(object? sender, EventArgs e) => ProfileRequested?.Invoke(this, e);
    private void MacrosClicked(object? sender, EventArgs e) => SetNutritionMode(false);
    private void NutrientsClicked(object? sender, EventArgs e)
    {
        if (overview?.Food.ExtraNutrients.Count == 0)
            CustomizeNutrientsClicked(sender, e);
        else
            SetNutritionMode(true);
    }

    private void CustomizeNutrientsClicked(object? sender, EventArgs e)
    {
        SetNutritionMode(true);
        NutrientsRequested?.Invoke(this, e);
    }

    private void SetNutritionMode(bool nutrients)
    {
        if (showNutrients == nutrients)
            return;
        showNutrients = nutrients;
        UpdateNutritionMode();
        NutritionModeChanged?.Invoke(this, nutrients);
    }

    private void UpdateNutritionMode()
    {
        if (!NutritionTabs.IsVisible && !DayModes.IsVisible)
        {
            Macros.IsVisible = true;
            NutrientOptions.IsVisible = false;
            return;
        }

        Macros.IsVisible = !showNutrients;
        NutrientOptions.IsVisible = showNutrients;
        Grid.SetColumn(ActiveTab, showNutrients ? 1 : 0);
        StyleTab(MacrosButton, !showNutrients);
        StyleTab(NutrientsButton, showNutrients);
    }

    private static void StyleTab(Button button, bool selected)
    {
        button.FontAttributes = selected ? FontAttributes.Bold : FontAttributes.None;
        SemanticProperties.SetDescription(button, selected ? $"{button.Text}, selected" : button.Text);
    }

    private static void SetSelected(Button button, bool selected)
    {
        button.SetDynamicResource(BackgroundColorProperty, selected ? "Accent" : "AccentSurface");
        button.SetDynamicResource(Button.TextColorProperty, selected ? "AccentText" : "Accent");
        SemanticProperties.SetDescription(button, selected ? $"{button.Text}, selected" : button.Text);
    }

    private static void ShowMacro(Label value, Label note, Grid bar, BoxView fill, DiaryProgress? metric, PlanMetric? planned)
    {
        value.Text = planned is not null && metric?.Logged.Subtotal is double amount
            ? planned.Format(amount) : Nutrition.FormatGrams(metric?.Logged.Subtotal);
        double fraction = Math.Clamp(metric?.Fraction ?? 0, 0, 1);
        bar.IsVisible = metric.HasValue;
        fill.IsVisible = fraction > 0;
        bar.ColumnDefinitions[0].Width = new GridLength(fraction, GridUnitType.Star);
        bar.ColumnDefinitions[1].Width = new GridLength(1 - fraction, GridUnitType.Star);
        var notes = new[] { CoverageNote(metric), TargetNote(metric?.Target, "g"),
            metric is { } progress ? planned?.BalanceText(progress) : null };
        SetNote(note, string.Join('\n', notes.OfType<string>()));
    }

    private static string? CoverageNote(DiaryProgress? metric) => metric is { Logged.IsComplete: false } partial
        ? $"{partial.Logged.KnownEntries:N0} of {partial.Logged.EntryCount:N0} entries" : null;

    private static string? TargetNote(double? target, string unit) => target is double amount
        ? $"Target {DiaryTargets.Format(amount, unit)}" : null;

    private static void SetNote(Label label, string? note)
    {
        label.Text = note;
        label.IsVisible = !string.IsNullOrEmpty(note);
    }

}
