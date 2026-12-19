namespace CalorieContext.Mobile;

public partial class HealthPage
{
    private void ClearWatchTiles()
    {
        WatchTiles.Clear();
        WatchTiles.RowDefinitions.Clear();
        WatchStatus.Text = WatchSource.Text = "";
        if (snapshot == null || !WatchPanel.IsVisible) return;

        var connection = mainNavigation.Connection;
        var supported = connection.Provider.Available;
        bool inRange = HealthConnectSummary.InRange(mainNavigation.Day, DailyNavigation.Today);
        WatchSource.Text = supported ? $"{connection.Source}  ›" : "Health Connect  ›";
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

    private async Task ReadWatchTilesAsync(DateOnly day, HealthMeasure[] chosen, CancellationToken token)
    {
        var connection = mainNavigation.Connection;
        var provider = connection.Provider;
        var source = connection.SourceId;
        var today = DailyNavigation.Today;
        if (!HealthConnectSummary.InRange(day, today)) return;
        WatchRefresh.IsEnabled = false;
        WatchStatus.Text = "Checking Health Connect…";
        try
        {
            var tiles = await ConnectedOverview.ReadAsync(day, DateTimeOffset.Now, TimeZoneInfo.Local, source, chosen, provider, token);
            var unit = tiles.Any(t => t.Reading.Info == HealthMeasureInfo.Weight && t.Reading.Value != null)
                ? await Task.Run(() => diary.ReadBodyProfile().Unit, token) : WeightUnit.Kilograms;
            token.ThrowIfCancellationRequested();
            if (!provider.Available || tiles.Length == 0 || connection.SourceId != source ||
                day != mainNavigation.Day || today != DailyNavigation.Today)
            {
                ClearWatchTiles();
                return;
            }

            int denied = 0;
            for (int i = 0; i < tiles.Length; i++)
            {
                var tile = tiles[i];
                if (!provider.Allowed(tile.Reading.Info))
                    tile = new(new(tile.Reading.Info, HealthReadState.NoPermission), day, false);
                if (tile.Reading.State == HealthReadState.NoPermission) denied++;
                if (i % 2 == 0) WatchTiles.RowDefinitions.Add(new(GridLength.Auto));
                var card = CreateWatchTile(tile, unit, day, source);
                WatchTiles.Add(card, i % 2, i / 2);
                if (i % 2 == 0 && i == tiles.Length - 1) Grid.SetColumnSpan(card, 2);
            }
            WatchStatus.Text = denied == tiles.Length ? "Tap a tile to review read access in Health Connect."
                : $"Checked {DateTime.Now:t} · Read only" + (denied > 0 ? $" · {denied} with access off" : "");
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

    private Border CreateWatchTile(ConnectedTile tile, WeightUnit unit, DateOnly day, string? source)
    {
        var reading = tile.Reading;
        var info = reading.Info;
        var result = HealthResultRow.Create(reading, unit);
        var grid = new Grid
        {
            ColumnDefinitions = [new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto)],
            RowDefinitions = [new(GridLength.Auto), new(GridLength.Auto), new(GridLength.Auto)],
            ColumnSpacing = 5, RowSpacing = 2
        };
        var icon = new GlyphView { Symbol = result.Icon, WidthRequest = 17, HeightRequest = 17, VerticalOptions = LayoutOptions.Center };
        icon.SetDynamicResource(GlyphView.TintProperty, "WaterAccent");
        grid.Add(icon);
        var name = new Label { Text = result.Name, FontSize = 13, FontAttributes = FontAttributes.Bold, VerticalOptions = LayoutOptions.Center };
        name.SetDynamicResource(Label.TextColorProperty, "WaterAccent");
        grid.Add(name, 1);
        var arrow = new Label { Text = "›", FontSize = 18, VerticalOptions = LayoutOptions.Center };
        arrow.SetDynamicResource(Label.TextColorProperty, "WaterAccent");
        grid.Add(arrow, 2);
        var amount = new Label { Text = result.Amount, FontSize = 19, FontAttributes = FontAttributes.Bold };
        grid.Add(amount, 0, 1);
        Grid.SetColumnSpan(amount, 3);
        var detail = new Label { Text = tile.Detail(TimeZoneInfo.Local), FontSize = 12 };
        detail.SetDynamicResource(StyleProperty, "Caption");
        grid.Add(detail, 0, 2);
        Grid.SetColumnSpan(detail, 3);
        var card = new Border
        {
            Content = grid, Padding = new Thickness(10, 7), StrokeThickness = 0,
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 12 },
            AutomationId = $"HealthTile{info.Metric}"
        };
        card.SetDynamicResource(BackgroundColorProperty, "WaterSurface");
        bool review = reading.State is HealthReadState.NoPermission or HealthReadState.Failed;
        SemanticProperties.SetDescription(card, $"{result.Name}. {result.Amount}. {detail.Text}. " +
            (review ? "Review Health Connect access" : "Open chart"));
        var tap = new TapGestureRecognizer();
        tap.Tapped += async (_, _) =>
        {
            var connection = mainNavigation.Connection;
            if (opening || day != mainNavigation.Day || snapshot == null || !WatchTiles.Children.Contains(card)) return;
            if (review || source != connection.SourceId || !connection.Provider.Available || !connection.Provider.Allowed(info))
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
