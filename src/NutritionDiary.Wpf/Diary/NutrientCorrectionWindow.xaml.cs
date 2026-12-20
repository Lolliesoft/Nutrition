using System.IO;
using System.Windows;
using System.Windows.Controls;
using CalorieContext.Core;
using Microsoft.Data.Sqlite;
using static CalorieContext.Core.DiaryCorrections;

namespace NutritionDiary.Wpf;

internal partial class NutrientCorrectionWindow : Window
{
    private readonly DiaryCorrections storage;
    private readonly Row row;
    private Preview? review;
    private Undo? undo;

    internal NutrientCorrectionWindow(Window? owner, SqliteConnection database, long id, string? nutrient = null)
    {
        storage = new(database, false);
        row = storage.Read(id);
        InitializeComponent();
        if (owner != null) Owner = owner;
        Heading.Text = row.Name;
        Portion.Text = row.Caption;
        if (row.Cells["serving"] is string unit && (unit == "g" || unit == "mL" || unit == "oz"))
            Portion.Text = $"{row.Day} · {row.Meal} · {row.Cells["quantity"]} {unit}";
        Marker.Text = row.Marker;
        Earlier.Visibility = row.Portion == "Logged portion" ? Visibility.Collapsed : Visibility.Visible;
        Field.ItemsSource = NutritionField.Food;
        Field.SelectedItem = NutritionField.Food.FirstOrDefault(f => f.Name == nutrient)
            ?? NutritionField.Food.FirstOrDefault(f => Current(row, f) == null) ?? NutritionField.Food[0];
    }

    private void SelectField(object sender, SelectionChangedEventArgs e)
    {
        if (Field.SelectedItem is not NutritionField field) return;
        RecordedValue.Text = "Recorded · " + Recorded(row, field);
        Prompt.Text = $"Amount for this portion ({field.Unit})";
        Amount.Clear();
        Message.Text = "";
    }

    private void Run(Action action)
    {
        Message.Text = "";
        try { action(); }
        catch (Exception error) when (error is SqliteException or InvalidOperationException or ArgumentException
            or IOException or InvalidDataException or System.Text.Json.JsonException)
        {
            Message.Text = error is InvalidOperationException or ArgumentException ? error.Message :
                "Couldn’t read or update this portion. Reopen it and try again.";
        }
    }

    private void SaveClicked(object sender, RoutedEventArgs e) => Run(() =>
    {
        if (undo != null) { DialogResult = true; return; }
        if (review == null)
        {
            if (Field.SelectedItem is not NutritionField field || !TryAmount(Amount.Text, out double amount))
                throw new ArgumentException("Select a nutrient and enter an amount from 0 to 999999999.");
            review = storage.Review(row, field, amount, Earlier.IsChecked == true);
            EditPanel.Visibility = Visibility.Collapsed;
            Back.Visibility = ReviewPanel.Visibility = Visibility.Visible;
            Back.Content = "Edit";
            RememberHint.Text = ReportStorage.RememberHelp;
            Remember.Visibility = Template(review) == null ? Visibility.Collapsed : Visibility.Visible;
            Remember.IsChecked = false;
            Save.Content = "Save correction";
            Summary.Text = $"{field.Name} · {Recorded(row, field)} → {amount:G} {field.Unit}";
            Hint.Text = Earlier.IsChecked != true ? "Only this diary entry will change." :
                review.Candidates.Length == 0 ? "No earlier matches with a missing value." :
                "Also update these earlier portions? Only checked entries will be included." +
                (review.Limited ? " Showing the latest 100 matches." : "");
            Choices.Children.Clear();
            foreach (var candidate in review.Candidates)
                Choices.Children.Add(new CheckBox { Content = candidate.Caption, Tag = candidate.Id, Margin = new Thickness(0, 4, 0, 4) });
        }
        else
        {
            var ids = Choices.Children.OfType<CheckBox>().Where(x => x.IsChecked == true).Select(x => (long)x.Tag).ToArray();
            undo = storage.Apply(review, ids, Remember.IsChecked == true);
            Remember.Visibility = Visibility.Collapsed;
            Choices.Children.Clear();
            Marker.Text = undo.Edits[0].After.Marker;
            Back.Content = "Undo correction";
            CloseChoice.Visibility = Visibility.Collapsed;
            Save.Content = "Done";
            Hint.Text = (ids.Length == 0 ? "1 entry updated." : $"{ids.Length + 1} entries updated.") +
                " You can undo this change until you close this window.";
        }
        Scroll.ScrollToTop();
    });

    private void BackClicked(object sender, RoutedEventArgs e) => Run(() =>
    {
        if (undo != null)
        {
            storage.Revert(undo);
            undo = null;
            Marker.Text = row.Marker;
            Message.Text = "Correction undone.";
        }
        review = null;
        Save.Content = "Review correction";
        Back.Visibility = ReviewPanel.Visibility = Visibility.Collapsed;
        CloseChoice.Visibility = EditPanel.Visibility = Visibility.Visible;
        Scroll.ScrollToTop();
    });
}
