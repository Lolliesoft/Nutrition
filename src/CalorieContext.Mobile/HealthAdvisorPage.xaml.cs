using System.Globalization;
using CalorieContext.Core;
using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

public partial class HealthAdvisorPage : ContentPage
{
    private readonly DiaryStore diary;
    private readonly HealthAdvisorSettings original;
    private readonly Action<HealthAdvisorSettings>? updateDraft;
    private readonly (Button Tab, View Content)[] sections;
    private readonly Dictionary<FoodAllergens, CheckBox> allergenOptions = [];
    private readonly Dictionary<CareCondition, CheckBox> conditionOptions = [];
    private readonly Dictionary<IngredientWatch, CheckBox> watchOptions = [];
    private readonly CheckBox alcohol;
    private readonly CheckBox processedMeat;
    private readonly CheckBox fdaNotices;
    private readonly CheckBox hydrogenatedOils;
    private readonly CheckBox caffeine;

    private async void ReadDisclaimer(object? sender, EventArgs e)
    {
        if (sender is not Button button || !button.IsEnabled || Navigation.NavigationStack.LastOrDefault() != this) return;
        button.IsEnabled = false;
        try { await Navigation.PushAsync(new AboutPolicyPage(AboutTopic.Disclaimer)); }
        finally { button.IsEnabled = true; }
    }

    internal HealthAdvisorPage(DiaryStore diary, HealthAdvisorSettings settings, Action<HealthAdvisorSettings>? updateDraft = null)
    {
        this.diary = diary;
        original = settings;
        this.updateDraft = updateDraft;
        InitializeComponent();
        if (updateDraft is not null) SaveButton.Text = "Use in profile";
        ProfileKeyboard.Attach(this, SectionsScroll);
        sections = [(DailyTab, AdvisorEditor), (CareTab, CareSection), (LabelsTab, LabelsSection), (SafetyTab, SafetySection)];
        AdvisorEditor.Load(settings);
        AdvisorEditor.Edited += (_, _) => SettingsError.IsVisible = false;
        KidneySwitch.IsToggled = KidneyLimits.IsVisible = settings.Kidney.Enabled;
        PotassiumLimit.Text = settings.Kidney.PotassiumMaximum?.ToString(CultureInfo.CurrentCulture);
        PhosphorusLimit.Text = settings.Kidney.PhosphorusMaximum?.ToString(CultureInfo.CurrentCulture);
        ProteinLimit.Text = settings.Kidney.ProteinMaximum?.ToString(CultureInfo.CurrentCulture);
        KidneySwitch.Toggled += (_, args) =>
        {
            KidneyLimits.IsVisible = args.Value;
            SettingsError.IsVisible = false;
        };
        foreach (var limit in new[] { PotassiumLimit, PhosphorusLimit, ProteinLimit })
            limit.TextChanged += (_, _) => SettingsError.IsVisible = false;

        GlutenSwitch.IsToggled = settings.Labels.Gluten;
        LoadAllergens(settings.Labels.Allergens);
        LoadConditions(settings.Care);
        var safety = settings.Care.Safety;
        alcohol = AddOption(SafetyAlerts, "Alcoholic beverages", "AdvisorAlcohol", safety.AlcoholicBeverages);
        processedMeat = AddOption(SafetyAlerts, "Processed meat", "AdvisorProcessedMeat", safety.ProcessedMeat);
        fdaNotices = AddOption(SafetyAlerts, "U.S. FDA additive notices for Red 3 and BVO", "AdvisorFdaNotices", safety.FdaAdditiveNotices);
        hydrogenatedOils = AddOption(SafetyAlerts, "Partially hydrogenated oils", "AdvisorHydrogenatedOils", safety.PartiallyHydrogenatedOils);
        caffeine = AddOption(DietaryOptions, "Caffeine and sleep", "AdvisorCaffeineSleep", safety.CaffeineSleep);
        watchOptions[IngredientWatch.Red40] = AddOption(IngredientOptions, "Red 40 (Allura Red AC)", "AdvisorWatchRed40",
            safety.Watch.HasFlag(IngredientWatch.Red40));
        watchOptions[IngredientWatch.HighFructoseCornSyrup] = AddOption(IngredientOptions,
            "High-fructose corn syrup when added sugars are reported", "AdvisorWatchHfcs", safety.Watch.HasFlag(IngredientWatch.HighFructoseCornSyrup));
        watchOptions[IngredientWatch.Aspartame] = AddOption(IngredientOptions, "Aspartame", "AdvisorWatchAspartame",
            safety.Watch.HasFlag(IngredientWatch.Aspartame));
        KidneyReference.CommandParameter = HealthAdvisor.KidneySource;
        AllergyReference.CommandParameter = HealthAdvisor.AllergySource;
        GlutenReference.CommandParameter = FoodSafety.CeliacSource;
        SwallowingReference.CommandParameter = new HealthReference("IDDSI framework", "https://www.iddsi.org/standards/framework");
        SelectSection(updateDraft is null ? DailyTab : CareTab);
    }

    private async void TabClicked(object? sender, EventArgs e)
    {
        if (sender is Button tab)
        {
            SelectSection(tab);
            await SectionsScroll.ScrollToAsync(0, 0, animated: false);
        }
    }

    private void SelectSection(Button selected)
    {
        foreach (var (tab, content) in sections)
        {
            bool active = tab == selected;
            content.IsVisible = active;
            tab.SetDynamicResource(BackgroundColorProperty, active ? "Accent" : "AccentSurface");
            tab.SetDynamicResource(Button.TextColorProperty, active ? "AccentText" : "Accent");
            SemanticProperties.SetDescription(tab, active ? $"{tab.Text}, selected" : tab.Text);
        }
    }

    private void LoadAllergens(FoodAllergens selected)
    {
        (FoodAllergens Allergen, string Label)[] options =
        [
            (FoodAllergens.Milk, "Milk"), (FoodAllergens.Egg, "Egg"), (FoodAllergens.Fish, "Fish"),
            (FoodAllergens.Crustaceans, "Crustacean shellfish"), (FoodAllergens.TreeNuts, "Tree nuts"),
            (FoodAllergens.Peanut, "Peanut"), (FoodAllergens.Wheat, "Wheat"), (FoodAllergens.Soy, "Soy"),
            (FoodAllergens.Sesame, "Sesame")
        ];
        foreach (var (allergen, label) in options)
            allergenOptions.Add(allergen, AddOption(AllergenOptions, label, $"AdvisorAllergen{allergen}", selected.HasFlag(allergen)));
    }

    private void LoadConditions(AdvisorCareSettings settings)
    {
        (CareCondition Condition, string Label)[] options =
        [
            (CareCondition.Hyperlipidemia, "High cholesterol or triglycerides"), (CareCondition.Gout, "Gout"),
            (CareCondition.Ibs, "Irritable bowel syndrome (IBS)"), (CareCondition.Ibd, "Inflammatory bowel disease (IBD)"),
            (CareCondition.Pku, "Phenylketonuria (PKU)")
        ];
        foreach (var (condition, label) in options)
            conditionOptions.Add(condition, AddOption(ConditionOptions, label, $"Advisor{condition}", settings.Conditions.HasFlag(condition)));
        var dysphagia = AddOption(SwallowingOption, "Dysphagia", "AdvisorDysphagia", settings.Conditions.HasFlag(CareCondition.Dysphagia));
        conditionOptions.Add(CareCondition.Dysphagia, dysphagia);
        SwallowingFields.IsVisible = dysphagia.IsChecked;
        dysphagia.CheckedChanged += (_, args) => SwallowingFields.IsVisible = args.Value;
        FoodLevel.ItemsSource = new[] { "Unspecified", "3", "4", "5", "6", "7" };
        DrinkLevel.ItemsSource = new[] { "Unspecified", "0", "1", "2", "3", "4" };
        FoodLevel.SelectedIndex = settings.FoodLevel is int food ? food - 2 : 0;
        DrinkLevel.SelectedIndex = settings.DrinkLevel is int drink ? drink + 1 : 0;
        Preparation.Text = settings.Preparation;
    }

    private static CheckBox AddOption(VerticalStackLayout group, string label, string automationId, bool selected)
    {
        var check = new CheckBox { IsChecked = selected, AutomationId = automationId };
        check.SetDynamicResource(CheckBox.ColorProperty, "Accent");
        SemanticProperties.SetDescription(check, label);
        var caption = new Label { Text = label, VerticalOptions = LayoutOptions.Center };
        AutomationProperties.SetIsInAccessibleTree(caption, false);
        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, _) => check.IsChecked = !check.IsChecked;
        caption.GestureRecognizers.Add(tap);
        var row = new Grid { ColumnDefinitions = [new(GridLength.Auto), new(GridLength.Star)], MinimumHeightRequest = 48 };
        row.Add(check);
        row.Add(caption, 1);
        group.Add(row);
        return check;
    }

    private AdvisorCareSettings ReadCare()
    {
        var conditions = CareCondition.None;
        foreach (var (condition, option) in conditionOptions)
            if (option.IsChecked)
                conditions |= condition;
        var watch = IngredientWatch.None;
        foreach (var (ingredient, option) in watchOptions)
            if (option.IsChecked)
                watch |= ingredient;
        var safety = new FoodSafetyPreferences(alcohol.IsChecked, processedMeat.IsChecked, fdaNotices.IsChecked, watch)
        {
            CaffeineSleep = caffeine.IsChecked,
            PartiallyHydrogenatedOils = hydrogenatedOils.IsChecked
        };
        return new(conditions, FoodLevel.SelectedIndex > 0 ? FoodLevel.SelectedIndex + 2 : null,
            DrinkLevel.SelectedIndex > 0 ? DrinkLevel.SelectedIndex - 1 : null,
            Preparation.Text?.Trim() is { Length: > 0 } instructions ? instructions : null, safety);
    }

    private bool TryReadKidney(out KidneyCarePlan plan)
    {
        plan = original.Kidney with { Enabled = false };
        if (!KidneySwitch.IsToggled)
            return true;

        if (!DiaryTargets.TryParseOptional(PotassiumLimit.Text, original.Kidney.PotassiumMaximum, out var potassium)
            || !DiaryTargets.TryParseOptional(PhosphorusLimit.Text, original.Kidney.PhosphorusMaximum, out var phosphorus)
            || !DiaryTargets.TryParseOptional(ProteinLimit.Text, original.Kidney.ProteinMaximum, out var protein))
            return false;

        plan = new KidneyCarePlan(true, potassium, phosphorus, protein);
        return true;
    }

    private LabelCheckSettings ReadLabelChecks()
    {
        var selected = FoodAllergens.None;
        foreach (var (allergen, check) in allergenOptions)
            if (check.IsChecked)
                selected |= allergen;
        return new LabelCheckSettings(selected, GlutenSwitch.IsToggled);
    }

    private async void ReferenceClicked(object? sender, EventArgs e)
    {
        if (sender is Button { CommandParameter: HealthReference reference } &&
            !await Browser.Default.OpenAsync(new Uri(reference.Url), BrowserLaunchMode.External))
            ShowError("The reference could not open in a browser.");
    }

    private async void SaveClicked(object? sender, EventArgs e)
    {
        if (!SaveButton.IsEnabled)
            return;

        if (!AdvisorEditor.TryRead(out var settings, out var message))
        {
            SelectSection(DailyTab);
            ShowError(message);
            return;
        }
        if (!TryReadKidney(out var kidney))
        {
            SelectSection(CareTab);
            ShowError("Enter each daily limit as a number greater than zero, or leave it blank.");
            return;
        }
        settings = settings with { Kidney = kidney, Labels = ReadLabelChecks(), Care = ReadCare() };

        SaveButton.IsEnabled = false;
        try
        {
            if (updateDraft is null)
                await Task.Run(() => diary.SaveHealthAdvisorEdits(original, settings));
            else
                updateDraft(settings);
            await Navigation.PopAsync();
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            ShowError("Health Advisor settings could not be saved. Try again.");
        }
        finally
        {
            SaveButton.IsEnabled = true;
        }
    }

    private void ShowError(string message)
    {
        SettingsError.Text = message;
        SettingsError.IsVisible = true;
        SemanticScreenReader.Default.Announce(message);
    }
}
