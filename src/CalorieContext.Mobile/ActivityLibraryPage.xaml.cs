using System.Collections.ObjectModel;
using Android.Views;
using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

public partial class ActivityLibraryPage : ContentPage
{
    private readonly DiaryStore diary;
    private readonly DateOnly day;
    private readonly Task<ActivityLibrary> load;
    private readonly Action<string, ActivityPace?, double?> apply;
    private ActivityShelf shelf;
    private ActivityLibrary? library;
    private ObservableCollection<ActivityChoice> rows = [];
    private SoftInput? previousSoftInput;
    private bool working;
    private bool IsCurrent => ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this);

    internal ActivityLibraryPage(DiaryStore diary, DateOnly day, Task<ActivityLibrary> load, bool recent,
        Action<string, ActivityPace?, double?> apply)
    {
        this.diary = diary;
        this.day = day;
        this.load = load;
        this.apply = apply;
        shelf = recent ? ActivityShelf.Recent : ActivityShelf.All;
        InitializeComponent();
        Category.ItemsSource = new[] { "All categories" }.Concat(ActivityLibrary.Categories).ToArray();
        Category.SelectedIndex = 0;
        ShowShelf();
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (Platform.CurrentActivity?.Window is { Attributes: { } attributes } window)
        {
            previousSoftInput ??= attributes.SoftInputMode;
            window.SetSoftInputMode((attributes.SoftInputMode & ~SoftInput.MaskAdjust) | SoftInput.AdjustResize);
        }
        if (library != null || working) return;
        working = true;
        Count.Text = "Loading…";
        try
        {
            library = await load;
        }
        catch (Exception ex) when (ex is SqliteException or IOException or InvalidDataException)
        {
            library = new ActivityLibrary([], [], []);
            if (IsCurrent) await DisplayAlertAsync("History unavailable", "You can still browse all activities. Reopen this list to retry.", "OK");
        }
        finally { working = false; }
        if (IsCurrent) Refresh();
    }

    protected override void OnDisappearing()
    {
        if (previousSoftInput is { } mode) Platform.CurrentActivity?.Window?.SetSoftInputMode(mode);
        previousSoftInput = null;
        base.OnDisappearing();
    }

    private void ChangeShelf(object? sender, EventArgs args)
    {
        shelf = sender == RecentsTab ? ActivityShelf.Recent : sender == FavoritesTab ? ActivityShelf.Favorites : ActivityShelf.All;
        ShowShelf();
    }

    private void ShowShelf()
    {
        var active = shelf switch { ActivityShelf.Recent => RecentsTab, ActivityShelf.Favorites => FavoritesTab, _ => AllTab };
        foreach (var tab in new[] { AllTab, RecentsTab, FavoritesTab })
        {
            tab.SetDynamicResource(BackgroundColorProperty, tab == active ? "Accent" : "AccentSurface");
            tab.SetDynamicResource(Button.TextColorProperty, tab == active ? "AccentText" : "InactiveTabText");
            SemanticProperties.SetDescription(tab, tab.Text + (tab == active ? ", selected" : ""));
        }
        Category.IsVisible = shelf == ActivityShelf.All;
        Refresh();
    }

    private void FilterChanged(object? sender, EventArgs args) => Refresh();

    private void Refresh()
    {
        if (library == null) return;
        var category = Category.SelectedIndex > 0 ? Category.SelectedItem as string : null;
        rows = new(library.Search(shelf, Query.Text, category));
        Results.ItemsSource = rows;
        if (rows.Count > 0) Results.ScrollTo(0, animate: false);
        ShowCount();
    }

    private void ShowCount()
    {
        Count.Text = rows.Count == 1 ? "1 activity" : $"{rows.Count} activities";
        Empty.IsVisible = rows.Count == 0;
        Empty.Text = !string.IsNullOrWhiteSpace(Query.Text) || (Category.IsVisible && Category.SelectedIndex > 0)
            ? "No matches here. Try a different search or enter your own activity."
            : shelf == ActivityShelf.Favorites ? "Tap the star beside an activity in All or Recent to save it here."
            : $"Activities you log on or before {day:MMM d} will appear here.";
    }

    private async void ToggleFavorite(object? sender, EventArgs args)
    {
        if (working || !IsCurrent || library == null || sender is not Button { CommandParameter: ActivityChoice row }) return;
        if (!await PremiumAccess.RequireAsync(this, PremiumFeature.Activity)) return;
        working = true;
        try
        {
            await Task.Run(() => diary.SetActivityFavorite(row.Name, !row.Favorite, row.Pace == null));
            library.SetFavorite(row.Name, !row.Favorite, row.Pace == null);
            if (!IsCurrent) return;
            var index = rows.IndexOf(row);
            if (index < 0) Refresh();
            else
            {
                if (shelf == ActivityShelf.Favorites) rows.RemoveAt(index);
                else rows[index] = row with { Favorite = !row.Favorite };
                ShowCount();
            }
        }
        catch (Exception ex) when (ex is SqliteException or IOException or InvalidDataException or ArgumentException)
        {
            if (IsCurrent) await DisplayAlertAsync("Favorites", "Couldn’t update this favorite. Try again.", "OK");
        }
        finally { working = false; }
    }

    private async void SelectActivity(object? sender, EventArgs args)
    {
        if (sender is Button { CommandParameter: ActivityChoice row }) await ChooseAsync(row.Name, row.Pace, row.Minutes);
    }

    private async void EnterManually(object? sender, EventArgs args)
    {
        var name = Query.Text?.Trim() ?? "";
        await ChooseAsync(name.Length <= ActivityCheckIn.MaxNameLength ? name : "", null);
    }

    private async Task ChooseAsync(string name, ActivityPace? pace, double? minutes = null)
    {
        if (working || !IsCurrent) return;
        working = true;
        try
        {
            Query.Unfocus();
            apply(name, pace, minutes);
            await Navigation.PopAsync();
        }
        finally { working = false; }
    }
}
