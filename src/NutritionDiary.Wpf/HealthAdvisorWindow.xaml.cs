using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using CalorieContext.Core;

namespace NutritionDiary.Wpf;

internal sealed partial class HealthAdvisorWindow : Window
{
    private readonly HealthNutrition? dailyNutrition, portionNutrition;
    private readonly string? foodName;
    private readonly FoodSafetyEvidence? foodSafetyEvidence;
    private readonly MealCarbohydrates? meal;
    private readonly bool isProblemFood;
    private readonly (CheckBox Control, FoodAllergens Allergen)[] allergenChoices;

    public HealthProfile Profile { get; private set; }

    public HealthAdvisorWindow(Window owner, HealthProfile profile, Nutrients? total, long waterMillilitres, DateTime date,
        Nutrients? selected, string? selectedName, string? portionDescription, bool openPortion,
        FoodHealthEvidence? portionEvidence = null, string? oxalateSummary = null, FoodSafetyEvidence? foodSafetyEvidence = null,
        MealCarbohydrates? meal = null, bool isProblemFood = false)
    {
        InitializeComponent();
        Owner = owner;
        MaxHeight = SystemParameters.WorkArea.Height;
        Profile = profile;
        dailyNutrition = total is null ? null : HealthIntegration.Convert(total);
        portionNutrition = selected is null ? null : HealthIntegration.Convert(selected, portionEvidence);
        foodName = selectedName;
        this.foodSafetyEvidence = foodSafetyEvidence;
        this.meal = meal;
        this.isProblemFood = isProblemFood;
        allergenChoices =
        [
            (MilkAllergyCheck, FoodAllergens.Milk), (EggAllergyCheck, FoodAllergens.Egg),
            (FishAllergyCheck, FoodAllergens.Fish), (ShellfishAllergyCheck, FoodAllergens.Crustaceans),
            (TreeNutAllergyCheck, FoodAllergens.TreeNuts), (PeanutAllergyCheck, FoodAllergens.Peanut),
            (WheatAllergyCheck, FoodAllergens.Wheat), (SoyAllergyCheck, FoodAllergens.Soy), (SesameAllergyCheck, FoodAllergens.Sesame)
        ];
        foreach (var (control, allergen) in allergenChoices)
            control.IsChecked = profile.Allergens.HasFlag(allergen);

        LiverCheck.IsChecked = profile.Liver;
        StonesCheck.IsChecked = profile.Stones;
        HeartCheck.IsChecked = profile.Cardiovascular;
        DiabetesCheck.IsChecked = profile.Diabetes;
        DigestiveCheck.IsChecked = profile.Digestive;
        BloodPressureCheck.IsChecked = profile.HighBloodPressure;
        RefluxCheck.IsChecked = profile.Reflux;
        LactoseCheck.IsChecked = profile.LactoseIntolerance;
        LipidsCheck.IsChecked = profile.Hyperlipidemia;
        GoutCheck.IsChecked = profile.Gout;
        IbsCheck.IsChecked = profile.Ibs;
        IbdCheck.IsChecked = profile.Ibd;
        CkdCheck.IsChecked = profile.ChronicKidneyDisease;
        DysphagiaCheck.IsChecked = profile.Dysphagia;
        PkuCheck.IsChecked = profile.Pku;
        AlcoholAlertsCheck.IsChecked = profile.FoodSafety.AlcoholicBeverages;
        ProcessedMeatAlertsCheck.IsChecked = profile.FoodSafety.ProcessedMeat;
        FdaNoticesCheck.IsChecked = profile.FoodSafety.FdaAdditiveNotices;
        TransFatCheck.IsChecked = profile.FoodSafety.PartiallyHydrogenatedOils;
        CeliacCheck.IsChecked = profile.FoodSafety.CeliacDisease;
        CaffeineCheck.IsChecked = profile.FoodSafety.CaffeineSleep;
        Red40Check.IsChecked = profile.FoodSafety.Watch.HasFlag(IngredientWatch.Red40);
        HfcsCheck.IsChecked = profile.FoodSafety.Watch.HasFlag(IngredientWatch.HighFructoseCornSyrup);
        AspartameCheck.IsChecked = profile.FoodSafety.Watch.HasFlag(IngredientWatch.Aspartame);
        StoneBox.SelectedItem = StoneBox.Items.OfType<ComboBoxItem>().FirstOrDefault(item => Equals(item.Tag, profile.Stone))
            ?? StoneBox.Items[0];
        DiabetesTypeBox.SelectedItem = DiabetesTypeBox.Items.OfType<ComboBoxItem>().FirstOrDefault(item => Equals(item.Tag, profile.DiabetesType))
            ?? DiabetesTypeBox.Items[0];
        SodiumBox.Text = TargetText(profile.SodiumBudget);
        FatBox.Text = TargetText(profile.SaturatedFatBudget);
        CalciumBox.Text = TargetText(profile.CalciumTarget);
        CarbBox.Text = TargetText(profile.CarbohydrateBudget);
        MealCarbBox.Text = TargetText(profile.MealCarbohydrateBudget);
        KidneyProteinBox.Text = TargetText(profile.KidneyProteinBudget);
        KidneyPotassiumBox.Text = TargetText(profile.KidneyPotassiumBudget);
        KidneyPhosphorusBox.Text = TargetText(profile.KidneyPhosphorusBudget);
        FoodLevelBox.Text = profile.IddsiFoodLevel?.ToString(CultureInfo.CurrentCulture) ?? "";
        DrinkLevelBox.Text = profile.IddsiDrinkLevel?.ToString(CultureInfo.CurrentCulture) ?? "";
        SwallowNotesBox.Text = profile.SwallowingInstructions ?? "";

        DiaryDate.Text = date.ToString("D", CultureInfo.CurrentCulture);
        WaterSummary.Text = $"Water logged: {DiaryWaterStorage.Format(waterMillilitres)}";
        OxalateSummary.Text = oxalateSummary;
        DiaryEmpty.Visibility = dailyNutrition is null ? Visibility.Visible : Visibility.Collapsed;
        PortionName.Text = selectedName ?? "Food portion";
        PortionAmount.Text = portionDescription;
        PortionAmount.Visibility = portionDescription is null ? Visibility.Collapsed : Visibility.Visible;
        foreach (var reference in HealthAdvisor.References)
            ReferenceList.Children.Add(HealthGuidanceView.ReferenceLink(reference));

        foreach (var checkBox in new[] { LiverCheck, StonesCheck, HeartCheck, DiabetesCheck, DigestiveCheck, BloodPressureCheck, RefluxCheck, LactoseCheck,
            LipidsCheck, GoutCheck, IbsCheck, IbdCheck, CkdCheck, DysphagiaCheck, PkuCheck,
            AlcoholAlertsCheck, ProcessedMeatAlertsCheck, FdaNoticesCheck, TransFatCheck, CeliacCheck, CaffeineCheck, Red40Check, HfcsCheck, AspartameCheck }
            .Concat(allergenChoices.Select(choice => choice.Control)))
        {
            checkBox.Checked += (_, _) => UpdatePreview();
            checkBox.Unchecked += (_, _) => UpdatePreview();
        }
        foreach (var field in new[] { SodiumBox, FatBox, CalciumBox, CarbBox, MealCarbBox, KidneyProteinBox, KidneyPotassiumBox,
            KidneyPhosphorusBox, FoodLevelBox, DrinkLevelBox, SwallowNotesBox })
            field.TextChanged += (_, _) => UpdatePreview();
        StoneBox.SelectionChanged += (_, _) => UpdatePreview();
        DiabetesTypeBox.SelectionChanged += (_, _) => UpdatePreview();

        SaveProfileButton.Click += (_, _) =>
        {
            if (UpdatePreview() is not HealthProfile candidate) return;
            Profile = candidate;
            DialogResult = true;
        };
        AdvisorTabs.SelectedItem = openPortion ? PortionTab : profile.Enabled ? DiaryTab : profile.FoodSafety.Enabled ? FoodSafetyTab : ProfileTab;
        UpdatePreview();
    }

    private HealthProfile? UpdatePreview()
    {
        HealthProfile candidate;
        try
        {
            candidate = new HealthProfile(LiverCheck.IsChecked == true, StonesCheck.IsChecked == true,
                DigestiveCheck.IsChecked == true, StoneBox.SelectedItem is ComboBoxItem { Tag: StoneType stone } ? stone : StoneType.Unknown,
                ReadTarget(SodiumBox, "sodium budget"), ReadTarget(FatBox, "saturated fat budget"),
                ReadTarget(CalciumBox, "dietary calcium target"))
            {
                Cardiovascular = HeartCheck.IsChecked == true,
                Diabetes = DiabetesCheck.IsChecked == true,
                HighBloodPressure = BloodPressureCheck.IsChecked == true,
                Reflux = RefluxCheck.IsChecked == true,
                LactoseIntolerance = LactoseCheck.IsChecked == true,
                CarbohydrateBudget = ReadTarget(CarbBox, "total carbohydrate budget"),
                MealCarbohydrateBudget = ReadTarget(MealCarbBox, "carbohydrate budget per meal or snack"),
                DiabetesType = DiabetesTypeBox.SelectedItem is ComboBoxItem { Tag: DiabetesKind kind } ? kind : DiabetesKind.Unspecified,
                Hyperlipidemia = LipidsCheck.IsChecked == true,
                Gout = GoutCheck.IsChecked == true,
                Ibs = IbsCheck.IsChecked == true,
                Ibd = IbdCheck.IsChecked == true,
                ChronicKidneyDisease = CkdCheck.IsChecked == true,
                KidneyProteinBudget = ReadTarget(KidneyProteinBox, "daily protein maximum", "Care plans"),
                KidneyPotassiumBudget = ReadTarget(KidneyPotassiumBox, "daily potassium maximum", "Care plans"),
                KidneyPhosphorusBudget = ReadTarget(KidneyPhosphorusBox, "daily phosphorus maximum", "Care plans"),
                Allergens = allergenChoices.Where(choice => choice.Control.IsChecked == true)
                    .Aggregate(FoodAllergens.None, (selected, choice) => selected | choice.Allergen),
                Dysphagia = DysphagiaCheck.IsChecked == true,
                IddsiFoodLevel = ReadLevel(FoodLevelBox, "food", 3, 7),
                IddsiDrinkLevel = ReadLevel(DrinkLevelBox, "drink", 0, 4),
                SwallowingInstructions = string.IsNullOrWhiteSpace(SwallowNotesBox.Text) ? null : SwallowNotesBox.Text.Trim(),
                Pku = PkuCheck.IsChecked == true,
                FoodSafety = new(AlcoholAlertsCheck.IsChecked == true, ProcessedMeatAlertsCheck.IsChecked == true, FdaNoticesCheck.IsChecked == true,
                    (Red40Check.IsChecked == true ? IngredientWatch.Red40 : IngredientWatch.None) |
                    (HfcsCheck.IsChecked == true ? IngredientWatch.HighFructoseCornSyrup : IngredientWatch.None) |
                    (AspartameCheck.IsChecked == true ? IngredientWatch.Aspartame : IngredientWatch.None))
                {
                    PartiallyHydrogenatedOils = TransFatCheck.IsChecked == true,
                    CeliacDisease = CeliacCheck.IsChecked == true,
                    CaffeineSleep = CaffeineCheck.IsChecked == true
                }
            };
        }
        catch (ArgumentException ex)
        {
            ProfileError.Text = ex.Message;
            ProfileError.Visibility = Visibility.Visible;
            SaveProfileButton.IsEnabled = false;
            DiaryGuidance.ShowMessage(ex.Message);
            PortionGuidance.ShowMessage(ex.Message);
            return null;
        }

        ProfileError.Visibility = Visibility.Collapsed;
        SaveProfileButton.IsEnabled = true;
        OxalateSummary.Visibility = candidate.Stones && !string.IsNullOrWhiteSpace(OxalateSummary.Text)
            ? Visibility.Visible : Visibility.Collapsed;
        if (!candidate.Enabled)
            DiaryGuidance.ShowMessage("Choose a condition or food allergy to see daily guidance.");
        else
            DiaryGuidance.ShowNotes(HealthAdvisor.Evaluate(candidate, dailyNutrition, daily: true));

        if (portionNutrition is null)
            PortionGuidance.ShowMessage(foodName is null ? "Choose a food in the library to review its portion."
                : "Choose a serving and enter a positive quantity in the food library.");
        else
        {
            var logged = dailyNutrition ?? HealthIntegration.Convert(Nutrients.Sum([]));
            var checks = HealthAdvisor.CheckPortion(candidate, logged, portionNutrition, foodName ?? "", isProblemFood, foodSafetyEvidence, meal);
            IReadOnlyList<HealthNote> notes = [.. checks.OrderByDescending(check => check.Status)
                .Select(check => new HealthNote(check.Condition, check.Label, check.Reason)),
                .. HealthAdvisor.Evaluate(candidate, portionNutrition, foodName: foodName)];
            if (foodSafetyEvidence is not null)
                notes = [.. notes, .. FoodSafety.Assess(candidate.FoodSafety, foodSafetyEvidence).Notes()];
            if (notes.Count > 0)
                PortionGuidance.ShowNotes(notes);
            else
                PortionGuidance.ShowMessage(candidate.HasFoodGuidance
                    ? "The available product record returned zero matches for your selected food alerts."
                    : "Choose a condition or a food safety alert to see guidance.");
        }
        return candidate;
    }

    private static string TargetText(double? value) => value?.ToString(CultureInfo.CurrentCulture) ?? "";

    private static double? ReadTarget(TextBox field, string label, string tab = "Profile")
    {
        if (string.IsNullOrWhiteSpace(field.Text)) return null;
        if (!double.TryParse(field.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out double value) ||
            !double.IsFinite(value) || value <= 0)
            throw new ArgumentException($"Enter a positive {label} on the {tab} tab or leave it blank.");
        return value;
    }

    private static int? ReadLevel(TextBox field, string label, int minimum, int maximum)
    {
        if (string.IsNullOrWhiteSpace(field.Text)) return null;
        if (!int.TryParse(field.Text, NumberStyles.Integer, CultureInfo.CurrentCulture, out int value) || value < minimum || value > maximum)
            throw new ArgumentException($"Enter an IDDSI {label} level from {minimum} to {maximum} on the Care plans tab or leave it blank.");
        return value;
    }
}
