using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using CalorieContext.Core;

namespace NutritionDiary.Wpf;

public partial class MainWindow
{
    private const int ProblemFoodsLibrary = 5;

    void HealthDashboard_Click(object sender, RoutedEventArgs e)
    {
        if (!ready) return;
        Run(() =>
        {
            var date = DateOnly.FromDateTime(Day.SelectedDate ?? DateTime.Today);
            var dashboard = new HealthDashboardWindow(this, S, date, healthProfile, owner =>
            {
                Run(() => ShowHealthAdvisor(owner));
                return healthProfile;
            });
            if (dashboard.ShowDialog() == true && dashboard.OpenDiaryDate is DateOnly selected)
            {
                DiaryTabs.SelectedIndex = 0;
                Day.SelectedDate = selected.ToDateTime(TimeOnly.MinValue);
            }
        });
    }

    FoodHealthContext FoodHealthFor(string date, Food food) => FoodHealthForDay(date, food, []);

    FoodHealthContext FoodHealthForDay(string date, Food food, IReadOnlyList<DiaryEntry> planned)
    {
        var goals = new ReportStorage(S.TargetDatabase).ReadGoals();
        var diaryEntries = healthProfile.Enabled || goals.Length != 0 ? S.Entries(date) : [];
        diaryEntries.AddRange(planned);
        var logged = healthProfile.Enabled ? HealthIntegration.Convert(Nutrients.Sum(diaryEntries.Select(entry => entry.Nutrition))) : null;
        var diaryDate = DateOnly.ParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture);
        Action<bool>? mark = healthProfile.UsesProblemFoods ? marked =>
        {
            S.SetFoodTrigger(food, marked);
            if (libraryMode == ProblemFoodsLibrary)
                Dispatcher.BeginInvoke(new Action(() => { if (ready && libraryMode == ProblemFoodsLibrary) Run(Search); }));
        } : null;
        var facts = S.HealthFacts(food);
        var safety = FoodSafety.Assess(healthProfile.FoodSafety, S.FoodSafetyEvidenceFor(food, facts));
        return new(healthProfile, logged, diaryDate, S.IsFoodTrigger(food), mark, facts, safety)
        {
            DayGoals = goals.Length > 0 ? WindowsGoalDay.Create(date, goals, diaryEntries) : null,
            MealCarbs = healthProfile.Diabetes && healthProfile.MealCarbohydrateBudget is not null
                ? diaryEntries.GroupBy(entry => entry.Meal).ToDictionary(group => group.Key, group => Nutrients.Sum(group.Select(entry => entry.Nutrition)).Carbs)
                : null
        };
    }

    void ChangeProblemMark(Food food, bool marked)
    {
        S.SetFoodTrigger(food, marked);
        if (libraryMode == ProblemFoodsLibrary) Search();
        Status.Text = marked ? $"Added {food.Name} to Problem Foods." : $"Removed {food.Name} from Problem Foods.";
    }

    void ShowProblemFoods_Click(object sender, RoutedEventArgs e)
    {
        if (!ready) return;
        Run(() => { DiaryTabs.SelectedIndex = 0; SetLibrary(ProblemFoodsLibrary); });
    }

    void RenderProblemFoods(string query)
    {
        var marks = S.ProblemFoods();
        var words = query.Split(' ', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        int displayed = 0;
        foreach (var mark in marks)
        {
            if (!words.All(word => mark.Name.Contains(word, StringComparison.CurrentCultureIgnoreCase))) continue;
            var item = new TreeViewItem
            {
                Header = mark.Food is Food food ? $"{mark.Name}  •  {food.Source}" : $"{mark.Name}  •  Unavailable in the current catalog",
                Tag = (object?)mark.Food ?? mark
            };
            MarkHeader(item);
            LibraryTree.Items.Add(item);
            displayed++;
        }
        ResultCount.Text = marks.Count == 0 ? "Use a food’s menu to mark it as a problem food."
            : $"{displayed:N0} of {marks.Count:N0} problem foods";
    }

    void EditFoodLabel(Food food, Serving? serving)
    {
        var existing = S.UserFoodLabel(food);
        double basis = serving?.Amount ?? food.Reference;
        string ForSelectedServing(double? amount) => (amount * (basis / food.Reference))?.ToString(CultureInfo.CurrentCulture) ?? "";
        var dialog = new InputDialog(this, $"Food label — {food.Name}",
        [
            ("basis", $"Serving amount on the label ({food.Unit})", basis.ToString(CultureInfo.CurrentCulture)),
            ("added", "Added sugars per label serving (g, optional)", ForSelectedServing(existing?.AddedSugars)),
            ("potassium", "Potassium per label serving (mg, optional)", ForSelectedServing(existing?.Potassium)),
            ("phosphorus", "Phosphorus per label serving (mg, optional)", ForSelectedServing(existing?.Phosphorus)),
            ("ingredients", "Ingredient list from the label (optional)", existing?.Ingredients ?? "")
        ]);
        if (dialog.ShowDialog() != true) return;

        double? added = Optional(dialog.Get("added"), "added sugars");
        double? potassium = Optional(dialog.Get("potassium"), "potassium");
        double? phosphorus = Optional(dialog.Get("phosphorus"), "phosphorus");
        if (added is not null || potassium is not null || phosphorus is not null)
        {
            double factor = food.Reference / Number(dialog.Get("basis"), "label serving amount", positive: true);
            if (!double.IsFinite(factor) || factor <= 0)
                throw new ArgumentException("The label serving amount is outside the supported range.");
            added *= factor;
            potassium *= factor;
            phosphorus *= factor;
        }
        S.SaveFoodLabel(food, added, dialog.Get("ingredients"), potassium, phosphorus);
        Status.Text = $"Saved label details for {food.Name}.";
    }
}
