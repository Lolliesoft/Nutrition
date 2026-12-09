using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

public partial class MedicationChangeEditorPage : ContentPage
{
    private static readonly MedicationChangeKind[] Kinds = Enum.GetValues<MedicationChangeKind>();
    private readonly DiaryStore diary;
    private readonly MedicationChange? original;
    private bool saving;

    internal MedicationChangeEditorPage(DiaryStore diary, DateOnly selected, MedicationChange? original)
    {
        this.diary = diary;
        this.original = original;
        InitializeComponent();
        Title = original is null ? "Add medication change" : "Edit medication change";
        DeleteButton.IsVisible = original is not null;
        var date = (original?.Day ?? selected).ToDateTime(TimeOnly.MinValue);
        if (date < ChangeDate.MinimumDate)
            ChangeDate.MinimumDate = date;
        if (date > ChangeDate.MaximumDate)
            ChangeDate.MaximumDate = date;
        ChangeDate.Date = date;
        MedicationName.MaxLength = SavedMedication.MaxNameLength;
        MedicationName.Text = original?.Name;
        ChangeKind.ItemsSource = Kinds.Select(MedicationChange.KindLabel).ToArray();
        ChangeKind.SelectedIndex = original is null ? -1 : Array.IndexOf(Kinds, original.Kind);
        Notes.MaxLength = DiaryStore.MaxNoteLength;
        Notes.Text = original?.Notes;
    }

    protected override bool OnBackButtonPressed() => saving || base.OnBackButtonPressed();

    private async void SaveClicked(object? sender, EventArgs e)
    {
        if (ChangeDate.Date is not DateTime date || string.IsNullOrWhiteSpace(MedicationName.Text) || ChangeKind.SelectedIndex < 0)
        {
            ShowStatus("Enter a date, medication name, and what changed.");
            return;
        }
        var change = new MedicationChange(original?.Id ?? 0, DateOnly.FromDateTime(date), MedicationName.Text,
            Kinds[ChangeKind.SelectedIndex], Notes.Text ?? "");
        await UpdateAsync(() => diary.SaveMedicationChange(change, original));
    }

    private async void DeleteClicked(object? sender, EventArgs e)
    {
        if (!saving && original is not null &&
            await DisplayAlertAsync("Delete medication change?", $"{original.Name} · {original.Day:d}", "Delete", "Cancel"))
            await UpdateAsync(() => diary.DeleteMedicationChange(original));
    }

    private async Task UpdateAsync(Action update)
    {
        if (saving)
            return;
        saving = true;
        SaveButton.IsEnabled = DeleteButton.IsEnabled = Form.IsEnabled = false;
        NavigationPage.SetHasBackButton(this, false);
        Status.IsVisible = false;
        try
        {
            await Task.Run(update);
            if (ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this))
                await Navigation.PopAsync();
            else if (Navigation.NavigationStack.Contains(this))
                Navigation.RemovePage(this);
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException)
        {
            ShowStatus(error.Message);
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            ShowStatus("The medication change could not be updated. Try again.");
        }
        finally
        {
            saving = false;
            SaveButton.IsEnabled = DeleteButton.IsEnabled = Form.IsEnabled = true;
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
