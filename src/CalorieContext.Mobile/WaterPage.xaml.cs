using CalorieContext.Core;
using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

public partial class WaterPage : ContentPage
{
    private readonly DiaryStore diary;
    private readonly DateOnly day;
    private WaterDay? snapshot;
    private DashboardWaterChange? undo;
    private int loadVersion;
    private bool editing;
    private WaterUnit Unit => snapshot?.Unit ?? WaterUnit.Millilitres;
    // The dashboard shortcut is local to this phone, independent of widget amounts and dated goals.
    private const string StepKey = "dashboard.water.step.ml";
    internal static int? QuickMl
    {
        get
        {
            int ml = Preferences.Default.Get(StepKey, 0);
            return WaterEntry.IsValidAmount(ml) ? ml : null;
        }
    }

    internal WaterPage(DiaryStore diary, DateOnly day)
    {
        this.diary = diary;
        this.day = day;
        InitializeComponent();
        ProfileKeyboard.Attach(this, WaterScroll);
        WaterDate.Text = day.ToString("D");
        Units.ItemsSource = WaterMeasure.Names;
    }

    // Each row has two children. Measure the space inside the card so the amount,
    // time and controls can reflow independently when the window or text size changes.
    private void FitWaterRow(object? sender, EventArgs args)
    {
        if (sender is not Grid { Width: > 0 } row) return;
        double scale = Math.Max(1, Android.App.Application.Context.Resources?.Configuration?.FontScale ?? 1);
        double minimum = row == Presets ? 200 : row == Feedback ? 216 : 264;
        bool stack = row.Width < minimum * scale;
        var action = (View)row.Children[1];
        if (Grid.GetRow(action) == (stack ? 1 : 0)) return;

        Grid.SetColumnSpan((View)row.Children[0], stack ? 2 : 1);
        Grid.SetColumn(action, stack ? 0 : 1);
        Grid.SetRow(action, stack ? 1 : 0);
        Grid.SetColumnSpan(action, stack ? 2 : 1);
        row.RowSpacing = stack ? 4 : 0;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await RefreshAsync();
    }

    protected override void OnDisappearing()
    {
        loadVersion++;
        undo = null;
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
            ShowWater(water, status);
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            if (request == loadVersion)
            {
                snapshot = null;
                ShowStatus("The water log could not load. Reopen Water to try again.");
            }
        }
    }

    private void ShowWater(WaterDay water, string? status, DashboardWaterChange? added = null)
    {
        snapshot = water;
        Units.SelectedIndex = (int)Unit;
        Units.IsEnabled = !editing;
        SemanticProperties.SetDescription(Units, $"Water unit, {WaterMeasure.Names[(int)Unit]}");
        // Android uses the placeholder as the edit hint and reads the typed value itself.
        CustomAmount.Placeholder = $"Amount ({Unit.Symbol()})";
        int first = Unit.QuickAmount();
        int second = first == 237 ? 473 : 500;
        Small.Text = $"+ {Unit.Format(first)}";
        Small.CommandParameter = first;
        ShowStep(water);
        Large.Text = $"+ {Unit.Format(second)}";
        Large.CommandParameter = second;
        Total.Text = Unit.Format(water.Millilitres);
        Goal.Text = water.Goal is int goal ? $"Daily goal {Unit.Format(goal)}" : "No daily goal set";
        GoalButton.IsVisible = day == DateOnly.FromDateTime(DateTime.Today);
        GoalButton.Text = water.Goal.HasValue ? "Edit goal" : "Set goal";
        GoalProgress.IsVisible = water.Goal.HasValue;
        GoalProgress.Progress = water.Goal is int target ? Math.Min(1, (double)water.Millilitres / target) : 0;
        if (water.Goal is int amount)
            SemanticProperties.SetDescription(GoalProgress, $"{Total.Text} of {Unit.Format(amount)}");
        BindableLayout.SetItemsSource(Entries, water.Entries);
        EmptyEntries.IsVisible = water.Entries.Count == 0;
        ShowStatus(status, added);
    }

    private async void ChangeUnit(object? sender, EventArgs e)
    {
        if (snapshot is null || editing || Units.SelectedIndex < 0 || Units.SelectedIndex == (int)Unit) return;
        var next = (WaterUnit)Units.SelectedIndex;
        long pending = 0;
        if (!string.IsNullOrWhiteSpace(CustomAmount.Text) && !Unit.TryRead(CustomAmount.Text, WaterEntry.MaxMillilitres, out pending))
        {
            Units.SelectedIndex = (int)Unit;
            ShowStatus("Finish or clear the amount before switching units.");
            return;
        }
        await EditAsync(async () =>
        {
            await Task.Run(() => diary.SaveWaterUnit(next));
            if (pending > 0) CustomAmount.Text = next.Input(pending);
            await RefreshAsync();
        });
        Units.SelectedIndex = (int)Unit;
    }

    private async void PresetClicked(object? sender, EventArgs e)
    {
        if (sender is Button { CommandParameter: int amount })
            await AddAsync(amount);
    }

    private async void CustomClicked(object? sender, EventArgs e)
    {
        if (editing || snapshot is null)
            return;
        if (!TryReadAmount(CustomAmount.Text, out int amount))
        {
            CustomAmount.Unfocus();
            ShowStatus(AmountHelp);
            await WaterScroll.ScrollToAsync(Feedback, ScrollToPosition.MakeVisible, false);
            return;
        }
        CustomAmount.Unfocus();
        await AddAsync(amount, clearCustom: true);
    }

    private Task AddAsync(int amount, bool clearCustom = false) => EditAsync(async () =>
    {
        var before = snapshot!;
        int request = loadVersion;
        var time = TimeOnly.FromDateTime(DateTime.Now);
        var change = await Task.Run(() => diary.StepWater(day, true, time, before, amount));
        if (request != loadVersion) return;
        if (change is null)
        {
            await RefreshAsync("The water log changed. Check the amount and try again.");
            return;
        }
        if (clearCustom)
            CustomAmount.Text = string.Empty;
        ShowWater(change.After, change.Message + ".", change);
        await WaterScroll.ScrollToAsync(Feedback, ScrollToPosition.MakeVisible, false);
    });

    private async void UndoClicked(object? sender, EventArgs e)
    {
        if (undo is not { } change) return;
        await EditAsync(async () =>
        {
            int request = loadVersion;
            bool restored = await Task.Run(() => diary.UndoWaterStep(change));
            if (request != loadVersion) return;
            await RefreshAsync(restored ? "Water addition undone." : "The log changed. Nothing was undone.");
        });
    }

    private async void EditClicked(object? sender, EventArgs e)
    {
        if (sender is Button { CommandParameter: WaterEntry entry } && entry.Day == day)
        {
            await EditAsync(async () =>
            {
                string help = entry.IsDailyTotal ? $"Enter the daily amount from Windows in {Unit.Symbol()}." : AmountHelp;
                string? text = await PromptAmountAsync("Edit water entry", help, entry.Millilitres, entry.IsDailyTotal ? 17 : 10);
                if (text is null)
                    return;
                if (!Unit.TryRead(text, entry.IsDailyTotal ? WaterDiaryTransfer.MaxMillilitres : WaterEntry.MaxMillilitres, out long amount))
                {
                    ShowStatus(help);
                    return;
                }
                if (!await PremiumAccess.RequireAsync(this, PremiumFeature.Diary)) return;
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
                if (!await PremiumAccess.RequireAsync(this, PremiumFeature.Diary)) return;
                await Task.Run(() => diary.DeleteWater(entry));
                await RefreshAsync("Water entry removed.");
            });
        }
    }

    private void ShowStep(WaterDay water)
    {
        var configured = QuickMl;
        StepDescription.Text = Unit.Format(water.QuickStep(true, configured)) +
            (configured is null ? " per tap · Default" : " per tap");
    }

    private async void StepClicked(object? sender, EventArgs e) => await EditAsync(async () =>
    {
        var water = snapshot!;
        string? text = await PromptAmountAsync("Dashboard water amount",
            $"Enter the amount per tap in {Unit.Symbol()}. Leave it blank to use {Unit.Format(Unit.QuickAmount())}.",
            water.QuickStep(true, QuickMl));
        if (text is null) return;
        if (string.IsNullOrWhiteSpace(text)) Preferences.Default.Remove(StepKey);
        else if (TryReadAmount(text, out int ml)) Preferences.Default.Set(StepKey, ml);
        else { ShowStatus(AmountHelp); return; }
        ShowStep(water);
        ShowStatus("Dashboard amount saved.");
    });

    private async void GoalClicked(object? sender, EventArgs e) => await EditAsync(async () =>
    {
        if (await EditGoalAsync(this, diary, day, snapshot!)) await RefreshAsync("Daily water goal updated.");
    });

    internal static async Task<bool> EditGoalAsync(Page page, DiaryStore diary, DateOnly day, WaterDay water)
    {
        if (day != DailyNavigation.Today || water.Day != day) return false;
        var unit = water.Unit;
        var targets = await Task.Run(() => diary.ReadTargetMonth(day).Dates[day.Day - 1]);
        string message = targets.WaterSource == "Profile"
            ? $"Enter your goal in {unit.Symbol()} to see the drop fill. Leave blank to log without a goal."
            : $"Today uses a custom {targets.WaterSource.ToLowerInvariant()} goal of {unit.Format(targets.Effective.Water!.Value)}. " +
              $"Change it in Progress → Targets. This edits your profile default in {unit.Symbol()} only. Leave blank to clear it.";
        string? text = await page.DisplayPromptAsync(targets.WaterSource == "Profile" ? "Daily water goal" : "Profile water goal",
            message,
            "Save", "Cancel", unit.Symbol(), maxLength: 10, keyboard: Keyboard.Numeric,
            initialValue: targets.Profile.Water is int goal ? unit.Input(goal) : "");
        if (text is null) return false;
        int? next = null;
        if (!string.IsNullOrWhiteSpace(text))
        {
            if (!unit.TryRead(text, WaterEntry.MaxMillilitres, out long amount))
            {
                await page.DisplayAlertAsync("Daily water goal", InputHelp(unit), "OK");
                return false;
            }
            next = (int)amount;
        }
        if (day != DailyNavigation.Today || !await PremiumAccess.RequireAsync(page, PremiumFeature.Diary))
            return false;
        await Task.Run(() => diary.SaveWaterGoal(next));
        return true;
    }

    private Task<string> PromptAmountAsync(string title, string message, long? amount, int maxLength = 10) =>
        DisplayPromptAsync(title, message, "Save", "Cancel", Unit.Symbol(), maxLength: maxLength, keyboard: Keyboard.Numeric,
            initialValue: amount is long ml ? Unit.Input(ml) : "");

    private async Task EditAsync(Func<Task> edit)
    {
        if (editing || snapshot is null || !await PremiumAccess.RequireAsync(this, PremiumFeature.Diary))
            return;
        editing = true;
        Units.IsEnabled = false;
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
            Units.IsEnabled = snapshot is not null;
        }
    }

    private string AmountHelp => InputHelp(Unit);
    private static string InputHelp(WaterUnit unit) => unit == WaterUnit.Millilitres
        ? $"Enter a whole amount from 1 to {WaterEntry.MaxMillilitres:N0} mL."
        : $"Enter a positive amount in {unit.Symbol()} up to {unit.Input(WaterEntry.MaxMillilitres)}. Saved to the nearest mL.";

    private bool TryReadAmount(string? text, out int amount)
    {
        bool valid = Unit.TryRead(text, WaterEntry.MaxMillilitres, out var ml);
        amount = (int)ml;
        return valid;
    }

    private void ShowStatus(string? text, DashboardWaterChange? added = null)
    {
        undo = added;
        Feedback.IsVisible = text != null;
        UndoButton.IsVisible = added != null;
        if (added != null) SemanticProperties.SetDescription(UndoButton, $"Undo adding {Unit.Format(added.Delta)} of water");
        Status.Text = text;
        Status.IsVisible = text is not null;
        if (text is not null)
            SemanticScreenReader.Default.Announce(added != null ? text + " Undo available." : text);
    }
}
