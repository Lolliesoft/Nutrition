using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

public partial class DiaryPage
{
    private DashboardWaterChange? waterUndo;
    private IDispatcherTimer? undoTimer;

    private async void WaterAdjustmentClicked(object? sender, EventArgs args)
    {
        if (opening || summarySheet != null || Content is not Grid host || displayedDay != day ||
            Progress.Water is not { } snapshot || snapshot.Day != day ||
            !await PremiumAccess.RequireAsync(this, PremiumFeature.Diary)) return;
        ClearWaterUndo();
        var selected = day;
        var sheet = new WaterAdjustmentSheet(selected, snapshot, snapshot.QuickStep(true, WaterPage.QuickMl),
            CloseSummary, async (add, ml) =>
            {
                if (summarySheet is not WaterAdjustmentSheet || day != selected) return;
                CloseSummary();
                // Keep the amount and date the user previewed, even after a resume or widget update.
                await ChangeWaterAsync(add, ml, snapshot);
            },
            () => { CloseSummary(); WaterClicked(sender, args); },
            () => { CloseSummary(); WaterGoalClicked(sender, args); })
        {
            Margin = new Thickness(-12, -2, -12, 0)
        };
        AttachSheet(host, sheet, sheet.Heading);
    }

    private async void WaterGoalClicked(object? sender, EventArgs args)
    {
        if (opening || day != DailyNavigation.Today || displayedDay != day || Progress.Water is not { } water)
            return;
        opening = true;
        try
        {
            if (!await PremiumAccess.RequireAsync(this, PremiumFeature.Diary)) return;
            if (await WaterPage.EditGoalAsync(this, diary, day, water) && onScreen)
            {
                ClearWaterUndo();
                await RefreshSelectedDayAsync();
            }
        }
        catch (Exception ex) when (ex is SqliteException or InvalidDataException or InvalidOperationException)
        {
            if (onScreen) await DisplayAlertAsync("Daily water goal", "Couldn’t update the goal. Please try again.", "OK");
        }
        finally { opening = false; }
    }

    private async void WaterStepClicked(object? sender, bool add) => await ChangeWaterAsync(add);
    private async void UndoWaterClicked(object? sender, EventArgs args) => await ChangeWaterAsync(null);
    private void DismissWaterClicked(object? sender, EventArgs args) => ClearWaterUndo();

    private async Task ChangeWaterAsync(bool? add, int? amount = null, WaterDay? preview = null)
    {
        if (opening || displayedDay != day || (preview ?? Progress.Water) is not { } water || water.Day != day) return;
        var selected = day;
        var previous = waterUndo;
        if (add is null && previous?.Day != selected) return;
        opening = true;
        try
        {
            if (!await PremiumAccess.RequireAsync(this, PremiumFeature.Diary)) return;
            var now = TimeOnly.FromDateTime(DateTime.Now);
            DashboardWaterChange? change = null;
            bool saved;
            if (add.HasValue)
            {
                int ml = amount ?? water.QuickStep(add.Value, WaterPage.QuickMl);
                change = await Task.Run(() => diary.StepWater(selected, add.Value, now, water, ml));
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
            var updated = change?.After ?? previous!.Before;
            Progress.UpdateWater(updated);
            WaterTool.Show(updated);
            if (change is null) return;
            waterUndo = change;
            WaterChangeText.Text = change.Message;
            DateBar.IsVisible = false;
            WaterUndoPanel.IsVisible = true;
            undoTimer ??= Dispatcher.CreateTimer();
            undoTimer.Interval = WaterUndoTimeout();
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

    private static TimeSpan WaterUndoTimeout()
    {
        const int standard = 7000;
        var manager = Android.App.Application.Context.GetSystemService(Android.Content.Context.AccessibilityService)
            as Android.Views.Accessibility.AccessibilityManager;
        int timeout = manager?.IsTouchExplorationEnabled == true ? 15000 : standard;
        if (manager != null && OperatingSystem.IsAndroidVersionAtLeast(29))
            timeout = Math.Max(timeout, manager.GetRecommendedTimeoutMillis(standard,
                Android.Views.Accessibility.ContentMode.Controls | Android.Views.Accessibility.ContentMode.Text));
        return TimeSpan.FromMilliseconds(timeout);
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
