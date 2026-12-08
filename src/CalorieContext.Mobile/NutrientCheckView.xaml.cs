using System.Globalization;
using CalorieContext.Core;

namespace CalorieContext.Mobile;

public partial class NutrientCheckView : ContentView
{
    private readonly AdvisorNutrient nutrient;
    private readonly LoggedNutrient? logged;
    private readonly double? target;
    private readonly bool includesDraft;
    private readonly HealthReference? reference;
    private bool alert;

    internal NutrientCheckView(AdvisorNutrient nutrient, LoggedNutrient? logged, double? target, DateOnly day,
        bool includesDraft = false, HealthReference? reference = null)
    {
        this.nutrient = nutrient;
        this.logged = logged;
        this.target = target;
        this.includesDraft = includesDraft;
        this.reference = reference;
        InitializeComponent();

        Summary.AutomationId = $"{nutrient.AutomationName}Summary";
        WhyButton.AutomationId = $"Why{nutrient.AutomationName}";
        SemanticProperties.SetDescription(WhyButton, $"Explain {nutrient.Name} check");
        DiaryDate.Text = day.ToString("D", CultureInfo.CurrentCulture);
        TargetCaption.Text = nutrient == AdvisorNutrient.MealCarbs ? "Your carb target per meal or snack"
            : $"Your daily {nutrient.Name} {TargetType}";
        TargetRow.IsVisible = target.HasValue;
        TargetAmount.Text = FormatAmount(target);
        ReferenceButton.Text = reference?.Title;
        ReferenceButton.IsVisible = reference is not null;
    }

    private string TargetType => reference == HealthAdvisor.KidneySource ? "limit" : "target";

    internal void Show(Nutrition? portion, bool validPortion = true) =>
        ShowPortionAmount(portion is { } amount ? nutrient.Read(amount) : null, validPortion);

    internal void ShowPortionAmount(double? amount, bool validPortion = true) =>
        Render(logged, amount, validPortion, meal: null);

    internal void ShowForMeal(string meal, LoggedNutrient? logged, double? portion, bool validPortion = true) =>
        Render(logged, portion, validPortion, meal);

    private void Render(LoggedNutrient? loggedTotal, double? portion, bool validPortion, string? meal)
    {
        var prefix = meal is null ? "" : $"{meal} · ";
        InfoAction.IsVisible = loggedTotal.HasValue;
        if (loggedTotal is not { } logged)
        {
            SetAlert(false);
            Summary.Text = includesDraft ? $"{prefix}Draft and diary totals could not be loaded."
                : $"{prefix}Logged {nutrient.Name} could not be loaded.";
            Details.IsVisible = false;
            return;
        }

        string name = nutrient.Name;
        string targetNoun = meal is null ? name : "carb";
        string targetType = TargetType;
        var check = new NutrientCheck(logged, portion, target);
        var comparison = check.Comparison;
        SetAlert(validPortion && logged.IsComplete && comparison?.Status == PortionHealthStatus.OverTarget);
        var summary = (validPortion, check.KnownPortion, logged.IsComplete, comparison?.Status) switch
        {
            (false, _, _, _) => $"Enter a portion to check {name}",
            (_, null, _, _) => $"{nutrient.DisplayName} unavailable for this portion",
            (_, _, false, _) => $"Partial {targetNoun} total",
            (_, _, _, PortionHealthStatus.OverTarget) => $"Over {targetNoun} {targetType}",
            (_, _, _, PortionHealthStatus.Review) => $"Review {targetNoun} portion",
            (_, _, _, PortionHealthStatus.WithinTarget) => $"Within {targetNoun} {targetType}",
            _ => check.Projected is double projected ? $"{FormatAmount(projected)} projected {name}" : $"{nutrient.DisplayName} total unavailable"
        };
        Summary.Text = meal is not null && comparison is { } mealComparison
            ? $"{prefix}{FormatAmount(mealComparison.Projected)} projected · {summary}"
            : prefix + summary;

        LoggedCaption.Text = (includesDraft, logged.IsComplete) switch
        {
            (true, true) => "Draft and diary",
            (true, false) => "Known draft and diary subtotal",
            (false, true) => $"Logged {name}",
            _ => "Known logged subtotal"
        };
        LoggedAmount.Text = FormatAmount(logged.Subtotal);
        PortionAmount.Text = FormatAmount(check.KnownPortion);
        ProjectedCaption.Text = logged.IsComplete ? "Projected total" : "Known projected subtotal";
        ProjectedAmount.Text = FormatAmount(check.Projected);
        Coverage.IsVisible = !logged.IsComplete;
        string entryKind = includesDraft ? "draft or logged" : "logged";
        Coverage.Text = $"{logged.KnownEntries:N0} of {logged.EntryCount:N0} {entryKind} entries have {name} values.";
        Outcome.Text = comparison switch
        {
            { Remaining: < 0 } budget => $"{FormatAmount(-budget.Remaining)} over your {targetType}.",
            { Remaining: 0 } => $"At your {targetNoun} {targetType}.",
            { } budget => $"{FormatAmount(budget.Remaining)} left after this portion.",
            null when target.HasValue && (!logged.IsComplete || check.KnownPortion is null) =>
                $"A complete total is needed to compare with your {targetType}.",
            _ => null
        };
        Outcome.IsVisible = Outcome.Text is not null;
    }

    private void WhyClicked(object? sender, EventArgs e)
    {
        Details.IsVisible = !Details.IsVisible;
        UpdateWhyDescription();
    }

    private void SetAlert(bool warning)
    {
        if (alert != warning)
        {
            alert = warning;
            CheckGlyph.Symbol = alert ? AppGlyph.Alert : AppGlyph.Information;
            CheckGlyph.SetDynamicResource(GlyphView.TintProperty, alert ? "HealthAlert" : "HealthInfo");
        }
        UpdateWhyDescription();
    }

    private void UpdateWhyDescription() => SemanticProperties.SetDescription(WhyButton,
        Details.IsVisible ? $"Hide {nutrient.Name} details" : $"Explain {nutrient.Name} {(alert ? "alert" : "check")}");

    private async void ReferenceClicked(object? sender, EventArgs e)
    {
        if (reference is not null)
            await Browser.Default.OpenAsync(new Uri(reference.Url), BrowserLaunchMode.External);
    }

    private string FormatAmount(double? amount) => amount switch
    {
        > 0 and < 0.01 => $"<{0.01:0.##} {nutrient.Unit}",
        double known => $"{known:#,0.##} {nutrient.Unit}",
        _ => "—"
    };
}
