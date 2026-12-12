using System.Windows;
using CalorieContext.Core;

namespace NutritionDiary.Wpf;

internal partial class DiaryNoteWindow : Window
{
    internal DiaryNoteWindow(Window owner, DateOnly day, string? note)
    {
        InitializeComponent();
        Owner = owner;
        DateCaption.Text = day.ToString("D");
        NoteInput.MaxLength = DiaryNoteTransfer.MaxLength;
        NoteInput.Text = note ?? "";
        Loaded += (_, _) => NoteInput.Focus();
    }

    internal string Note { get; private set; } = "";

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        string note = DiaryNoteTransfer.Normalize(NoteInput.Text);
        if (note.Length > DiaryNoteTransfer.MaxLength)
        {
            Status.Text = $"Enter up to {DiaryNoteTransfer.MaxLength:N0} characters.";
            return;
        }
        Note = note;
        DialogResult = true;
    }
}
