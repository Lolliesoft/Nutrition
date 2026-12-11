using System.Globalization;
using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

public partial class BodyProfilePage : ContentPage
{
    private readonly DiaryStore diary;
    private readonly BodyProfileStatus original;
    private WeightUnit weightUnit;
    private HeightUnit heightUnit;
    private bool saving;

    internal BodyProfilePage(DiaryStore diary, BodyProfileStatus original)
    {
        this.diary = diary;
        this.original = original;
        weightUnit = original.Unit;
        heightUnit = original.Settings.HeightUnit;
        InitializeComponent();
        InitialWeightFields.IsVisible = original.Current is null;
        CurrentWeightFields.IsVisible = original.Current is not null;
        WeightUnits.ItemsSource = new[] { "kg", "lb" };
        HeightUnits.ItemsSource = new[] { "Centimeters (cm)", "Feet and inches (ft/in)" };
        Sex.ItemsSource = new[] { "Not set", "Male", "Female" };
        WeightUnits.SelectedIndex = (int)weightUnit;
        HeightUnits.SelectedIndex = (int)heightUnit;
        Sex.SelectedIndex = original.Settings.Sex is { } sex ? (int)sex + 1 : 0;
        Target.Text = original.Settings.TargetKg is double kg
            ? WeightInput(new WeightCheckIn(default, kg, WeightUnit.Kilograms).AmountIn(weightUnit)) : null;
        ShowWeightUnit();
        ShowHeight(original.Settings.HeightCm);
    }

    protected override bool OnBackButtonPressed() => saving || base.OnBackButtonPressed();

    private void WeightUnitChanged(object? sender, EventArgs e)
    {
        if (WeightUnits.SelectedIndex < 0 || (WeightUnit)WeightUnits.SelectedIndex == weightUnit)
            return;
        var next = (WeightUnit)WeightUnits.SelectedIndex;
        Convert(InitialWeight);
        Convert(Target);
        weightUnit = next;
        ShowWeightUnit();

        void Convert(Entry entry)
        {
            if (Nutrition.TryParseAmount(entry.Text, out var amount) && WeightCheckIn.IsValidAmount(amount, weightUnit))
                entry.Text = WeightInput(new WeightCheckIn(default, amount, weightUnit).AmountIn(next));
        }
    }

    private void ShowWeightUnit()
    {
        string unit = WeightCheckIn.Symbol(weightUnit);
        InitialWeightLabel.Text = $"Starting weight ({unit})";
        TargetLabel.Text = $"Target weight ({unit})";
        CurrentWeight.Text = original.Current is { } current ? $"{current.Format(weightUnit)} · {current.Day:d}" : null;
    }

    private void HeightUnitChanged(object? sender, EventArgs e)
    {
        if (HeightUnits.SelectedIndex < 0 || (HeightUnit)HeightUnits.SelectedIndex == heightUnit)
            return;
        TryReadHeight(out var centimeters);
        heightUnit = (HeightUnit)HeightUnits.SelectedIndex;
        ShowHeight(centimeters);
    }

    private void ShowHeight(double? cm)
    {
        MetricHeight.IsVisible = heightUnit == HeightUnit.Centimeters;
        ImperialHeight.IsVisible = !MetricHeight.IsVisible;
        Centimeters.Text = cm is double number ? WeightInput(number) : null;
        if (cm is double height)
        {
            var (feet, inches) = BodyProfile.SplitHeight(height, 5);
            Feet.Text = feet.ToString("0", CultureInfo.CurrentCulture);
            Inches.Text = WeightInput(inches);
        }
        else
        {
            Feet.Text = Inches.Text = null;
        }
    }

    private bool TryReadHeight(out double? cm)
    {
        cm = null;
        if (heightUnit == HeightUnit.Centimeters)
            return DiaryTargets.TryParseOptional(Centimeters.Text, null, out cm);
        if (string.IsNullOrWhiteSpace(Feet.Text) && string.IsNullOrWhiteSpace(Inches.Text))
            return true;
        if (!ReadPart(Feet.Text, out var feet) || feet != Math.Truncate(feet)
            || !ReadPart(Inches.Text, out var inches) || inches >= 12)
            return false;
        double height = (feet * 12 + inches) * BodyProfile.CentimetersPerInch;
        if (!double.IsFinite(height) || height <= 0)
            return false;
        cm = height;
        return true;

        static bool ReadPart(string? text, out double number)
        {
            number = 0;
            return string.IsNullOrWhiteSpace(text) || Nutrition.TryParseAmount(text, out number);
        }
    }

    private async void SaveClicked(object? sender, EventArgs e)
    {
        if (saving)
            return;
        if (!TryReadHeight(out var cm))
        {
            ShowError("Enter a height above zero. For feet and inches, enter whole feet and fewer than 12 inches.");
            return;
        }
        if (!TryReadWeight(Target.Text, out var goal) || !TryReadWeight(InitialWeight.Text, out var first))
        {
            ShowError("Enter weight values above zero, or leave them blank.");
            return;
        }

        if (cm is double entered && original.Settings.HeightCm is double saved && Math.Abs(entered - saved) < 0.00002)
            cm = saved;
        WeightCheckIn? initial = original.Current is null && first is double amount
            ? new(DateOnly.FromDateTime(DateTime.Today), amount, weightUnit) : null;
        double? goalKg = goal is double target ? new WeightCheckIn(default, target, weightUnit).AmountIn(WeightUnit.Kilograms) : null;
        var edited = new BodyProfile(cm, heightUnit, weightUnit, Sex.SelectedIndex > 0 ? (BodySex)(Sex.SelectedIndex - 1) : null, goalKg);
        saving = true;
        Status.IsVisible = false;
        SaveButton.IsEnabled = Form.IsEnabled = false;
        NavigationPage.SetHasBackButton(this, false);
        try
        {
            await Task.Run(() => diary.SaveBodyProfile(original.Settings, edited, initial));
            if (ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this))
                await Navigation.PopAsync();
        }
        catch (Exception error) when (error is InvalidOperationException or ArgumentException)
        {
            ShowError(error.Message);
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            ShowError("Body measurements could not be saved. Try again.");
        }
        finally
        {
            saving = false;
            SaveButton.IsEnabled = Form.IsEnabled = true;
            NavigationPage.SetHasBackButton(this, true);
        }
    }

    private bool TryReadWeight(string? text, out double? value) =>
        DiaryTargets.TryParseOptional(text, null, out value) && (value is null || WeightCheckIn.IsValidAmount(value.Value, weightUnit));

    private static string WeightInput(double value) => value.ToString("0.#####", CultureInfo.CurrentCulture);

    private void ShowError(string text)
    {
        Status.Text = text;
        Status.IsVisible = true;
        SemanticScreenReader.Default.Announce(text);
    }
}
