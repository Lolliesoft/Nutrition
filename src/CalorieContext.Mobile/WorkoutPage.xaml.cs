using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

internal sealed record WorkoutRow(ConnectedWorkout Workout, bool Saved)
{
    public string Name => Workout.Name;
    public string Duration => ActivityCheckIn.FormatMinutes(Workout.Minutes);
    public string Detail => $"{Workout.Source.Name} · {Workout.Start.LocalDateTime:t} – {Workout.End.LocalDateTime:t}";
    public bool CanAdd => !Saved;
}

public partial class WorkoutPage : ContentPage
{
    private readonly DiaryStore diary;
    private readonly ConnectedHealth connection;
    private IHealthDataProvider Provider => connection.Provider;
    private static DateOnly Today => DailyNavigation.Today;
    private DateOnly day;
    private bool all, visible, requesting, adding;
    private string? SourceId => all ? null : connection.SourceId;
    private CancellationTokenSource? pending;

    internal WorkoutPage(DiaryStore diary, ConnectedHealth connection, DateOnly day)
    {
        this.diary = diary;
        this.connection = connection;
        this.day = day;
        InitializeComponent();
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

    private async void DayClicked(object? sender, EventArgs e)
    {
        day = day.AddDays(sender == Earlier ? -1 : 1);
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
        DayLabel.Text = day == Today ? $"Today · {day:MMM d}" : day.ToString("ddd, MMM d");
        Earlier.IsEnabled = HealthConnectSummary.InRange(day.AddDays(-1), Today);
        Later.IsEnabled = day < Today;
        SourceFilter.Text = SourceId == null ? HealthSources.All : connection.Source;
        SourceFilter.IsEnabled = connection.SourceId != null;
        SourceFilter.Text += SourceFilter.IsEnabled ? "  ▾" : "";
        using var request = pending = new CancellationTokenSource();
        Status.Text = "Checking for completed workouts…";
        try
        {
            var window = HealthDay.For(day, TimeZoneInfo.Local);
            var batch = await Provider.ReadWorkoutsAsync(window, request.Token);
            request.Token.ThrowIfCancellationRequested();
            var workouts = batch.Completed(window, DateTimeOffset.Now, SourceId);
            var saved = await Task.Run(() => diary.SavedWorkouts(workouts), request.Token);
            if (request.IsCancellationRequested || !visible) return;
            if (!Provider.CanReadWorkouts) { await LoadAsync(); return; }
            BindableLayout.SetItemsSource(List, workouts.Select(w => new WorkoutRow(w, saved.Contains(w.Key))).ToArray());
            Status.Text = (notice == null ? "" : notice + "\n") + (workouts.Length == 0
                ? "No completed workouts shared. Sync your fitness app, check your source or try another day."
                : $"{workouts.Length} completed · Updated {DateTime.Now:t}") + (batch.Incomplete ? " · Partial results" : "");
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch (Exception ex) when (ex is IOException or SqliteException or InvalidDataException)
        {
            if (!request.IsCancellationRequested) Status.Text = "Couldn’t load workouts. Check access and refresh.";
        }
        finally { if (pending == request) pending = null; }
    }

    private async void AddClicked(object? sender, EventArgs e)
    {
        if (adding || sender is not Button { BindingContext: WorkoutRow { Saved: false } row }) return;
        var date = day;
        var source = SourceId;
        adding = true;
        Controls.IsEnabled = List.IsEnabled = false;
        using var request = pending = new CancellationTokenSource();
        try
        {
            if (!await DisplayAlertAsync("Save activity check-in?",
                $"{date:ddd, MMM d} · {row.Name} · {row.Duration}\n{row.Detail}\n\nThis saves a diary copy and a reference to prevent duplicates. Android backups include both.",
                "Save check-in", "Cancel") || request.IsCancellationRequested) return;
            var zone = TimeZoneInfo.Local;
            var window = HealthDay.For(date, zone);
            var batch = await Provider.ReadWorkoutsAsync(window, request.Token);
            request.Token.ThrowIfCancellationRequested();
            var now = DateTimeOffset.Now;
            if (!visible || !Provider.CanReadWorkouts || date != day || source != SourceId ||
                !HealthConnectSummary.InRange(date, Today) || !batch.Completed(window, now, source).Contains(row.Workout))
            {
                await LoadAsync("Workout changed. Review the latest details.");
                return;
            }
            bool added = await Task.Run(() => diary.TryImportWorkout(date, row.Workout, source, zone, now), request.Token);
            if (!request.IsCancellationRequested)
                await LoadAsync(added ? "Saved to activity check-ins." : "This workout is already saved.");
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch (Exception ex) when (ex is IOException or SqliteException or InvalidDataException)
        {
            if (!request.IsCancellationRequested) await LoadAsync("Couldn’t save this workout. Check access and try again.");
        }
        finally
        {
            if (pending == request) pending = null;
            adding = false;
            Controls.IsEnabled = List.IsEnabled = true;
        }
    }
}
