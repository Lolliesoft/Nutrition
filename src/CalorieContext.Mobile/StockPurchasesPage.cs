using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

internal sealed class StockPurchasesPage : ContentPage
{
    private sealed class Row(ShoppingItem item)
    {
        public ShoppingItem Item { get; } = item;
        public bool Selected { get; set; } = true;
        public int Location { get; set; }
    }

    internal StockPurchasesPage(DiaryStore diary, MealPlanWeek week, ShoppingItem[] items)
    {
        Title = "Stock pantry";
        var rows = items.Select(i => new Row(i)).ToArray();
        var header = PlannerSheet.Note($"{week.DateRange} · Purchased items with a quantity that haven’t been stocked. Each selection creates a separate batch. Add dates later in Pantry.");
        var save = new Button { Text = "Add to pantry", AutomationId = "StockSelected" };
        save.SetDynamicResource(StyleProperty, "ActionButton");
        var list = new CollectionView
        {
            ItemsSource = rows, SelectionMode = SelectionMode.None,
            ItemTemplate = new DataTemplate(() =>
            {
                var box = new CheckBox();
                var title = PlannerSheet.Heading("");
                title.FontSize = 16;
                var location = new Picker { Title = "Location", ItemsSource = Enum.GetNames<PantryLocation>() };
                var line = new Grid { ColumnDefinitions = [new(44), new(GridLength.Star), new(112)], ColumnSpacing = 4 };
                line.Add(box);
                line.Add(title, 1);
                line.Add(location, 2);
                // Detach while rebinding recycled cells so a previous selection cannot leak to the next row.
                Row? bound = null;
                line.BindingContextChanged += (_, _) =>
                {
                    bound = null;
                    if (line.BindingContext is not Row row) return;
                    title.Text = $"{row.Item.Name} · {row.Item.Portion}";
                    SemanticProperties.SetDescription(box, "Stock " + title.Text);
                    SemanticProperties.SetDescription(location, "Location for " + row.Item.Name);
                    box.IsChecked = row.Selected;
                    location.SelectedIndex = row.Location;
                    bound = row;
                };
                box.CheckedChanged += (_, e) => { if (bound != null) bound.Selected = e.Value; };
                location.SelectedIndexChanged += (_, _) =>
                {
                    if (bound != null && location.SelectedIndex >= 0) bound.Location = location.SelectedIndex;
                };
                return PlannerSheet.Panel(line);
            })
        };
        var layout = new Grid { Padding = 14, RowSpacing = 10, RowDefinitions = [new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto)] };
        layout.Add(header);
        layout.Add(list, 0, 1);
        layout.Add(save, 0, 2);
        Content = layout;
        save.Clicked += async (_, _) =>
        {
            if (!save.IsEnabled) return;
            var chosen = rows.Where(r => r.Selected).Select(r => (r.Item, (PantryLocation)r.Location)).ToArray();
            if (chosen.Length == 0) { await DisplayAlertAsync(Title!, "Select at least one item.", "OK"); return; }
            save.IsEnabled = false;
            try
            {
                if (!await DisplayAlertAsync("Add to pantry?", string.Join("\n", chosen.GroupBy(x => x.Item2)
                    .Select(g => $"{g.Key} · {g.Count()}")) + "\nYour purchased list will stay checked.", "Add", "Cancel")) return;
                if (!await Task.Run(() => diary.StockPurchases(week, chosen)))
                    await DisplayAlertAsync(Title!, "The list or pantry changed. Nothing was added. Review the refreshed list.", "OK");
                if (Navigation.NavigationStack.LastOrDefault() == this) await Navigation.PopAsync();
            }
            catch (Exception error) when (error is SqliteException or InvalidDataException or IOException)
            {
                await DisplayAlertAsync(Title!, "Couldn’t stock these purchases. Reopen the shopping list and try again.", "OK");
            }
            finally { save.IsEnabled = true; }
        };
    }
}
