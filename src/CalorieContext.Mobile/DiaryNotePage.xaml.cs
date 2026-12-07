using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

public partial class DiaryNotePage : ContentPage
{
    private readonly DiaryStore diary;
    private readonly DateOnly day;
    private bool closing;

    internal DiaryNotePage(DiaryStore diary, DateOnly day, string? note)
    {
        this.diary = diary;
        this.day = day;
        InitializeComponent();
        DateCaption.Text = day.ToString("D");
        NoteInput.MaxLength = DiaryStore.MaxNoteLength;
        NoteInput.Text = note;
    }

    protected override bool OnBackButtonPressed() => closing || base.OnBackButtonPressed();

    private async void CancelClicked(object? sender, EventArgs e)
    {
        if (closing)
            return;
        closing = true;
        try { await Navigation.PopModalAsync(); }
        finally { closing = false; }
    }

    private async void SaveClicked(object? sender, EventArgs e)
    {
        if (closing)
            return;
        closing = true;
        CancelButton.IsEnabled = SaveButton.IsEnabled = false;
        var note = NoteInput.Text;
        try
        {
            await Task.Run(() => diary.SaveDiaryNote(day, note));
            NoteInput.Unfocus();
            await Navigation.PopModalAsync();
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            Status.Text = "The note could not be saved. Try again.";
            Status.IsVisible = true;
        }
        finally
        {
            closing = false;
            CancelButton.IsEnabled = SaveButton.IsEnabled = true;
        }
    }
}
