using Microsoft.Data.Sqlite;
using CalorieContext.Core;

namespace CalorieContext.Mobile;

// This modal has its own navigation root. Saving food can pop to that root without
// replacing the dashboard date or discarding the comparison underneath it.
internal sealed class ReportDiaryPage : ContentPage
{
    private readonly DiaryStore diary;
    private readonly FoodCatalog catalog;
    private readonly DateOnly date;
    private readonly string? measure;
    private readonly VerticalStackLayout foods = new() { Spacing = 8 };
    private readonly Button water = new() { Text = "Water", FontSize = 14 };
    private bool opening;
    private int version;

    internal ReportDiaryPage(DiaryStore diary, FoodCatalog catalog, DateOnly date, string? measure)
    {
        this.diary = diary;
        this.catalog = catalog;
        this.date = date;
        this.measure = measure;
        Title = "Food diary";
        var title = new Label { Text = date.ToString("D"), FontSize = 20, FontAttributes = FontAttributes.Bold };
        SemanticProperties.SetHeadingLevel(title, SemanticHeadingLevel.Level1);
        var actions = new Grid { ColumnDefinitions = [new(GridLength.Star), new(GridLength.Star)], ColumnSpacing = 6 };
        var add = new Button { Text = "+ Add food", FontSize = 14 };
        add.Clicked += async (_, _) => await Open(() => Task.FromResult<Page>(new FoodSearchPage(diary, catalog, date)));
        water.Clicked += async (_, _) => await Open(() => Task.FromResult<Page>(new WaterPage(diary, date)));
        water.SetDynamicResource(BackgroundColorProperty, "AccentSurface");
        water.SetDynamicResource(Button.TextColorProperty, "Accent");
        actions.Add(add);
        actions.Add(water, 1);
        var close = new Button { Text = "Back to report", AutomationId = "BackToNutrition" };
        close.Clicked += async (_, _) =>
        {
            if (opening) return;
            opening = true;
            try { await Navigation.PopModalAsync(); }
            finally { opening = false; }
        };
        var layout = new Grid { RowDefinitions = [new(GridLength.Star), new(GridLength.Auto)],
            Padding = new Thickness(16, 10), RowSpacing = 8 };
        var body = new VerticalStackLayout { Spacing = 12, Children = { title, actions, foods } };
        layout.Add(new ScrollView { Content = body });
        layout.Add(close, 0, 1);
        Content = layout;
    }

    protected override void OnDisappearing()
    {
        version++;
        base.OnDisappearing();
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        int current = ++version;
        foods.Children.Clear();
        foods.Add(new Label { Text = "Reading meals…" });
        try
        {
            var (plan, amount) = await Task.Run(() => (diary.ReadMealPlan(date), diary.ReadWaterDay(date).Millilitres));
            if (current != version) return;
            water.Text = $"Water · {amount:N0} mL";
            foods.Children.Clear();
            if (measure != null) foods.Add(new Label { Text = $"{measure} by food", FontAttributes = FontAttributes.Bold });
            if (plan.Logged.Count == 0) foods.Add(new Label { Text = "No foods logged." });
            var meals = DiaryEntry.Meals.ToList();
            foreach (var group in plan.Logged.GroupBy(e => e.Meal).OrderBy(g => meals.IndexOf(g.Key)))
            {
                var heading = new Label { Text = group.Key, FontAttributes = FontAttributes.Bold, FontSize = 18 };
                SemanticProperties.SetHeadingLevel(heading, SemanticHeadingLevel.Level2);
                foods.Add(heading);
                foreach (var entry in group)
                {
                    var description = entry.PortionDescription;
                    string value = measure == null ? entry.Energy : Amount(entry.Nutrition, measure);
                    var button = new Button
                    {
                        Text = entry.Name + "   ›\n" + (description == null ? "" : description + "  ·  ") + value,
                        HorizontalOptions = LayoutOptions.Fill, LineBreakMode = LineBreakMode.WordWrap,
                        Padding = new Thickness(10, 10), FontSize = 15
                    };
                    button.SetDynamicResource(BackgroundColorProperty, "AccentSurface");
                    button.SetDynamicResource(Button.TextColorProperty, "Accent");
                    button.Clicked += async (_, _) => await Open(async () =>
                    {
                        CatalogFood? food = entry.FoodId is int id ? await catalog.GetAsync(id) : null;
                        return new EntryPage(diary, date, food, entry, recipeCatalog: catalog);
                    });
                    foods.Add(button);
                    if (entry.Nutrition.Details.Corrections != 0)
                        foods.Add(new Label { FontSize = 13, Text = "User corrected · " +
                            NutritionField.CorrectedNames(entry.Nutrition.Details.Corrections) });
                    if (measure != null)
                    {
                        var correct = new Button { Text = "Correct " + measure, FontSize = 14 };
                        correct.SetDynamicResource(StyleProperty, "SecondaryButton");
                        correct.Clicked += async (_, _) => await Open(() => Task.FromResult<Page>(
                            new NutrientCorrectionPage(diary, entry.Id, measure)));
                        foods.Add(correct);
                    }
                }
            }
            if (plan.Draft.Count > 0)
            {
                foods.Add(new Label { Text = "Planned · not logged", FontSize = 18, FontAttributes = FontAttributes.Bold });
                foreach (var entry in plan.Draft)
                    foods.Add(new Label { Text = $"{entry.Meal}  ·  {entry.Name}  ·  {entry.Energy}" });
            }
        }
        catch (Exception ex) when (ex is SqliteException or IOException or InvalidDataException or FormatException)
        {
            if (current != version) return;
            foods.Children.Clear();
            foods.Add(new Label { Text = "Couldn’t load the foods for this date. Reopen this day to try again." });
        }
    }

    private static string Amount(Nutrition nutrition, string name)
    {
        var field = DiaryNutrient.Macros.Concat(DiaryNutrient.Optional).FirstOrDefault(f => f.Name == name);
        if (name == "Calories") return nutrition.Calories is >= 0 ? Nutrition.FormatCalories(nutrition.Calories) : "Calories missing";
        return field?.Read(nutrition) is double n && double.IsFinite(n) && n >= 0
            ? $"{n:0.###} {field.Unit}" : $"{name} missing";
    }

    private async Task Open(Func<Task<Page>> create)
    {
        if (opening) return;
        opening = true;
        try
        {
            var next = await create();
            if (Navigation.NavigationStack.LastOrDefault() == this) await Navigation.PushAsync(next);
        }
        catch (Exception ex) when (ex is IOException or SqliteException or InvalidDataException)
        { await DisplayAlertAsync("Diary", "Unable to open the food or diary. Try again.", "OK"); }
        finally { opening = false; }
    }
}
