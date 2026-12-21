using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using CalorieContext.Core;
using Microsoft.Data.Sqlite;
using Microsoft.Win32;

namespace NutritionDiary.Wpf;

internal sealed record GroceryRow(GroceryLine Item, bool Bought, bool Edited)
{
    public string Name => Item.Name + (Bought ? "  ·  Purchased" : Edited ? "  ·  Edited" : "");
    public string Caption => Item.Need + "  ·  " + (Item.Purchase?.Cost?.ToString("C2") ?? "Unpriced");
}

internal partial class GroceryWindow : Window
{
    private readonly Store store;
    private readonly DateOnly start;
    private bool imported, binding, dirty, unsaved;
    private string? sourcePath;
    private GroceryLine[] baseline = [];
    private readonly HashSet<int> purchases = [];
    private int active = -1;
    internal GrocerySheet Sheet { get; private set; } = null!;

    internal GroceryWindow(Window? owner, Store store, DateOnly start)
    {
        this.store = store;
        this.start = start;
        InitializeComponent();
        Owner = owner;
        foreach (var field in new[] { Pack1, Pack2, Cost1, Cost2, Quantity }) field.TextChanged += (_, _) => Preview();
        Purchased.Checked += (_, _) => Preview();
        Purchased.Unchecked += (_, _) => Preview();
        Closing += (_, args) => { if (!CanLeave()) args.Cancel = true; };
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
        binding = true;
        Sheet = sheet;
        imported = external;
        active = -1;
        dirty = false;
        Period.Text = $"{(external ? "Android shopping list" : "Windows draft")}  ·  {sheet.First:MMM d} – {sheet.Last:MMM d, yyyy}";
        Estimate.Text = sheet.Estimate;
        Details.Text = external ? "Edit a copy. Keep each item, then save changes for Android. Your Windows draft and prices stay separate." :
            sheet.Lines.Length == 0 ? "No draft meals in this period. Select another plan date or open an Android shopping file." :
            "Seven days from the selected plan date. Matching names and units are grouped. Prepared meals stay as listed.";
        Instruction.Text = external ? "Use the original unit. Enter both prices or leave both blank." :
            "Compare one or two sizes. Leave prices blank for the least extra food. Clear all fields and save to remove a price.";
        AndroidEdit.Visibility = Reply.Visibility = Revert.Visibility = external ? Visibility.Visible : Visibility.Collapsed;
        Save.Content = external ? "_Keep item changes" : "_Save prices and sizes";
        Save.IsEnabled = false;
        Editor.Visibility = sheet.Lines.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        Copy.IsEnabled = sheet.Lines.Length > 0;
        Groceries.ItemsSource = sheet.Lines.Select((l, i) => new GroceryRow(l, external && purchases.Contains(i), external && l != baseline[i])).ToArray();
        if (sheet.Lines.Length > 0) Groceries.SelectedIndex = index;
        binding = false;
        BindSelected();
    }

    private bool CanLeave() => !imported || (!dirty && !unsaved) ||
        MessageBox.Show(this, "Discard grocery changes that haven’t been saved to a return file?", Title,
            MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;

    private void SelectItem(object sender, SelectionChangedEventArgs e)
    {
        if (binding) return;
        if (imported && dirty && active >= 0)
        {
            binding = true;
            Groceries.SelectedIndex = active;
            binding = false;
            Status.Text = "Keep or reset the current item before switching.";
            return;
        }
        BindSelected();
    }

    private void BindSelected()
    {
        if (Groceries.SelectedItem is not GroceryRow item) return;
        binding = true;
        active = Groceries.SelectedIndex;
        var line = item.Item;
        QuantityLabel.Text = line.Amount == null ? "Review the missing quantity on your phone first." : $"Amount to buy ({line.Unit})";
        Quantity.Text = line.Amount?.ToString("0.######") ?? "";
        Purchased.IsChecked = item.Bought;
        AndroidEdit.IsEnabled = line.Amount != null && line.Unit != "?";
        foreach (var field in new[] { Pack1, Pack2, Cost1, Cost2 }) field.IsReadOnly = imported && !AndroidEdit.IsEnabled;
        Chosen.Text = line.Summary;
        Units.Text = $"Pack size ({line.Unit})";
        Pack1.Text = line.Packs?.First.Size.ToString("0.###") ?? "";
        Cost1.Text = line.Packs?.First.Price?.ToString("0.00") ?? "";
        Pack2.Text = line.Packs?.Second?.Size.ToString("0.###") ?? "";
        Cost2.Text = line.Packs?.Second?.Price?.ToString("0.00") ?? "";
        binding = false;
        Preview();
    }

    private PackageOptions? Edited => PackageOptions.Parse(Pack1.Text, Cost1.Text, Pack2.Text, Cost2.Text);

    private void Preview()
    {
        if (binding || Groceries.SelectedItem is not GroceryRow row) return;
        Save.IsEnabled = Reply.IsEnabled = false;
        dirty = true;
        Status.Text = "";
        try
        {
            var proposed = imported ? GroceryEdit.EditedLine(row.Item, Quantity.Text, Edited) : row.Item with { Packs = Edited };
            Suggestion.Text = proposed.Recommendation;
            dirty = proposed != row.Item || imported && Purchased.IsChecked != row.Bought;
            Save.IsEnabled = dirty && (!imported || AndroidEdit.IsEnabled);
            int count = imported ? Changes().Edits.Length : 0;
            Reply.IsEnabled = !dirty && count > 0;
            Status.Text = dirty ? "Preview only. Keep this change before switching items." :
                count > 0 ? $"Ready for Android · {count}" : "";
        }
        catch (InvalidDataException ex) { Suggestion.Text = ex.Message; }
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (Groceries.SelectedItem is not GroceryRow row) return;
        try
        {
            var packages = Edited;
            if (imported)
            {
                var proposed = GroceryEdit.EditedLine(row.Item, Quantity.Text, packages);
                if (!AndroidEdit.IsEnabled) return;
                Sheet.Lines[active] = proposed;
                if (Purchased.IsChecked == true) purchases.Add(active); else purchases.Remove(active);
                unsaved = Changes().Edits.Length > 0;
                ShowSheet(Sheet, true, active);
                return;
            }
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
        var incoming = GrocerySheet.Decode(data);
        baseline = incoming.Lines.ToArray();
        purchases.Clear();
        unsaved = false;
        sourcePath = Path.GetFullPath(path);
        ShowSheet(incoming, true);
    }

    private void Import_Click(object sender, RoutedEventArgs e)
    {
        if (!CanLeave()) return;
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
        if (!CanLeave()) return;
        try { LoadDraft(); }
        catch (Exception ex) when (ex is InvalidDataException or SqliteException)
        {
            MessageBox.Show(this, "Could not read saved draft items.", Title);
        }
    }

    internal GroceryChanges Changes() => new(1, Sheet.First, Sheet.Last,
        Sheet.Lines.Select((line, i) => new GroceryEdit(baseline[i], line, purchases.Contains(i)))
            .Where(e => e.Before != e.After || e.Purchased).ToArray());

    private void Revert_Click(object sender, RoutedEventArgs e)
    {
        if (!imported || active < 0) return;
        Sheet.Lines[active] = baseline[active];
        purchases.Remove(active);
        unsaved = Changes().Edits.Length > 0;
        ShowSheet(Sheet, true, active);
    }

    private void Reply_Click(object sender, RoutedEventArgs e)
    {
        if (!imported || dirty) return;
        var dialog = new SaveFileDialog { Title = "Save changes for Android", AddExtension = true,
            FileName = $"Shopping-{Sheet.First:yyyyMMdd}.ccchanges.json", DefaultExt = ".ccchanges.json",
            Filter = "CalorieContext grocery changes (*.ccchanges.json)|*.ccchanges.json" };
        if (dialog.ShowDialog(this) != true) return;
        if (Path.GetFullPath(dialog.FileName).Equals(sourcePath, StringComparison.OrdinalIgnoreCase))
        {
            MessageBox.Show(this, "Choose a different file to keep your original Android list.", Title);
            return;
        }
        try
        {
            var bytes = Changes().Encode();
            var temporary = dialog.FileName + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllBytes(temporary, bytes);
                File.Move(temporary, dialog.FileName, overwrite: true);
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
            unsaved = false;
            Status.Text = "Saved. On Android, open Shopping list → Windows → Review Windows changes.";
        }
        catch (Exception error) when (error is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, "Couldn’t save grocery changes. Check the location and try again.", Title);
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
