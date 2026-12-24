using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

internal sealed record HealthResultRow(string Name, string Detail, string Amount, AppGlyph Icon, bool Divider)
{
    internal static HealthResultRow Create(HealthRead read, WeightUnit unit, string? selectedSource = null)
    {
        var metric = read.Info.Metric;
        string detail = read.State switch
        {
            HealthReadState.NoPermission => "Access off",
            HealthReadState.Empty when selectedSource != null => $"No reading from {selectedSource} for this day",
            HealthReadState.Empty when metric == HealthMeasure.Sleep => "No completed sleep for this wake date",
            HealthReadState.Empty when metric is HealthMeasure.Steps or HealthMeasure.Distance or HealthMeasure.ActiveEnergy
                => "No total · Check source priority",
            HealthReadState.Empty => "No reading shared for this day",
            HealthReadState.Failed => "Couldn’t read · Retry sync",
            _ when metric == HealthMeasure.Sleep && read.Value?.Measured is { } wake => $"{read.Value.Sources} · Woke {wake.LocalDateTime:t}",
            _ => read.Value!.Measured is { } whenRead
                ? $"{read.Value.Sources} · {whenRead.LocalDateTime:t}" : read.Value.Sources
        };
        var icon = metric switch
        {
            HealthMeasure.Steps => AppGlyph.Steps,
            HealthMeasure.Distance => AppGlyph.Trends,
            HealthMeasure.ActiveEnergy => AppGlyph.Flame,
            HealthMeasure.HeartRate or HealthMeasure.RestingHeartRate or HealthMeasure.BloodPressure => AppGlyph.Pulse,
            HealthMeasure.Sleep => AppGlyph.Moon,
            HealthMeasure.Weight => AppGlyph.Scale,
            HealthMeasure.BodyFat => AppGlyph.Target,
            _ => AppGlyph.Health
        };
        return new(read.Info.Name, detail, read.Value?.Format(metric, unit) ?? "—", icon, metric != HealthMeasure.BloodGlucose);
    }
}

public partial class HealthConnectPage : ContentPage
{
    private readonly DiaryStore diary;
    private readonly ConnectedHealth connection;
    private DateOnly day;
    private IHealthDataProvider Provider => connection.Provider;
    private (HealthRead Row, WeightCheckIn Weight)? preview;
    private bool requesting;
    private bool visible;
    private HashSet<HealthMeasureInfo> permissions = [];
    private CancellationTokenSource? pending;
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.Today);

    private readonly bool duringSetup;

    internal HealthConnectPage(DiaryStore diary, DateOnly selected, ConnectedHealth connection, bool duringSetup = false)
    {
        this.duringSetup = duringSetup;
        this.diary = diary;
        this.connection = connection;
        day = selected;
        InitializeComponent();
        Title = Provider.Name;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        visible = true;
        if (Window != null)
        {
            Window.Resumed += Resumed;
            Window.Stopped += Stopped;
        }
        RefreshOnOpen();
    }

    protected override bool OnBackButtonPressed() => MovementAwards.Close(this) || base.OnBackButtonPressed();

    protected override void OnDisappearing()
    {
        visible = false;
        if (Window != null)
        {
            Window.Resumed -= Resumed;
            Window.Stopped -= Stopped;
        }
        Clear();
        base.OnDisappearing();
    }

    private void Stopped(object? sender, EventArgs args)
    {
        visible = false;
        Clear();
    }

    private void Resumed(object? sender, EventArgs args)
    {
        visible = true;
        if (!requesting) RefreshOnOpen();
    }

    private async void RefreshOnOpen()
    {
        if (connection.AutoRefresh) await SyncAsync();
        else UpdateAccess();
    }

    private void AutoChanged(object? sender, ToggledEventArgs e)
    {
        if (!visible || e.Value == connection.AutoRefresh) return;
        connection.AutoRefresh = e.Value;
        RefreshOnOpen();
    }

    private void Clear()
    {
        MovementAwards.Close(this);
        pending?.Cancel();
        pending = null;
        preview = null;
        ImportPanel.IsVisible = false;
        WeightStatus.Text = null;
        Status.Text = null;
        discovered = null;
        CompareActivity.IsVisible = false;
        CloseComparison();
        SourcePicker.IsVisible = false;
        SourceOptions.Clear();
        SourceCount.Text = SourceNote.Text = null;
        BindableLayout.SetItemsSource(Readings, null);
        ReadingsCard.IsVisible = Explanation.IsVisible = Status.IsVisible = false;
    }

    private bool UpdateAccess()
    {
        Clear();
        bool supported = Provider.Available && PremiumAccess.Allows(PremiumFeature.Health);
        permissions = supported ? HealthMeasureInfo.All.Where(Provider.Allowed).ToHashSet() : [];
        int count = permissions.Count;
        if (count == 0) connection.Forget();
        else
            foreach (var info in HealthMeasureInfo.All)
                if (!permissions.Contains(info)) connection.Revoke(info.Metric);
        AccessTitle.Text = !supported ? "Unavailable" : count == 0 ? "Choose access" : "Read access enabled";
        AccessSummary.Text = !PremiumAccess.Allows(PremiumFeature.Health) ? "Health access requires Premium."
            : !supported ? Provider.UnavailableMessage
            : count == 0 ? "Read-only access on this phone" : $"{count} of {HealthMeasureInfo.All.Length} types allowed";
        Intro.IsVisible = supported && count == 0;
        Controls.IsVisible = count > 0;
        MoreViews.IsVisible = supported && !duringSetup;
        VitalOffer.IsVisible = supported && !HealthMeasureInfo.Vitals.All(Provider.Allowed);
        Manage.IsVisible = Help.IsVisible = supported;
        if (count == 0) return false;
        var today = Today;
        Auto.IsToggled = connection.AutoRefresh;
        if (!HealthConnectSummary.InRange(day, today)) day = today;
        DayLabel.Text = day == today ? $"Today · {day:MMM d}" : day.ToString("ddd, MMM d");
        Earlier.IsEnabled = day > today.AddDays(1 - HealthConnectSummary.HistoryDays);
        Later.IsEnabled = day < today;
        Earlier.Opacity = Earlier.IsEnabled ? 1 : 0.4;
        Later.Opacity = Later.IsEnabled ? 1 : 0.4;
        UpdateSourceButton();
        ByMeasure.IsEnabled = SourceButton.IsEnabled = true;
        SourceCount.Text = "Sync to find apps";
        Sync.Text = "Sync now";
        Sync.IsEnabled = true;
        ShowStatus("Tap Sync now to find sources and read this day.");
        return true;
    }

    private HealthSources? discovered;

    private bool SameAccess() => PremiumAccess.Allows(PremiumFeature.Health) && Provider.Available &&
        HealthMeasureInfo.All.All(info => permissions.Contains(info) == Provider.Allowed(info));

    private async void ByMeasureClicked(object? sender, EventArgs e)
    {
        if (!visible || pending != null) return;
        if (discovered == null) await SyncAsync(showAwards: false);
        if (visible && Provider.Available && discovered is { } sources)
            await Navigation.PushAsync(new SourceChoicesPage(connection, sources));
    }

    private void UpdateSourceButton()
    {
        int count = connection.Plan.Overrides.Count;
        ByMeasure.Text = count > 0
            ? $"Sources by measurement · {count} custom" : "Sources by measurement";
        var source = discovered != null && connection.SourceId is { } id
            ? discovered.DisplayName(Provider.Resolve(id)) : connection.Source;
        SourceButton.Text = $"{source}  {(SourcePicker.IsVisible ? "▴" : "▾")}";
        SemanticProperties.SetDescription(SourceButton, $"Data source, {source}, {(SourcePicker.IsVisible ? "collapse" : "expand")}");
    }

    private void ShowSources(HealthSources sources)
    {
        discovered = sources;
        CompareActivity.IsVisible = sources.HasActivity(Provider.Allowed);
        UpdateSourceButton();
        var options = sources.Options;
        int count = options.Length;
        SourceCount.Text = $"{count} {(count == 1 ? "source" : "sources")} found";
        if (sources.Incomplete) SourceCount.Text += " · Partial";
        SourceOptions.Clear();
        AddChoice(null, HealthSources.All, "Use Health Connect totals and the latest measurements.");
        foreach (var option in options)
        {
            AddChoice(option.Source.Id, sources.DisplayName(option.Source), string.Join(" · ", option.Types.Select(i => i.Name)));
        }
        if (connection.SourceId is { } selected && options.All(o => o.Source.Id != selected))
            AddChoice(selected, sources.DisplayName(Provider.Resolve(selected)), sources.Incomplete ? "Saved choice · Search incomplete" : "Saved choice · No recent readings found");
        SourceNote.Text = sources.Incomplete
            ? "Some sources may be missing. Choose All sources, open a day with a reading from that app and sync again."
            : "Based on shared readings from the last 28 days. Sync your fitness app first if a source is missing.";

        void AddChoice(string? id, string title, string detail)
        {
            bool selected = id == connection.SourceId;
            var button = new Button
            {
                Text = selected ? $"✓  {title}" : title, FontSize = 15, LineBreakMode = LineBreakMode.CharacterWrap,
                Padding = new Thickness(8, 5), MinimumHeightRequest = 48
            };
            button.SetDynamicResource(BackgroundColorProperty, selected ? "Accent" : "AccentSurface");
            button.SetDynamicResource(Button.TextColorProperty, selected ? "AccentText" : "Accent");
            SemanticProperties.SetDescription(button, selected ? $"{title}, selected" : title);
            button.Clicked += async (_, _) =>
            {
                if (!visible || pending != null) return;
                SourcePicker.IsVisible = false;
                if (id == connection.SourceId) { UpdateSourceButton(); return; }
                connection.Select(id);
                await SyncAsync();
            };
            SourceOptions.Add(button);
            SourceOptions.Add(new Label { Text = detail, FontSize = 13, Style = (Style)Application.Current!.Resources["Caption"] });
        }
    }

    private void CloseComparison()
    {
        ActivityComparison.Clear();
        ActivityComparison.IsVisible = false;
        CompareActivity.Text = "Compare activity sources  ▾";
        CompareActivity.IsEnabled = true;
    }

    private async void CompareActivityClicked(object? sender, EventArgs e)
    {
        if (!visible || pending != null || discovered is not { } sources) return;
        if (ActivityComparison.IsVisible) { CloseComparison(); return; }
        var date = day;
        var window = HealthDay.For(date, TimeZoneInfo.Local);
        var plan = connection.Plan;
        bool CanRead() => SameAccess()
            && HealthConnectSummary.InRange(date, Today) && window == HealthDay.For(date, TimeZoneInfo.Local)
            && connection.Plan == plan && sources.HasActivity(Provider.Allowed);
        if (!CanRead()) { UpdateAccess(); return; }

        using var request = pending = new CancellationTokenSource();
        CompareActivity.Text = "Checking activity…";
        CompareActivity.IsEnabled = ByMeasure.IsEnabled = SourceButton.IsEnabled = SaveWeight.IsEnabled = false;
        try
        {
            var apps = await sources.CompareActivityAsync(window, Provider.Allowed, Provider.ReadAsync, request.Token);
            if (request.IsCancellationRequested || !visible) return;
            if (!CanRead() || apps.Length == 0) { UpdateAccess(); return; }
            ActivityComparison.Add(new Label { Text = $"Activity · {date:ddd, MMM d}", FontAttributes = FontAttributes.Bold });
            var help = new Label { Text = "Each app shows its own totals. The same activity can appear in several apps. These numbers stay separate." +
                (sources.Incomplete ? " Some sources may be missing. Tap Sync now to check again." : "") };
            help.SetDynamicResource(StyleProperty, "Caption");
            ActivityComparison.Add(help);
            foreach (var app in apps)
            {
                var name = sources.DisplayName(app.Source);
                var rows = new VerticalStackLayout { Spacing = 5 };
                var heading = new Label { Text = name, FontAttributes = FontAttributes.Bold };
                SemanticProperties.SetHeadingLevel(heading, SemanticHeadingLevel.Level2);
                rows.Add(heading);
                foreach (var row in app.Readings)
                {
                    var text = row.State switch
                    {
                        HealthReadState.Available => row.Value!.Format(row.Info.Metric, WeightUnit.Kilograms),
                        HealthReadState.Failed => "Read failed",
                        HealthReadState.NoPermission => "Access off",
                        _ => "No total"
                    };
                    bool selected = plan.Id(row.Info.Metric) == app.Source.Id;
                    var line = new Grid { ColumnDefinitions = [new(GridLength.Star), new(GridLength.Auto)], ColumnSpacing = 8 };
                    line.Add(new Label { Text = row.Info.Name + (selected ? " · Selected" : ""), FontSize = 14 });
                    line.Add(new Label { Text = text, FontAttributes = FontAttributes.Bold, FontSize = 14 }, 1);
                    rows.Add(line);
                }
                if (app.Changes(plan, Provider.Allowed).Length > 0)
                {
                    var review = new Button { Text = "Review activity choices  ›", FontSize = 14, LineBreakMode = LineBreakMode.WordWrap };
                    review.SetDynamicResource(StyleProperty, "SecondaryButton");
                    SemanticProperties.SetDescription(review, $"Review activity choices for {name}");
                    review.Clicked += async (_, _) =>
                    {
                        if (!visible || pending != null || !review.IsEnabled || discovered != sources) return;
                        if (!CanRead()) { UpdateAccess(); return; }
                        review.IsEnabled = false;
                        try { await Navigation.PushAsync(new SourceChoicesPage(connection, sources, app)); }
                        finally { review.IsEnabled = true; }
                    };
                    rows.Add(review);
                }
                var card = new Border { Content = rows };
                card.SetDynamicResource(StyleProperty, "ReviewCard");
                ActivityComparison.Add(card);
            }
            CompareActivity.Text = "Hide activity sources  ▴";
            ActivityComparison.IsVisible = true;
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch (Exception ex) when (ex is IOException or TimeoutException or Java.Lang.SecurityException or UnauthorizedAccessException)
        {
            if (!request.IsCancellationRequested) CompareActivity.Text = "Couldn’t compare · Retry";
        }
        finally
        {
            if (pending == request)
            {
                pending = null;
                CompareActivity.IsEnabled = ByMeasure.IsEnabled = SourceButton.IsEnabled = true;
                SaveWeight.IsEnabled = SaveWeight.IsVisible;
            }
        }
    }

    private async void HistoryClicked(object? sender, EventArgs e)
    {
        if (requesting || !visible || sender is not Button button || !button.IsEnabled) return;
        button.IsEnabled = false;
        try { await Navigation.PushAsync(new NutritionHistoryPage(diary, day, connection: connection)); }
        finally { button.IsEnabled = true; }
    }

    private async void SleepClicked(object? sender, EventArgs e)
    {
        if (visible && Navigation.NavigationStack.LastOrDefault() == this)
            await Navigation.PushAsync(new SleepInsightsPage(diary, connection, HealthConnectSummary.InRange(day, Today) ? day : Today));
    }

    private async void WorkoutsClicked(object? sender, EventArgs e)
    {
        if (visible && Navigation.NavigationStack.LastOrDefault() == this)
            await Navigation.PushAsync(new WorkoutPage(diary, connection, day));
    }

    private void ShowStatus(string text)
    {
        Status.Text = text;
        Status.IsVisible = true;
    }

    private async void ConnectClicked(object? sender, EventArgs e)
    {
        if (requesting) return;
        requesting = true;
        VitalsAccess.IsEnabled = Connect.IsEnabled = Manage.IsEnabled = false;
        bool vitals = sender == VitalsAccess;
        try
        {
            if (vitals) await Provider.RequestVitalsAsync();
            else await Provider.RequestAsync();
        }
        catch (Exception error) when (error is PermissionException or IOException or InvalidOperationException)
        {
            if (visible) ShowStatus("Open Manage to choose CalorieContext permissions in Health Connect.");
            return;
        }
        finally
        {
            requesting = false;
            VitalsAccess.IsEnabled = Connect.IsEnabled = Manage.IsEnabled = true;
        }
        if (!visible) return;
        if (UpdateAccess()) await SyncAsync();
        else ShowStatus("Nothing shared yet. Tap Manage to allow readings.");
        if (visible && vitals && !HealthMeasureInfo.Vitals.Any(Provider.Allowed))
            ShowStatus("Vital sign access is off. Tap Manage to change permissions.");
    }

    private void ManageClicked(object? sender, EventArgs e)
    {
        if (!Provider.Manage())
            ShowStatus("Open Health Connect in Android Settings and select CalorieContext to change access.");
    }

    private async void PrivacyClicked(object? sender, EventArgs e) =>
        await DisplayAlertAsync($"{Provider.Name} privacy", Provider.Privacy, "Close");

    private async void ChangeDay(object? sender, EventArgs e)
    {
        day = day.AddDays(sender == Earlier ? -1 : 1);
        await SyncAsync();
    }

    private async void SourceClicked(object? sender, EventArgs e)
    {
        if (pending != null) return;
        if (SourceOptions.Count == 0) await SyncAsync(showAwards: false);
        if (!visible || SourceOptions.Count == 0) return;
        SourcePicker.IsVisible = !SourcePicker.IsVisible;
        UpdateSourceButton();
    }

    private async void DiagnosticsClicked(object? sender, EventArgs e)
    {
        if (!visible || sender is not Button { IsEnabled: true } button) return;
        button.IsEnabled = false;
        try { await Navigation.PushAsync(new ConnectionCheckPage(diary, connection)); }
        finally { button.IsEnabled = true; }
    }

    private async void SyncClicked(object? sender, EventArgs e) => await SyncAsync();

    private async Task SyncAsync(bool showAwards = true)
    {
        if (!visible || !UpdateAccess()) return;
        using var request = new CancellationTokenSource();
        pending = request;
        ByMeasure.IsEnabled = Sync.IsEnabled = SourceButton.IsEnabled = false;
        SourceCount.Text = "Finding sources…";
        Sync.Text = "Syncing…";
        ShowStatus("Reading the selected day from Health Connect…");
        try
        {
            var date = day;
            var rows = await connection.ReadAsync(date, HealthMeasureInfo.All, request.Token, force: true);
            var checkedAt = connection.CheckedAt(date, HealthMeasureInfo.All);
            var today = Today;
            var zone = TimeZoneInfo.Local;
            var range = new HealthDay(HealthDay.For(today.AddDays(1 - HealthConnectSummary.HistoryDays), zone).Start,
                HealthDay.For(today, zone).End);
            var unit = WeightUnit.Kilograms;
            WeightCheckIn? existing = null;
            bool weightCheckUnavailable = false;
            var row = rows.FirstOrDefault(r => r.Info == HealthMeasureInfo.Weight && r.Value != null);
            if (row != null)
            {
                try
                {
                    (unit, existing) = await Task.Run(() =>
                        (diary.ReadBodyProfile().Unit, diary.ReadCheckInDay(date).Weight), request.Token);
                }
                catch (Exception error) when (error is SqliteException or IOException or InvalidDataException)
                {
                    // The diary is needed for weight import only. Keep independent provider readings available.
                    weightCheckUnavailable = true;
                }
            }
            if (request.IsCancellationRequested || !visible) return;
            if (!SameAccess() || rows.Length != HealthMeasureInfo.All.Length ||
                rows.Any(r => (r.State != HealthReadState.NoPermission) != permissions.Contains(r.Info)))
            {
                UpdateAccess();
                return;
            }
            BindableLayout.SetItemsSource(Readings, rows.Select(reading => HealthResultRow.Create(reading, unit,
                reading.State == HealthReadState.Empty && connection.Plan.Id(reading.Info.Metric) is { } id
                    ? Provider.Resolve(id).Name : null)).ToArray());
            if (!duringSetup && !weightCheckUnavailable && row != null && HealthConnectSummary.WeightFor(row, date, TimeZoneInfo.Local, unit) is { } weight)
            {
                preview = (row, weight);
                ImportPanel.IsVisible = true;
                SaveWeight.IsVisible = existing == null;
                SaveWeight.IsEnabled = false;
                WeightStatus.Text = existing != null
                    ? $"{date:MMM d} · Already checked in at {existing.Format(unit)}. Your entry is unchanged."
                    : $"{date:MMM d} · {weight.Format(unit)} from {row.Value!.Sources}";
            }
            ReadingsCard.IsVisible = Explanation.IsVisible = true;
            Explanation.Text = "Checked shows when CalorieContext read Health Connect. Your watch may have synced earlier. Sleep uses the longest completed session ending on the selected local date. Only weights and workouts you confirm become check-ins.";
            int values = rows.Count(r => r.Value != null);
            int failed = rows.Count(r => r.State == HealthReadState.Failed);
            string status = HealthConnectSummary.SyncStatus(rows, checkedAt);
            if (failed > 0) status += "\nSome readings couldn’t load. Check access and try syncing again.";
            else if (values == 0)
                status += connection.Plan.Overrides.Count > 0
                    ? "\nCheck Sources by measurement or try a different date."
                    : connection.SourceId != null
                    ? $"\nNo readings from {connection.Source} for this day. Try All sources or a different day."
                    : "\nNo readings for this day. Sync your fitness app or try a previous day.";
            if (weightCheckUnavailable) status += "\nCouldn’t check saved weights. Sync again before saving a weight.";
            ShowStatus(status);
            var sources = await HealthSources.DiscoverAsync(range, rows, Provider.Allowed, Provider.FindSourcesAsync, request.Token);
            if (request.IsCancellationRequested || !visible) return;
            if (!SameAccess())
            {
                UpdateAccess();
                return;
            }
            ShowSources(sources);
            if (sources.MissingHint(rows, connection.Plan) is { } hint) status += "\n" + hint;
            if (sources.Incomplete) status += "\nSource list incomplete. Sync again to retry.";
            ShowStatus(status);
            if (showAwards)
                await MovementAwards.CheckAsync(this, diary, date, rows.Where(r => Provider.Allowed(r.Info)),
                    () => visible && !request.IsCancellationRequested && day == date && SameAccess());
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch (Exception error) when (error is SqliteException or IOException or InvalidDataException
            or TimeoutException or OperationCanceledException or Java.Lang.SecurityException)
        {
            if (!request.IsCancellationRequested)
            {
                if (!SameAccess()) { UpdateAccess(); return; }
                SourceCount.Text = "Try again";
                ShowStatus("Couldn’t read the day. Check Health Connect access and try again.");
            }
        }
        finally
        {
            if (pending == request)
            {
                pending = null;
                ByMeasure.IsEnabled = Sync.IsEnabled = SourceButton.IsEnabled = true;
                SaveWeight.IsEnabled = SaveWeight.IsVisible;
                Sync.Text = "Sync now";
            }
        }
    }

    private async void SaveWeightClicked(object? sender, EventArgs e)
    {
        if (!visible || pending != null || preview is not { } choice) return;
        if (!SameAccess()) { UpdateAccess(); return; }
        var (row, weight) = choice;
        using var request = new CancellationTokenSource();
        pending = request;
        SaveWeight.IsEnabled = false;
        try
        {
            var value = row.Value!;
            var prompt = $"{weight.Format(weight.Unit)} · {weight.Day:D} at {value.Measured!.Value.LocalDateTime:t}\n{value.Sources}\n\nThis adds a weight check-in to your diary, including backups and Windows transfers. Your daily targets only change if you approve an update.";
            if (!await DisplayAlertAsync("Save this weight?", prompt, "Save check-in", "Cancel")
                || request.IsCancellationRequested) return;

            var current = (await connection.ReadAsync(weight.Day, [HealthMeasureInfo.Weight], request.Token, force: true)).SingleOrDefault();
            if (request.IsCancellationRequested) return;
            if (!SameAccess() || current == null || !HealthConnectSummary.SameWeight(row, current) ||
                HealthConnectSummary.WeightFor(current, weight.Day, TimeZoneInfo.Local, weight.Unit) != weight)
            {
                UpdateAccess();
                ShowStatus("The reading or access changed. Sync again to review your weight. Nothing was saved.");
                return;
            }

            var (saved, review, change) = await Task.Run(() =>
            {
                bool added = diary.TryImportWeight(weight, out var proposal, out var delta);
                return (added, proposal, delta);
            }, request.Token);
            if (request.IsCancellationRequested) return;
            SaveWeight.IsVisible = false;
            preview = null;
            WeightStatus.Text = saved ? $"Saved {weight.Format(weight.Unit)} to check-ins · {weight.Day:MMM d}"
                : $"A check-in already exists for {weight.Day:MMM d}. Your entry is unchanged.";
            SemanticScreenReader.Default.Announce(WeightStatus.Text);
            if (saved && visible && GoalResultPage.AfterWeight(diary, change, review) is { } result)
                await Navigation.PushAsync(result);
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch (Exception error) when (error is SqliteException or IOException or InvalidDataException)
        {
            if (!request.IsCancellationRequested) WeightStatus.Text = "Couldn’t save the check-in. Sync again and retry.";
        }
        finally
        {
            if (pending == request)
            {
                pending = null;
                SaveWeight.IsEnabled = true;
            }
        }
    }
}
