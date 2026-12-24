using Microsoft.Data.Sqlite;
using Microsoft.Maui.Controls.Shapes;
using AndroidView = Android.Views.View;
using Accessibility = Android.Views.ImportantForAccessibility;

namespace CalorieContext.Mobile;

public partial class DiaryPage
{
    private Grid? summarySheet;
    internal bool HasOpenDashboardAction => opening || summarySheet != null || IsWalkthroughActive || ShowingStreakCelebration;
    internal bool ShowHealthSummaryFirst => display.ShowHealthSummary;

    internal async Task ShowSummaryAsync(bool workouts)
    {
        if (opening || day != displayedDay || Content is not Grid host || summarySheet != null) return;
        opening = true;
        var selected = day;
        try
        {
            if (!await PremiumAccess.RequireAsync(this, workouts ? PremiumFeature.Activity : PremiumFeature.Health)) return;
            var body = new VerticalStackLayout { Spacing = 10, Padding = new Thickness(18, 10, 18, 16) };
            var heading = new Grid { ColumnDefinitions = [new(GridLength.Star), new(44)] };
            var title = new Label
            {
                Text = workouts ? "Workout summary" : "Health summary", FontAttributes = FontAttributes.Bold,
                FontSize = 22, VerticalOptions = LayoutOptions.Center
            };
            SemanticProperties.SetHeadingLevel(title, SemanticHeadingLevel.Level2);
            heading.Add(title);
            var close = new Button { Text = "×", Style = StyleFor("DateStep"), MinimumHeightRequest = 44 };
            SemanticProperties.SetDescription(close, "Close summary");
            close.Clicked += (_, _) => CloseSummary();
            heading.Add(close, 1);
            body.Add(heading);
            try
            {
                if (workouts)
                {
                    var range = new WorkoutPeriod(selected, false);
                    var (history, goals) = await Task.Run(() => (diary.ReadWorkoutHistory(range.Start, range.End),
                        diary.ReadActivityGoals(range.End).Weekly));
                    if (balance is { Visible: true } energy)
                        body.Add(SummaryRow(AppGlyph.Flame, $"{selected:MMM d} · Active {energy.ActiveText} · Net {energy.NetText} kcal", energy.Explanation));
                    body.Add(SummaryAction("Activity & sleep goals", OpenActivityGoalsAsync));
                    body.Add(Caption(range.Label));
                    var latest = history.Entries.FirstOrDefault();
                    if (latest != null)
                    {
                        body.Add(SummaryRow(AppGlyph.Workout, latest.Name + " · " + latest.Duration,
                            latest.DateLabel + (latest.HasHighlights ? "\n" + latest.Highlights : "")));
                        body.Add(new Label { Text = history.Summary, FontAttributes = FontAttributes.Bold });
                    }
                    else body.Add(Caption("No workouts logged in these seven days."));
                    if (goals?.Minutes is int target && target > 0)
                    {
                        var minutes = history.Entries.Sum(entry => entry.Activity.Minutes);
                        body.Add(Caption($"{minutes:0.#} / {target} min weekly goal"));
                        var bar = new ProgressBar { Progress = Math.Clamp(minutes / target, 0, 1) };
                        bar.SetDynamicResource(ProgressBar.ProgressColorProperty, "Accent");
                        body.Add(bar);
                    }
                    if (newWorkouts > 0) body.Add(Caption($"{newWorkouts} new to review in Health Connect"));
                    body.Add(SummaryAction("Add check-in", () => OpenDiaryPageAsync(() => new CheckInPage(diary, day))));
                }
                else
                {
                    var health = await Task.Run(() => diary.ReadHealthOverview(selected));
                    body.Add(Caption(selected.ToString("D")));
                    int alerts = health.Checks.Alerts.Count;
                    string status = alerts > 0 ? $"{alerts} to review" : health.FoodCount == 0 ? "No foods logged" :
                        health.Checks.Details.Count == 0 ? "Review your checks" : "No alerts in available data";
                    body.Add(SummaryRow(alerts > 0 ? AppGlyph.Alert : AppGlyph.Health, "Health Advisor", status, async () =>
                    {
                        if (health.Checks.Report.Length == 0 || await DisplayAlertAsync($"Health Advisor · {day:MMM d}",
                            health.Checks.Report, "Edit checks", "Close"))
                            await OpenDiaryPageAsync(() => new HealthAdvisorPage(diary, health.Advisor), PremiumFeature.Health);
                    }));
                    var reading = health.Biometrics?.Readings.Where(r => r.Day == selected)
                        .OrderByDescending(r => r.Minute).ThenByDescending(r => r.Id).FirstOrDefault();
                    body.Add(SummaryRow(AppGlyph.Pulse, "Biometrics", reading == null ? "No saved readings" :
                        $"{Measurement.For(reading.Metric).Name} · {reading.Amount} {reading.Unit}",
                        () => OpenDiaryPageAsync(() => new MeasurementsPage(diary, day), PremiumFeature.Health)));
                    body.Add(SummaryAction("Health Connect", () =>
                        OpenDiaryPageAsync(() => new HealthConnectPage(diary, day, mainNavigation.Connection), PremiumFeature.Health)));
                }
            }
            catch (Exception error) when (error is SqliteException or InvalidDataException)
            {
                body.Add(Caption("The summary could not be loaded. Try the full screen."));
            }
            if (day != selected || displayedDay != selected || Navigation.NavigationStack.LastOrDefault() != this) return;
            if (workouts)
            {
                body.Add(SummaryAction("View all workouts", () =>
                    OpenDiaryPageAsync(() => new WorkoutHistoryPage(diary, mainNavigation.Connection, day, newWorkouts), PremiumFeature.Activity), true));
                var hint = Caption("Weekly goals · Insights · Saved activities");
                hint.HorizontalTextAlignment = TextAlignment.Center;
                body.Add(hint);
            }
            else
            {
                body.Add(SummaryAction("View all health tools", () => mainNavigation.OpenHealthAsync(this), true));
                var preference = new Switch { IsToggled = display.ShowHealthSummary };
                SemanticProperties.SetDescription(preference, "Show this summary first");
                preference.Toggled += (_, e) => SaveDisplay(display with { ShowHealthSummary = e.Value });
                var line = new Grid { ColumnDefinitions = [new(GridLength.Star), new(GridLength.Auto)] };
                line.Add(new Label { Text = "Show this summary first", VerticalOptions = LayoutOptions.Center });
                line.Add(preference, 1);
                body.Add(line);
            }

            var dismiss = new Button { BackgroundColor = Colors.Transparent };
            AutomationProperties.SetIsInAccessibleTree(dismiss, false);
            dismiss.Clicked += (_, _) => CloseSummary();
            var panel = new Border
            {
                VerticalOptions = LayoutOptions.End, StrokeThickness = 0,
                StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(22, 22, 0, 0) },
                Content = new ScrollView { Content = body }
            };
            panel.SetDynamicResource(BackgroundColorProperty, "CardSurface");
            summarySheet = new Grid { BackgroundColor = Color.FromArgb("#60061423"), Children = { dismiss, panel } };
            // Android ScrollView fills its viewport even when there are only a few rows.
            // Fit the sheet to those rows, keeping scrolling available at large text sizes.
            summarySheet.SizeChanged += (sender, _) =>
            {
                if (sender is not Grid { Width: > 0, Height: > 0 } sheet) return;
                double contentHeight = ((IView)body).Measure(sheet.Width, double.PositiveInfinity).Height;
                if (contentHeight > 0)
                    panel.HeightRequest = Math.Min(Math.Ceiling(contentHeight) + 2, sheet.Height);
            };
            AttachSheet(host, summarySheet, title);
        }
        finally { opening = false; }
    }

    private async Task OpenActivityGoalsAsync()
    {
        try
        {
            var history = await Task.Run(() => diary.ReadActivityHistory());
            if (onScreen) await OpenDiaryPageAsync(() => new ActivityGoalsPage(diary, history));
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException or IOException)
        {
            if (onScreen) await DisplayAlertAsync("Activity goals", "Couldn’t read your saved goals. Please try again.", "OK");
        }
    }

    private static Style StyleFor(string key) => (Style)Application.Current!.Resources[key];
    private static Label Caption(string text) => new() { Text = text, Style = StyleFor("Caption") };

    private Button SummaryAction(string text, Func<Task> action, bool primary = false)
    {
        var button = new Button { Text = text, Style = StyleFor(primary ? "ActionButton" : "SecondaryButton") };
        button.Clicked += async (_, _) =>
        {
            if (summarySheet == null) return;
            CloseSummary();
            await action();
        };
        return button;
    }

    private View SummaryRow(AppGlyph symbol, string title, string detail, Func<Task>? action = null)
    {
        var content = new Grid { ColumnDefinitions = [new(28), new(GridLength.Star)], ColumnSpacing = 10,
            Padding = new Thickness(12, 10), InputTransparent = true };
        var icon = new GlyphView { Symbol = symbol, HeightRequest = 24, WidthRequest = 24, VerticalOptions = LayoutOptions.Center };
        icon.SetDynamicResource(GlyphView.TintProperty, "Accent");
        content.Add(icon);
        content.Add(new VerticalStackLayout { Spacing = 3, Children =
            { new Label { Text = title, FontAttributes = FontAttributes.Bold }, Caption(detail) } }, 1);
        var card = new Grid();
        if (action != null)
        {
            var tap = SummaryAction("", action);
            SemanticProperties.SetDescription(tap, $"{title}, {detail}");
            card.Add(tap);
        }
        card.Add(content);
        var border = new Border { Content = card, StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = 14 } };
        border.SetDynamicResource(BackgroundColorProperty, "AccentSurface");
        return border;
    }

    // On Android, setting ExcludedWithChildren on a MAUI layout can still leave its
    // nested buttons in TalkBack's traversal. Hide the underlying native roots as
    // a group, preserving their original flags and individual child semantics.
    private readonly List<(AndroidView Root, Accessibility Previous)> coveredRoots = [];

    private void CoverDashboard(Grid host)
    {
        foreach (var child in host.Children.OfType<View>()) Cover(child);
        if (NavigationPage.GetTitleView(this) is View toolbar)
        {
            Cover(toolbar);
            toolbar.IsEnabled = false;
        }

        void Cover(View child)
        {
            if (child.Handler?.PlatformView is not AndroidView root || root.Handle == IntPtr.Zero) return;
            coveredRoots.Add((root, root.ImportantForAccessibility));
            root.ImportantForAccessibility = Accessibility.NoHideDescendants;
        }
    }

    private void UncoverDashboard()
    {
        foreach (var (root, previous) in coveredRoots)
            if (root.Handle != IntPtr.Zero) root.ImportantForAccessibility = previous;
        coveredRoots.Clear();
        if (NavigationPage.GetTitleView(this) is View toolbar) toolbar.IsEnabled = true;
    }

    private void AttachSheet(Grid host, Grid sheet, Label heading)
    {
        summarySheet = sheet;
        Grid.SetRowSpan(sheet, host.RowDefinitions.Count);
        CoverDashboard(host);
        heading.Loaded += (_, _) => Dispatcher.Dispatch(() =>
        {
            if (heading.IsLoaded && summarySheet == sheet) heading.SetSemanticFocus();
        });
        host.Add(sheet);
    }

    private void CloseSummary()
    {
        if (summarySheet == null || Content is not Grid host) return;
        bool returnToWater = summarySheet is WaterAdjustmentSheet;
        if (summarySheet is WaterAdjustmentSheet water) water.DismissKeyboard();
        host.Remove(summarySheet);
        summarySheet = null;
        UncoverDashboard();
        if (returnToWater && onScreen)
            Dispatcher.Dispatch(() =>
            {
                if (onScreen && summarySheet == null && guideOverlay == null && Navigation.ModalStack.Count == 0)
                    Progress.FocusWater();
            });
    }

    protected override bool OnBackButtonPressed()
    {
        if (MovementAwards.Close(this)) return true;
        if (guideOverlay != null)
        {
            PauseWalkthrough();
            return true;
        }
        if (summarySheet == null) return base.OnBackButtonPressed();
        CloseSummary();
        return true;
    }
}
