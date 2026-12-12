using System.Globalization;
using CalorieContext.Core;
using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

public partial class WaterPage : ContentPage
{
    private readonly DiaryStore diary;
    private readonly DateOnly day;
    private WaterDay? snapshot;
    private int loadVersion;
    private bool editing;

    internal WaterPage(DiaryStore diary, DateOnly day)
    {
        this.diary = diary;
        this.day = day;
        InitializeComponent();
        WaterDate.Text = day.ToString("D");
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await RefreshAsync();
    }

    protected override void OnDisappearing()
    {
        loadVersion++;
        base.OnDisappearing();
    }

    private async Task RefreshAsync(string? status = null)
    {
        int request = ++loadVersion;
        try
        {
            var water = await Task.Run(() => diary.ReadWaterDay(day));
            if (request != loadVersion)
                return;
            snapshot = water;
            Total.Text = WaterEntry.Format(water.Millilitres);
            Goal.Text = water.Goal is int goal ? $"Daily goal {WaterEntry.Format(goal)}" : "No daily goal set";
            GoalButton.Text = water.Goal.HasValue ? "Edit goal" : "Set goal";
            GoalProgress.IsVisible = water.Goal.HasValue;
            GoalProgress.Progress = water.Goal is int target ? Math.Min(1, (double)water.Millilitres / target) : 0;
            if (water.Goal is int amount)
                SemanticProperties.SetDescription(GoalProgress, $"{Total.Text} of {WaterEntry.Format(amount)}");
            BindableLayout.SetItemsSource(Entries, water.Entries);
            EmptyEntries.IsVisible = water.Entries.Count == 0;
            ShowStatus(status);
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            if (request == loadVersion)
                ShowStatus("The water log could not load. Reopen Water to try again.");
        }
    }

    private async void PresetClicked(object? sender, EventArgs e)
    {
        if (sender is Button { CommandParameter: string text } && TryReadAmount(text, out int amount))
            await AddAsync(amount);
    }

    private async void CustomClicked(object? sender, EventArgs e)
    {
        if (editing)
            return;
        if (!TryReadAmount(CustomAmount.Text, out int amount))
        {
            ShowStatus(AmountHelp);
            return;
        }
        CustomAmount.Unfocus();
        await AddAsync(amount, clearCustom: true);
    }

    private Task AddAsync(int amount, bool clearCustom = false) => EditAsync(async () =>
    {
        var time = TimeOnly.FromDateTime(DateTime.Now);
        var entry = new WaterEntry(0, day, amount, time.Hour * 60 + time.Minute);
        await Task.Run(() => diary.SaveWater(entry));
        if (clearCustom)
            CustomAmount.Text = string.Empty;
        await RefreshAsync($"{entry.Amount} logged.");
    });

    private async void EditClicked(object? sender, EventArgs e)
    {
        if (sender is Button { CommandParameter: WaterEntry entry } && entry.Day == day)
        {
            await EditAsync(async () =>
            {
                string help = entry.IsDailyTotal ? "Enter the daily amount from Windows in mL." : AmountHelp;
                string? text = await PromptAmountAsync("Edit water entry", help, entry.Millilitres, entry.IsDailyTotal ? 12 : 4);
                if (text is null)
                    return;
                if (!long.TryParse(text, NumberStyles.Integer, CultureInfo.CurrentCulture, out long amount) ||
                    !(entry.IsDailyTotal ? WaterDiaryTransfer.IsValidTotal(amount) : WaterEntry.IsValidAmount(amount)))
                {
                    ShowStatus(help);
                    return;
                }
                await Task.Run(() => diary.SaveWater(entry with { Millilitres = amount }));
                await RefreshAsync("Water entry updated.");
            });
        }
    }

    private async void RemoveClicked(object? sender, EventArgs e)
    {
        if (sender is Button { CommandParameter: WaterEntry entry } && entry.Day == day)
        {
            await EditAsync(async () =>
            {
                if (!await DisplayAlertAsync("Remove water entry?", $"Remove {entry.Amount} from {day:D}?", "Remove", "Cancel"))
                    return;
                await Task.Run(() => diary.DeleteWater(entry));
                await RefreshAsync("Water entry removed.");
            });
        }
    }

    private async void GoalClicked(object? sender, EventArgs e)
    {
        await EditAsync(async () =>
        {
            string? text = await PromptAmountAsync("Daily water goal",
                "Enter your personal goal in mL. Leave it blank to remove the goal.", snapshot?.Goal);
            if (text is null)
                return;
            int? goal = null;
            if (!string.IsNullOrWhiteSpace(text))
            {
                if (!TryReadAmount(text, out int amount))
                {
                    ShowStatus(AmountHelp);
                    return;
                }
                goal = amount;
            }
            await Task.Run(() => diary.SaveWaterGoal(goal));
            await RefreshAsync(goal.HasValue ? "Daily water goal saved." : "Daily water goal cleared.");
        });
    }

    private Task<string> PromptAmountAsync(string title, string message, long? amount, int maxLength = 4) =>
        DisplayPromptAsync(title, message, "Save", "Cancel", "mL", maxLength: maxLength, keyboard: Keyboard.Numeric,
            initialValue: amount?.ToString(CultureInfo.CurrentCulture));

    private async Task EditAsync(Func<Task> edit)
    {
        if (editing)
            return;
        editing = true;
        try
        {
            await edit();
        }
        catch (InvalidOperationException error)
        {
            await RefreshAsync(error.Message);
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            ShowStatus("The water log could not be updated. Try again.");
        }
        finally
        {
            editing = false;
        }
    }

    private static string AmountHelp => $"Enter a whole amount from 1 to {WaterEntry.MaxMillilitres:N0} mL.";

    private static bool TryReadAmount(string? text, out int amount) =>
        int.TryParse(text, NumberStyles.Integer, CultureInfo.CurrentCulture, out amount) && WaterEntry.IsValidAmount(amount);

    private void ShowStatus(string? text)
    {
        Status.Text = text;
        Status.IsVisible = text is not null;
        if (text is not null)
            SemanticScreenReader.Default.Announce(text);
    }
}
