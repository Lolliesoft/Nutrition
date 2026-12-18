using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

public partial class DashboardSettingsPage : ContentPage
{
    private readonly DiaryStore diary;
    private readonly DashboardSettings settings;
    private readonly DashboardShortcut[] order;
    private readonly HashSet<DashboardShortcut> hidden;

    internal DashboardSettingsPage(DiaryStore diary, DashboardSettings settings)
    {
        this.diary = diary;
        this.settings = settings;
        order = [..settings.Order];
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
        ShowTools();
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
