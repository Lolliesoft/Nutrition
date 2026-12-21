using System.Globalization;
using Microsoft.Maui.Media;

namespace CalorieContext.Mobile;

public partial class NutritionLabelScanView : ContentView
{
    private ContentPage? page;
    private Entry serving = null!;
    private ServingMeasurementsEditor measurements = null!;
    private NutritionDetailsEditor details = null!;
    private (string Key, Entry Input)[] fields = [];
    private Func<bool> isSaving = static () => false;

    public NutritionLabelScanView() => InitializeComponent();

    internal bool IsReading { get; private set; }

    internal void Connect(ContentPage owner, Entry servingInput, ServingMeasurementsEditor servingEditor,
        NutritionDetailsEditor editor, Func<bool> ownerIsSaving,
        params (string Key, Entry Input)[] amountInputs)
    {
        page = owner;
        serving = servingInput;
        measurements = servingEditor;
        details = editor;
        fields = amountInputs;
        isSaving = ownerIsSaving;
    }

    private async void ScanClicked(object? sender, EventArgs e) => await ScanAsync();

    internal async Task ScanAsync()
    {
        if (IsReading || isSaving() || page is not ContentPage owner)
            return;

        IsReading = true;
        ScanButton.IsEnabled = false;
        try
        {
            const string choose = "Choose photo";
            const string take = "Take photo";
            string[] options = MediaPicker.Default.IsCaptureSupported ? [take, choose] : [choose];
            var action = await owner.DisplayActionSheetAsync("Scan Nutrition Facts", "Cancel", null, options);
            if (action != choose && action != take)
                return;

            ShowStatus("Reading the label on this phone…");
            var draft = await AndroidNutritionLabelScanner.ScanAsync(action == take);
            if (!ReferenceEquals(owner.Navigation.NavigationStack.LastOrDefault(), owner))
                return;
            if (draft is null)
            {
                ScanStatus.IsVisible = false;
                return;
            }
            if (draft.Problem is not null)
            {
                ShowStatus(draft.Problem);
                return;
            }

            bool hasServing = !string.IsNullOrWhiteSpace(serving.Text);
            bool hasAmounts = fields.Any(field => !string.IsNullOrWhiteSpace(field.Input.Text)) || details.HasAmounts;
            bool changedServing = draft.Serving is string size && hasServing
                && !string.Equals(serving.Text.Trim(), size, StringComparison.CurrentCultureIgnoreCase);
            bool newBasis = changedServing || measurements.WeightWouldChange(draft.Measurements);
            string amountText = draft.Amounts.Count == 1 ? "1 amount" : $"{draft.Amounts.Count} amounts";
            string summary = draft.HasServingColumn ? $"Read {amountText} from the per-serving column." : $"Read {amountText}.";
            if (hasAmounts || hasServing || measurements.HasInput)
            {
                string effect = newBasis
                    ? $"The photo shows a serving of {draft.Serving}. Using it replaces the current serving and nutrition with the scanned draft."
                    : "Using the scan updates the matching fields in this draft. You can review and edit them before saving.";
                if (!await owner.DisplayAlertAsync("Use scanned amounts?", $"{summary}\n\n{effect}", "Use scan", "Cancel"))
                {
                    ScanStatus.IsVisible = false;
                    return;
                }
            }

            if (draft.Serving is not null)
                serving.Text = draft.Serving;
            measurements.ApplyScan(draft.Measurements, newBasis);
            foreach (var (key, input) in fields)
            {
                if (draft.Amounts.TryGetValue(key, out double value))
                    input.Text = value.ToString(CultureInfo.CurrentCulture);
                else if (newBasis)
                    input.Text = null;
            }
            details.ApplyScannedAmounts(draft.Amounts, newBasis);
            string review = draft.NeedsReview.Count == 0 ? "" : $" Check manually: {string.Join(", ", draft.NeedsReview)}.";
            ShowStatus($"{summary} Review the serving size and amounts before saving.{review}");
        }
        catch (OperationCanceledException) { ScanStatus.IsVisible = false; }
        catch (PermissionException)
        {
            ShowStatus("Camera access is off. Allow it in Android settings or choose a photo instead.");
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException
            or FeatureNotSupportedException or Java.Lang.Exception or InvalidOperationException)
        {
            ShowStatus("The photo could not be read. Try another photo or enter the values by hand.");
        }
        finally
        {
            IsReading = false;
            ScanButton.IsEnabled = true;
        }
    }

    private void ShowStatus(string message)
    {
        ScanStatus.Text = message;
        ScanStatus.IsVisible = true;
        SemanticScreenReader.Default.Announce(message);
    }
}
