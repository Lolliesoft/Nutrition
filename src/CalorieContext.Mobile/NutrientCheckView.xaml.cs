using System.Globalization;
using CalorieContext.Core;

namespace CalorieContext.Mobile;

public partial class NutrientCheckView : ContentView
{
    private readonly AdvisorNutrient nutrient;
    private readonly LoggedNutrient? logged;
    private readonly double? target;
    private readonly string title;

    internal NutrientCheckView(AdvisorNutrient nutrient, LoggedNutrient? logged, double? target, DateOnly day)
    {
        this.nutrient = nutrient;
        this.logged = logged;
        this.target = target;
        title = char.ToUpperInvariant(nutrient.Name[0]) + nutrient.Name[1..];
        InitializeComponent();

        Summary.AutomationId = $"{nutrient.AutomationName}Summary";
        WhyButton.AutomationId = $"Why{nutrient.AutomationName}";
        SemanticProperties.SetDescription(WhyButton, $"Explain {nutrient.Name} check");
        DiaryDate.Text = day.ToString("D", CultureInfo.CurrentCulture);
        TargetCaption.Text = $"Your daily {nutrient.Name} target";
        TargetRow.IsVisible = target.HasValue;
        DailyTarget.Text = FormatAmount(target);
        if (logged is null)
        {
            Summary.Text = $"Diary {nutrient.Name} could not be loaded.";
            WhyButton.IsVisible = false;
        }
    }

    internal void Show(NutritionDetails portion, bool validPortion = true)
    {
        if (logged is not { } dayTotal)
            return;

        string name = nutrient.Name;
        var check = new NutrientCheck(dayTotal, nutrient.Read(portion), target);
        var comparison = check.Comparison;
        Summary.Text = (validPortion, check.KnownPortion, dayTotal.IsComplete, comparison?.Status) switch
        {
            (false, _, _, _) => $"Enter a portion to check {name}",
            (_, null, _, _) => $"{title} unavailable for this portion",
            (_, _, false, _) => $"Partial {name} total",
            (_, _, _, PortionHealthStatus.OverTarget) => $"Over {name} target",
            (_, _, _, PortionHealthStatus.Review) => $"Review {name} portion",
            (_, _, _, PortionHealthStatus.WithinTarget) => $"Within {name} target",
            _ => check.Projected is double projected ? $"{FormatAmount(projected)} projected {name}" : $"{title} total unavailable"
        };

        LoggedCaption.Text = dayTotal.IsComplete ? $"Logged {name}" : "Known logged subtotal";
        LoggedAmount.Text = FormatAmount(dayTotal.Subtotal);
        PortionAmount.Text = FormatAmount(check.KnownPortion);
        ProjectedCaption.Text = dayTotal.IsComplete ? "Projected total" : "Known projected subtotal";
        ProjectedAmount.Text = FormatAmount(check.Projected);
        Coverage.IsVisible = !dayTotal.IsComplete;
        Coverage.Text = $"{dayTotal.KnownEntries:N0} of {dayTotal.EntryCount:N0} logged entries have {name} values.";
        Outcome.Text = comparison switch
        {
            { Remaining: < 0 } budget => $"{FormatAmount(-budget.Remaining)} over your target.",
            { Remaining: 0 } => $"At your {name} target.",
            { } budget => $"{FormatAmount(budget.Remaining)} left after this portion.",
            null when target.HasValue && !dayTotal.IsComplete => "A complete total is needed to compare with your target.",
            _ => null
        };
        Outcome.IsVisible = Outcome.Text is not null;
    }

    private void WhyClicked(object? sender, EventArgs e)
    {
        Details.IsVisible = !Details.IsVisible;
        WhyButton.Text = Details.IsVisible ? "Hide" : "Why?";
        SemanticProperties.SetDescription(WhyButton, Details.IsVisible ? $"Hide {nutrient.Name} details" : $"Explain {nutrient.Name} check");
    }

    private string FormatAmount(double? amount) => amount switch
    {
        > 0 and < 0.01 => $"<{0.01:0.##} {nutrient.Unit}",
        double known => $"{known:#,0.##} {nutrient.Unit}",
        _ => "—"
    };
}
