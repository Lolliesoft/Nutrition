using CalorieContext.Core;
using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

public partial class DiaryNotePage : ContentPage
{
    private readonly DiaryStore diary;
    private readonly DateOnly day;
    private readonly string original;
    private bool closing;

    internal DiaryNotePage(DiaryStore diary, DateOnly day, string? note)
    {
        this.diary = diary;
        this.day = day;
        original = DiaryNoteTransfer.Normalize(note);
        InitializeComponent();
        DateCaption.Text = day.ToString("D");
        NoteInput.MaxLength = DiaryStore.MaxNoteLength;
        NoteInput.Text = note;
        NoteInput.TextChanged += (_, _) => UpdateCount();
        UpdateCount();
    }

    private void UpdateCount()
    {
        int remaining = DiaryStore.MaxNoteLength - (NoteInput.Text?.Length ?? 0);
        Count.Text = remaining == 0 ? "Character limit reached" : $"{remaining:N0} characters left";
        if (remaining == 0) SemanticScreenReader.Default.Announce(Count.Text);
    }

    private bool Changed => DiaryNoteTransfer.Normalize(NoteInput.Text) != original;

    protected override bool OnBackButtonPressed()
    {
        if (closing) return true;
        if (!Changed) return base.OnBackButtonPressed();
        CancelClicked(this, EventArgs.Empty);
        return true;
    }

    private async void CancelClicked(object? sender, EventArgs e)
    {
        if (closing)
            return;
        closing = true;
        try
        {
            if (Changed && !await DisplayAlertAsync("Discard note changes?",
                "Your edits for this day haven’t been saved.", "Discard", "Keep editing")) return;
            await Navigation.PopModalAsync();
        }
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
            if (original.Length > 0 && DiaryNoteTransfer.Normalize(note).Length == 0 &&
                !await DisplayAlertAsync("Clear this note?", $"Remove the saved note for {day:D}?", "Clear", "Keep editing"))
                return;
            if (!PremiumAccess.Allows(PremiumFeature.Diary))
            {
                Status.Text = "Your diary is now read-only. Copy any unsaved text before closing this note.";
                Status.IsVisible = true;
                return;
            }
            NoteInput.IsReadOnly = true;
            await Task.Run(() => diary.SaveDiaryNote(day, note));
            NoteInput.Unfocus();
            await Navigation.PopModalAsync();
            SemanticScreenReader.Default.Announce(string.IsNullOrWhiteSpace(note) ? "Note cleared." : "Note saved.");
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            Status.Text = "The note could not be saved. Try again.";
            Status.IsVisible = true;
            SemanticScreenReader.Default.Announce(Status.Text);
        }
        finally
        {
            closing = false;
            NoteInput.IsReadOnly = false;
            CancelButton.IsEnabled = SaveButton.IsEnabled = true;
        }
    }
}
