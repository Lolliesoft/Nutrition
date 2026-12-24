using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

public partial class DailyTargetsPage : ContentPage
{
    private static readonly TargetReviewThreshold[] Thresholds = Enum.GetValues<TargetReviewThreshold>();
    private readonly DiaryStore diary;
    private readonly ProfileSettings original;

    private readonly TargetProposal? proposal;
    private BodyProfileStatus? basis;

    internal DailyTargetsPage(DiaryStore diary, ProfileSettings targets, TargetProposal? proposal = null)
    {
        this.diary = diary;
        original = targets;
        this.proposal = proposal;
        InitializeComponent();
        ProfileKeyboard.Attach(this, TargetsScroll);
        TargetsEditor.Load(proposal?.Proposed ?? targets.Targets, split: targets.Split);
        if (proposal is not null)
        {
            Title = "Review estimated targets";
            ReviewInfo.Text = $"{targets.Targets.Calories:N0} → {proposal.Proposed.Calories:N0} kcal";
            if (proposal.WeightStart is { } start)
            {
                ReviewInfo.Text += $"\nFrom tomorrow, {start:MMM d}. Today’s targets stay the same.";
                SaveButton.Text = "Apply from tomorrow";
            }
            if (proposal.MaintenanceReason is { Length: > 0 } reason)
                ReviewInfo.Text += $"\n{reason} This estimate uses maintenance calories. Your weight goal stays the same.";
            ReviewInfo.IsVisible = true;
        }
        ThresholdChoice.ItemsSource = Thresholds.Select(value => value == TargetReviewThreshold.EveryChange
            ? "Every change" : $"{(int)value} kcal or more").ToArray();
        ThresholdChoice.SelectedIndex = Array.IndexOf(Thresholds, diary.ReviewThresholdFor(original));
        UpdateChoice.ItemsSource = Enum.GetValues<TargetAdjustmentMode>().Select(mode => mode.Label()).ToArray();
        UpdateChoice.SelectedIndex = (int)targets.Mode;
        TargetsEditor.Edited += UpdateModeChanged;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (basis is not null) return;
        SaveButton.IsEnabled = false;
        try
        {
            if (proposal is not null) basis = proposal.Body;
            else
            {
                var (body, upcoming) = await Task.Run(() => (diary.ReadBodyProfile(), diary.ReadUpcomingTargetDay()));
                basis = body;
                if (upcoming.HasValue)
                {
                    ReviewInfo.Text = $"Targets shown are scheduled for {upcoming.Value:MMM d}. Editing calories or macros here replaces the scheduled plan and starts today.";
                    ReviewInfo.IsVisible = true;
                }
            }
            ShowUpdateHint();
            SaveButton.IsEnabled = true;
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            ShowError("Couldn’t check your measurements. Reopen Daily targets to try again.");
        }
    }

    private void UpdateModeChanged(object? sender, EventArgs e)
    {
        SaveError.IsVisible = false;
        ShowUpdateHint();
    }

    private void ShowUpdateHint()
    {
        if (UpdateChoice.SelectedIndex < 0) return;
        var mode = (TargetAdjustmentMode)UpdateChoice.SelectedIndex;
        ThresholdPanel.IsVisible = mode != TargetAdjustmentMode.Fixed;
        if (mode == TargetAdjustmentMode.Fixed)
        {
            UpdateHint.Text = "Your targets stay the same until you edit them.";
            return;
        }
        bool recommended = original.Goals.Method == TargetMethod.Recommended;
        ThresholdLabel.Text = mode == TargetAdjustmentMode.Ask
            ? "When to ask on this device" : recommended ? "Health Connect and maintenance reviews" : "When to ask for Health Connect weights";
        SemanticProperties.SetDescription(ThresholdChoice, ThresholdLabel.Text);
        if (basis is not null && TargetAdjustments.Estimate(original, basis, out var reason) is null &&
            TargetAdjustments.DisplayEstimate(original, basis) is null)
        {
            UpdateHint.Text = $"Updates paused. {reason}";
            return;
        }
        string action = mode == TargetAdjustmentMode.Ask
            ? "After a weight or profile change, we compare your estimate with your saved target."
            : "Weight check-ins and profile edits update targets automatically. We ask before using a saved Health Connect weight to change targets.";
        if (recommended)
        {
            action += " Weight-based changes start the next day.";
            if (mode == TargetAdjustmentMode.Automatic) action += " We always ask before switching to maintenance calories.";
        }
        string macros = TargetsEditor.Split is not null ? "Your percentages stay linked." :
            original.Goals.Method == TargetMethod.Recommended ? "Recommended macros follow calories. Custom grams stay fixed." :
            "Your custom grams stay fixed.";
        UpdateHint.Text = $"{action} {macros}";
    }

    internal static async Task OfferAsync(ContentPage page, DiaryStore diary, TargetProposal? offer)
    {
        if (offer is null || page.Navigation.NavigationStack.LastOrDefault() != page) return;
        string saved = offer.Reason == TargetChange.ReviewedWeight ? "Weight saved." : "Profile saved.";
        string message = $"{saved} Your new estimate is {offer.Proposed.Calories:N0} kcal per day. " +
            $"Your saved target is {offer.Profile.Targets.Calories:N0} kcal. " +
            (offer.WeightStart is { } start ? $"Changes start tomorrow, {start:MMM d}." : "You can review the change before saving.");
        if (await page.DisplayAlertAsync("Review daily targets?", message, "Review targets", "Keep targets") &&
            page.Navigation.NavigationStack.LastOrDefault() == page)
            page.Navigation.InsertPageBefore(new DailyTargetsPage(diary, offer.Profile, offer), page);
    }

    private async void SaveClicked(object? sender, EventArgs e)
    {
        if (!SaveButton.IsEnabled)
            return;
        if (!TargetsEditor.TryRead(out var edited, out var message))
        {
            ShowError(message);
            return;
        }

        SaveButton.IsEnabled = false;
        try
        {
            if (edited.Protein != original.Targets.Protein &&
                original.Advisor.Kidney is { Enabled: true, ProteinMaximum: double limit } && edited.Protein > limit &&
                !await DisplayAlertAsync("Review protein target", EnergyEstimate.CareNotice(edited, original.Advisor)!,
                    "Keep manual target", "Go back")) return;

            var mode = (TargetAdjustmentMode)UpdateChoice.SelectedIndex;
            var threshold = ThresholdChoice.SelectedIndex >= 0 ? Thresholds[ThresholdChoice.SelectedIndex] : diary.ReviewThresholdFor(original);
            if (mode != original.Mode && mode != TargetAdjustmentMode.Fixed)
            {
                if (edited.Calories is null || basis is null)
                {
                    ShowError("Set a daily calorie target and complete your profile first.");
                    return;
                }
                if (TargetAdjustments.Estimate(original, basis, out var reason) is null &&
                    TargetAdjustments.DisplayEstimate(original, basis) is null)
                {
                    ShowError(reason);
                    return;
                }
            }
            var updated = original with { Targets = edited, Split = TargetsEditor.Split,
                Adjustment = mode == original.Mode ? original.Adjustment : mode };
            bool accepted = proposal is not null && edited == proposal.Proposed && updated.Split == original.Split;
            if (!accepted && (updated.Targets != original.Targets || updated.Split != original.Split) &&
                original.Goals.Method == TargetMethod.Recommended)
                updated = updated with { Goals = original.Goals.WithMethod(TargetMethod.Customize) };
            await Task.Run(() => diary.SaveProfileSettings(original, updated, estimateBasis: proposal?.Body ??
                (mode != original.Mode && mode != TargetAdjustmentMode.Fixed ? basis : null),
                explicitChange: proposal?.WeightStart != null ? TargetChange.ReviewedWeight
                    : accepted ? proposal!.Reason : TargetChange.Manual, weightStart: proposal?.WeightStart));
            if (mode != TargetAdjustmentMode.Fixed && threshold != diary.ReviewThresholdFor(original))
            {
                Preferences.Default.Set(App.ReviewThresholdKey, (int)threshold);
                diary.ReviewThreshold = threshold;
            }
            if (Navigation.NavigationStack.LastOrDefault() == this) await Navigation.PopAsync();
        }
        catch (InvalidOperationException error)
        {
            ShowError(error.Message);
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            ShowError("Daily targets could not be saved. Try again.");
        }
        finally
        {
            SaveButton.IsEnabled = true;
        }
    }

    private void ShowError(string message)
    {
        SaveError.Text = message;
        SaveError.IsVisible = true;
        SemanticScreenReader.Default.Announce(message);
    }
}
