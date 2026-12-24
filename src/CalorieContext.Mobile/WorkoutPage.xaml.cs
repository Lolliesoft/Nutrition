using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

internal sealed class WorkoutRow(WorkoutChoice choice, Action changed) : System.ComponentModel.INotifyPropertyChanged
{
    internal WorkoutChoice Choice => choice;
    internal ConnectedWorkout Workout => choice.Workout;
    internal ActivityCheckIn[] Matches => choice.Matches;
    internal bool Enrich => choice.Enrich;
    internal bool Saved => choice.Saved;
    public bool BulkEligible => choice.BulkEligible;
    public string SelectLabel => $"Include {Name}, {Duration}, {Detail}. {Note}";
    public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
    private bool selected;
    public bool Selected
    {
        get => selected;
        set
        {
            if (selected == value || !BulkEligible) return;
            selected = value;
            PropertyChanged?.Invoke(this, new(nameof(Selected)));
            changed();
        }
    }
    public string Name => Workout.Name;
    public string Duration => ActivityCheckIn.FormatMinutes(Workout.Minutes);
    public string Detail => $"{choice.Day:MMM d} · {Workout.Source.Name} · {Workout.Start.LocalDateTime:t} – {Workout.End.LocalDateTime:t}";
    public bool CanAdd => !Saved || Enrich;
    public string Action => Enrich ? "Add details" : choice.Existing != null ? "Review overlap"
        : Matches.Length > 0 ? "Review possible match" : "Review and save";
    public string Note
    {
        get
        {
            if (Enrich) return "Saved without workout details";
            if (choice.Existing?.Overlap == WorkoutOverlap.Exact) return "Already saved";
            var notes = new List<string>();
            if (choice.Existing is { } other)
            {
                var title = Saved ? "Already covered by" : "Overlaps a saved workout";
                notes.Add($"{title} · {other.Name} · {other.Source} · {other.Start.LocalDateTime:MMM d}, {other.Start.LocalDateTime:t} – {other.End.LocalDateTime:t}");
            }
            else if (choice.Peer is { } peer)
                notes.Add($"Also recorded at this time · {peer.Source.Name} · {peer.Name} · {peer.Start.LocalDateTime:t}. Choose one recording.");
            if (!Saved && Matches.Length > 0)
                notes.Add(Matches.Length == 1 ? $"Similar check-in · {Matches[0].Name} · {ActivityCheckIn.FormatMinutes(Matches[0].Minutes)}"
                    : $"{Matches.Length} similar check-ins. Choose which to link.");
            return string.Join("\n", notes);
        }
    }
    public bool HasNote => Note.Length > 0;
}

public partial class WorkoutPage : ContentPage
{
    private readonly DiaryStore diary;
    private readonly ConnectedHealth connection;
    private IHealthDataProvider Provider => connection.Provider;
    private static DateOnly Today => DailyNavigation.Today;
    private DateOnly day;
    private int span;
    private WorkoutRow[] rows = [];
    private bool selecting;
    private DateOnly FirstDay => WorkoutReview.First(day, span, Today);
    private HealthDay ReviewWindow => WorkoutReview.Window(day, span, Today, TimeZoneInfo.Local);
    private bool all, visible, requesting, adding;
    private string? SourceId => all ? null : connection.SourceId;
    private CancellationTokenSource? pending;

    internal WorkoutPage(DiaryStore diary, ConnectedHealth connection, DateOnly day, int days = 1)
    {
        this.diary = diary;
        this.connection = connection;
        this.day = day;
        span = days;
        InitializeComponent();
        Discover.IsToggled = connection.DiscoverWorkouts;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        if (Window != null)
        {
            Window.Resumed += Resume;
            Window.Stopped += Stop;
        }
        Resume(this, EventArgs.Empty);
    }

    protected override void OnDisappearing()
    {
        if (Window != null)
        {
            Window.Resumed -= Resume;
            Window.Stopped -= Stop;
        }
        Stop(this, EventArgs.Empty);
        base.OnDisappearing();
    }

    private void Stop(object? sender, EventArgs e)
    {
        visible = false;
        Clear();
    }

    private void Clear()
    {
        pending?.Cancel();
        pending = null;
        rows = [];
        SelectionBar.IsVisible = false;
        BindableLayout.SetItemsSource(List, null);
        Status.Text = "";
    }

    private async void Resume(object? sender, EventArgs e)
    {
        visible = true;
        if (!requesting) await LoadAsync();
    }

    private async void RequestClicked(object? sender, EventArgs e)
    {
        if (requesting) return;
        requesting = true;
        Allow.IsEnabled = false;
        try { await Provider.RequestWorkoutsAsync(); }
        catch (Exception ex) when (ex is IOException or PermissionException or InvalidOperationException)
        {
            // Manage also works after Android stops presenting permission prompts.
        }
        finally { requesting = false; Allow.IsEnabled = true; }
        if (visible) await LoadAsync();
    }

    private void ManageClicked(object? sender, EventArgs e)
    {
        if (!Provider.Manage()) Status.Text = "Open Health Connect and manage app permissions for CalorieContext.";
    }

    private void DiscoveryChanged(object? sender, ToggledEventArgs e) => connection.DiscoverWorkouts = e.Value;

    private async void RangeClicked(object? sender, EventArgs e)
    {
        span = sender == Range1 ? 1 : sender == Range7 ? 7 : sender == Range14 ? 14 : 28;
        if (span != 1) day = Today;
        await LoadAsync();
    }

    private async void DayClicked(object? sender, EventArgs e)
    {
        day = DateOnly.FromDayNumber(Math.Clamp(day.DayNumber + (sender == Earlier ? -span : span),
            Today.DayNumber + 1 - HealthConnectSummary.HistoryDays, Today.DayNumber));
        await LoadAsync();
    }

    private async void FilterClicked(object? sender, EventArgs e)
    {
        all = !all;
        await LoadAsync();
    }

    private async void RefreshClicked(object? sender, EventArgs e) => await LoadAsync();

    private async Task LoadAsync(string? notice = null)
    {
        Clear();
        bool allowed = Provider.Available && Provider.CanReadWorkouts;
        Controls.IsVisible = allowed;
        Allow.IsVisible = !allowed;
        if (!allowed)
        {
            Status.Text = "Exercise access is optional. If the prompt doesn’t appear, use Manage to enable Exercise.";
            return;
        }
        if (!HealthConnectSummary.InRange(day, Today)) day = Today;
        foreach (var (tab, days) in new[] { (Range1, 1), (Range7, 7), (Range14, 14), (Range28, 28) })
        {
            tab.SetDynamicResource(BackgroundColorProperty, span == days ? "Accent" : "AccentSurface");
            tab.SetDynamicResource(Button.TextColorProperty, span == days ? "AccentText" : "Accent");
            SemanticProperties.SetDescription(tab, span == days ? tab.Text + ", selected" : tab.Text);
        }
        DayLabel.Text = FirstDay != day ? $"{FirstDay:MMM d} – {day:MMM d}" :
            day == Today ? $"Today · {day:MMM d}" : day.ToString("ddd, MMM d");
        Earlier.IsEnabled = HealthConnectSummary.InRange(FirstDay.AddDays(-1), Today);
        Later.IsEnabled = day < Today;
        SourceFilter.Text = SourceId == null ? HealthSources.All : connection.Source;
        SourceFilter.IsEnabled = connection.SourceId != null;
        SourceFilter.Text += SourceFilter.IsEnabled ? "  ▾" : "";
        using var request = pending = new CancellationTokenSource();
        Status.Text = "Checking for completed workouts…";
        try
        {
            var zone = TimeZoneInfo.Local;
            var window = ReviewWindow;
            var batch = await Provider.ReadWorkoutsAsync(window, request.Token);
            request.Token.ThrowIfCancellationRequested();
            var workouts = batch.Completed(window, DateTimeOffset.Now, SourceId);
            var choices = await Task.Run(() => WorkoutReview.Review(workouts, diary, zone), request.Token);
            if (request.IsCancellationRequested || !visible) return;
            if (!Provider.CanReadWorkouts) { await LoadAsync(); return; }
            rows = choices.Select(c => new WorkoutRow(c, UpdateSelection)).ToArray();
            BindableLayout.SetItemsSource(List, rows);
            SelectionBar.IsVisible = rows.Any(r => r.BulkEligible);
            UpdateSelection();
            Status.Text = (notice == null ? "" : notice + "\n") + (workouts.Length == 0
                ? "No completed workouts shared. Sync your fitness app, check your source or try another day."
                : $"{workouts.Length} completed · Updated {DateTime.Now:t}") + (batch.Incomplete ? " · Partial results" : "");
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch (Exception ex) when (ex is IOException or TimeoutException or SqliteException or InvalidDataException)
        {
            if (!request.IsCancellationRequested) Status.Text = "Couldn’t load workouts. Check access and refresh.";
        }
        finally { if (pending == request) pending = null; }
    }

    private void UpdateSelection()
    {
        if (selecting) return;
        int count = rows.Count(r => r.Selected);
        SaveSelected.Text = count == 0 ? "Save selected" : $"Save selected ({count})";
        SaveSelected.IsEnabled = count != 0;
        SelectNew.Text = count == 0 ? "Select new" : "Clear";
    }

    private void SelectNewClicked(object? sender, EventArgs e)
    {
        selecting = true;
        var keys = rows.Any(r => r.Selected) ? new HashSet<string>() :
            WorkoutReview.DistinctNew(rows.Select(r => r.Choice)).Select(c => c.Workout.Key).ToHashSet();
        foreach (var row in rows) row.Selected = keys.Contains(row.Workout.Key);
        selecting = false;
        UpdateSelection();
    }

    private async void SaveSelectedClicked(object? sender, EventArgs e)
    {
        var selected = rows.Where(r => r.Selected && r.BulkEligible).Select(r => r.Choice).ToArray();
        if (adding || selected.Length == 0 || !visible) return;
        if (WorkoutReview.DistinctNew(selected).Count() != selected.Length)
        {
            await DisplayAlertAsync("Overlapping workouts", "Two or more sessions overlap by at least 60%. Choose one recording. Review any separate activities individually.", "OK");
            return;
        }
        var source = SourceId;
        var window = ReviewWindow;
        var zone = TimeZoneInfo.Local;
        string preview = string.Join("\n", selected.Select(c =>
            $"{c.Day:MMM d} · {c.Workout.Name} · {ActivityCheckIn.FormatMinutes(c.Workout.Minutes)} · {c.Workout.Source.Name}"));
        using var request = pending = new CancellationTokenSource();
        adding = true;
        SelectionBar.IsEnabled = Controls.IsEnabled = List.IsEnabled = false;
        try
        {
            if (!await DisplayAlertAsync($"Save {selected.Length} {(selected.Length == 1 ? "workout" : "workouts")}?",
                preview + "\n\nCreates activity check-ins with available distance, active calories and average heart rate from the same app and interval. Included in Android backups. Only the source selected in Activity & sleep goals can adjust today’s calorie budget.",
                "Save", "Cancel") || request.IsCancellationRequested) return;
            var items = new List<WorkoutImport>();
            foreach (var row in selected)
            {
                request.Token.ThrowIfCancellationRequested();
                if (!Provider.CanReadWorkouts) throw new IOException();
                SaveSelected.Text = $"Reading {items.Count + 1} of {selected.Length}…";
                var details = await WorkoutDetails.ReadAsync(row.Workout, Provider, request.Token);
                items.Add(new(row.Workout, row.Day, details));
            }
            var batch = await Provider.ReadWorkoutsAsync(window, request.Token);
            request.Token.ThrowIfCancellationRequested();
            var now = DateTimeOffset.Now;
            var current = batch.Completed(window, now, source).ToHashSet();
            if (!visible || source != SourceId || zone.Id != TimeZoneInfo.Local.Id ||
                items.Any(i => !current.Contains(i.Workout) || !i.Details.StillAllowed(Provider)))
                throw new InvalidDataException();
            if (!await PremiumAccess.RequireAsync(this, PremiumFeature.Health) ||
                !await PremiumAccess.RequireAsync(this, PremiumFeature.Activity)) return;
            await Task.Run(() => diary.ImportWorkouts(items, source, zone, now, request.Token), request.Token);
            if (!request.IsCancellationRequested) await LoadAsync($"Saved {items.Count} in Workouts.");
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch (Exception ex) when (ex is IOException or TimeoutException or SqliteException or InvalidDataException)
        {
            if (!request.IsCancellationRequested) await LoadAsync("Nothing saved. Check access and review the latest sessions.");
        }
        finally
        {
            if (pending == request) pending = null;
            adding = false;
            SelectionBar.IsEnabled = Controls.IsEnabled = List.IsEnabled = true;
            UpdateSelection();
        }
    }

    private async void AddClicked(object? sender, EventArgs e)
    {
        if (adding || sender is not Button { BindingContext: WorkoutRow { CanAdd: true } row }) return;
        var date = row.Choice.Day;
        var source = SourceId;
        adding = true;
        SelectionBar.IsEnabled = Controls.IsEnabled = List.IsEnabled = false;
        using var request = pending = new CancellationTokenSource();
        try
        {
            ActivityCheckIn? link = null;
            if (!row.Enrich && row.Matches.Length > 0)
            {
                string[] options = [.. row.Matches.Select((m, i) =>
                    $"Link {i + 1} · {m.Name} · {m.Details}"), "Save as a separate activity"];
                var choice = await DisplayActionSheetAsync("Similar check-in on " + date.ToString("MMM d"), "Cancel", null, options);
                int index = Array.IndexOf(options, choice);
                if (index < 0 || request.IsCancellationRequested) return;
                if (index < row.Matches.Length) link = row.Matches[index];
            }
            string previous = Status.Text;
            Status.Text = "Checking workout details…";
            var details = await WorkoutDetails.ReadAsync(row.Workout, Provider, request.Token);
            request.Token.ThrowIfCancellationRequested();
            Status.Text = previous;
            if (!details.StillAllowed(Provider))
            {
                await LoadAsync("Access changed. Review this session again.");
                return;
            }

            string action = row.Enrich ? "Save details" : link != null ? "Link check-in" : "Save check-in";
            string message = row.Enrich ? "Your saved activity stays unchanged." : link != null
                ? $"Keeps {link.Name} · {ActivityCheckIn.FormatMinutes(link.Minutes)}. No new entry."
                : "This creates one activity check-in.";
            if (!row.Enrich && row.Choice.Existing != null)
            {
                message = $"{row.Note}\nBoth workouts will count. Continue only if they were separate activities.\n\n{message}";
                action = link == null ? "Save separately" : "Link separately";
            }
            if (!await DisplayAlertAsync(action + "?",
                $"{date:ddd, MMM d} · {row.Name} · {row.Duration}\n{row.Detail}\n\n{details.Describe(row.Workout.Minutes)}" +
                $"\n\n{message} Android backups include these details. Workout calories don’t increase your budget again.",
                action, "Cancel") || request.IsCancellationRequested) return;
            var zone = TimeZoneInfo.Local;
            var window = HealthDay.For(date, zone);
            var batch = await Provider.ReadWorkoutsAsync(window, request.Token);
            request.Token.ThrowIfCancellationRequested();
            var now = DateTimeOffset.Now;
            if (!visible || !details.StillAllowed(Provider) || date < FirstDay || date > day || source != SourceId ||
                !HealthConnectSummary.InRange(date, Today) || !batch.Completed(window, now, source).Contains(row.Workout))
            {
                await LoadAsync("Workout or access changed. Review the latest details.");
                return;
            }
            if (!await PremiumAccess.RequireAsync(this, PremiumFeature.Health) ||
                !await PremiumAccess.RequireAsync(this, PremiumFeature.Activity)) return;
            bool added = await Task.Run(() => diary.TryImportWorkout(date, row.Workout, source, zone, now,
                details, link, allowSeparate: row.Matches.Length > 0 && link == null, detailsOnly: row.Enrich,
                reviewed: row.Choice), request.Token);
            if (!request.IsCancellationRequested)
                await LoadAsync(added ? "Saved in Workouts." : "Already saved or changed. Check your workout history.");
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch (Exception ex) when (ex is IOException or TimeoutException or SqliteException or InvalidDataException)
        {
            if (!request.IsCancellationRequested) await LoadAsync("Couldn’t save this workout. Check access and try again.");
        }
        finally
        {
            if (pending == request) pending = null;
            adding = false;
            SelectionBar.IsEnabled = Controls.IsEnabled = List.IsEnabled = true;
        }
    }
}
