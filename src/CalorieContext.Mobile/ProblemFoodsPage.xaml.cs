using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

public partial class ProblemFoodsPage : ContentPage
{
    private readonly DiaryStore diary;
    private bool updating;

    internal ProblemFoodsPage(DiaryStore diary)
    {
        this.diary = diary;
        InitializeComponent();
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        try { await RefreshAsync(); }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            Empty.Text = "The Problem Foods list could not load. Reopen it to try again.";
        }
    }

    private async Task RefreshAsync()
    {
        Foods.ItemsSource = await Task.Run(diary.ReadProblemFoods);
        Empty.Text = "Mark a food in its details to add it here.";
    }

    private async void RemoveClicked(object? sender, EventArgs e)
    {
        if (updating || sender is not Button { CommandParameter: ProblemFood item })
            return;
        updating = true;
        Status.IsVisible = false;
        try
        {
            await Task.Run(() => diary.SetProblemFood(item, marked: false));
            await RefreshAsync();
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException or ArgumentException)
        {
            Status.Text = "The food could not be removed. Reopen the list to refresh it.";
            Status.IsVisible = true;
        }
        finally { updating = false; }
    }
}
