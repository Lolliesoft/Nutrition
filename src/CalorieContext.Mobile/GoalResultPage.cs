using Microsoft.Data.Sqlite;
using Microsoft.Maui.Controls.Shapes;

namespace CalorieContext.Mobile;

// A weight check-in can produce both a milestone and a target proposal. Keep the
// two independent and show a single result so one never obscures the other.
internal sealed class GoalResultPage : ContentPage
{
    private readonly VerticalStackLayout content = new()
    {
        MaximumWidthRequest = 520, VerticalOptions = LayoutOptions.Center,
        Padding = new Thickness(16, 20, 16, 24), Spacing = 12
    };
    private bool saving;

    internal GoalResultPage(GoalResult[] results, string? name,
        DiaryStore? diary = null, TargetProposal? review = null)
    {
        Title = review != null ? "Weight saved" : "Goal progress";
        if (results.Length > 0)
            content.Add(Celebration(results, name, review == null ? () => Navigation.PopAsync() : null));
        if (diary != null && review != null) Review(diary, review);
        Content = new ScrollView { Content = content };
    }

    // Connected readings use this same card in place. Leaving the screen would
    // discard a manual sync and any weight waiting for confirmation.
    internal static View Celebration(GoalResult[] results, string? name, Func<Task>? done)
    {
        Button Control(string label, string id, Func<Task> onClick)
        {
            var button = new Button { Text = label, AutomationId = id, LineBreakMode = LineBreakMode.WordWrap };
            button.Clicked += async (_, _) =>
            {
                if (!button.IsEnabled) return;
                button.IsEnabled = false;
                try { await onClick(); }
                finally { button.IsEnabled = true; }
            };
            return button;
        }

        var item = results[0];
        bool group = results.Length > 1;
        bool motion = CelebrationSettingsPage.Motion;
        var art = new GoalArt(group ? GoalIcon.Combined : item.Icon, motion) { HeightRequest = 180 };
        var hero = new VerticalStackLayout { Spacing = 0 };
        hero.Add(art);
        var text = new VerticalStackLayout { Padding = new Thickness(14, 10, 14, 14), Spacing = 10 };
        var heading = new Label
        {
            Text = group ? results.Length == 2 ? "Two goals reached!" : $"{results.Length} goals reached!" : item.Heading(name),
            AutomationId = "GoalHeading", FontSize = 23, FontAttributes = FontAttributes.Bold,
            HorizontalTextAlignment = TextAlignment.Center
        };
        SemanticProperties.SetHeadingLevel(heading, SemanticHeadingLevel.Level1);
        text.Add(heading);
        text.Add(new Label
        {
            Text = group ? (string.IsNullOrWhiteSpace(name) ? "Great work!" : $"Great work, {name.Trim()}!") : item.Detail,
            HorizontalTextAlignment = TextAlignment.Center
        });
        foreach (var goal in results) text.Add(Amount(goal));
        if (done != null) text.Add(Control("Done", "GoalDone", done));
        if (motion)
        {
            var replay = Control("Replay celebration", "GoalReplay", () =>
            {
                art.Replay();
                return Task.CompletedTask;
            });
            replay.SetDynamicResource(StyleProperty, "SecondaryButton");
            text.Add(replay);
        }
        hero.Add(text);
        var card = Card(hero);
        card.Padding = 0;
        return card;
    }

    internal static GoalResultPage? AfterWeight(DiaryStore diary, WeightChange? change, TargetProposal? review)
    {
        var result = change != null && CelebrationSettingsPage.Weight
            ? GoalCelebrations.Weight(change, DailyNavigation.Today) : null;
        if (result != null && !MovementAwards.Due(result, DailyNavigation.Today)) result = null;
        if (result == null && review == null) return null;
        var screen = new GoalResultPage(result == null ? [] : [result], change?.FirstName, diary: diary, review: review);
        if (result != null)
        {
            var day = DailyNavigation.Today;
            screen.Appearing += (_, _) => MovementAwards.Record(result, day);
        }
        return screen;
    }

    private static Border Amount(GoalResult result)
    {
        var info = new VerticalStackLayout { Spacing = 5 };
        var line = new Grid { ColumnDefinitions = [new(GridLength.Star), new(GridLength.Auto)], ColumnSpacing = 8 };
        line.Add(new Label { Text = result.Value, FontAttributes = FontAttributes.Bold });
        var mark = new Label { FontAttributes = FontAttributes.Bold, FontSize = 15 };
        mark.SetDynamicResource(Label.TextColorProperty, "Accent");
        line.Add(mark, 1);
        info.Add(line);
        if (result.Progress is double progress)
        {
            mark.Text = $"{(progress < 1 ? Math.Min(99, Math.Round(progress * 100)) : 100)}%";
            var bar = new ProgressBar { Progress = progress, HeightRequest = 8 };
            bar.SetDynamicResource(ProgressBar.ProgressColorProperty, "Accent");
            info.Add(bar);
        }
        else mark.Text = "✓";
        info.Add(Caption(result.Target));
        var block = new Border
        {
            StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = 12 },
            Padding = new Thickness(12, 10), Content = info
        };
        block.SetDynamicResource(BackgroundColorProperty, "AccentSurface");
        return block;
    }

    private static Border Card(View view)
    {
        var border = new Border { Content = view };
        border.SetDynamicResource(StyleProperty, "ReviewCard");
        return border;
    }

    private static Label Caption(string text)
    {
        var label = new Label { Text = text };
        label.SetDynamicResource(StyleProperty, "Caption");
        return label;
    }

    private Button Action(string label, string id, Func<Task> execute, bool secondary = false)
    {
        var button = new Button { Text = label, AutomationId = id, LineBreakMode = LineBreakMode.WordWrap };
        if (secondary) button.SetDynamicResource(StyleProperty, "SecondaryButton");
        button.Clicked += async (_, _) =>
        {
            if (saving || Navigation.NavigationStack.LastOrDefault() != this) return;
            saving = true;
            content.IsEnabled = false;
            try { await execute(); }
            finally { saving = false; content.IsEnabled = true; }
        };
        return button;
    }

    protected override bool OnBackButtonPressed() => saving || base.OnBackButtonPressed();

    private void Review(DiaryStore diary, TargetProposal offer)
    {
        var profile = offer.Profile;
        var before = profile.Targets;
        var after = offer.Proposed;
        var stack = new VerticalStackLayout { Spacing = 10 };
        var title = new Label { Text = "Update daily targets?", FontSize = 21, FontAttributes = FontAttributes.Bold };
        SemanticProperties.SetHeadingLevel(title, SemanticHeadingLevel.Level2);
        stack.Add(title);
        stack.Add(Caption(offer.WeightStart is { } start
            ? $"Your weight is saved. New targets would start tomorrow, {start:MMM d}. Today’s targets stay the same."
            : "Your weight is saved. Review the new estimate before changing your daily plan."));
        if (offer.MaintenanceReason is { Length: > 0 } reason)
            stack.Add(Caption($"{reason} The proposal uses maintenance calories. Your weight goal stays the same."));
        var table = new Grid { ColumnDefinitions = [new(new GridLength(1.4, GridUnitType.Star)),
            new(GridLength.Star), new(GridLength.Star)], RowSpacing = 8, ColumnSpacing = 5 };
        void Row(string caption, string old, string next, bool bold = false)
        {
            int row = table.RowDefinitions.Count;
            table.RowDefinitions.Add(new(GridLength.Auto));
            string[] values = [caption, old, next];
            for (int i = 0; i < 3; i++)
            {
                var cell = new Label { Text = values[i], FontSize = 14,
                    FontAttributes = bold ? FontAttributes.Bold : FontAttributes.None,
                    HorizontalTextAlignment = i > 0 ? TextAlignment.End : TextAlignment.Start };
                if (i == 2) cell.SetDynamicResource(Label.TextColorProperty, "Accent");
                table.Add(cell, i, row);
            }
        }
        static string Number(double? value) => value?.ToString("#,##0.##") ?? "—";
        if (offer.PreviousBody is { } previous)
        {
            var unit = offer.Body.Unit;
            var prior = TargetAdjustments.DisplayEstimate(profile, previous);
            var next = TargetAdjustments.DisplayEstimate(profile, offer.Body);
            Row("Estimates", "Before", "Now", true);
            Row("Weight", previous.Current?.Format(unit) ?? "—", offer.Body.Current?.Format(unit) ?? "—");
            Row("BMI", previous.Bmi?.ToString("0.0") ?? "—", offer.Body.Bmi?.ToString("0.0") ?? "—");
            Row("BMR (kcal)", Number(prior?.Resting), Number(next?.Resting));
            Row("Maintenance (kcal)", Number(prior?.Maintenance), Number(next?.Maintenance));
        }
        Row("Daily plan", "Saved", "Proposed", true);
        Row("Calories", Number(before.Calories), Number(after.Calories), true);
        Row("Protein (g)", Number(before.Protein), Number(after.Protein));
        Row("Carbs (g)", Number(before.Carbs), Number(after.Carbs));
        Row("Fat (g)", Number(before.Fat), Number(after.Fat));
        stack.Add(table);
        stack.Add(Caption((offer.WeightStart.HasValue ? "" : "Changes start today. ") + (profile.Split != null ? "Your macro percentages stay linked." :
            profile.Goals.Method == TargetMethod.Recommended ? "Recommended macros follow the estimate." : "Custom grams stay fixed.")));
        var comparison = Card(stack);
        content.Add(comparison);
        var edited = profile with { Targets = after };
        var actions = new VerticalStackLayout { Spacing = 6 };
        content.Add(actions);
        async Task ApplyAsync(bool undo)
        {
            try
            {
                await Task.Run(() => diary.SaveProfileSettings(undo ? edited : profile, undo ? profile : edited,
                    estimateBasis: offer.Body, explicitChange: offer.WeightStart.HasValue ? TargetChange.ReviewedWeight
                        : undo ? TargetChange.Manual : offer.Reason, weightStart: offer.WeightStart));
            }
            catch (Exception ex) when (ex is InvalidOperationException or SqliteException or IOException or InvalidDataException)
            {
                await DisplayAlertAsync("Targets unchanged", ex is InvalidOperationException ? ex.Message :
                    "Your check-in is saved. Reopen Daily targets to try again.", "OK");
                return;
            }
            if (undo) { await Navigation.PopAsync(); return; }
            comparison.IsVisible = false;
            actions.Clear();
            string confirmation = offer.WeightStart is { } day
                ? $"Daily targets for {day:MMM d} · {after.Calories:N0} kcal"
                : $"Daily targets updated · {after.Calories:N0} kcal";
            actions.Add(new Label { Text = confirmation, FontAttributes = FontAttributes.Bold,
                HorizontalTextAlignment = TextAlignment.Center, AutomationId = "GoalUpdated" });
            actions.Add(Action("Done", "GoalDone", () => Navigation.PopAsync()));
            actions.Add(Action("Undo target update", "UndoGoalTargets", () => ApplyAsync(true), secondary: true));
        }
        actions.Add(Action(offer.WeightStart.HasValue ? "Apply from tomorrow" : "Update daily targets",
            "ApplyGoalTargets", () => ApplyAsync(false)));
        actions.Add(Action("Review and customize", "CustomizeGoalTargets", async () =>
        {
            Navigation.InsertPageBefore(new DailyTargetsPage(diary, profile, offer), this);
            await Navigation.PopAsync();
        }, secondary: true));
        actions.Add(Action("Keep current targets", "KeepGoalTargets", () => Navigation.PopAsync(), secondary: true));
    }
}
