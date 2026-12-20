using CalorieContext.Core;

namespace CalorieContext.Mobile;

internal sealed class GroceryBudgetPage : PlannerSheet
{
    private readonly DiaryStore diary;
    private readonly MealPlanWeek week;
    private readonly ShoppingItem[] items;
    private readonly GrocerySheet sheet;
    private readonly Picker selector = new() { Title = "To buy" };
    private readonly Label cost = Heading("");
    private readonly Label suggestion = new() { FontAttributes = FontAttributes.Bold };
    private readonly Label status = Note("");
    private readonly Entry size = Field("Pack size"), price = Field("Price per pack"),
        size2 = Field("Second size"), price2 = Field("Second price");
    private readonly Button apply, share;
    private bool loading, saving;

    internal GroceryBudgetPage(DiaryStore diary, MealPlanWeek week, ShoppingItem[] items, GrocerySheet sheet)
        : base("Prices & packs")
    {
        this.diary = diary;
        this.week = week;
        this.items = items;
        this.sheet = sheet;
        Body.Add(Panel(Note(week.DateRange + " · To buy"), cost,
            Note("Estimated subtotal using saved prices in one currency. Items without prices are excluded. No tax or discounts added.")));
        selector.ItemsSource = sheet.Lines.Select(l => l.Summary).ToArray();
        selector.SelectedIndexChanged += (_, _) => LoadLine();
        apply = Tap("Use purchase amount", ApplyAsync);
        share = Tap("Share for Windows", ShareAsync);
        Body.Add(Panel(selector, Note("Use the unit shown above. Compare one or two sizes. Leave both prices blank to minimize extra food."),
            Pair(Note("Pack size"), Note("Price per pack")), Pair(size, price), Pair(size2, price2), suggestion, status,
            Tap("Save prices & sizes", SaveAsync, true), apply));
        Body.Add(share);
        Body.Add(Note("Saving empty fields clears this item’s prices and sizes. Package settings apply to future lists with the same item name and unit."));
        foreach (var field in new[] { size, price, size2, price2 })
            field.TextChanged += (_, _) => { if (!loading) Update(); };
        selector.SelectedIndex = 0;
    }

    private static Entry Field(string title)
    {
        var entry = new Entry { Keyboard = Keyboard.Numeric, Placeholder = title, FontSize = 15, MaxLength = 12 };
        SemanticProperties.SetDescription(entry, title);
        return entry;
    }

    private void LoadLine()
    {
        if (selector.SelectedIndex < 0) return;
        loading = true;
        var packs = sheet.Lines[selector.SelectedIndex].Packs;
        size.Text = packs?.First.Size.ToString("0.###") ?? "";
        price.Text = packs?.First.Price?.ToString("0.00") ?? "";
        size2.Text = packs?.Second?.Size.ToString("0.###") ?? "";
        price2.Text = packs?.Second?.Price?.ToString("0.00") ?? "";
        cost.Text = sheet.Estimate;
        loading = false;
        Update();
    }

    private PackageOptions? Edited => PackageOptions.Parse(size.Text, price.Text, size2.Text, price2.Text);
    private int[] Sources(GroceryLine line) => Enumerable.Range(0, items.Length).Where(i =>
        !items[i].IsDone && items[i].Name.Trim().Equals(line.Name, StringComparison.OrdinalIgnoreCase) &&
        items[i].Quantity?.Unit.Trim().Equals(line.Unit, StringComparison.OrdinalIgnoreCase) == true).ToArray();

    private void Update()
    {
        if (selector.SelectedIndex < 0) return;
        var line = sheet.Lines[selector.SelectedIndex];
        apply.IsVisible = share.IsEnabled = false;
        status.Text = "";
        try
        {
            var proposed = line with { Packs = Edited };
            suggestion.Text = proposed.Recommendation;
            if (proposed.Packs != line.Packs) status.Text = "Preview · save before switching items.";
            else
            {
                share.IsEnabled = true;
                if (line.Purchase is { } purchase && purchase.Amount > line.Amount)
                {
                    apply.IsVisible = Sources(line).Length == 1;
                    if (!apply.IsVisible) status.Text = "Combined quantity · edit the separate items in your list.";
                }
            }
        }
        catch (InvalidDataException ex) { suggestion.Text = ex.Message; }
        status.IsVisible = !string.IsNullOrEmpty(status.Text);
    }

    private async Task SaveAsync()
    {
        if (saving || selector.SelectedIndex < 0) return;
        int index = selector.SelectedIndex;
        var original = sheet.Lines[index];
        var packs = Edited;
        saving = true;
        try
        {
            if (!await Task.Run(() => diary.SaveGroceryPacks(original, packs)))
                throw new InvalidDataException("Prices changed. Reopen the shopping list to refresh.");
            sheet.Lines[index] = original with { Packs = packs };
            cost.Text = sheet.Estimate;
            if (index == selector.SelectedIndex)
            {
                Update();
                status.IsVisible = true;
                status.Text = packs == null ? "Cleared" : "Saved for this item and unit";
            }
        }
        finally { saving = false; }
    }

    private async Task ApplyAsync()
    {
        if (saving || selector.SelectedIndex < 0) return;
        var line = sheet.Lines[selector.SelectedIndex];
        var positions = Sources(line);
        if (positions.Length != 1 || line.Packs != Edited || line.Purchase is not { } purchase || purchase.Amount <= line.Amount) return;
        var source = items[positions[0]];
        if (!await DisplayAlertAsync("Update shopping list?",
            $"{line.Name} · {line.Need} → {purchase.Amount:0.###} {line.Unit}\nOnly the amount to buy will change.", "Update", "Cancel")) return;
        var updated = source.IsManual ? source with { Amount = (double)purchase.Amount } :
            source with { Adjustment = new((double)purchase.Amount, line.Unit) };
        if (!await Task.Run(() => diary.TrySaveShoppingItem(week, positions[0], source, updated)))
            throw new InvalidDataException("List changed. Reopen the shopping list and try again.");
        await Navigation.PopAsync();
    }

    private async Task ShareAsync()
    {
        if (saving || selector.SelectedIndex < 0 || Edited != sheet.Lines[selector.SelectedIndex].Packs) return;
        string? action = await DisplayActionSheetAsync(
            $"Export {sheet.Lines.Length} items with dates, quantities, units, sizes and prices for Windows",
            "Cancel", null, "Save file", "Choose app");
        if (action is not ("Save file" or "Choose app")) return;
        byte[] bytes = sheet.Encode();
        try
        {
            if (action == "Save file")
            {
                if (Platform.CurrentActivity is not MainActivity activity) throw new IOException();
                if (await AndroidFileDocument.SaveAsync(activity, $"Groceries-{week.First:yyyyMMdd}.ccshop.json",
                    "application/json", stream => stream.Write(bytes), verify: true))
                    await DisplayAlertAsync("Shopping file saved", "Open it in Meal planner → Weekly groceries on Windows.", "Close");
                return;
            }

            // The Android file provider exposes only this folder for grocery exports.
            // A recipient can read the file after the share sheet has closed.
            string folder = Directory.CreateDirectory(Path.Combine(FileSystem.CacheDirectory, "shopping-exports")).FullName;
            foreach (var old in Directory.EnumerateFiles(folder, "Groceries-*.ccshop.json"))
                if (File.GetLastWriteTimeUtc(old) < DateTime.UtcNow.AddDays(-1)) File.Delete(old);
            string path = Path.Combine(folder, $"Groceries-{week.First:yyyyMMdd}-{Guid.NewGuid():N}.ccshop.json");
            await File.WriteAllBytesAsync(path, bytes);
            await Share.Default.RequestAsync(new ShareFileRequest { Title = "CalorieContext groceries",
                File = new ShareFile(path, "application/json") });
        }
        catch (Exception ex) when (ex is FeatureNotSupportedException or UnauthorizedAccessException or ArgumentException
            or Java.Lang.RuntimeException or Java.IO.IOException or InvalidOperationException)
        {
            await DisplayAlertAsync("Export unavailable", "Try another file location or sharing app.", "Close");
        }
    }
}
