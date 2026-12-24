using System.Globalization;
using Android.Views;
using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

public partial class CheckInEditorPage : ContentPage
{
    private readonly DiaryStore diary;
    private readonly DateOnly day;
    private readonly bool editingWeight;
    private readonly WeightCheckIn? weight;
    private readonly ActivityCheckIn? activity;
    private SoftInput? previousSoftInput;
    private bool working;

    private CheckInEditorPage(DiaryStore diary, DateOnly day)
    {
        this.diary = diary;
        this.day = day;
        InitializeComponent();
        DateCaption.Text = day.ToString("D", CultureInfo.CurrentCulture);
    }

    internal CheckInEditorPage(DiaryStore diary, DateOnly day, WeightCheckIn? weight, WeightUnit preferredUnit)
        : this(diary, day)
    {
        this.weight = weight;
        editingWeight = true;
        Title = weight is null ? "Record weight" : "Edit weight";
        SaveButton.Text = "Save weight";
        WeightFields.IsVisible = true;
        UnitPicker.ItemsSource = new[] { WeightCheckIn.Symbol(WeightUnit.Kilograms), WeightCheckIn.Symbol(WeightUnit.Pounds) };
        UnitPicker.SelectedIndex = (weight?.Unit ?? preferredUnit) == WeightUnit.Pounds ? 1 : 0;
        string? amount = weight?.Amount.ToString(CultureInfo.CurrentCulture);
        WeightInput.MaxLength = Math.Max(WeightInput.MaxLength, amount?.Length ?? 0);
        WeightInput.Text = amount;
        SetRemoveVisibility(weight is not null);
    }

    internal CheckInEditorPage(DiaryStore diary, DateOnly day, CheckInDay context, WorkoutEntry? entry,
        Action<string>? reuse = null) : this(diary, day)
    {
        reuseWorkout = reuse;
        activity = entry?.Activity;
        Title = activity is null ? "Add activity" : "Edit activity";
        ActivityFields.IsVisible = true;
        SetRemoveVisibility(activity is not null);
        ConfigureActivity(context, entry);
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (Platform.CurrentActivity?.Window is { Attributes: { } attributes } window)
        {
            previousSoftInput ??= attributes.SoftInputMode;
            window.SetSoftInputMode((attributes.SoftInputMode & ~SoftInput.MaskAdjust) | SoftInput.AdjustResize);
        }
        if (!editingWeight && activity == null) await ShowShortcutsAsync();
    }

    protected override void OnDisappearing()
    {
        if (previousSoftInput is { } mode)
            Platform.CurrentActivity?.Window?.SetSoftInputMode(mode);
        previousSoftInput = null;
        base.OnDisappearing();
    }

    private string Subject => editingWeight ? "weight" : "activity";
    internal PremiumFeature RequiredAccess => editingWeight ? PremiumFeature.Diary : PremiumFeature.Activity;
    private bool IsTopPage => ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this);

    private void SetRemoveVisibility(bool editing)
    {
        RemoveButton.IsVisible = editing;
        if (!editing)
        {
            Grid.SetColumn(SaveButton, 0);
            Grid.SetColumnSpan(SaveButton, 2);
        }
    }

    private void NameCompleted(object? sender, EventArgs e) => ActivityMinutes.Focus();

    private async void AmountCompleted(object? sender, EventArgs e)
    {
        if (sender is Entry field && IsTopPage)
        {
            await field.HideSoftInputAsync(CancellationToken.None);
            field.Unfocus();
        }
    }

    private async void SaveClicked(object? sender, EventArgs e)
    {
        if (working)
            return;

        if (editingWeight)
        {
            var unit = UnitPicker.SelectedIndex == 1 ? WeightUnit.Pounds : WeightUnit.Kilograms;
            if (!Nutrition.TryParseOptionalAmount(WeightInput.Text, weight?.Amount, out var amount)
                || amount is not double value || !WeightCheckIn.IsValidAmount(value, unit))
            {
                ShowError("Enter a weight greater than zero.");
                return;
            }
            WeightChange? weightChange = null;
            await PersistAsync(() => diary.SaveWeight(new WeightCheckIn(day, value, unit), out weightChange),
                savedWeight: () => weightChange);
            return;
        }

        await SaveActivityAsync();
    }

    private async void RemoveClicked(object? sender, EventArgs e)
    {
        if (weight is not null)
            await PersistAsync(() => { diary.DeleteWeight(day); return null; }, removing: true);
        else if (activity is { } recorded)
            await PersistAsync(() => { diary.DeleteActivity(recorded); return null; }, removing: true);
    }

    private async Task PersistAsync(Func<TargetProposal?> change, bool removing = false,
        Func<WeightChange?>? savedWeight = null)
    {
        if (working)
            return;
        working = true;
        FormError.IsVisible = false;
        ActivityFields.IsEnabled = false;
        SaveButton.IsEnabled = RemoveButton.IsEnabled = false;
        try
        {
            var warning = original?.Key != null ? $"{DateCaption.Text}\nThis removes the saved workout and its check-in from CalorieContext. Health Connect keeps the original." : DateCaption.Text;
            if (removing && !await DisplayAlertAsync($"Remove this {Subject}?", warning, "Remove", "Cancel"))
                return;
            if (!IsTopPage || !await PremiumAccess.RequireAsync(this, RequiredAccess)) return;
            var review = await Task.Run(change);
            if (IsTopPage && savedWeight != null &&
                GoalResultPage.AfterWeight(diary, savedWeight(), review) is { } result)
                Navigation.InsertPageBefore(result, this);
            if (IsTopPage)
                await Navigation.PopAsync();
        }
        catch (InvalidOperationException error)
        {
            ShowError(error.Message);
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            string action = removing ? "removed" : "saved";
            ShowError($"The {Subject} could not be {action}. Try again.");
        }
        finally
        {
            working = false;
            SaveButton.IsEnabled = RemoveButton.IsEnabled = true;
            ActivityFields.IsEnabled = true;
            if (!editingWeight) UpdateActivity();
        }
    }



    private void ShowError(string message)
    {
        FormError.Text = message;
        FormError.IsVisible = true;
        SemanticScreenReader.Default.Announce(message);
    }
}
