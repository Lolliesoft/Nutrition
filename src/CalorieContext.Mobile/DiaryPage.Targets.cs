using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

public partial class DiaryPage
{
    private TargetNotice? targetUpdate;

    private void ShowTargetNotice(TargetNotice? notice)
    {
        targetUpdate = notice;
        TargetNoticePanel.IsVisible = notice is not null;
        if (notice is null) return;
        var source = notice.Reason == TargetChange.AutomaticWeight ? "Latest weight check-in" : "Profile change";
        bool scheduled = notice.Day > diary.PlanDay();
        TargetNoticeTitle.Text = scheduled ? "Daily targets scheduled" : "Daily targets updated";
        TargetNoticeContext.Text = scheduled ? $"{source} · Starts {notice.Day:MMM d}" : $"{source} · {notice.Day:MMM d}";
        TargetNoticeEnergy.Text = $"{notice.Before.Calories:#,##0.##} → {notice.After.Calories:#,##0.##} kcal";
    }

    private async void ViewTargetChangesClicked(object? sender, EventArgs e)
    {
        if (opening || targetUpdate is not { } notice) return;
        opening = true;
        try
        {
            var before = notice.Before;
            var after = notice.After;
            string change = $"{notice.Reason.Label()}\nEffective {notice.Day:D}\n\n" +
                $"Calories   {TargetNoticeEnergy.Text}\n" +
                $"Protein   {Grams(before.Protein)} → {Grams(after.Protein)}\n" +
                $"Carbs   {Grams(before.Carbs)} → {Grams(after.Carbs)}\n" +
                $"Fat   {Grams(before.Fat)} → {Grams(after.Fat)}";
            if (notice.Split is { } split) change += $"\n\n{split.Summary}";
            if (notice.Day > diary.PlanDay()) change += "\n\nToday’s targets stay the same.";
            await DisplayAlertAsync("Daily target changes", change +
                "\n\nManage updates in Profile → Daily targets → Edit.", "Close");
        }
        finally { opening = false; }

        static string Grams(double? value) => value.HasValue ? DiaryTargets.Format(value.Value, "g") : "Unset";
    }

    private async void UndoTargetUpdateClicked(object? sender, EventArgs e) => await ResolveUpdateAsync(undo: true);

    private async void DismissTargetUpdateClicked(object? sender, EventArgs e) => await ResolveUpdateAsync(undo: false);

    private async Task ResolveUpdateAsync(bool undo)
    {
        if (opening || targetUpdate is not { } notice) return;
        opening = true;
        try
        {
            var when = notice.Day > diary.PlanDay() ? $"from {notice.Day:MMM d}" : "starting today";
            if (undo && !await DisplayAlertAsync("Undo daily target update?",
                $"Restore {notice.Before.Calories:#,##0.##} kcal and the previous macros {when}? " +
                "Your check-ins, profile and update setting will stay as they are.", "Undo", "Cancel")) return;
            bool resolved = await Task.Run(() => diary.ResolveTargetNotice(notice.Id, undo));
            await RefreshSelectedDayAsync();
            if (!resolved) await DisplayAlertAsync("Targets changed", "This update is no longer available.", "OK");
        }
        catch (Exception error) when (error is SqliteException or InvalidOperationException or InvalidDataException)
        {
            await DisplayAlertAsync("Couldn’t update targets", "Check your current daily targets and try again.", "OK");
        }
        finally { opening = false; }
    }
}
