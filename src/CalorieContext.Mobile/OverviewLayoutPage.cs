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
    private readonly List<HealthMeasure> connected;
    private readonly Switch trends = new() { AutomationId = "ConnectedTrends" };
    private readonly Switch changes = new() { AutomationId = "ConnectedChanges" };
    private readonly Grid trendsRow;
    private readonly Grid changesRow;
    private readonly Button summaries = new() { Text = "Summaries", Padding = new Thickness(4, 0), FontSize = 15 };
    private readonly Button readings = new() { Text = "Health Connect", Padding = new Thickness(4, 0), FontSize = 15, AutomationId = "ArrangeConnected" };
    private bool showConnected;
    private readonly Button save = new() { Text = "Save layout" };

    internal OverviewLayoutPage(DiaryStore store, OverviewSettings current, bool health, bool showConnected = false)
    {
        this.store = store;
        this.health = health;
        Title = health ? "Customize Health" : "Customize Progress";
        order = new(health ? current.Health : current.Progress);
        pins = new(current.Pins);
        hidden = new(current.Hidden);
        connected = new(current.Connected);
        trends.IsToggled = current.ConnectedTrends;
        changes.IsToggled = current.ConnectedChanges;
        trendsRow = Option("7-day graphs", trends);
        changesRow = Option("Change from previous day", changes);
        this.showConnected = health && showConnected;
        var reset = new Button { Text = "Reset order" };
        reset.SetDynamicResource(StyleProperty, "SecondaryButton");
        reset.Clicked += (_, _) =>
        {
            if (this.showConnected)
            {
                connected.Sort((a, b) => Array.IndexOf(ConnectedOverview.Choices, ConnectedOverview.Info(a))
                    .CompareTo(Array.IndexOf(ConnectedOverview.Choices, ConnectedOverview.Info(b))));
                Render();
                return;
            }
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
        var page = new Grid { RowDefinitions = [new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto)], Padding = 16 };
        if (health)
        {
            var tabs = new Grid { ColumnDefinitions = [new(GridLength.Star), new(GridLength.Star)], ColumnSpacing = 6 };
            tabs.Add(summaries);
            tabs.Add(readings, 1);
            page.Add(tabs);
            summaries.Clicked += (_, _) => { this.showConnected = false; Render(); };
            readings.Clicked += (_, _) => { this.showConnected = true; Render(); };
        }
        page.Add(new ScrollView { Content = rows, Margin = new Thickness(0,0,0,12) }, 0, 1);
        page.Add(buttons, 0, 2);
        Content = page;
        Render();
    }

    private void Render()
    {
        rows.Clear();
        if (health)
        {
            foreach (var tab in new[] { summaries, readings })
            {
                bool selected = (tab == readings) == showConnected;
                tab.SetDynamicResource(BackgroundColorProperty, selected ? "Accent" : "AccentSurface");
                tab.SetDynamicResource(Button.TextColorProperty, selected ? "AccentText" : "Accent");
                SemanticProperties.SetDescription(tab, selected ? $"{tab.Text}, selected" : tab.Text);
            }
            if (showConnected)
            {
                RenderConnected();
                return;
            }
        }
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
            var label = key switch
            {
                "Appointments" => "Schedule",
                "Connected activity" => "Workouts & connected activity",
                _ => key
            };
            AddRow(label, order, i, health ? action : null, action, () =>
            {
                if (!hidden.Remove(key)) hidden.Add(key);
            });
        }
    }

    private void RenderConnected()
    {
        Heading("Watch and phone readings");
        rows.Add(new Label { Text = "Choose what appears in At a glance. Readings leave your diary totals unchanged.", FontSize = 14 });
        rows.Add(trendsRow);
        rows.Add(changesRow);
        for (int i = 0; i < connected.Count; i++)
        {
            var metric = connected[i];
            AddRow(ConnectedOverview.Info(metric).Name, connected, i, "×", "Remove", () => connected.Remove(metric));
        }
        if (connected.Count == ConnectedOverview.Choices.Length) return;
        Heading("Available readings");
        foreach (var info in ConnectedOverview.Choices.Where(info => !connected.Contains(info.Metric)))
        {
            var item = new Grid { ColumnDefinitions = [new(GridLength.Star), new(GridLength.Auto)], ColumnSpacing = 6 };
            item.Add(new Label { Text = info.Name, FontAttributes = FontAttributes.Bold, VerticalOptions = LayoutOptions.Center });
            var add = new Button { Text = "+ Add", AutomationId = $"AddConnected{info.Metric}", MinimumHeightRequest = 48 };
            add.SetDynamicResource(StyleProperty, "SecondaryButton");
            SemanticProperties.SetDescription(add, $"Add {info.Name} to At a glance");
            add.Clicked += (_, _) => { connected.Add(info.Metric); Render(); };
            item.Add(add, 1);
            rows.Add(item);
        }
    }

    private static Grid Option(string text, Switch toggle)
    {
        var row = new Grid { ColumnDefinitions = [new(GridLength.Star), new(GridLength.Auto)], ColumnSpacing = 8 };
        var label = new Label { Text = text, VerticalOptions = LayoutOptions.Center, FontAttributes = FontAttributes.Bold };
        toggle.SetDynamicResource(Switch.OnColorProperty, "WaterAccent");
        SemanticProperties.SetDescription(toggle, text);
        row.Add(label);
        row.Add(toggle, 1);
        return row;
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
        var tiles = connected.ToArray();
        var showTrends = trends.IsToggled;
        var showChanges = changes.IsToggled;
        try
        {
            await Task.Run(() => store.ChangeOverview(existing => health
                ? existing with { Health = cards, Hidden = off, Connected = tiles,
                    ConnectedTrends = showTrends, ConnectedChanges = showChanges }
                : existing with { Progress = cards, Pins = selected }));
            if (Navigation.NavigationStack.LastOrDefault() == this) await Navigation.PopAsync();
        }
        catch (Exception ex) when (ex is SqliteException or InvalidDataException)
        { await DisplayAlertAsync("Could not save layout", "Please try again.", "OK"); }
        finally { Content.IsEnabled = save.IsEnabled = true; }
    }
}
