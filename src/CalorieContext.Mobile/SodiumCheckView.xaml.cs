using System.Globalization;
using CalorieContext.Core;

namespace CalorieContext.Mobile;

public partial class SodiumCheckView : ContentView
{
    public SodiumCheckView() => InitializeComponent();

    internal void Show(SodiumCheck check, DateOnly day, bool validPortion)
    {
        var comparison = check.Comparison;
        Summary.Text = (validPortion, check.KnownPortion, check.Logged.IsComplete, comparison?.Status) switch
        {
            (false, _, _, _) => "Enter a portion to check sodium",
            (_, null, _, _) => "Sodium unavailable for this portion",
            (_, _, false, _) => "Partial sodium total",
            (_, _, _, PortionHealthStatus.OverTarget) => "Over sodium target",
            (_, _, _, PortionHealthStatus.Review) => "Review sodium portion",
            (_, _, _, PortionHealthStatus.WithinTarget) => "Within sodium target",
            _ => check.Projected is double projected ? $"{FormatAmount(projected)} projected sodium" : "Sodium total unavailable"
        };

        DiaryDate.Text = day.ToString("D", CultureInfo.CurrentCulture);
        LoggedCaption.Text = check.Logged.IsComplete ? "Logged sodium" : "Known logged subtotal";
        LoggedAmount.Text = FormatAmount(check.Logged.Subtotal);
        PortionAmount.Text = FormatAmount(check.KnownPortion);
        ProjectedCaption.Text = check.Logged.IsComplete ? "Projected total" : "Known projected subtotal";
        ProjectedAmount.Text = FormatAmount(check.Projected);
        TargetRow.IsVisible = check.Target.HasValue;
        DailyTarget.Text = FormatAmount(check.Target);
        Coverage.IsVisible = !check.Logged.IsComplete;
        Coverage.Text = $"{check.Logged.KnownEntries:N0} of {check.Logged.EntryCount:N0} logged entries have sodium values.";
        Outcome.Text = comparison switch
        {
            { Remaining: < 0 } budget => $"{FormatAmount(-budget.Remaining)} over your target.",
            { Remaining: 0 } => "At your sodium target.",
            { } budget => $"{FormatAmount(budget.Remaining)} left after this portion.",
            null when check.Target.HasValue && !check.Logged.IsComplete => "A complete total is needed to compare with your target.",
            _ => null
        };
        Outcome.IsVisible = Outcome.Text is not null;
        IsVisible = true;
    }

    internal void ShowUnavailable()
    {
        Summary.Text = "Diary sodium could not be loaded.";
        WhyButton.IsVisible = false;
        Details.IsVisible = false;
        IsVisible = true;
    }

    private void WhyClicked(object? sender, EventArgs e)
    {
        Details.IsVisible = !Details.IsVisible;
        WhyButton.Text = Details.IsVisible ? "Hide" : "Why?";
    }

    private static string FormatAmount(double? amount) => amount switch
    {
        > 0 and < 0.01 => $"<{0.01:0.##} mg",
        double known => $"{known:#,0.##} mg",
        _ => "—"
    };
}
