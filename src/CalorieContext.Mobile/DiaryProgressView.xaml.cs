namespace CalorieContext.Mobile;

public partial class DiaryProgressView : ContentView
{
    private readonly CalorieArc ring = new();
    private static readonly BindableProperty TrackProperty = BindableProperty.Create("MeterTrack", typeof(Color),
        typeof(DiaryProgressView), Colors.Transparent, propertyChanged: (view, _, value) =>
        {
            var meter = (DiaryProgressView)view;
            meter.ring.Track = (Color)value;
            meter.RingCanvas.Invalidate();
        });
    internal event EventHandler? WaterGoalRequested;
    internal event EventHandler<bool>? WaterStepRequested;
    internal WaterDay? Water => overview?.Water;
    private bool showNutrients;
    private bool showProjection;
    private bool stackMacros;
    private bool sideBySide;
    private DiaryDaySummary? displayed;
    private DailyOverview? overview;
    internal event EventHandler? ProfileRequested;
    internal event EventHandler? WaterRequested;
    internal event EventHandler? NutrientsRequested;
    internal event EventHandler<DiaryNutrient>? InspectNutrient;
    internal event EventHandler<bool>? NutritionModeChanged;
    internal event EventHandler<PlanReview?>? ReviewChanged;
    internal bool Projected => showProjection;
    internal View GuideCalories => CalorieRing;
    internal View GuideWater => SummaryWater;
    internal View? GuideModes => DayModes.IsVisible && overview?.CanProject == true
        ? showProjection ? ConsumedButton : ProjectedButton : null;
    internal View GuideNutrients => showNutrients ? MacrosButton : NutrientsButton;

    internal bool TryGuideTab(GuideTopic topic)
    {
        if (topic == GuideTopic.Nutrients)
        {
            if (!showNutrients && overview?.Food.ExtraNutrients.Count == 0) return false;
            SetNutritionMode(!showNutrients);
            return true;
        }
        if (overview?.CanProject != true) return false;
        showProjection = !showProjection;
        RefreshMode();
        return true;
    }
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
        SetDynamicResource(TrackProperty, "ProgressTrack");
    }

    internal void ShowDashboard(DailyOverview? summary, bool nutrients)
    {
        overview = summary;
        showNutrients = nutrients;
        bool compact = summary?.Dashboard.CompactSummary == true;
        DayModes.IsVisible = !compact || summary?.CanProject == true;
        SummaryContent.Spacing = compact ? 3 : 5;
        SummaryWater.IsVisible = summary?.Dashboard.ShowWaterByCalories == true;
        ShowWater(summary?.Water);
        RefreshMode();
    }

    private void EnergyResized(object? sender, EventArgs e)
    {
        Dispatcher.Dispatch(() =>
        {
            if (EnergyGrid.Width <= 0) return;
            var previous = (stackMacros, sideBySide);
            ResizeMeters();
            if (previous != (stackMacros, sideBySide)) ShowMacros();
        });
    }

    private void ResizeMeters()
    {
        var config = Android.App.Application.Context.Resources?.Configuration;
        double width = EnergyGrid.Width > 0 ? EnergyGrid.Width : (config?.ScreenWidthDp ?? 360) - 46;
        double scale = Math.Max(config?.FontScale ?? 1f, 1);
        bool compact = overview?.Dashboard.CompactSummary == true;
        // Keep the meal planner's regular summary. Give large text the full width on phones.
        sideBySide = overview != null && width >= 298 * scale;
        Grid.SetColumnSpan(EnergyColumn, sideBySide ? 1 : 2);
        Grid.SetRow(NutritionColumn, sideBySide ? 0 : 1);
        Grid.SetColumn(NutritionColumn, sideBySide ? 1 : 0);
        Grid.SetColumnSpan(NutritionColumn, sideBySide ? 1 : 2);
        EnergyGrid.RowSpacing = sideBySide ? 0 : 6;
        NutritionColumn.Spacing = sideBySide ? 3 : 5;
        ConsumedButton.FontSize = ProjectedButton.FontSize =
            DashboardSettings.ActionTextSize((width - 58) / 2, scale, 13, 5.1);
        double nutritionWidth = sideBySide ? (width - EnergyGrid.ColumnSpacing) * .56 : width;
        MacrosButton.FontSize = NutrientsButton.FontSize =
            DashboardSettings.ActionTextSize((nutritionWidth - 44) * 1.2 / 2.2, scale, sideBySide ? 12 : 13, 4.45);
        double arcWidth = sideBySide ? (width - EnergyGrid.ColumnSpacing) * .44 : width;
        CalorieRing.HeightRequest = sideBySide ? Math.Clamp(arcWidth * .56, 75, 115)
            : Math.Max(compact ? 86 : Math.Clamp(width * .32, 86, 115), Math.Min(165, 80 * scale));
        CaloriesRemaining.FontSize = CaloriesRemaining.Text?.Length > 6 ? 17 :
            sideBySide ? (arcWidth < 150 * scale ? 22 : 26) : compact || width < 305 || scale > 1.2 ? 22 : 28;
        CaloriesTotal.FontSize = sideBySide ? 12 : 13;
        SetTargetButton.FontSize = sideBySide ? 12 : 14;

        // Keep +/- and the precise editor independent. Wrap the status below the amount as needed.
        bool wrapWater = DiaryMetricLayout.StackWater(width, scale) || width < 284 * scale ||
            WaterPercent.Text?.Length > 5;
        Grid.SetColumnSpan(WaterSummary, wrapWater ? 2 : 1);
        foreach (var status in new View[] { WaterGoal, WaterPercent })
        {
            Grid.SetRow(status, wrapWater ? 1 : 0);
            Grid.SetColumn(status, wrapWater ? 1 : 2);
            Grid.SetColumnSpan(status, wrapWater ? 2 : 1);
            status.HorizontalOptions = LayoutOptions.Center;
        }
        Grid.SetRowSpan(MinusHost, wrapWater ? 2 : 1);
        Grid.SetRowSpan(PlusHost, wrapWater ? 2 : 1);
        Grid.SetColumnSpan(WaterDetails, WaterGoal.IsVisible && !wrapWater ? 1 : 2);
        Grid.SetRowSpan(WaterDetails, !WaterGoal.IsVisible && wrapWater ? 2 : 1);

        stackMacros = sideBySide || DiaryMetricLayout.Stack(width, scale);
        Macros.RowSpacing = sideBySide ? 6 : stackMacros ? 10 : 0;
        Position(ProteinColumn, ProteinHeading, ProteinTotal, ProteinNote, ProteinBar, 0);
        Position(CarbsColumn, CarbsHeading, CarbsTotal, CarbsNote, CarbsBar, 1);
        Position(FatColumn, FatHeading, FatTotal, FatNote, FatBar, 2);
        void Position(Grid column, Label heading, Label value, Label note, Grid bar, int index)
        {
            Grid.SetColumn(column, stackMacros ? 0 : index);
            Grid.SetRow(column, stackMacros ? index : 0);
            Grid.SetColumnSpan(column, stackMacros ? 3 : 1);
            Grid.SetColumnSpan(heading, stackMacros ? 1 : 2);
            Grid.SetColumnSpan(value, stackMacros ? 1 : 2);
            Grid.SetColumn(value, stackMacros ? 1 : 0);
            Grid.SetRow(value, stackMacros ? 0 : 1);
            value.HorizontalTextAlignment = stackMacros ? TextAlignment.End : TextAlignment.Start;
            heading.FontSize = sideBySide ? 12 : 14;
            value.FontSize = sideBySide ? 13 : 16;
            note.FontSize = sideBySide ? 11 : 12;
            bar.HeightRequest = sideBySide ? 5 : 6;
        }
    }

    internal void FocusWater()
    {
        if (SummaryWater.IsVisible && WaterDetails.IsLoaded) WaterDetails.SetSemanticFocus();
    }

    private void GoalClicked(object? sender, EventArgs e) => WaterGoalRequested?.Invoke(this, e);
    private void WaterClicked(object? sender, EventArgs e) => WaterRequested?.Invoke(this, e);
    private void LessWaterClicked(object? sender, EventArgs e) => WaterStepRequested?.Invoke(this, false);
    private void MoreWaterClicked(object? sender, EventArgs e) => WaterStepRequested?.Invoke(this, true);

    internal void UpdateWater(WaterDay water)
    {
        if (overview is null) return;
        overview = overview with { Water = water };
        ShowWater(water, animate: true);
        RefreshMode();
    }

    private void ShowWater(WaterDay? water, bool animate = false)
    {
        if (!SummaryWater.IsVisible || water is null) return;
        var unit = water.Unit;
        long amount = water.Millilitres;
        int step = water.QuickStep(true, WaterPage.QuickMl);
        LessWater.IsEnabled = amount > 0;
        MinusHost.Opacity = amount > 0 ? 1 : .45;
        MoreWater.IsEnabled = water.CanAdjust(true, step);
        SemanticProperties.SetDescription(LessWater, $"Remove {unit.Format(Math.Min(step, amount))} of water");
        SemanticProperties.SetDescription(MoreWater, $"Add {unit.Format(step)} of water");
        WaterAmount.Text = water.Goal is > 0
            ? $"{unit.DisplayNumber(amount)} / {unit.Format(water.Goal.Value)}" : $"{unit.Format(amount)} · No goal";
        WaterGoal.IsVisible = water.GoalRatio is null && water.Day == DailyNavigation.Today;
        WaterPercent.Text = water.Percentage;
        WaterPercent.IsVisible = water.GoalRatio is not null;
        SemanticProperties.SetDescription(WaterDetails, $"Log water, {WaterAmount.Text}" +
            (water.GoalRatio is null ? "" : $", {water.Percentage} of goal"));
        SemanticProperties.SetHint(WaterDetails, "Add or subtract an exact amount, or open the water log.");
        DropCanvas.SetLevel(water.GoalRatio, animate);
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
            "Projected adds the remaining foods in that day’s meal plan without logging them.\n\n" +
            "The calorie arc turns yellow at 80% of your target. The arc and each macro or nutrient bar turn red above their own target.\n\n" +
            "If a food is missing a value, the subtotal includes only known amounts. Tap a nutrient to review the missing foods.\n\n" +
            "Nutrient bars include enabled Health Advisor limits. If two limits differ, the lower one applies. Tap a nutrient to review both settings.";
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
        SetNote(CaloriesTarget, selected?.Calories.HasTarget == true && extraKcal is > 0
            ? $"{original:N0} base + {extraKcal:N0} active = {selected.Calories.Target:N0} kcal" : null);
        FocusSummary.Text = overview is null || selected is null ? null :
            TargetComparison.FocusText(overview.Dashboard.Focus, selected, overview.Water, showProjection);
        FocusStrip.IsVisible = FocusSummary.Text is not null;
        var planned = overview?.PlannedEnergy;
        PlanNote.IsVisible = planned is not null;
        PlanNote.Text = planned is not null
            ? $"{(showProjection ? "Includes" : "+")} {planned} planned"
            : null;
        ReviewChanged?.Invoke(this, showProjection ? overview?.ProjectedReview : overview?.ConsumedReview);
    }

    internal void Show(DiaryDaySummary? day, bool projected = false)
    {
        displayed = day;
        var calories = day?.Calories;
        bool partial = calories is { Logged.IsComplete: false };
        string logged = calories?.Logged.Subtotal is double total
            ? total.ToString(projected ? "#,0.##" : "#,0.#") : "—";
        string goal = calories is { HasTarget: true } ? $" / {calories.Value.Target:#,0.##}" : "";
        CaloriesTotal.Text = $"{logged}{goal} kcal" + (partial ? " known" : "");
        SetNote(CaloriesCoverage, CoverageNote(calories));
        var energy = DashboardEnergy.From(calories);
        CalorieRing.IsVisible = calories.HasValue;
        SetTargetButton.IsVisible = calories is { HasTarget: false } && ProfileRequested is not null;
        RingLabels.IsVisible = !SetTargetButton.IsVisible;
        CaloriesRemaining.IsVisible = energy.Balance.HasValue;
        CaloriesRemaining.Text = energy.Balance is double remaining
            ? Math.Abs(remaining).ToString(projected ? "#,0.##" : "#,0.#") : null;
        RemainingCaption.Text = energy.Balance switch
        {
            < 0 => "kcal over",
            not null => "kcal left",
            _ when calories is { HasTarget: true } => "Partial data",
            _ => "No target"
        };
        var balance = energy.Balance.HasValue ? $"{CaloriesRemaining.Text} {RemainingCaption.Text}" : RemainingCaption.Text;
        SemanticProperties.SetDescription(CaloriesTotal, $"{(projected ? "Projected" : "Consumed")} {CaloriesTotal.Text}. {balance}.");
        ring.Energy = energy;
        ResizeMeters();
        RingCanvas.Invalidate();

        ShowMacros();
        NutritionTabs.IsVisible = day is not null && NutrientsRequested is not null;
        SummaryDivider.IsVisible = !NutritionTabs.IsVisible;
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
        // Avoid building invisible nutrient tiles or rebuilding equivalent ones
        // when water, a meal note or another unrelated field changes.
        if (showNutrients)
        {
            var totals = displayed?.ExtraNutrients;
            if (totals == null || AdditionalTotals.Totals == null || !AdditionalTotals.Totals.SequenceEqual(totals))
                AdditionalTotals.Totals = totals;
        }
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

    private void ShowMacros()
    {
        ShowMacro(ProteinHeading, ProteinTotal, ProteinNote, ProteinBar, ProteinFill, nameof(ProteinFill), PlanMetric.Protein);
        ShowMacro(CarbsHeading, CarbsTotal, CarbsNote, CarbsBar, CarbsFill, nameof(CarbsFill), PlanMetric.Carbs);
        ShowMacro(FatHeading, FatTotal, FatNote, FatBar, FatFill, nameof(FatFill), PlanMetric.Fat);
    }

    private void ShowMacro(Label heading, Label value, Label note, Grid bar, BoxView fill, string tint, PlanMetric macro)
    {
        DiaryProgress? metric = displayed == null ? null : macro.Read(displayed);
        string text = metric?.Logged.Subtotal is double amount ? macro.Format(amount) : "—";
        value.Text = text;
        double fraction = Math.Clamp(metric?.Fraction ?? 0, 0, 1);
        bar.IsVisible = metric?.Logged.IsComplete == true;
        fill.IsVisible = fraction > 0;
        fill.SetDynamicResource(BoxView.ColorProperty, metric?.OverTarget == true ? "OverTarget" : tint);
        bar.ColumnDefinitions[0].Width = new GridLength(fraction, GridUnitType.Star);
        bar.ColumnDefinitions[1].Width = new GridLength(1 - fraction, GridUnitType.Star);
        var notes = new[] { CoverageNote(metric), TargetNote(metric?.Target, "g"),
            metric is { } progress ? macro.BalanceText(progress) : null };
        SetNote(note, string.Join(stackMacros ? " · " : "\n", notes.OfType<string>()));
        SemanticProperties.SetDescription(value, $"{heading.Text}. {text}. {note.Text}");
        AutomationProperties.SetIsInAccessibleTree(note, false);
    }

    private static string? CoverageNote(DiaryProgress? metric) => metric is { Logged.IsComplete: false } partial
        ? $"{partial.Logged.KnownEntries:N0} of {partial.Logged.EntryCount:N0} with data" : null;

    private static string? TargetNote(double? target, string unit) => target is double amount
        ? $"Target {DiaryTargets.Format(amount, unit)}" : null;

    private static void SetNote(Label label, string? note)
    {
        label.Text = note;
        label.IsVisible = !string.IsNullOrEmpty(note);
    }

}
