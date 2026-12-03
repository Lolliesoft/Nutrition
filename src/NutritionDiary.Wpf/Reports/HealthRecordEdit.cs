using System.Globalization;
using System.IO;
using System.Windows;
using Microsoft.Data.Sqlite;

namespace NutritionDiary.Wpf;

internal static class HealthRecordEdit
{
    internal static long? Lab(Window owner, Store store, LabResult original, bool canChangeDate)
    {
        (string Key, string Label, string Value)[] fields =
        [
            ("test", "Test name", original.Test),
            ("result", "Result as reported", original.Result),
            ("unit", "Unit (optional)", original.Unit),
            ("range", "Lab reference range (optional)", original.ReferenceRange),
            ("source", "Lab or source (optional)", original.Source)
        ];
        if (canChangeDate) fields = [DateField(original.Date), .. fields];
        return Prompt(owner, canChangeDate ? "Lab result" : $"Lab result — {original.Date:d}", fields, dialog =>
        {
            string result = dialog.Get("result");
            var draft = original with
            {
                Date = canChangeDate ? Date(dialog.Get("date")) : original.Date,
                Test = dialog.Get("test"), Result = result, Unit = dialog.Get("unit"), ReferenceRange = dialog.Get("range"),
                Source = dialog.Get("source"), DecimalSeparator = result == original.Result ? original.DecimalSeparator : "",
                ReportedCritical = dialog.OptionChecked
            };
            return store.SaveLabResult(draft, original.Id == 0 ? null : original);
        }, ("Marked critical by the lab", original.ReportedCritical));
    }

    internal static (string Key, string Label, string Value) DateField(DateOnly date) =>
        ("date", "Date (YYYY-MM-DD)", ReportRange.Key(date));

    internal static DateOnly Date(string input) =>
        DateOnly.TryParseExact(input, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            ? date : throw new ArgumentException("Enter a valid date in YYYY-MM-DD format.");

    internal static long? PromptDated(Window owner, string title, DateOnly date, string label, string value,
        Func<DateOnly, string, long> save) => Prompt(owner, title,
        [DateField(date), ("detail", label, value)],
        dialog => save(Date(dialog.Get("date")), dialog.Get("detail")));

    private static long? Prompt(Window owner, string title, (string Key, string Label, string Value)[] fields,
        Func<InputDialog, long> save, (string Label, bool IsChecked)? option = null)
    {
        while (true)
        {
            var dialog = new InputDialog(owner, title, fields, option);
            if (dialog.ShowDialog() != true) return null;
            try { return save(dialog); }
            catch (ArgumentException ex)
            {
                fields = fields.Select(field => (field.Key, field.Label, dialog.Get(field.Key))).ToArray();
                if (option is { } choice) option = (choice.Label, dialog.OptionChecked);
                MessageBox.Show(owner, ex.Message, title, MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex) when (IsRecordError(ex))
            {
                MessageBox.Show(owner, ex.Message, title, MessageBoxButton.OK, MessageBoxImage.Warning);
                return null;
            }
        }
    }

    internal static bool IsRecordError(Exception ex) =>
        ex is SqliteException or IOException or UnauthorizedAccessException or InvalidOperationException;

    internal static bool ConfirmRemoval(Window owner, string description) =>
        MessageBox.Show(owner, $"Remove {description}?", "Health records", MessageBoxButton.YesNo,
            MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;
}
