using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

public partial class HealthCalendarImportPage : ContentPage
{
    private readonly DiaryStore diary;
    private readonly CalendarTransferPreview preview;
    private bool importing;

    internal HealthCalendarImportPage(DiaryStore diary, string name, CalendarTransferPreview preview)
    {
        this.diary = diary;
        this.preview = preview;
        InitializeComponent();
        FileName.Text = name;
        int count = preview.Events.Count;
        ReviewCounts.Text = $"{count:N0} ready · {preview.Duplicates:N0} already present · {preview.Skipped:N0} skipped";
        Events.ItemsSource = preview.Events.Select(row => new ScheduledEventRow(row.Event, Next: null)).ToArray();
        Import.Text = $"Import {count:N0} {(count == 1 ? "event" : "events")}";
        Import.IsVisible = count > 0;
        Cancel.Text = Import.IsVisible ? "Cancel" : "Close";
    }

    protected override bool OnBackButtonPressed() => importing || base.OnBackButtonPressed();

    private async void CloseClicked(object? sender, EventArgs e)
    {
        if (!importing)
            await Navigation.PopAsync();
    }

    private async void ImportClicked(object? sender, EventArgs e)
    {
        if (importing || preview.Events.Count == 0)
            return;
        importing = true;
        Import.IsEnabled = Cancel.IsEnabled = false;
        NavigationPage.SetHasBackButton(this, false);
        Error.IsVisible = false;
        try
        {
            var result = await Task.Run(() => diary.ImportHealthCalendar(preview));
            bool notifications = !result.RemindersAdded || await HealthReminders.RequestAccessAsync();
            await HealthReminders.RefreshAsync();
            string message = $"{result.Added:N0} added · {result.Duplicates:N0} already present · {result.Skipped:N0} skipped";
            if (!notifications)
                message += "\nEnable CalorieContext notifications in Android Settings to receive reminders.";
            await DisplayAlertAsync("Calendar imported", message, "OK");
            await Navigation.PopAsync();
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            Error.Text = "The calendar could not be imported. Try opening the file again.";
            Error.IsVisible = true;
        }
        finally
        {
            importing = false;
            Import.IsEnabled = Cancel.IsEnabled = true;
            NavigationPage.SetHasBackButton(this, true);
        }
    }
}
