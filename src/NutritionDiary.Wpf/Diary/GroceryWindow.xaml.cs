using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using CalorieContext.Core;
using Microsoft.Data.Sqlite;
using Microsoft.Win32;

namespace NutritionDiary.Wpf;

internal sealed record GroceryRow(GroceryLine Item)
{
    public string Name => Item.Name;
    public string Caption => Item.Need + "  ·  " + (Item.Purchase?.Cost?.ToString("C2") ?? "Unpriced");
}

internal partial class GroceryWindow : Window
{
    private readonly Store store;
    private readonly DateOnly start;
    private bool imported;
    internal GrocerySheet Sheet { get; private set; } = null!;

    internal GroceryWindow(Window? owner, Store store, DateOnly start)
    {
        this.store = store;
        this.start = start;
        InitializeComponent();
        Owner = owner;
        foreach (var field in new[] { Pack1, Pack2, Cost1, Cost2 }) field.TextChanged += (_, _) => Preview();
        LoadDraft();
    }

    private void LoadDraft()
    {
        var last = DateOnly.FromDayNumber(Math.Min(DateOnly.MaxValue.DayNumber, start.DayNumber + 6));
        var entries = Enumerable.Range(0, last.DayNumber - start.DayNumber + 1)
            .SelectMany(n => store.PlannedEntries(start.AddDays(n).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)));
        var lines = GroceryLine.Group(entries.Select(e => new GroceryLine(e.Name.Trim(),
            string.IsNullOrWhiteSpace(e.Serving) ? "serving" : e.Serving.Trim(), GroceryLine.Quantity(e.Quantity))));
        ShowSheet(new(1, start, last, GroceryStorage.Load(store.TargetDatabase, lines)), false);
    }

    private void ShowSheet(GrocerySheet sheet, bool external, int index = 0)
    {
        Sheet = sheet;
        imported = external;
        Period.Text = $"{(external ? "Android shopping list" : "Windows draft")}  ·  {sheet.First:MMM d} – {sheet.Last:MMM d, yyyy}";
        Estimate.Text = sheet.Estimate;
        Details.Text = external ? "Read-only preview of items still to buy. Your draft and local prices are unchanged." :
            sheet.Lines.Length == 0 ? "No draft meals in this period. Select another plan date or open an Android shopping file." :
            "Seven days from the selected plan date. Matching names and units are grouped. Prepared meals stay as listed.";
        Instruction.Text = external ? "Package sizes and prices from the shared file." :
            "Compare one or two sizes. Leave prices blank for the least extra food. Clear all fields and save to remove a price.";
        foreach (var field in new[] { Pack1, Pack2, Cost1, Cost2 }) field.IsReadOnly = external;
        Save.Visibility = external ? Visibility.Collapsed : Visibility.Visible;
        Editor.Visibility = sheet.Lines.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        Copy.IsEnabled = sheet.Lines.Length > 0;
        Groceries.ItemsSource = sheet.Lines.Select(l => new GroceryRow(l)).ToArray();
        if (sheet.Lines.Length > 0) Groceries.SelectedIndex = index;
    }

    private void SelectItem(object sender, SelectionChangedEventArgs e)
    {
        if (Groceries.SelectedItem is not GroceryRow item) return;
        var line = item.Item;
        Chosen.Text = line.Summary;
        Units.Text = $"Pack size ({line.Unit})";
        Pack1.Text = line.Packs?.First.Size.ToString("0.###") ?? "";
        Cost1.Text = line.Packs?.First.Price?.ToString("0.00") ?? "";
        Pack2.Text = line.Packs?.Second?.Size.ToString("0.###") ?? "";
        Cost2.Text = line.Packs?.Second?.Price?.ToString("0.00") ?? "";
        Preview();
    }

    private PackageOptions? Edited => PackageOptions.Parse(Pack1.Text, Cost1.Text, Pack2.Text, Cost2.Text);

    private void Preview()
    {
        if (Groceries.SelectedItem is not GroceryRow row) return;
        Save.IsEnabled = false;
        Status.Text = "";
        try
        {
            var proposed = row.Item with { Packs = imported ? row.Item.Packs : Edited };
            Suggestion.Text = proposed.Recommendation;
            Save.IsEnabled = !imported && proposed.Packs != row.Item.Packs;
            if (Save.IsEnabled) Status.Text = "Preview only. Save before switching items.";
        }
        catch (InvalidDataException ex) { Suggestion.Text = ex.Message; }
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (imported || Groceries.SelectedItem is not GroceryRow row) return;
        try
        {
            var packages = Edited;
            if (!GroceryStorage.Save(store.TargetDatabase, row.Item, packages))
            {
                Status.Text = "Prices changed. Reload the Windows draft and try again.";
                return;
            }
            int index = Groceries.SelectedIndex;
            Sheet.Lines[index] = row.Item with { Packs = packages };
            ShowSheet(Sheet, false, index);
            Status.Text = "Saved for this item and unit.";
        }
        catch (Exception ex) when (ex is SqliteException or InvalidDataException)
        {
            Status.Text = "Could not save. Check the item and try again.";
        }
    }

    internal void OpenList(string path)
    {
        using var stream = File.OpenRead(path);
        if (stream.Length > GrocerySheet.ByteLimit) throw new InvalidDataException("File too large.");
        byte[] data = new byte[(int)stream.Length];
        stream.ReadExactly(data);
        ShowSheet(GrocerySheet.Decode(data), true);
    }

    private void Import_Click(object sender, RoutedEventArgs e)
    {
        var chooser = new OpenFileDialog { Filter = "Android groceries (*.ccshop.json)|*.ccshop.json|JSON (*.json)|*.json" };
        if (chooser.ShowDialog(this) != true) return;
        try { OpenList(chooser.FileName); }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, "Choose a valid CalorieContext shopping file up to 2 MB.", Title);
        }
    }

    private void Local_Click(object sender, RoutedEventArgs e)
    {
        try { LoadDraft(); }
        catch (Exception ex) when (ex is InvalidDataException or SqliteException)
        {
            MessageBox.Show(this, "Could not read saved draft items.", Title);
        }
    }

    private void Copy_Click(object sender, RoutedEventArgs e)
    {
        string text = Period.Text + "\n" + Estimate.Text + "\n\n" +
            string.Join("\n", Sheet.Lines.Select(l => l.Summary + (l.Purchase != null ? "\n" + l.Recommendation : "")));
        try { Clipboard.SetText(text); }
        catch (System.Runtime.InteropServices.ExternalException) { MessageBox.Show(this, "Could not copy. Please try again.", Title); }
    }
}
