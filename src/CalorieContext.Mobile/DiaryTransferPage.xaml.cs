using Android.Content;
using Microsoft.Data.Sqlite;
using NutritionDiary.Wpf;

namespace CalorieContext.Mobile;

public partial class DiaryTransferPage : ContentPage
{
    private readonly DiaryStore diary;
    private bool busy;

    internal DiaryTransferPage(DiaryStore diary, DateOnly selectedDay)
    {
        this.diary = diary;
        InitializeComponent();
        From.Date = ReportRange.EndingOn(selectedDay, 7).Start.ToDateTime(TimeOnly.MinValue);
        Through.Date = selectedDay.ToDateTime(TimeOnly.MinValue);
        UpdateDates();
    }

    private bool IsTopPage => ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this);

    private void DateChanged(object? sender, DateChangedEventArgs e) => UpdateDates();

    private void UpdateDates()
    {
        if (SaveButton is null || From is null || Through is null || busy)
            return;
        bool valid = From.Date is DateTime start && Through.Date is DateTime end && start <= end;
        SaveButton.IsEnabled = valid;
        ShowStatus(valid ? null : "Choose an end date on or after the start date.");
    }

    private async void SaveClicked(object? sender, EventArgs e)
    {
        if (busy || From.Date is not DateTime start || Through.Date is not DateTime end || start > end)
            return;

        busy = true;
        DateFields.IsEnabled = SaveButton.IsEnabled = false;
        Progress.IsVisible = Progress.IsRunning = true;
        ShowStatus("Preparing diary file…");
        try
        {
            var file = await Task.Run(() => diary.ReadDiaryTransfer(DateOnly.FromDateTime(start), DateOnly.FromDateTime(end)));
            if (!IsTopPage)
                return;
            if (file.Entries.Length == 0)
            {
                ShowStatus("There are no food entries in this date range.");
                return;
            }
            if (Platform.CurrentActivity is not MainActivity activity)
                throw new IOException("Could not open the Android file picker.");

            string name = FormattableString.Invariant($"CalorieContext-Android-Diary-{file.Start:yyyy-MM-dd}-to-{file.End:yyyy-MM-dd}.json");
            if (await AndroidFileDocument.SaveAsync(activity, name, "application/json", file.Write))
                ShowStatus($"Saved {file.Entries.Length:N0} food {(file.Entries.Length == 1 ? "entry" : "entries")}. " +
                    "Copy the file to your PC and open File → Import Android diary in CalorieContext.");
            else
                ShowStatus("Diary export canceled.");
        }
        catch (InvalidDataException error)
        {
            ShowStatus(error.Message);
        }
        catch (Exception error) when (error is SqliteException or IOException or UnauthorizedAccessException
            or ActivityNotFoundException or Java.IO.IOException or Java.Lang.SecurityException)
        {
            ShowStatus("The diary file could not be saved. Try again or choose another folder.");
        }
        finally
        {
            busy = false;
            DateFields.IsEnabled = SaveButton.IsEnabled = true;
            Progress.IsRunning = Progress.IsVisible = false;
        }
    }

    private void ShowStatus(string? message)
    {
        Status.Text = message ?? "";
        Status.IsVisible = message is not null;
        if (message is not null && IsTopPage)
            SemanticScreenReader.Default.Announce(message);
    }
}
