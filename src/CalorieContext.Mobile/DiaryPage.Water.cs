using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

public partial class DiaryPage
{
    private DashboardWaterChange? waterUndo;
    private IDispatcherTimer? undoTimer;

    private async void WaterStepClicked(object? sender, bool add) => await ChangeWaterAsync(add);
    private async void UndoWaterClicked(object? sender, EventArgs args) => await ChangeWaterAsync(null);
    private void DismissWaterClicked(object? sender, EventArgs args) => ClearWaterUndo();

    private async Task ChangeWaterAsync(bool? add)
    {
        if (opening || displayedDay != day || Progress.Water is not { } water) return;
        var selected = day;
        var previous = waterUndo;
        if (add is null && previous?.Day != selected) return;
        opening = true;
        try
        {
            var now = TimeOnly.FromDateTime(DateTime.Now);
            DashboardWaterChange? change = null;
            bool saved;
            if (add.HasValue)
            {
                change = await Task.Run(() => diary.StepWater(selected, add.Value, now, water));
                saved = change is not null;
            }
            else saved = await Task.Run(() => diary.UndoWaterStep(previous!));

            if (day != selected || Navigation.NavigationStack.LastOrDefault() != this) return;
            ClearWaterUndo();
            if (!saved)
            {
                await RefreshSelectedDayAsync();
                await DisplayAlertAsync("Water log changed", "Review the updated amount and try again.", "OK");
                return;
            }
            Progress.UpdateWater(change?.After ?? previous!.Before);
            if (change is null) return;
            waterUndo = change;
            WaterChangeText.Text = change.Message;
            DateBar.IsVisible = false;
            WaterUndoPanel.IsVisible = true;
            undoTimer ??= Dispatcher.CreateTimer();
            undoTimer.Interval = TimeSpan.FromSeconds(7);
            undoTimer.IsRepeating = false;
            undoTimer.Tick += DismissWaterClicked;
            undoTimer.Start();
            SemanticScreenReader.Default.Announce(change.Message + ". Undo available.");
        }
        catch (Exception ex) when (ex is SqliteException or InvalidDataException or InvalidOperationException)
        {
            ClearWaterUndo();
            await RefreshSelectedDayAsync();
            await DisplayAlertAsync("Water", "Could not update the water log. Review the amount and try again.", "OK");
        }
        finally { opening = false; }
    }

    private void ClearWaterUndo()
    {
        if (undoTimer is not null)
        {
            undoTimer.Stop();
            undoTimer.Tick -= DismissWaterClicked;
        }
        waterUndo = null;
        WaterUndoPanel.IsVisible = false;
        DateBar.IsVisible = true;
    }
}
