using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

public partial class DashboardSettingsPage : ContentPage
{
    private readonly DiaryStore diary;
    private readonly DashboardSettings settings;
    private readonly DashboardShortcut[] order;
    private readonly DashboardSection[] cards;
    private readonly DashboardLink[] links;
    private readonly List<HealthMeasure> watch;
    private readonly HashSet<DashboardShortcut> hidden;
    private async void WidgetsClicked(object? sender, EventArgs e)
    {
        if (Navigation.NavigationStack.LastOrDefault() == this) await Navigation.PushAsync(new WidgetSettingsPage());
    }

    internal DashboardSettingsPage(DiaryStore diary, DashboardSettings settings)
    {
        this.diary = diary;
        this.settings = settings;
        order = [..settings.Order];
        cards = [..settings.Sections];
        links = [..settings.Links];
        watch = [..settings.Watch];
        hidden = [..settings.Hidden];
        InitializeComponent();
        PresetChoice.ItemsSource = Enum.GetNames<DashboardPreset>();
        PresetChoice.SelectedIndexChanged += (_, _) =>
        {
            ApplyPreset.IsEnabled = PresetChoice.SelectedIndex >= 0;
            PresetHint.Text = (DashboardPreset)PresetChoice.SelectedIndex switch
            {
                DashboardPreset.Kitchen => "Pin Recipes, Pantry and Shopping list. Meal plan and Workouts stay in •••.",
                DashboardPreset.Minimal => "Compact calories, fewer tools and no bottom shortcut row. All links stay in •••.",
                DashboardPreset.Fitness => "Lead with connected activity. Pin Workouts, Goal calendar and Weekly recap.",
                DashboardPreset.Health => "Show Health Advisor alerts and connected activity first when available.",
                DashboardPreset.Nutrition => "Full nutrition card with Recipes, Meal plan and Workouts.",
                _ => "Try a layout, then adjust it. Nothing changes until you save."
            };
        };
        WaterByCalories.IsToggled = !settings.WaterInShortcutRow;
        WaterByCalories.Toggled += (_, _) => ShowTools();
        RememberMeals.IsToggled = settings.RememberMeals;
        RememberNutrition.IsToggled = settings.RememberNutrition;
        AdvisorAlerts.IsToggled = settings.AdvisorAlerts;
        Compact.IsToggled = settings.CompactSummary;
        ActivityCard.IsToggled = !settings.HideActivity;
        Greet.IsToggled = !settings.HideGreeting;
        DailyLink.IsToggled = settings.DailyNutritionButton;
        BudgetLink.IsToggled = settings.WeeklyBudgetButton;
        NextMeal.IsToggled = settings.NextMealCard;
        Kitchen.IsToggled = settings.KitchenCard;
        HealthSummary.IsToggled = settings.ShowHealthSummary;
        FocusChoice.ItemsSource = Enum.GetNames<DailyFocus>();
        FocusChoice.SelectedIndex = (int)settings.Focus;
        WatchStyle.ItemsSource = new[] { "Standard · two columns", "Compact · single row", "Detailed · trends and goals" };
        WatchStyle.SelectedIndex = (int)settings.WatchStyle;
        LinkStyleChoice.ItemsSource = new[] { "Icons and text", "Icons only", "Hide row · use the ••• menu" };
        LinkStyleChoice.SelectedIndex = (int)settings.LinkStyle;
        LinkStyleChoice.SelectedIndexChanged += (_, _) => ShowLayout();
        ShowLayout();
        ShowWatch();
        ShowTools();
    }

    private void ResetLayoutClicked(object? sender, EventArgs e)
    {
        PresetChoice.SelectedIndex = -1;
        ApplyLayout(DashboardPreset.Nutrition);
    }

    private void ApplyPresetClicked(object? sender, EventArgs e)
    {
        if (PresetChoice.SelectedIndex >= 0) ApplyLayout((DashboardPreset)PresetChoice.SelectedIndex);
    }

    private void ApplyLayout(DashboardPreset preset)
    {
        var defaults = DashboardSettings.Preset(preset);
        defaults.Sections.CopyTo(cards, 0);
        defaults.Links.CopyTo(links, 0);
        defaults.Order.CopyTo(order, 0);
        hidden.Clear();
        hidden.UnionWith(defaults.Hidden);
        AdvisorAlerts.IsToggled = defaults.AdvisorAlerts;
        Compact.IsToggled = defaults.CompactSummary;
        NextMeal.IsToggled = defaults.NextMealCard;
        Kitchen.IsToggled = defaults.KitchenCard;
        ActivityCard.IsToggled = !defaults.HideActivity;
        Greet.IsToggled = !defaults.HideGreeting;
        WatchStyle.SelectedIndex = (int)defaults.WatchStyle;
        WaterByCalories.IsToggled = true;
        ShowTools();
        LinkStyleChoice.SelectedIndex = (int)defaults.LinkStyle;
        ShowLayout();
        PresetHint.Text = $"{preset} layout applied here. Tap Save changes to keep it.";
    }

    private void ShowLayout()
    {
        Fill(CardOrder, cards, DashboardSettings.Label, null);
        LinkOrder.IsVisible = LinkStyleChoice.SelectedIndex != (int)DashboardLinkStyle.MoreOnly;
        Fill(LinkOrder, links, DashboardSettings.Label, ReplaceLink);

        void Fill<T>(VerticalStackLayout container, T[] items, Func<T, string> label, Action<int>? choose)
        {
            container.Clear();
            for (int i = 0; i < items.Length; i++)
            {
                int index = i;
                string name = label(items[i]);
                var line = new Grid { ColumnDefinitions = [new(GridLength.Star), new(44), new(44)], ColumnSpacing = 6 };
                if (choose == null)
                    line.Add(new Label { Text = name, FontSize = 15, VerticalOptions = LayoutOptions.Center });
                else
                {
                    var pick = new Button { Text = name + "  ▾", AutomationId = $"DashboardLink{index}", FontSize = 15, Padding = 4 };
                    pick.SetDynamicResource(StyleProperty, "SecondaryButton");
                    SemanticProperties.SetDescription(pick, $"Shortcut {index + 1}, {name}. Change destination");
                    pick.Clicked += (_, _) => choose(index);
                    line.Add(pick);
                }
                foreach (int offset in new[] { -1, 1 })
                {
                    int other = index + offset;
                    string direction = offset < 0 ? "Up" : "Down";
                    var move = new Button { Text = offset < 0 ? "↑" : "↓", Padding = 0, FontSize = 19,
                        MinimumWidthRequest = 0, MinimumHeightRequest = 44, IsVisible = other >= 0 && other < items.Length,
                        AutomationId = $"Arrange{items[i]}{direction}" };
                    move.SetDynamicResource(StyleProperty, "SecondaryButton");
                    SemanticProperties.SetDescription(move, $"Move {name} {direction.ToLowerInvariant()}");
                    move.Clicked += (_, _) =>
                    {
                        (items[index], items[other]) = (items[other], items[index]);
                        ShowLayout();
                    };
                    line.Add(move, offset < 0 ? 1 : 2);
                }
                container.Add(line);
            }
        }
    }

    private async void ReplaceLink(int index)
    {
        var choices = Enum.GetValues<DashboardLink>().Except(links).ToArray();
        var selected = await DisplayActionSheetAsync($"Replace {DashboardSettings.Label(links[index])}", "Cancel", null,
            choices.Select(DashboardSettings.Label).ToArray());
        int match = Array.FindIndex(choices, link => DashboardSettings.Label(link) == selected);
        if (match < 0) return;
        links[index] = choices[match];
        ShowLayout();
    }

    private void ShowWatch()
    {
        WatchOrder.Clear();
        AddWatch.IsVisible = watch.Count < 4;
        foreach (var metric in watch)
        {
            var index = watch.IndexOf(metric);
            var title = ConnectedOverview.Info(metric).Name;
            var row = new Grid { ColumnDefinitions = [new(GridLength.Star), new(44), new(44), new(44)], ColumnSpacing = 4 };
            void Action(int column, string text, string hint, bool enabled, EventHandler clicked)
            {
                var button = new Button
                {
                    Text = text, FontSize = column == 0 ? 14 : 20, Padding = new Thickness(3),
                    MinimumHeightRequest = 44, LineBreakMode = LineBreakMode.WordWrap,
                    IsEnabled = enabled, Opacity = enabled ? 1 : 0.35
                };
                button.SetDynamicResource(StyleProperty, "SecondaryButton");
                SemanticProperties.SetDescription(button, $"{hint} {title}");
                button.Clicked += clicked;
                row.Add(button, column);
            }
            void Move(int to)
            {
                (watch[index], watch[to]) = (watch[to], watch[index]);
                ShowWatch();
            }
            Action(0, title, "Replace", true, async (_, _) => await ChooseWatchAsync(index));
            Action(1, "↑", "Move up", index > 0, (_, _) => Move(index - 1));
            Action(2, "↓", "Move down", index < watch.Count - 1, (_, _) => Move(index + 1));
            Action(3, "×", "Remove", watch.Count > 1, (_, _) => { watch.RemoveAt(index); ShowWatch(); });
            WatchOrder.Add(row);
        }
    }

    private async void AddWatchClicked(object? sender, EventArgs e) => await ChooseWatchAsync(watch.Count);

    private async Task ChooseWatchAsync(int index)
    {
        var options = DashboardSettings.WatchOptions.Where(i => !watch.Contains(i.Metric)).ToArray();
        var name = await DisplayActionSheetAsync("Choose a measurement", "Cancel", null, options.Select(i => i.Name).ToArray());
        if (options.FirstOrDefault(i => i.Name == name) is not { } choice || index >= 4) return;
        if (index == watch.Count) watch.Add(choice.Metric);
        else watch[index] = choice.Metric;
        ShowWatch();
    }

    private void ShowTools()
    {
        Tools.Clear();
        var movable = order.Where(tool => !WaterByCalories.IsToggled || tool != DashboardShortcut.Water).ToArray();
        foreach (var tool in movable.Concat(order.Except(movable)))
        {
            string name = DashboardSettings.Label(tool);
            int index = Array.IndexOf(movable, tool);
            var line = new Grid
            {
                ColumnDefinitions = [new(GridLength.Star), new(44), new(44), new(GridLength.Auto)],
                ColumnSpacing = 3
            };
            var label = new Label { Text = name, FontSize = 14, VerticalOptions = LayoutOptions.Center };
            line.Add(label);
            if (index < 0) Grid.SetColumnSpan(label, 3);
            foreach (int offset in index < 0 ? Array.Empty<int>() : new[] { -1, 1 })
            {
                string direction = offset < 0 ? "Up" : "Down";
                int other = index + offset;
                var button = new Button
                {
                    AutomationId = $"Move{tool}{direction}", Text = offset < 0 ? "↑" : "↓",
                    MinimumWidthRequest = 0, MinimumHeightRequest = 44, Padding = 0,
                    FontSize = 19, IsEnabled = other >= 0 && other < movable.Length
                };
                button.SetDynamicResource(BackgroundColorProperty, "AccentSurface");
                button.SetDynamicResource(Button.TextColorProperty, "Accent");
                SemanticProperties.SetDescription(button, $"Move {name} {direction.ToLowerInvariant()}");
                button.Clicked += (_, _) =>
                {
                    int from = Array.IndexOf(order, tool), to = Array.IndexOf(order, movable[other]);
                    (order[from], order[to]) = (order[to], order[from]);
                    ShowTools();
                };
                line.Add(button, offset < 0 ? 1 : 2);
            }
            var pin = new Switch { IsToggled = !hidden.Contains(tool), AutomationId = $"Pin{tool}" };
            SemanticProperties.SetDescription(pin, "Show " + name);
            pin.Toggled += (_, args) => { if (args.Value) hidden.Remove(tool); else hidden.Add(tool); };
            line.Add(pin, 3);
            Tools.Add(line);
        }
    }

    private async void SaveClicked(object? sender, EventArgs e)
    {
        if (!SaveButton.IsEnabled) return;
        SaveButton.IsEnabled = false;
        var edited = settings with
        {
            Sections = [..cards], Links = [..links], LinkStyle = (DashboardLinkStyle)Math.Max(0, LinkStyleChoice.SelectedIndex),
            Order = [..order], Hidden = [..hidden], RememberNutrition = RememberNutrition.IsToggled,
            ShortcutsCustomized = true,
            Focus = (DailyFocus)Math.Max(0, FocusChoice.SelectedIndex),
            Watch = [..watch], WatchStyle = (DashboardWatchStyle)WatchStyle.SelectedIndex,
            CompactSummary = Compact.IsToggled, HideActivity = !ActivityCard.IsToggled,
            HideGreeting = !Greet.IsToggled, DailyNutritionButton = DailyLink.IsToggled,
            WeeklyBudgetButton = BudgetLink.IsToggled,
            NextMealCard = NextMeal.IsToggled, KitchenCard = Kitchen.IsToggled,
            ShowHealthSummary = HealthSummary.IsToggled,
            WaterInShortcutRow = !WaterByCalories.IsToggled,
            RememberMeals = RememberMeals.IsToggled, AdvisorAlerts = AdvisorAlerts.IsToggled,
            ExpandedMeals = RememberMeals.IsToggled ? settings.ExpandedMeals : null,
            MedicationsExpanded = RememberMeals.IsToggled && settings.MedicationsExpanded,
            ShowNutrients = RememberNutrition.IsToggled && settings.ShowNutrients
        };
        try
        {
            await Task.Run(() => diary.SaveDashboardSettings(edited));
            if (Navigation.NavigationStack.LastOrDefault() == this) await Navigation.PopAsync();
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            await DisplayAlertAsync("Dashboard", "The shortcut changes could not be saved. Try again.", "OK");
        }
        finally { SaveButton.IsEnabled = true; }
    }
}
