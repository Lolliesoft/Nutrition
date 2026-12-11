using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

public partial class HealthLabEditorPage : ContentPage
{
    private readonly DiaryStore diary;
    private readonly HealthLabResult? original;
    private bool saving;

    internal HealthLabEditorPage(DiaryStore diary, DateOnly selected, HealthLabResult? original)
    {
        this.diary = diary;
        this.original = original;
        InitializeComponent();
        Title = original is null ? "Add lab result" : "Edit lab result";
        DeleteButton.IsVisible = original is not null;
        TestName.MaxLength = HealthLabResult.TestLimit;
        ReportedResult.MaxLength = HealthLabResult.ResultLimit;
        ReportedUnit.MaxLength = HealthLabResult.UnitLimit;
        ReferenceRange.MaxLength = LabSource.MaxLength = HealthLabResult.DetailLimit;
        ResultDate.Date = (original?.Day ?? selected).ToDateTime(TimeOnly.MinValue);
        TestName.Text = original?.Test;
        ReportedResult.Text = original?.Result;
        ReportedUnit.Text = original?.Unit;
        ReferenceRange.Text = original?.ReferenceRange;
        LabSource.Text = original?.Source;
    }

    protected override bool OnBackButtonPressed() => saving || base.OnBackButtonPressed();

    private async void SaveClicked(object? sender, EventArgs e)
    {
        if (ResultDate.Date is not DateTime date || string.IsNullOrWhiteSpace(TestName.Text) ||
            string.IsNullOrWhiteSpace(ReportedResult.Text))
        {
            ShowStatus("Enter the result date, test name, and reported result.");
            return;
        }
        var result = new HealthLabResult(original?.Id ?? 0, DateOnly.FromDateTime(date), TestName.Text, ReportedResult.Text,
            ReportedUnit.Text ?? "", ReferenceRange.Text ?? "", LabSource.Text ?? "")
        {
            DecimalSeparator = ReportedResult.Text.Trim() == original?.Result ? original.DecimalSeparator : "",
            ReportedCritical = ReportedResult.Text.Trim() == original?.Result && original.ReportedCritical
        };
        await UpdateAsync(() => diary.SaveLabResult(result, original));
    }

    private async void DeleteClicked(object? sender, EventArgs e)
    {
        if (!saving && original is not null &&
            await DisplayAlertAsync("Delete lab result?", $"{original.Test} · {original.Day:d}", "Delete", "Cancel"))
            await UpdateAsync(() => diary.DeleteLabResult(original));
    }

    private async Task UpdateAsync(Action update)
    {
        if (saving)
            return;
        saving = true;
        SaveButton.IsEnabled = DeleteButton.IsEnabled = false;
        NavigationPage.SetHasBackButton(this, false);
        Status.IsVisible = false;
        try
        {
            await Task.Run(update);
            await Navigation.PopAsync();
        }
        catch (Exception error) when (error is InvalidOperationException or ArgumentException)
        {
            ShowStatus(error.Message);
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            ShowStatus("The lab result could not be updated. Try again.");
        }
        finally
        {
            saving = false;
            SaveButton.IsEnabled = DeleteButton.IsEnabled = true;
            NavigationPage.SetHasBackButton(this, true);
        }
    }

    private void ShowStatus(string text)
    {
        Status.Text = text;
        Status.IsVisible = true;
        SemanticScreenReader.Default.Announce(text);
    }
}
