using System.Windows;

namespace NutritionDiary.Wpf;

public partial class MainWindow
{
    private void DiaryNotes_Click(object sender, RoutedEventArgs e) => Run(() =>
    {
        if (!ready)
            return;
        var day = DateOnly.FromDateTime(Day.SelectedDate ?? DateTime.Today);
        string key = ReportRange.Key(day);
        string? current = S.ReadDiaryNote(key);
        var editor = new DiaryNoteWindow(this, day, current);
        if (editor.ShowDialog() != true)
            return;

        S.SaveDiaryNote(key, current, editor.Note);
        Status.Text = editor.Note.Length == 0 ? "Diary note cleared." : "Diary note saved.";
    });
}
