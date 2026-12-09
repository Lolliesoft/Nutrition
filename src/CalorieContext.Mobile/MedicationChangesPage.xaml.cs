using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

public partial class MedicationChangesPage : ContentPage
{
    private readonly DiaryStore diary;
    private readonly DateOnly activeDay;
    private bool opening;
    private int loadVersion;

    internal MedicationChangesPage(DiaryStore diary, DateOnly activeDay)
    {
        this.diary = diary;
        this.activeDay = activeDay;
        InitializeComponent();
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        int request = ++loadVersion;
        try
        {
            var changes = await Task.Run(diary.ReadMedicationChanges);
            if (request != loadVersion)
                return;
            Status.Text = "No medication changes recorded.";
            Results.ItemsSource = changes;
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            if (request != loadVersion)
                return;
            Status.Text = "Medication changes could not load. Reopen this page to try again.";
            Results.ItemsSource = Array.Empty<MedicationChange>();
        }
    }

    protected override void OnDisappearing()
    {
        loadVersion++;
        base.OnDisappearing();
    }

    private async void AddClicked(object? sender, EventArgs e) => await OpenEditorAsync(null);

    private async void EditClicked(object? sender, EventArgs e)
    {
        if (sender is Button { CommandParameter: MedicationChange change })
            await OpenEditorAsync(change);
    }

    private async Task OpenEditorAsync(MedicationChange? change)
    {
        if (opening)
            return;
        opening = true;
        try { await Navigation.PushAsync(new MedicationChangeEditorPage(diary, activeDay, change)); }
        finally { opening = false; }
    }
}
