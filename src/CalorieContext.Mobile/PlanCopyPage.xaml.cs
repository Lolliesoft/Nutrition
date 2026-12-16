using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

public partial class PlanCopyPage : ContentPage
{
    private readonly DiaryStore diary;
    private readonly ReusablePlan source;
    private readonly Action<DateOnly> applied;
    private DateOnly destination;
    private PlanCopyPreview? preview;
    private int version;
    private int changeCount;
    private bool busy;

    internal PlanCopyPage(DiaryStore diary, ReusablePlan source, DateOnly destination, Action<DateOnly> applied)
    {
        this.diary = diary;
        this.source = source;
        this.destination = destination;
        this.applied = applied;
        InitializeComponent();
        Heading.Text = source.IsWeek ? "Destination week" : "Destination day";
        SemanticProperties.SetDescription(Earlier, source.IsWeek ? "Previous week" : "Previous day");
        SemanticProperties.SetDescription(Later, source.IsWeek ? "Next week" : "Next day");
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await RefreshAsync();
    }

    protected override void OnDisappearing()
    {
        version++;
        base.OnDisappearing();
    }

    private async Task RefreshAsync()
    {
        int request = ++version;
        bool update = UpdateList.IsChecked;
        var date = destination;
        string range = source.IsWeek ? MealPlanWeek.Containing(date).DateRange : date.ToString("ddd, MMM d, yyyy");
        Destination.Text = $"{range}  ▾";
        Earlier.IsEnabled = date.DayNumber >= Step;
        Later.IsEnabled = date.DayNumber <= DateOnly.MaxValue.DayNumber - Step;
        SemanticProperties.SetDescription(Destination, $"Choose destination, {range}");
        preview = null;
        Apply.IsEnabled = false;
        Summary.Text = "Checking portions…";
        ChangesButton.IsVisible = ListChanges.IsVisible = false;
        ListSummary.Text = "Optional · Refresh from the full week’s drafts and keep manual items.";
        BindableLayout.SetItemsSource(Days, null);
        try
        {
            var result = await Task.Run(() => diary.PreviewPlanCopy(source, date, update));
            if (version != request)
                return;

            preview = result;
            if (result.Shopping is { } list && result.Count > 0)
            {
                int toBuy = list.After.Count(item => !item.IsDone);
                ListSummary.Text = $"{result.Week.DateRange} · {toBuy} to buy. Manual items stay on the list.";
                var changes = list.Changes().ToArray();
                changeCount = changes.Length;
                ChangesButton.IsVisible = changeCount > 0;
                ChangesButton.Text = $"Show shopping changes ({changeCount})";
                ListChanges.Text = string.Join("\n", changes);
            }
            BindableLayout.SetItemsSource(Days, result.Days);
            Summary.Text = result.Count > 0
                ? $"{result.Count} to add · {result.Skipped} already there. Your diary stays unchanged."
                : "All selected portions are already here. Choose a different date.";
            Apply.IsEnabled = result.Count > 0;
        }
        catch (InvalidOperationException error)
        {
            if (request == version)
                Summary.Text = error.Message;
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            if (request == version)
                Summary.Text = "Preview unavailable. Choose the destination again to retry.";
        }
    }

    private int Step => source.IsWeek ? 7 : 1;

    private async void StepClicked(object? sender, EventArgs e)
    {
        if (busy || sender is not Button { IsEnabled: true }) return;
        destination = destination.AddDays(sender == Earlier ? -Step : Step);
        await RefreshAsync();
    }

    private async void DateClicked(object? sender, EventArgs e)
    {
        if (busy)
            return;
        busy = true;
        try
        {
            await Navigation.PushAsync(new DiaryCalendarPage(diary, destination, date => destination = date, CalendarMode.Plan));
        }
        finally
        {
            busy = false;
        }
    }

    private void ChangesClicked(object? sender, EventArgs e)
    {
        ListChanges.IsVisible = !ListChanges.IsVisible;
        ChangesButton.Text = ListChanges.IsVisible ? "Hide shopping changes" : $"Show shopping changes ({changeCount})";
    }

    private void ShoppingTapped(object? sender, TappedEventArgs e) => UpdateList.IsChecked = !UpdateList.IsChecked;
    private async void ShoppingChanged(object? sender, CheckedChangedEventArgs e) => await RefreshAsync();

    protected override bool OnBackButtonPressed() => busy || base.OnBackButtonPressed();

    private async void ApplyClicked(object? sender, EventArgs e)
    {
        if (busy || preview is not { Count: > 0 } reviewed)
            return;
        busy = true;
        Content.IsEnabled = false;
        try
        {
            string message = reviewed.Shopping is null ? "Your shopping list will stay unchanged."
                : $"The shopping list for {reviewed.Week.DateRange} will refresh from all drafts.";
            if (!await DisplayAlertAsync("Add to drafts?",
                $"{reviewed.Range}\n{reviewed.Count} to add · {reviewed.Skipped} skipped\n\n{message}\nNo foods will be logged.",
                "Add", "Cancel"))
                return;
            if (!await Task.Run(() => diary.TryApplyPlanCopy(reviewed)))
            {
                await DisplayAlertAsync("Plan changed", "Nothing was added. Review the updated preview before trying again.", "OK");
                await RefreshAsync();
                return;
            }
            applied(reviewed.Days.First(day => day.Added.Length > 0).Day);
            var stack = Navigation.NavigationStack;
            if (stack.LastOrDefault() != this)
                return;
            if (stack.Count >= 2 && stack[^2] is ReusePlanPage picker)
                Navigation.RemovePage(picker);
            await Navigation.PopAsync();
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            await DisplayAlertAsync("Could not copy", "No changes were saved. Check your storage and try again.", "OK");
            await RefreshAsync();
        }
        finally
        {
            Content.IsEnabled = true;
            busy = false;
        }
    }
}
