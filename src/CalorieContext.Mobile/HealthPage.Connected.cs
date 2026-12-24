namespace CalorieContext.Mobile;

public partial class HealthPage
{
    protected override bool OnBackButtonPressed() => MovementAwards.Close(this) || base.OnBackButtonPressed();

    private void ClearWatchTiles()
    {
        MovementAwards.Close(this);
        WatchTiles.Clear();
        WatchTiles.RowDefinitions.Clear();
        WatchLegend.IsVisible = false;
        WatchStatus.Text = WatchSource.Text = "";
        if (snapshot == null || !WatchPanel.IsVisible) return;

        var connection = mainNavigation.Connection;
        var supported = connection.Provider.Available;
        bool inRange = HealthConnectSummary.InRange(mainNavigation.Day, DailyNavigation.Today);
        WatchSource.Text = supported ? $"{connection.Label(snapshot.Layout.Connected.Select(ConnectedOverview.Info))}  ›" : "Health Connect  ›";
        SemanticProperties.SetDescription(WatchSource, $"Open Health Connect. {WatchSource.Text}");
        WatchRefresh.IsEnabled = WatchRefresh.IsVisible = supported && inRange;
        WatchRefresh.Text = connection.AutoRefresh ? "Refresh" : "Read now";
        WatchStatus.Text = !supported ? connection.Provider.UnavailableMessage
            : !inRange ? $"Choose a date in the last {HealthConnectSummary.HistoryDays} days to see connected readings."
            : !connection.AutoRefresh ? "Automatic refresh is off. Read now checks just these tiles."
            : "Tap Refresh to check your readings.";
    }

    private void RefreshWatchClicked(object? sender, EventArgs e)
    {
        if (WatchRefresh.IsEnabled && snapshot != null) connected.Refresh(manual: true);
    }

    private async Task ReadWatchTilesAsync(DateOnly day, OverviewSettings layout, CancellationToken token)
    {
        var connection = mainNavigation.Connection;
        var provider = connection.Provider;
        var source = connection.Plan;
        var today = DailyNavigation.Today;
        if (!HealthConnectSummary.InRange(day, today)) return;
        WatchRefresh.IsEnabled = false;
        WatchStatus.Text = "Checking Health Connect…";
        try
        {
            var tiles = await ConnectedOverview.ReadAsync(day, DateTimeOffset.Now, TimeZoneInfo.Local, source.Default,
                layout.Connected, provider, token, layout.ConnectedTrends, layout.ConnectedChanges, source);
            var (unit, goals) = await Task.Run(() => (
                tiles.Any(t => t.Reading.Info == HealthMeasureInfo.Weight && t.Reading.Value != null)
                    ? diary.ReadBodyProfile().Unit : WeightUnit.Kilograms,
                diary.ReadActivityGoals(day)), token);
            token.ThrowIfCancellationRequested();
            if (!provider.Available || tiles.Length == 0 || connection.Plan != source ||
                day != mainNavigation.Day || today != DailyNavigation.Today)
            {
                ClearWatchTiles();
                return;
            }

            int denied = 0, missing = 0, failed = 0;
            bool historyIncomplete = false;
            for (int i = 0; i < tiles.Length; i++)
            {
                var tile = tiles[i];
                if (!provider.Allowed(tile.Reading.Info))
                    tile = new(new(tile.Reading.Info, HealthReadState.NoPermission), day, false);
                if (tile.Reading.State == HealthReadState.NoPermission) denied++;
                if (tile.Reading.State == HealthReadState.Empty) missing++;
                if (tile.Reading.State == HealthReadState.Failed) failed++;
                historyIncomplete |= tile.Days.Any(d => d.Reading?.State == HealthReadState.Failed);
                if (i % 2 == 0) WatchTiles.RowDefinitions.Add(new(GridLength.Auto));
                var card = CreateWatchTile(tile, unit, day, source, goals, layout);
                WatchTiles.Add(card, i % 2, i / 2);
                if (i % 2 == 0 && i == tiles.Length - 1) Grid.SetColumnSpan(card, 2);
            }
            string hint = failed > 0 ? "Some reads failed. Tap a tile to check access."
                : denied > 0 ? "Tap a tile with access off to review permissions."
                : historyIncomplete ? "Some earlier readings couldn’t load. Tap Refresh to try again."
                : missing > 0 ? "Missing data? Sync your fitness app, then refresh." : "Read only";
            WatchStatus.Text = denied == tiles.Length ? hint : $"Checked {DateTime.Now:t} · {hint}";
            WatchLegend.IsVisible = denied + failed < tiles.Length && (layout.ConnectedTrends || layout.ConnectedChanges);
            var legend = new List<string>();
            if (layout.ConnectedTrends) legend.Add($"{DiaryWeek.FirstDay(day):MMM d} – {day:MMM d}");
            if (layout.ConnectedChanges) legend.Add($"Change vs {day.AddDays(-1):MMM d}");
            WatchLegend.Text = string.Join("  ·  ", legend);
            await MovementAwards.CheckAsync(this, diary, day,
                tiles.Where(t => provider.Allowed(t.Reading.Info)).Select(t => t.Reading),
                () => !token.IsCancellationRequested && day == mainNavigation.Day && connection.Plan == source && provider.Available,
                goals);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or
            UnauthorizedAccessException or Microsoft.Data.Sqlite.SqliteException or TimeoutException)
        {
            if (!token.IsCancellationRequested) WatchStatus.Text = "Couldn’t read Health Connect. Try again or check access.";
        }
        finally
        {
            if (!token.IsCancellationRequested) WatchRefresh.IsEnabled = true;
        }
    }

    private Border CreateWatchTile(ConnectedTile tile, WeightUnit unit, DateOnly day, HealthSourcePlan source,
        ActivityGoals goals, OverviewSettings layout)
    {
        var info = tile.Reading.Info;
        var review = tile.Reading.State is HealthReadState.NoPermission or HealthReadState.Failed;
        var card = WatchCard.Create(tile, unit, day, goals, layout.ConnectedTrends, layout.ConnectedChanges);
        var tap = new TapGestureRecognizer();
        tap.Tapped += async (_, _) =>
        {
            var connection = mainNavigation.Connection;
            if (opening || day != mainNavigation.Day || snapshot == null || !WatchTiles.Children.Contains(card)) return;
            if (review || source != connection.Plan || !connection.Provider.Available || !connection.Provider.Allowed(info))
            {
                await OpenAsync(() => new HealthConnectPage(diary, day, connection));
                return;
            }
            if (!HealthConnectSummary.InRange(tile.ChartDay, DailyNavigation.Today))
            {
                connected.Refresh();
                return;
            }
            if (info == HealthMeasureInfo.Sleep)
                await OpenAsync(() => new SleepInsightsPage(diary, connection, day));
            else
                await OpenAsync(() => new NutritionHistoryPage(diary, tile.ChartDay, connection: connection, initialReading: info));
        };
        card.GestureRecognizers.Add(tap);
        return card;
    }
}
