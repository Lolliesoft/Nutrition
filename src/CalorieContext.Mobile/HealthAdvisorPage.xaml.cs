using System.Globalization;
using CalorieContext.Core;
using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

public partial class HealthAdvisorPage : ContentPage
{
    private readonly DiaryStore diary;
    private readonly HealthAdvisorSettings original;
    private readonly (Button Tab, View Content)[] sections;
    private readonly Dictionary<FoodAllergens, CheckBox> allergenOptions = [];

    internal HealthAdvisorPage(DiaryStore diary, HealthAdvisorSettings settings)
    {
        this.diary = diary;
        original = settings;
        InitializeComponent();
        sections = [(DailyTab, AdvisorEditor), (CareTab, CareSection), (LabelsTab, LabelsSection)];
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
        KidneyReference.CommandParameter = HealthAdvisor.KidneySource;
        AllergyReference.CommandParameter = HealthAdvisor.AllergySource;
        GlutenReference.CommandParameter = FoodSafety.CeliacSource;
        SelectSection(DailyTab);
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
        {
            var check = new CheckBox { IsChecked = selected.HasFlag(allergen), AutomationId = $"AdvisorAllergen{allergen}" };
            check.SetDynamicResource(CheckBox.ColorProperty, "Accent");
            SemanticProperties.SetDescription(check, label);
            var caption = new Label { Text = label, VerticalOptions = LayoutOptions.Center };
            AutomationProperties.SetIsInAccessibleTree(caption, false);
            var tap = new TapGestureRecognizer();
            tap.Tapped += (_, _) => check.IsChecked = !check.IsChecked;
            caption.GestureRecognizers.Add(tap);
            var row = new Grid { ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star) } };
            row.Add(check, 0, 0);
            row.Add(caption, 1, 0);
            AllergenOptions.Add(row);
            allergenOptions.Add(allergen, check);
        }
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
        settings = settings with { Kidney = kidney, Labels = ReadLabelChecks() };

        SaveButton.IsEnabled = false;
        try
        {
            await Task.Run(() => diary.SaveHealthAdvisorEdits(original, settings));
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
