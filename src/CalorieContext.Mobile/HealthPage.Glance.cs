using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

public partial class HealthPage
{
    private async void ArrangeClicked(object? sender, EventArgs e)
    {
        if (opening) return;
        try
        {
            var layout = snapshot?.Layout ?? await Task.Run(diary.ReadOverviewSettings);
            if (Navigation.NavigationStack.LastOrDefault() == this)
                await OpenAsync(() => new OverviewLayoutPage(diary, layout, health: true, showConnected: sender == ChooseReadings));
        }
        catch (Exception ex) when (ex is InvalidDataException or SqliteException)
        { await DisplayAlertAsync("Health", "Could not load your layout.", "OK"); }
    }

    private void ShowGlance(HealthOverview health, DateOnly day)
    {
        GlanceRows.Clear();
        GlanceDate.Text = day.ToString("MMM d");
        foreach (var key in health.Layout.Health.Except(health.Layout.Hidden))
        {
            switch (key)
            {
                case "Health Advisor":
                    int count = health.Checks.Alerts.Count;
                    Add(key, count == 0 ? AppGlyph.Health : AppGlyph.Alert, count != 0 ? $"{count} to review" :
                        health.FoodCount == 0 ? "No foods logged" : health.Checks.Details.Count == 0 ?
                        "Review your checks" : "No alerts in available data", async () =>
                        {
                            if (health.Checks.Report.Length == 0 || await DisplayAlertAsync($"Health Advisor · {day:MMM d}",
                                health.Checks.Report, "Edit checks", "Close"))
                                await OpenAsync(() => new HealthAdvisorPage(diary, health.Advisor));
                        });
                    break;
                case "Biometrics":
                    var bio = health.Biometrics?.Readings.Where(x => x.Day == day)
                        .OrderByDescending(x => x.Minute).ThenByDescending(x => x.Id).FirstOrDefault();
                    Add(key, AppGlyph.Pulse, bio == null ? "No saved readings" : $"{Measurement.For(bio.Metric).Name} · {bio.Amount} {bio.Unit}",
                        () => OpenAsync(() => new MeasurementsPage(diary, day)));
                    break;
                case "Appointments":
                    var events = health.Appointments;
                    Add("Schedule", AppGlyph.Streak, events.Length == 0 ? "No events scheduled" :
                        events[0] + (events.Length > 1 ? $" · +{events.Length - 1}" : ""), async () =>
                        {
                            if (events.Length == 0 || await DisplayAlertAsync(day.ToString("D"), string.Join("\n\n", events), "Open schedule", "Close"))
                                await OpenAsync(() => new HealthSchedulePage(diary));
                        });
                    break;
                case "Medications & supplements":
                    Add(key, AppGlyph.Pill, $"{health.MedicationLogs} logged", () => OpenAsync(() => new MedicationTrackerPage(diary, day)));
                    break;
                case "Activity":
                    Add(key, AppGlyph.Steps, health.ActiveMinutes == 0 ? "No activity check-ins" : $"{health.ActiveMinutes:0.#} min in check-ins",
                        () => OpenAsync(() => new CheckInPage(diary, day)));
                    break;
            }
        }
        WatchPanel.IsVisible = health.Layout.Connected.Length > 0;
        ChooseReadings.IsVisible = !WatchPanel.IsVisible && mainNavigation.Connection.Provider.Available;
        GlanceDate.IsVisible = !ChooseReadings.IsVisible;
        GlanceCard.IsVisible = GlanceRows.Count > 0 || WatchPanel.IsVisible;

        void Add(string name, AppGlyph icon, string summary, Func<Task> show)
        {
            if (GlanceRows.Count != 0)
            {
                var line = new BoxView { HeightRequest = 1 };
                line.SetDynamicResource(BoxView.ColorProperty, "CardStroke");
                GlanceRows.Add(line);
            }
            var row = new Grid { ColumnDefinitions = [new(28), new(GridLength.Star), new(22)], Padding = new Thickness(0,7),
                ColumnSpacing = 8, MinimumHeightRequest = 54 };
            var glyph = new GlyphView { Symbol = icon, HeightRequest = 22, WidthRequest = 22, VerticalOptions = LayoutOptions.Center };
            glyph.SetDynamicResource(GlyphView.TintProperty, icon == AppGlyph.Alert ? "Accent" : "WaterAccent");
            row.Add(glyph);
            var detail = new Label { Text = summary, FontSize = 13, MaxLines = 2, LineBreakMode = LineBreakMode.TailTruncation };
            detail.SetDynamicResource(StyleProperty, "Caption");
            row.Add(new VerticalStackLayout { Spacing = 1, VerticalOptions = LayoutOptions.Center, Children =
                { new Label { Text = name, FontAttributes = FontAttributes.Bold, FontSize = 15 }, detail } }, 1);
            var arrow = new Label { Text = "›", FontSize = 22, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center };
            arrow.SetDynamicResource(Label.TextColorProperty, "Accent");
            row.Add(arrow, 2);
            var tap = new TapGestureRecognizer();
            tap.Tapped += async (_, _) => { if (!opening && snapshot == health && mainNavigation.Day == day) await show(); };
            row.GestureRecognizers.Add(tap);
            SemanticProperties.SetDescription(row, $"Open {name}. {summary}");
            GlanceRows.Add(row);
        }
    }
}
