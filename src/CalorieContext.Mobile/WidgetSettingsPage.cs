using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

internal sealed class WidgetSettingsPage : ContentPage
{
    private readonly VerticalStackLayout body = new() { Spacing = 12, Padding = new Thickness(16, 12, 16, 30) };
    private bool busy;

    internal WidgetSettingsPage()
    {
        Title = "Home screen widgets";
        Content = new ScrollView { Content = body };
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await LoadAsync();
    }

    private async Task LoadAsync()
    {
        if (busy) return;
        busy = true;
        body.Clear();
        body.Add(new Label { Text = "Your widgets", FontSize = 23, FontAttributes = FontAttributes.Bold });
        body.Add(Note("Touch and hold your home screen, choose Widgets → CalorieContext, then drag a widget into place. Resize it using the handles."));
        try
        {
            var (items, unit) = await HomeWidgets.SettingsAsync();
            if (items.Length == 0) body.Add(Note("Add Daily overview, Compact or Quick add to your home screen first. Come back here to customize each copy."));
            else
            {
                body.Add(Note("Saved only on this phone. Anyone who can see your home screen can see enabled totals. Tap the eye on a widget to hide them."));
                foreach (var (item, options) in items) body.Add(Card(item, options, unit));
            }
        }
        catch (Exception ex) when (Unavailable(ex)) { body.Add(Note("Couldn’t load widgets. Reopen this screen to try again.")); }
        finally { busy = false; }
    }

    private static bool Unavailable(Exception error) =>
        error is SqliteException or InvalidDataException or IOException or InvalidOperationException or Java.Lang.RuntimeException;

    private static Label Note(string text)
    {
        var note = new Label { Text = text };
        note.SetDynamicResource(StyleProperty, "Caption");
        return note;
    }

    private Border Card(WidgetInstance item, WidgetOptions saved, WaterUnit unit)
    {
        var stack = new VerticalStackLayout { Spacing = 7 };
        var card = new Border { Content = stack };
        card.SetDynamicResource(StyleProperty, "ReviewCard");
        var title = new Label { Text = item.Title + "  ·  #" + item.Id, FontAttributes = FontAttributes.Bold, FontSize = 19 };
        SemanticProperties.SetHeadingLevel(title, SemanticHeadingLevel.Level2);
        stack.Add(title);
        if (item.Width > 0 && item.Height > 0)
            stack.Add(Note($"{item.Width} × {item.Height} dp" + (item.Kind == HomeWidgetKind.Daily && item.Compact ? " · Widen for macros" : "")));
        var actions = saved.Actions.ToList();
        var options = saved;
        var amount = new Entry { Keyboard = Keyboard.Numeric, Text = saved.DrinkMl is int ml ? unit.Input(ml) : "",
            Placeholder = $"Default · {unit.Format(unit.QuickAmount())}", AutomationId = "WidgetAmount" + item.Id };
        SemanticProperties.SetDescription(amount, $"Water per tap in {unit.Symbol()}");
        var drink = new VerticalStackLayout { Spacing = 2, IsVisible = saved.HasWater(item), Children = {
            Note($"Water per tap ({unit.Symbol()}) · Leave blank for {unit.Format(unit.QuickAmount())}. The Dashboard has its own amount."), amount } };
        if (item.Kind == HomeWidgetKind.Quick)
        {
            stack.Add(Note("Choose one to four buttons. Tap ↑ to move an action earlier."));
            var rows = new VerticalStackLayout();
            stack.Add(rows);
            void Populate()
            {
                rows.Clear();
                foreach (var action in actions.Concat(Enum.GetValues<WidgetAction>().Except(actions)).ToArray())
                {
                    int index = actions.IndexOf(action);
                    var row = Toggle(WidgetOptions.Label(action), index >= 0, enabled =>
                    {
                        if (enabled) actions.Add(action);
                        else actions.Remove(action);
                        drink.IsVisible = actions.Contains(WidgetAction.Water);
                        Populate();
                    });
                    var up = new Button { Text = "↑", MinimumWidthRequest = 48, MinimumHeightRequest = 48,
                        Padding = 2, IsVisible = index > 0 };
                    up.SetDynamicResource(StyleProperty, "SecondaryButton");
                    SemanticProperties.SetDescription(up, "Move " + WidgetOptions.Label(action) + " up");
                    up.Clicked += (_, _) =>
                    {
                        (actions[index - 1], actions[index]) = (actions[index], actions[index - 1]);
                        Populate();
                    };
                    row.Add(up, 1);
                    rows.Add(row);
                }
            }
            Populate();
        }
        else
        {
            stack.Add(Toggle("Show totals", saved.Totals, on => options = options with { Totals = on }));
            var metric = new Picker { Title = "Calories", ItemsSource = new[] { "Calories remaining", "Calories consumed" },
                SelectedIndex = saved.Consumed ? 1 : 0 };
            metric.SelectedIndexChanged += (_, _) => options = options with { Consumed = metric.SelectedIndex == 1 };
            stack.Add(metric);
            if (item.Kind == HomeWidgetKind.Daily)
            {
                stack.Add(Toggle("Protein", saved.Protein, on => options = options with { Protein = on }));
                stack.Add(Toggle("Carbs", saved.Carbs, on => options = options with { Carbs = on }));
                stack.Add(Toggle("Fat", saved.Fat, on => options = options with { Fat = on }));
            }
            stack.Add(Toggle("Water", saved.Water, on =>
            {
                options = options with { Water = on };
                drink.IsVisible = on;
            }));
        }
        stack.Add(drink);
        var message = Note("");
        message.IsVisible = false;
        var save = new Button { Text = "Save widget", AutomationId = "SaveWidget" + item.Id };
        SemanticProperties.SetDescription(save, $"Save {item.Title} widget {item.Id}");
        save.Clicked += async (_, _) =>
        {
            if (busy) return;
            message.IsVisible = true;
            if (actions.Count == 0) { message.Text = "Choose at least one action."; return; }
            // Hiding the control must not make its validation error impossible to fix.
            int? serving = drink.IsVisible ? null : saved.DrinkMl;
            if (drink.IsVisible && !string.IsNullOrWhiteSpace(amount.Text))
            {
                if (!unit.TryRead(amount.Text, WaterEntry.MaxMillilitres, out var ml))
                {
                    message.Text = $"Enter a positive amount up to {unit.Format(WaterEntry.MaxMillilitres)} or leave it blank.";
                    return;
                }
                serving = (int)ml;
            }
            var edited = options with { Actions = actions.ToArray(), DrinkMl = serving };
            save.IsEnabled = false;
            busy = true;
            try
            {
                if (!await HomeWidgets.SaveAsync(item, saved, edited))
                {
                    message.Text = "This widget changed. Reopen settings to review it.";
                    return;
                }
                saved = edited;
                message.Text = "Widget saved";
            }
            catch (Exception ex) when (Unavailable(ex)) { message.Text = "Couldn’t update the widget. Reopen settings to check."; }
            finally { busy = false; save.IsEnabled = true; }
        };
        stack.Add(message);
        stack.Add(save);
        return card;
    }

    private static Grid Toggle(string text, bool initial, Action<bool> set)
    {
        var row = new Grid { ColumnDefinitions = [new(GridLength.Star), new(GridLength.Auto), new(GridLength.Auto)], ColumnSpacing = 8 };
        var toggle = new Switch { IsToggled = initial, MinimumWidthRequest = 48, MinimumHeightRequest = 48 };
        SemanticProperties.SetDescription(toggle, text);
        toggle.Toggled += (_, e) => set(e.Value);
        row.Add(new Label { Text = text, VerticalOptions = LayoutOptions.Center });
        row.Add(toggle, 2);
        return row;
    }
}
