using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

public partial class SwapNotice : ContentView
{
    private FoodSwapUndo? undo;
    private MealSwapUndo? mealUndo;
    private DiaryStore? diary;
    private ScanMeal? builder;
    private Func<Task>? refresh;

    public SwapNotice() => InitializeComponent();

    internal void Show(DiaryStore store, Func<FoodSwapUndo, bool> visible, Func<Task> reload, ScanMeal? meal = null)
    {
        diary = store;
        builder = meal;
        refresh = reload;
        mealUndo = null;
        undo = store.LastSwap is { } current && visible(current) ? current : null;
        Message.Text = undo != null ? $"Swapped in {undo.After.Name}" : "";
        IsVisible = undo != null;
    }

    internal void ShowPlan(DiaryStore store, IEnumerable<DiaryEntry> drafts, Func<Task> reload)
    {
        Show(store, current => current.Matches(EntryDestination.Draft, drafts), reload);
        if (store.LastMealSwap is not { } action || !action.Matches(drafts)) return;
        mealUndo = action;
        Message.Text = action.IncludesPortions
            ? action.Meals.Length == 1 ? $"Updated {action.Name}" : $"Updated {action.Meals.Length} meals · {action.Name}"
            : action.Meals.Length == 1 ? $"Swapped in {action.Name}" : $"Swapped {action.Meals.Length} meals · {action.Name}";
        IsVisible = true;
    }

    private void DismissClicked(object? sender, EventArgs e)
    {
        if (undo != null) diary?.DismissSwap(undo);
        if (mealUndo != null) diary?.DismissMealSwap(mealUndo);
        IsVisible = false;
    }

    private async void UndoClicked(object? sender, EventArgs e)
    {
        if (diary == null || refresh == null || !IsEnabled) return;
        IsEnabled = false;
        try
        {
            if (mealUndo is { } plan)
            {
                if (!await Task.Run(() => diary.TryUndoMealSwap(plan)))
                {
                    diary.DismissMealSwap(plan);
                    if (Navigation.NavigationStack.LastOrDefault() is Page planner)
                        await planner.DisplayAlertAsync("Plan changed", "A meal or shopping list changed. Nothing was undone.", "OK");
                }
                await refresh();
                return;
            }
            if (undo is not { } current) return;
            // Keep the in-memory list on its owning thread, just like Edit portion.
            bool ok = builder == null ? await Task.Run(() => diary.TryUndoSwap(current)) : diary.TryUndoSwap(current, builder);
            if (!ok)
            {
                diary.DismissSwap(current);
                if (Navigation.NavigationStack.LastOrDefault() is Page page)
                    await page.DisplayAlertAsync("Food changed", "This swap can no longer be undone.", "OK");
            }
            await refresh();
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            Message.Text = "Couldn’t undo. Try again.";
        }
        finally { IsEnabled = true; }
    }
}
