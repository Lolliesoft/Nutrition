using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

public partial class MedicationTrackerPage : ContentPage
{
    private const string DragKey = "caloriecontext-medication";
    private readonly DiaryStore diary;
    private readonly DateOnly day;
    private IReadOnlyList<SavedMedication> items = [];
    private int loadVersion;
    private bool busy;

    internal MedicationTrackerPage(DiaryStore diary, DateOnly day)
    {
        this.diary = diary;
        this.day = day;
        InitializeComponent();
        DateCaption.Text = day.ToString("D");
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        int request = ++loadVersion;
        try
        {
            var saved = await Task.Run(diary.ReadSavedMedications);
            if (request != loadVersion)
                return;
            items = saved;
            BindableLayout.SetItemsSource(SavedItems, items);
            Empty.IsVisible = items.Count == 0;
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            if (request == loadVersion)
                ShowStatus("Saved items could not load. Reopen the tracker to try again.");
        }
    }

    protected override void OnDisappearing()
    {
        loadVersion++;
        base.OnDisappearing();
    }

    private async void NewClicked(object? sender, EventArgs e) => await OpenEditorAsync(null);

    private async void ScanClicked(object? sender, EventArgs e)
    {
        if (busy || !await PremiumAccess.RequireAsync(this, PremiumFeature.MedicationScanner)) return;
        busy = true;
        Status.IsVisible = false;
        try { await Navigation.PushAsync(new MedicationScanPage(diary)); }
        finally { busy = false; }
    }

    private async void EditClicked(object? sender, EventArgs e)
    {
        if (sender is Button { CommandParameter: SavedMedication item })
            await OpenEditorAsync(item);
    }

    private async Task OpenEditorAsync(SavedMedication? item)
    {
        if (busy)
            return;
        busy = true;
        try { await Navigation.PushAsync(new MedicationEditorPage(diary, item)); }
        finally { busy = false; }
    }

    private async void LogClicked(object? sender, EventArgs e)
    {
        if (sender is Button { CommandParameter: SavedMedication item })
            await LogAsync(item);
    }

    private void MedicationDragStarting(object? sender, DragStartingEventArgs e)
    {
        if (busy || sender is not Element { Parent.BindingContext: SavedMedication item })
        {
            e.Cancel = true;
            return;
        }
        e.Data.Text = "Medication or supplement";
        e.Data.Properties[DragKey] = item.Id;
    }

    private void DiaryDragOver(object? sender, DragEventArgs e)
    {
        bool accepted = !busy && e.Data.Properties.ContainsKey(DragKey);
        e.AcceptedOperation = accepted ? DataPackageOperation.Copy : DataPackageOperation.None;
        DropTarget.SetDynamicResource(Border.StrokeProperty, accepted ? "AccentStroke" : "CardStroke");
    }

    private void DiaryDragLeave(object? sender, DragEventArgs e) => DropTarget.SetDynamicResource(Border.StrokeProperty, "CardStroke");

    private async void DiaryDrop(object? sender, DropEventArgs e)
    {
        DropTarget.SetDynamicResource(Border.StrokeProperty, "CardStroke");
        if (e.Data.Properties.TryGetValue(DragKey, out var value) && value is Guid id
            && items.FirstOrDefault(item => item.Id == id) is { } selected)
            await LogAsync(selected);
    }

    private async Task LogAsync(SavedMedication item)
    {
        if (busy || !ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this))
            return;
        if (!await PremiumAccess.RequireAsync(this, PremiumFeature.Diary)) return;
        busy = true;
        SavedItems.IsEnabled = NewItem.IsEnabled = ScanItem.IsEnabled = false;
        var id = Guid.NewGuid();
        var now = DateTime.Now;
        TimeOnly? time = day == DateOnly.FromDateTime(now) ? TimeOnly.FromDateTime(now) : null;
        try
        {
            await Task.Run(() => diary.LogMedication(day, item.Id, id, time));
            string notice = $"Logged {item.Name} in the diary.";
            ShowStatus(notice);
            SemanticScreenReader.Default.Announce(notice);
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException or InvalidOperationException)
        {
            ShowStatus(error is InvalidOperationException ? error.Message : "The item could not be logged. Try again.");
        }
        finally
        {
            busy = false;
            SavedItems.IsEnabled = NewItem.IsEnabled = ScanItem.IsEnabled = true;
        }
    }

    private void ShowStatus(string message)
    {
        Status.Text = message;
        Status.IsVisible = true;
    }
}
