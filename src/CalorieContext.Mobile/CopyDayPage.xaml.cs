using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

public partial class CopyDayPage : ContentPage
{
    private readonly DiaryStore diary;
    private readonly DateOnly destination;
    private DateOnly source;
    private bool working;

    internal CopyDayPage(DiaryStore diary, DateOnly destination)
    {
        this.diary = diary;
        this.destination = destination;
        InitializeComponent();
        DestinationDate.Text = destination.ToString("D");
        SelectSource(destination == DateOnly.MinValue ? destination.AddDays(1) : destination.AddDays(-1));
    }

    private void SelectSource(DateOnly selected)
    {
        source = selected;
        SourceButton.Text = $"{source:D}  ▾";
        SemanticProperties.SetDescription(SourceButton, $"Choose source date, {source:D}");
        CopyButton.IsEnabled = source != destination;
        ShowNotice(source == destination ? "Choose a different source date." : null);
    }

    private async void ChooseSourceClicked(object? sender, EventArgs e)
    {
        if (working)
            return;
        working = true;
        try { await Navigation.PushAsync(new DiaryCalendarPage(diary, source, SelectSource, CalendarMode.CopySource)); }
        finally { working = false; }
    }

    private async void CopyClicked(object? sender, EventArgs e)
    {
        if (working || source == destination)
            return;
        DateOnly selected = source;
        working = true;
        SourceButton.IsEnabled = CopyButton.IsEnabled = false;
        ShowNotice(null);
        try
        {
            int copied = await Task.Run(() => diary.CopyDayFoods(selected, destination));
            if (!ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this))
                return;
            if (copied == 0)
            {
                ShowNotice($"There are no foods to copy from {selected:D}.");
                return;
            }
            string message = $"Copied {copied:N0} {(copied == 1 ? "food" : "foods")} to {destination:D}.";
            await DisplayAlertAsync("Food diary copied", message, "Done");
            if (ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this))
                await Navigation.PopAsync();
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            ShowNotice("The diary could not be copied. Try again.");
        }
        finally
        {
            working = false;
            SourceButton.IsEnabled = true;
            CopyButton.IsEnabled = source != destination;
        }
    }

    private void ShowNotice(string? message)
    {
        Notice.Text = message;
        Notice.IsVisible = message is not null;
        if (message is not null)
            SemanticScreenReader.Default.Announce(message);
    }
}
