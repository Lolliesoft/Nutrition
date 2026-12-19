using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

public partial class DashboardSettingsPage : ContentPage
{
    private readonly DiaryStore diary;
    private readonly DashboardSettings settings;
    private readonly DashboardShortcut[] order;
    private readonly List<HealthMeasure> watch;
    private readonly HashSet<DashboardShortcut> hidden;

    internal DashboardSettingsPage(DiaryStore diary, DashboardSettings settings)
    {
        this.diary = diary;
        this.settings = settings;
        order = [..settings.Order];
        watch = [..settings.Watch];
        hidden = [..settings.Hidden];
        InitializeComponent();
        WaterByCalories.IsToggled = !settings.WaterInShortcutRow;
        WaterByCalories.Toggled += (_, _) => ShowTools();
        RememberMeals.IsToggled = settings.RememberMeals;
        RememberNutrition.IsToggled = settings.RememberNutrition;
        AdvisorAlerts.IsToggled = settings.AdvisorAlerts;
        Compact.IsToggled = settings.CompactSummary;
        ActivityCard.IsToggled = !settings.HideActivity;
        Greet.IsToggled = !settings.HideGreeting;
        DailyLink.IsToggled = settings.DailyNutritionButton;
        FocusChoice.ItemsSource = Enum.GetNames<DailyFocus>();
        FocusChoice.SelectedIndex = (int)settings.Focus;
        WatchStyle.ItemsSource = new[] { "Standard · two columns", "Compact · single row", "Detailed · trends and goals" };
        WatchStyle.SelectedIndex = (int)settings.WatchStyle;
        ShowWatch();
        ShowTools();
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
            Order = [..order], Hidden = [..hidden], RememberNutrition = RememberNutrition.IsToggled,
            Focus = (DailyFocus)Math.Max(0, FocusChoice.SelectedIndex),
            Watch = [..watch], WatchStyle = (DashboardWatchStyle)WatchStyle.SelectedIndex,
            CompactSummary = Compact.IsToggled, HideActivity = !ActivityCard.IsToggled,
            HideGreeting = !Greet.IsToggled, DailyNutritionButton = DailyLink.IsToggled,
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
