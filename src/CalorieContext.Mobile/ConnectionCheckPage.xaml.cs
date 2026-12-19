using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

public partial class ConnectionCheckPage : ContentPage
{
    private readonly DiaryStore diary;
    private readonly ConnectedHealth connection;
    private CancellationTokenSource? pending;
    private bool visible;

    internal ConnectionCheckPage(DiaryStore diary, ConnectedHealth connection)
    {
        InitializeComponent();
        this.diary = diary;
        this.connection = connection;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        visible = true;
        if (Window != null) { Window.Stopped += Stop; Window.Resumed += CheckClicked; }
        CheckClicked(this, EventArgs.Empty);
    }

    protected override void OnDisappearing()
    {
        visible = false;
        if (Window != null) { Window.Stopped -= Stop; Window.Resumed -= CheckClicked; }
        Stop(this, EventArgs.Empty);
        base.OnDisappearing();
    }

    private void Stop(object? sender, EventArgs e)
    {
        pending?.Cancel();
        pending = null;
        Rows.Clear();
        Source.Text = Summary.Text = Details.Text = "";
    }

    private async void ManageClicked(object? sender, EventArgs e)
    {
        if (!connection.Provider.Manage()) await DisplayAlertAsync("Permissions", "Open Health Connect in Android Settings to review access.", "OK");
    }

    private async void CheckClicked(object? sender, EventArgs e)
    {
        if (!visible) return;
        Stop(this, EventArgs.Empty);
        using var request = pending = new CancellationTokenSource();
        var token = request.Token;
        var provider = connection.Provider;
        var plan = connection.Plan;
        var today = DailyNavigation.Today;
        var zone = TimeZoneInfo.Local;
        Check.IsEnabled = false;
        try
        {
            Manage.IsEnabled = provider.Available;
            Source.Text = provider.Available ? connection.Label(HealthMeasureInfo.All.Where(provider.Allowed)) : provider.Name;
            if (!provider.Available)
            {
                Summary.Text = "Unavailable";
                Details.Text = provider.UnavailableMessage;
                return;
            }
            Summary.Text = "Checking access…";
            var readings = await HealthDiagnostics.InspectAsync(today, zone, plan.Default, provider.Allowed, provider.ReadAsync, token,
                n => { if (!token.IsCancellationRequested) Summary.Text = $"Checking {n} of {HealthMeasureInfo.All.Length}…"; }, plan);
            var unit = await Task.Run(() => diary.ReadBodyProfile().Unit, token);
            token.ThrowIfCancellationRequested();
            if (!provider.Available || connection.Plan != plan || today != DailyNavigation.Today)
            {
                Summary.Text = "Source or date changed. Check again.";
                return;
            }
            int allowed = 0, available = 0, failed = 0;
            foreach (var item in readings)
            {
                var info = item.Reading.Info;
                var row = provider.Allowed(info) ? item : new ConnectionReading(new(info, HealthReadState.NoPermission), null);
                if (row.Reading.State != HealthReadState.NoPermission) allowed++;
                if (row.Reading.State == HealthReadState.Failed) failed++;
                if (row.Day != null) available++;
                var result = HealthResultRow.Create(row.Reading, unit);
                var name = new Label { Text = result.Name, FontAttributes = FontAttributes.Bold, FontSize = 16 };
                var amount = new Label { Text = result.Amount, FontAttributes = FontAttributes.Bold, FontSize = 16 };
                amount.SetDynamicResource(Label.TextColorProperty, "Accent");
                var top = new Grid { ColumnDefinitions = [new(GridLength.Star), new(GridLength.Auto)], ColumnSpacing = 8 };
                top.Add(name);
                top.Add(amount, 1);
                var detail = new Label { Text = row.Explanation(today, zone), FontSize = 13 };
                detail.SetDynamicResource(StyleProperty, "Caption");
                var card = new Border { Content = new VerticalStackLayout { Children = { top, detail }, Spacing = 4 }, Padding = new Thickness(12,9) };
                card.SetDynamicResource(StyleProperty, "ReviewCard");
                Rows.Add(card);
            }
            Summary.Text = $"{allowed} allowed · {available} with readings" + (failed > 0 ? $" · {failed} failed" : "");
            Details.Text = $"Checked {DateTime.Now:t} · Read only" + (allowed == 0 ? "\nUse Manage to choose what to share." : "");
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex) when (ex is InvalidOperationException or SqliteException or InvalidDataException or IOException or UnauthorizedAccessException)
        {
            if (!token.IsCancellationRequested) { Rows.Clear(); Summary.Text = "Check failed. Review access and try again."; }
        }
        finally { if (pending == request) { pending = null; Check.IsEnabled = true; } }
    }
}
