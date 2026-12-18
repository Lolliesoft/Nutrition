using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

// Use a draft so Back discards the entire arrangement, including removals.
internal sealed class OverviewLayoutPage : ContentPage
{
    private readonly DiaryStore store;
    private readonly bool health;
    private readonly VerticalStackLayout rows = new() { Spacing = 6 };
    private readonly List<string> order;
    private readonly List<ChartPin> pins;
    private readonly HashSet<string> hidden;
    private readonly Button save = new() { Text = "Save layout" };

    internal OverviewLayoutPage(DiaryStore store, OverviewSettings current, bool health)
    {
        this.store = store;
        this.health = health;
        Title = health ? "Customize Health" : "Customize Progress";
        order = new(health ? current.Health : current.Progress);
        pins = new(current.Pins);
        hidden = new(current.Hidden);
        var reset = new Button { Text = "Reset order" };
        reset.SetDynamicResource(StyleProperty, "SecondaryButton");
        reset.Clicked += (_, _) =>
        {
            order.Clear();
            order.AddRange(health ? OverviewSettings.HealthCards : OverviewSettings.ProgressCards);
            if (health) hidden.Clear();
            else pins.Sort((a, b) => Array.IndexOf(current.Pins, a).CompareTo(Array.IndexOf(current.Pins, b)));
            Render();
        };
        save.Clicked += SaveClicked;
        var buttons = new Grid { ColumnDefinitions = [new(GridLength.Star), new(GridLength.Star)], ColumnSpacing = 6 };
        buttons.Add(reset);
        buttons.Add(save, 1);
        var page = new Grid { RowDefinitions = [new(GridLength.Star), new(GridLength.Auto)], RowSpacing = 12, Padding = 16 };
        page.Add(new ScrollView { Content = rows });
        page.Add(buttons, 0, 1);
        Content = page;
        Render();
    }

    private void Render()
    {
        rows.Clear();
        if (!health)
        {
            Heading("Pinned comparisons");
            if (pins.Count == 0) rows.Add(new Label { Text = "Choose a measure and period under Compare, then tap Pin." });
            for (int i = 0; i < pins.Count; i++)
            {
                var pin = pins[i];
                AddRow(pin.Label, pins, i, "×", "Unpin", () => pins.Remove(pin));
            }
        }
        Heading(health ? "At a glance" : "Weekly charts");
        if (health) rows.Add(new Label { Text = "Hide or reorder summaries. Your records and reminders are unchanged." });
        for (int i = 0; i < order.Count; i++)
        {
            var key = order[i];
            string action = hidden.Contains(key) ? "Show" : "Hide";
            AddRow(health && key == "Appointments" ? "Schedule" : key, order, i, health ? action : null, action, () =>
            {
                if (!hidden.Remove(key)) hidden.Add(key);
            });
        }
    }

    private void Heading(string title) => rows.Add(new Label
    {
        Text = title, FontAttributes = FontAttributes.Bold, FontSize = 19, Margin = new Thickness(0, 8)
    });

    private void AddRow<T>(string title, List<T> list, int index, string? action, string description, Action apply)
    {
        var row = new Grid { ColumnDefinitions = [new(GridLength.Star), new(GridLength.Auto), new(GridLength.Auto), new(GridLength.Auto)], ColumnSpacing = 3 };
        var label = new Label { Text = title, FontAttributes = FontAttributes.Bold, VerticalOptions = LayoutOptions.Center };
        if (health && action == "Show") label.Text += " (hidden)";
        row.Add(label);
        if (action != null) AddButton(1, action, description, true, apply);
        AddButton(2, "↑", "Move up", index > 0, () => Swap(index - 1));
        AddButton(3, "↓", "Move down", index + 1 < list.Count, () => Swap(index + 1));
        rows.Add(row);

        void Swap(int next) => (list[index], list[next]) = (list[next], list[index]);
        void AddButton(int column, string text, string label, bool enabled, Action change)
        {
            var button = new Button { Text = text, IsEnabled = enabled, Opacity = enabled ? 1 : .35, FontSize = text.Length > 1 ? 14 : 21,
                Padding = new Thickness(5,0), MinimumHeightRequest = 48, MinimumWidthRequest = 46 };
            button.SetDynamicResource(StyleProperty, "SecondaryButton");
            button.SetDynamicResource(BackgroundColorProperty, "AccentSurface");
            SemanticProperties.SetDescription(button, $"{label} {title}");
            button.Clicked += (_, _) => { change(); Render(); };
            row.Add(button, column);
        }
    }

    private async void SaveClicked(object? sender, EventArgs args)
    {
        if (!save.IsEnabled) return;
        Content.IsEnabled = save.IsEnabled = false;
        var cards = order.ToArray();
        var selected = pins.ToArray();
        var off = hidden.ToArray();
        try
        {
            await Task.Run(() => store.ChangeOverview(existing => health
                ? existing with { Health = cards, Hidden = off }
                : existing with { Progress = cards, Pins = selected }));
            if (Navigation.NavigationStack.LastOrDefault() == this) await Navigation.PopAsync();
        }
        catch (Exception ex) when (ex is SqliteException or InvalidDataException)
        { await DisplayAlertAsync("Could not save layout", "Please try again.", "OK"); }
        finally { Content.IsEnabled = save.IsEnabled = true; }
    }
}
