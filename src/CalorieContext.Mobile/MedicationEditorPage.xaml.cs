using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

public partial class MedicationEditorPage : ContentPage
{
    private readonly Action<string, string?, TimeOnly?> save;
    private readonly Action? remove;
    private readonly DiaryStore? store;
    private readonly SavedMedication? existing;
    private readonly PremiumFeature requiredAccess = PremiumFeature.Diary;
    private string? linkedBarcode;
    private bool busy;

    internal MedicationEditorPage(DiaryStore diary, SavedMedication? item)
        : this(item is null ? "New saved item" : "Edit saved item", item?.Name, item?.Amount,
            (name, amount, _) => diary.SaveMedication(new SavedMedication(item?.Id ?? Guid.NewGuid(), name, amount), item is not null),
            item is null ? null : () => diary.DeleteMedication(item.Id))
    {
        store = diary;
        existing = item;
    }

    internal MedicationEditorPage(DiaryStore diary, string? barcode, MedicationPackageMatch? match)
        : this(match == null ? "New saved item" : "Review package",
            match?.Name is { Length: <= SavedMedication.MaxNameLength } label ? label : null, null,
            (name, amount, _) =>
            {
                var item = new SavedMedication(Guid.NewGuid(), name, amount);
                if (barcode != null) diary.SaveMedicationWithBarcode(item, barcode, editing: false);
                else diary.SaveMedication(item, false);
            }, null)
    {
        requiredAccess = PremiumFeature.MedicationScanner;
        if (match != null)
        {
            MatchCard.IsVisible = true;
            MatchName.Text = match.Name;
            MatchDetails.Text = match.Details;
            MatchDetails.IsVisible = !string.IsNullOrWhiteSpace(match.Details);
            MatchSource.Text = $"{match.Source} · {match.Identifier}";
        }
        if (barcode != null)
        {
            BarcodeNumber.Text = $"Barcode to link · {MedicationPackageCode.RetailDigits(barcode)}";
            BarcodeInfo.IsVisible = true;
        }
        SaveButton.Text = barcode == null ? "Save item" : "Save and link barcode";
        ScanHint.IsVisible = true;
        ScanHint.Text = (match?.Name.Length > SavedMedication.MaxNameLength
            ? $"Enter a shorter name (up to {SavedMedication.MaxNameLength} characters). " : "") +
            "Enter your own amount if you wish. Saving creates a reusable item without logging it in the diary.";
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
        ProfileKeyboard.Attach(this, FieldsScroll);
        ProfileKeyboard.SetOrder(NameInput, AmountInput);
        Title = title;
        NameInput.MaxLength = SavedMedication.MaxNameLength;
        AmountInput.MaxLength = SavedMedication.MaxAmountLength;
        NameInput.Text = name;
        AmountInput.Text = amount;
        AmountLabel.Text = "Usual amount (optional)";
        RemoveButton.IsVisible = remove is not null;
    }

    protected override bool OnBackButtonPressed() => busy || base.OnBackButtonPressed();

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (existing == null || store == null) return;
        BarcodeInfo.IsVisible = false;
        try
        {
            linkedBarcode = await Task.Run(() => store.ReadMedicationBarcode(existing.Id));
            if (linkedBarcode == null || Navigation.NavigationStack.LastOrDefault() != this) return;
            BarcodeNumber.Text = $"Linked barcode · {MedicationPackageCode.RetailDigits(linkedBarcode)}";
            BarcodeInfo.IsVisible = Unlink.IsVisible = true;
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            ShowStatus("The linked barcode couldn’t be loaded. Reopen this item to retry.");
        }
    }

    private async void UnlinkClicked(object? sender, EventArgs e)
    {
        if (busy || store == null || existing == null || linkedBarcode is not { } code) return;
        busy = true;
        try
        {
            if (!await DisplayAlertAsync("Unlink barcode?", $"Remove the link to {MedicationPackageCode.RetailDigits(code)} now? The saved item and diary entries will stay.", "Unlink", "Cancel"))
                return;
            await Task.Run(() => store.LinkMedicationBarcode(existing, null, code));
            linkedBarcode = null;
            BarcodeInfo.IsVisible = false;
            ShowStatus("Barcode unlinked.");
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException or InvalidOperationException)
        {
            ShowStatus("Couldn’t unlink the barcode. Reopen this item to retry.");
        }
        finally { busy = false; }
    }

    private void ClearTimeClicked(object? sender, EventArgs e) => TimeInput.Time = null;

    private async void SaveClicked(object? sender, EventArgs e)
    {
        if (busy)
            return;
        if (MatchCard.IsVisible && !Verified.IsChecked)
        {
            ShowStatus("Confirm that the name and label details match your package before saving.");
            await FieldsScroll.ScrollToAsync(0, 0, true);
            return;
        }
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
        if (!await PremiumAccess.RequireAsync(this, requiredAccess)) return;
        busy = true;
        SaveButton.IsEnabled = RemoveButton.IsEnabled = false;
        try
        {
            await Task.Run(action);
            if (ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this))
            {
                if (Navigation.NavigationStack is [.., MedicationScanPage scanner, _])
                    Navigation.RemovePage(scanner);
                await Navigation.PopAsync();
            }
        }
        catch (Exception error) when (error is SqliteException or InvalidOperationException or InvalidDataException or ArgumentException)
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
