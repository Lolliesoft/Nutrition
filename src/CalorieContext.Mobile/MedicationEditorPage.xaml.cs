using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

public partial class MedicationEditorPage : ContentPage
{
    private readonly Action<string, string?, TimeOnly?> save;
    private readonly Action? remove;
    private bool busy;

    internal MedicationEditorPage(DiaryStore diary, SavedMedication? item)
        : this(item is null ? "New saved item" : "Edit saved item", item?.Name, item?.Amount,
            (name, amount, _) => diary.SaveMedication(new SavedMedication(item?.Id ?? Guid.NewGuid(), name, amount), item is not null),
            item is null ? null : () => diary.DeleteMedication(item.Id))
    {
    }

    internal MedicationEditorPage(DiaryStore diary, MedicationLog log)
        : this("Edit diary log", log.Name, log.Amount,
            (name, amount, time) => diary.SaveMedicationLog(log with { Name = name, Amount = amount, TimeTaken = time }),
            () => diary.DeleteMedicationLog(log))
    {
        TimeFields.IsVisible = DateCaption.IsVisible = true;
        TimeInput.Time = log.TimeTaken?.ToTimeSpan();
        DateCaption.Text = log.Day.ToString("D");
        AmountLabel.Text = "Amount taken (optional)";
    }

    private MedicationEditorPage(string title, string? name, string? amount, Action<string, string?, TimeOnly?> save, Action? remove)
    {
        this.save = save;
        this.remove = remove;
        InitializeComponent();
        Title = title;
        NameInput.MaxLength = SavedMedication.MaxNameLength;
        AmountInput.MaxLength = SavedMedication.MaxAmountLength;
        NameInput.Text = name;
        AmountInput.Text = amount;
        AmountLabel.Text = "Usual amount (optional)";
        RemoveButton.IsVisible = remove is not null;
    }

    protected override bool OnBackButtonPressed() => busy || base.OnBackButtonPressed();

    private void ClearTimeClicked(object? sender, EventArgs e) => TimeInput.Time = null;

    private async void SaveClicked(object? sender, EventArgs e)
    {
        if (busy)
            return;
        var name = NameInput.Text?.Trim();
        var amount = AmountInput.Text?.Trim();
        if (!SavedMedication.HasValidFields(name, amount))
        {
            ShowStatus("Enter a medication or supplement name.");
            return;
        }

        TimeOnly? time = TimeFields.IsVisible && TimeInput.Time is TimeSpan selected ? TimeOnly.FromTimeSpan(selected) : null;
        await ChangeAsync(() => save(name!, amount, time));
    }

    private async void RemoveClicked(object? sender, EventArgs e)
    {
        if (busy || remove is null)
            return;
        string item = TimeFields.IsVisible ? "this day's log" : "this saved item";
        if (await DisplayAlertAsync("Remove item?", $"Remove {item} from {SavedMedication.SectionTitle.ToLowerInvariant()}?", "Remove", "Cancel"))
            await ChangeAsync(remove);
    }

    private async Task ChangeAsync(Action action)
    {
        if (busy)
            return;
        busy = true;
        SaveButton.IsEnabled = RemoveButton.IsEnabled = false;
        try
        {
            await Task.Run(action);
            if (ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this))
                await Navigation.PopAsync();
        }
        catch (Exception error) when (error is SqliteException or InvalidOperationException or InvalidDataException)
        {
            ShowStatus(error is InvalidOperationException ? error.Message : "The change could not be saved. Try again.");
        }
        finally
        {
            busy = false;
            SaveButton.IsEnabled = RemoveButton.IsEnabled = true;
        }
    }

    private void ShowStatus(string text)
    {
        Status.Text = text;
        Status.IsVisible = true;
    }
}
