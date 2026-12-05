using System.Globalization;

namespace CalorieContext.Mobile;

public partial class DailyTargetsEditor : ContentView
{
    private DiaryTargets loaded;

    public DailyTargetsEditor()
    {
        InitializeComponent();
        foreach (var input in new[] { CaloriesInput, ProteinInput, CarbsInput, FatInput })
            input.TextChanged += (_, _) => Edited?.Invoke(this, EventArgs.Empty);
    }

    internal event EventHandler? Edited;

    internal void Load(DiaryTargets targets)
    {
        loaded = targets;
        CaloriesInput.Text = targets.Calories?.ToString(CultureInfo.CurrentCulture);
        ProteinInput.Text = targets.Protein?.ToString(CultureInfo.CurrentCulture);
        CarbsInput.Text = targets.Carbs?.ToString(CultureInfo.CurrentCulture);
        FatInput.Text = targets.Fat?.ToString(CultureInfo.CurrentCulture);
    }

    internal bool TryRead(out DiaryTargets targets, out string error)
    {
        targets = default;
        string nutrient;
        if (!DiaryTargets.TryParseOptional(CaloriesInput.Text, loaded.Calories, out var calories))
            nutrient = "calorie";
        else if (!DiaryTargets.TryParseOptional(ProteinInput.Text, loaded.Protein, out var protein))
            nutrient = "protein";
        else if (!DiaryTargets.TryParseOptional(CarbsInput.Text, loaded.Carbs, out var carbs))
            nutrient = "carb";
        else if (!DiaryTargets.TryParseOptional(FatInput.Text, loaded.Fat, out var fat))
            nutrient = "fat";
        else
        {
            targets = new DiaryTargets(calories, protein, carbs, fat);
            error = "";
            return true;
        }

        error = $"Enter a {nutrient} target greater than zero, or leave it blank.";
        return false;
    }
}
