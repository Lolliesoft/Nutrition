namespace CalorieContext.Mobile;

internal sealed class SourceChoicesPage : ContentPage
{
    internal SourceChoicesPage(ConnectedHealth connection, HealthSources discovered, SourceActivity? draft = null)
    {
        Title = "Sources by measurement";
        var rows = new VerticalStackLayout { Spacing = 9, Padding = new Thickness(18, 14) };
        var defaultName = connection.SourceId is { } id ? discovered.DisplayName(connection.Provider.Resolve(id)) : HealthSources.All;
        rows.Add(new Label { Text = $"Default · {defaultName}", FontSize = 21, FontAttributes = FontAttributes.Bold });
        var help = new Label
        {
            Text = "Choose an app for each measurement. Your choices apply to all dates on this phone. A missing reading stays blank. Workouts follow the default."
                + (discovered.Incomplete ? " Some sources could not be checked." : "")
        };
        help.SetDynamicResource(StyleProperty, "Caption");
        rows.Add(help);
        var changes = draft?.Changes(connection.Plan, connection.Provider.Allowed) ?? [];
        Label? proposal = null;
        if (draft != null && changes.Length > 0)
        {
            string names = string.Join(", ", HealthMeasureInfo.Activity.Where(t => changes.Contains(t.Metric)).Select(t => t.Name));
            proposal = new Label { Text = $"Proposed · {discovered.DisplayName(draft.Source)} for {names}. Review below before saving.",
                FontAttributes = FontAttributes.Bold };
            rows.Add(proposal);
        }
        var choices = new List<(HealthMeasure Metric, Picker Picker, List<string?> Ids)>();
        var summary = new Label();
        summary.SetDynamicResource(StyleProperty, "Caption");
        rows.Add(summary);
        var apps = discovered.Options.Where(o => discovered.Supported(o.Source.Id, connection.Provider.Allowed).Length > 0).ToArray();
        if (apps.Length > 0)
        {
            var prefer = new Button { Text = "Prefer one app…", AutomationId = "PreferHealthSource" };
            prefer.SetDynamicResource(StyleProperty, "SecondaryButton");
            prefer.Clicked += async (_, _) =>
            {
                if (!prefer.IsEnabled) return;
                prefer.IsEnabled = false;
                try
                {
                    var labels = apps.Select(o => discovered.DisplayName(o.Source)).ToArray();
                    var result = await DisplayActionSheetAsync("Use for supported measurements", "Cancel", null, labels);
                    var index = Array.IndexOf(labels, result);
                    if (index < 0 || result == "Cancel") return;
                    var source = apps[index].Source;
                    var supported = discovered.Supported(source.Id, connection.Provider.Allowed);
                    foreach (var choice in choices.Where(c => supported.Contains(c.Metric)))
                        {
                            int pos = choice.Ids.IndexOf(source.Id);
                            if (pos >= 2) choice.Picker.SelectedIndex = pos;
                        }
                }
                finally { prefer.IsEnabled = true; }
            };
            rows.Add(prefer);
        }
        void Describe()
        {
            int overrides = choices.Count(c => c.Picker.SelectedIndex > 0);
            summary.Text = $"{overrides} of {choices.Count} measurements override the default. " +
                "A preferred app changes only supported measurements. Review below, then save.";
        }
        foreach (var info in HealthMeasureInfo.All)
        {
            bool saved = connection.Plan.Overrides.TryGetValue(info.Metric, out var selected);
            if (draft != null && changes.Contains(info.Metric))
            {
                // Use inheritance if this is already the default. Do not pin it unnecessarily.
                saved = draft.Source.Id != connection.SourceId;
                selected = saved ? draft.Source.Id : null;
            }
            if (!connection.Provider.Allowed(info) && !saved) continue;
            var options = discovered.Options.Where(o => o.Types.Contains(info)).Select(o => o.Source).ToList();
            if (selected != null && options.All(s => s.Id != selected)) options.Add(connection.Provider.Resolve(selected));
            var ids = new List<string?> { null, null };
            var names = new List<string> { $"Default · {defaultName}", HealthSources.All };
            foreach (var app in options)
            {
                ids.Add(app.Id);
                var name = discovered.DisplayName(app);
                names.Add(name + (discovered.Options.Any(o => o.Source.Id == app.Id && o.Types.Contains(info)) ? "" : " · no recent data"));
            }
            rows.Add(new Label { Text = info.Name + (connection.Provider.Allowed(info) ? "" : " · access off"), FontAttributes = FontAttributes.Bold });
            var picker = new Picker
            {
                Title = info.Name, ItemsSource = names, AutomationId = $"Source{info.Metric}",
                SelectedIndex = !saved ? 0 : selected == null ? 1 : ids.IndexOf(selected)
            };
            SemanticProperties.SetHint(picker, $"Data source for {info.Name}");
            rows.Add(picker);
            choices.Add((info.Metric, picker, ids));
            picker.SelectedIndexChanged += (_, _) =>
            {
                if (proposal != null) proposal.IsVisible = false;
                Describe();
            };
        }
        Describe();
        var reset = new Button { Text = "Use default for all" };
        reset.SetDynamicResource(StyleProperty, "SecondaryButton");
        reset.Clicked += (_, _) => choices.ForEach(item => item.Picker.SelectedIndex = 0);
        rows.Add(reset);
        var save = new Button { Text = "Save sources", AutomationId = "SaveHealthSources" };
        save.SetDynamicResource(StyleProperty, "ActionButton");
        save.Clicked += async (_, _) =>
        {
            if (!save.IsEnabled) return;
            save.IsEnabled = false;
            connection.SelectByMeasure(choices.Where(c => c.Picker.SelectedIndex > 0)
                .ToDictionary(c => c.Metric, c => c.Ids[c.Picker.SelectedIndex]));
            await Navigation.PopAsync();
        };
        var grid = new Grid { RowDefinitions = [new(GridLength.Star), new(GridLength.Auto)] };
        grid.Add(new ScrollView { Content = rows });
        save.Margin = new Thickness(16, 8);
        grid.Add(save, 0, 1);
        Content = grid;
    }
}
