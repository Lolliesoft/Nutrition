using System.Globalization;
using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

public partial class CheckInEditorPage : ContentPage
{
    private readonly DiaryStore diary;
    private readonly DateOnly day;
    private readonly bool editingWeight;
    private readonly WeightCheckIn? weight;
    private readonly ActivityCheckIn? activity;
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

    internal CheckInEditorPage(DiaryStore diary, DateOnly day, ActivityCheckIn? activity) : this(diary, day)
    {
        this.activity = activity;
        Title = activity is null ? "Add activity" : "Edit activity";
        SaveButton.Text = "Save activity";
        ActivityFields.IsVisible = true;
        ActivityName.MaxLength = ActivityCheckIn.MaxNameLength;
        ActivityName.Text = activity?.Name;
        ActivityMinutes.Text = activity?.Minutes.ToString(CultureInfo.CurrentCulture);
        SetRemoveVisibility(activity is not null);
    }

    private string Subject => editingWeight ? "weight" : "activity";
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
            await PersistAsync(() => diary.SaveWeight(new WeightCheckIn(day, value, unit)));
            return;
        }

        var name = ActivityName.Text?.Trim();
        if (string.IsNullOrEmpty(name))
        {
            ShowError("Enter an activity name.");
            return;
        }
        if (!int.TryParse(ActivityMinutes.Text?.Trim(), NumberStyles.None, CultureInfo.CurrentCulture, out int minutes)
            || !ActivityCheckIn.IsValidDuration(minutes))
        {
            ShowError($"Enter a duration from 1 to {ActivityCheckIn.MaxMinutes:N0} whole minutes.");
            return;
        }
        await PersistAsync(() => diary.SaveActivity(new ActivityCheckIn(activity?.Id ?? 0, day, name, minutes)));
    }

    private async void RemoveClicked(object? sender, EventArgs e)
    {
        if (weight is not null)
            await PersistAsync(() => diary.DeleteWeight(day), removing: true);
        else if (activity is { } original)
            await PersistAsync(() => diary.DeleteActivity(original), removing: true);
    }

    private async Task PersistAsync(Action change, bool removing = false)
    {
        if (working)
            return;
        working = true;
        FormError.IsVisible = false;
        SaveButton.IsEnabled = RemoveButton.IsEnabled = false;
        try
        {
            if (removing && !await DisplayAlertAsync($"Remove this {Subject}?", DateCaption.Text, "Remove", "Cancel"))
                return;
            await Task.Run(change);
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
        }
    }

    private void ShowError(string message)
    {
        FormError.Text = message;
        FormError.IsVisible = true;
        SemanticScreenReader.Default.Announce(message);
    }
}
