using Microsoft.Data.Sqlite;
using Microsoft.Maui.Controls.Shapes;

namespace CalorieContext.Mobile;

public partial class SmartPlanPage : ContentPage
{
    private readonly DiaryStore diary;
    private readonly FoodCatalog catalog;
    private readonly DateOnly day;
    private readonly Dictionary<string, MealChoice> choices = [];
    private SmartMealPlan? source;
    private SmartPreview? preview;
    private bool saving;
    private int generation;

    internal SmartPlanPage(DiaryStore diary, FoodCatalog catalog, DateOnly day)
    {
        this.diary = diary;
        this.catalog = catalog;
        this.day = day;
        InitializeComponent();
        DateHeading.Text = day.ToString("ddd, MMM d, yyyy");
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (source == null) await LoadAsync();
    }

    protected override void OnDisappearing()
    {
        generation++;
        base.OnDisappearing();
    }

    private async Task LoadAsync()
    {
        int request = ++generation;
        Proposal.IsVisible = Library.IsVisible = Save.IsEnabled = false;
        source = null;
        Status.Text = "Finding recipes…";
        try
        {
            var result = await Task.Run(() =>
            {
                var data = diary.ReadSmartPlan(day, DateOnly.FromDateTime(DateTime.Today));
                return (data, picks: data.Suggest());
            });
            if (request != generation) return;
            source = result.data;
            Rows.Clear();
            choices.Clear();
            Save.IsVisible = source.OpenMeals.Length > 0 && source.Recipes.Count > 0;
            if (source.OpenMeals.Length == 0)
            {
                Status.Text = "All four meals already have logged or planned foods. Your day is unchanged.";
                return;
            }
            if (source.Recipes.Count == 0)
            {
                Status.Text = "Save a recipe to start planning. You can build one or import it from a link.";
                Library.IsVisible = true;
                return;
            }
            Status.Text = "Choose or skip each open meal. Logged and planned meals stay in place.";
            if (result.picks.Length == 0)
                Status.Text += " No automatic picks fit the available recipes and checks. You can still choose manually.";
            foreach (var pick in result.picks) choices[pick.Meal] = pick;
            foreach (string meal in source.OpenMeals) Rows.Add(MealRow(meal, source.Recipes));
            Proposal.IsVisible = true;
            UpdatePreview();
        }
        catch (Exception ex) when (ex is InvalidDataException or SqliteException)
        {
            if (request == generation) Status.Text = "Couldn’t load this plan. Reopen it to try again.";
        }
    }

    private View MealRow(string meal, IReadOnlyList<Recipe> recipes)
    {
        var selected = choices.GetValueOrDefault(meal);
        var picker = new Picker { Title = meal, AutomationId = "Pick" + meal, FontSize = 16 };
        picker.Items.Add("Skip this meal");
        foreach (var recipe in recipes) picker.Items.Add((recipe.Info.Favorite ? "★ " : "") + recipe.Name);
        picker.SelectedIndex = selected == null ? 0 : recipes.ToList().IndexOf(selected.Recipe) + 1;
        SemanticProperties.SetDescription(picker, meal + " recipe");
        var minus = Step("−", "Decrease");
        var plus = Step("+", "Increase");
        var amount = new Label { HorizontalTextAlignment = TextAlignment.Center, VerticalOptions = LayoutOptions.Center, FontSize = 15 };
        var portions = new Grid { ColumnDefinitions = [new(48), new(GridLength.Star), new(48)] };
        portions.Add(minus, 0);
        portions.Add(amount, 1);
        portions.Add(plus, 2);
        var detail = new Label { FontSize = 14 };
        detail.SetDynamicResource(StyleProperty, "Caption");
        var card = new Border
        {
            Padding = new Thickness(12, 10), StrokeShape = new RoundRectangle { CornerRadius = 16 },
            Content = new VerticalStackLayout
            {
                Spacing = 4, Children = { new Label { Text = meal, FontAttributes = FontAttributes.Bold }, picker, portions, detail }
            }
        };
        card.SetDynamicResource(BackgroundColorProperty, "CardSurface");
        card.SetDynamicResource(Border.StrokeProperty, "CardStroke");
        picker.SelectedIndexChanged += (_, _) => Change(picker.SelectedIndex <= 0 ? null :
            new(meal, recipes[picker.SelectedIndex - 1], 1));
        minus.Clicked += (_, _) => StepBy(-0.25);
        plus.Clicked += (_, _) => StepBy(0.25);
        Show(selected);
        return card;

        Button Step(string text, string action)
        {
            var button = new Button { Text = text, AutomationId = action + meal };
            button.SetDynamicResource(StyleProperty, "DateStep");
            SemanticProperties.SetDescription(button, $"{action} {meal} servings");
            return button;
        }
        void StepBy(double delta)
        {
            if (choices.TryGetValue(meal, out var pick))
                Change(pick with { Servings = Math.Clamp(pick.Servings + delta, 0.25, 10) });
        }
        void Change(MealChoice? pick)
        {
            if (pick == null) choices.Remove(meal);
            else choices[meal] = pick;
            Show(pick);
            UpdatePreview();
        }
        void Show(MealChoice? pick)
        {
            portions.IsVisible = detail.IsVisible = pick != null;
            if (pick == null) return;
            minus.IsEnabled = pick.Servings > 0.25;
            plus.IsEnabled = pick.Servings < 10;
            amount.Text = Recipe.DescribeServings(pick.Servings);
            var recipe = pick.Recipe;
            detail.Text = new RecipePlanPreview(source!.Existing.Project(),
                recipe.ForPortion(recipe.BatchNutrition, pick.Servings, PortionUnit.Servings)).Description;
        }
    }

    private MealChoice[] Selections() => source!.OpenMeals.Where(choices.ContainsKey).Select(m => choices[m]).ToArray();

    private void UpdatePreview()
    {
        try
        {
            preview = source!.Preview(Selections());
            var totals = preview.Totals;
            var energy = PlanMetric.Calories.Impact(totals.Calories);
            Energy.Text = $"{energy.Amount} · {energy.Balance}";
            MacroTotals.Totals = DiaryNutrientTotal.ForFoods(
                source.Existing.ProjectedEntries().Concat(preview.Additions), DiaryNutrient.Macros);
            var gaps = preview.Supplies.Where(s => !s.Ready).Select(s => $"{s.Name} · {s.Detail}").ToArray();
            Supplies.Text = gaps.Length > 0 ? string.Join("\n", gaps) :
                preview.Supplies.Length == 0 ? "No ingredients selected" : "All listed ingredients on hand";
            Advisor.Text = preview.Advisor.Alerts.Count > 0 ? preview.Advisor.Heading : "Health Advisor · View checks";
            Advisor.SetDynamicResource(Button.TextColorProperty, preview.Advisor.Alerts.Count > 0 ? "HealthAlert" : "HealthInfo");
            Save.IsEnabled = choices.Count > 0;
            Save.Text = choices.Count == 1 ? "Save 1 meal to draft" : $"Save {choices.Count} meals to draft";
        }
        catch (InvalidDataException)
        {
            preview = null;
            Save.IsEnabled = false;
            Energy.Text = "Check selected portions";
            MacroTotals.Totals = null;
            Supplies.Text = Advisor.Text = "";
        }
    }

    private async void LibraryClicked(object? sender, EventArgs e)
    {
        source = null;
        await Navigation.PushAsync(new RecipeLibraryPage(diary, catalog, day, null, EntryDestination.Draft));
    }

    private async void AdvisorClicked(object? sender, EventArgs e)
    {
        if (preview == null) return;
        await DisplayAlertAsync("Health Advisor", (preview.Advisor.Report.Length == 0
            ? "No applicable checks to show." : preview.Advisor.Report) +
            "\n\nReview the ingredients and original labels. Missing information limits these checks.", "Close");
    }

    private async void SaveClicked(object? sender, EventArgs e)
    {
        if (saving || preview == null || source == null || choices.Count == 0) return;
        saving = true;
        Proposal.IsEnabled = Save.IsEnabled = false;
        try
        {
            if (preview.Advisor.Alerts.Count > 0 &&
                !await DisplayAlertAsync("Review before saving", string.Join("\n\n", preview.Advisor.Alerts), "Save to draft", "Go back"))
                return;
            var selected = Selections();
            bool saved = await Task.Run(() => diary.TrySaveSmartPlan(source, selected, DateOnly.FromDateTime(DateTime.Today)));
            if (!ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this)) return;
            if (saved) await Navigation.PopAsync();
            else
            {
                await DisplayAlertAsync("Plan changed", "Nothing was saved. Review the updated suggestions.", "Reload");
                await LoadAsync();
            }
        }
        catch (Exception ex) when (ex is InvalidDataException or SqliteException)
        {
            await DisplayAlertAsync("Couldn’t save", "Check your plan and try again.", "Close");
        }
        finally
        {
            saving = false;
            Proposal.IsEnabled = true;
            Save.IsEnabled = choices.Count > 0 && preview != null;
        }
    }
}
