using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

public partial class DiaryNutrientsPage : ContentPage
{
    private readonly DiaryStore diary;
    private readonly Picker[] slots;
    private readonly DiaryNutrient[] options = DiaryNutrient.Optional.ToArray();
    private bool saving;

    internal DiaryNutrientsPage(DiaryStore diary, IReadOnlyList<DiaryNutrient> selected)
    {
        this.diary = diary;
        InitializeComponent();
        slots = [First, Second, Third];
        string[] names = ["None", .. options.Select(nutrient => $"{nutrient.Name} ({nutrient.Unit})")];
        for (int index = 0; index < slots.Length; index++)
        {
            var picker = slots[index];
            picker.ItemsSource = names;
            picker.SelectedIndex = Array.IndexOf(options, selected.ElementAtOrDefault(index)) + 1;
        }
    }

    private async void TargetsClicked(object? sender, EventArgs e)
    {
        if (saving) return;
        saving = true;
        try { await Navigation.PushAsync(new ReportSettingsPage(diary)); }
        finally { saving = false; }
    }

    private async void UseGoalsClicked(object? sender, EventArgs e)
    {
        if (saving) return;
        saving = true;
        try
        {
            var goals = await Task.Run(diary.ReadDisplayGoals);
            if (goals.Length == 0) { ShowStatus("Set a daily goal or limit first."); return; }
            var fields = goals.Take(3).Select(GoalBaseline.FieldFor).ToArray();
            for (int i = 0; i < slots.Length; i++)
                slots[i].SelectedIndex = i < fields.Length ? Array.IndexOf(options, fields[i]) + 1 : 0;
            ShowStatus("Review your choices and tap Save nutrients.");
        }
        catch (Exception ex) when (ex is SqliteException or InvalidDataException)
        {
            ShowStatus("Couldn’t load daily targets.");
        }
        finally { saving = false; }
    }

    private async void SaveClicked(object? sender, EventArgs e)
    {
        if (saving)
            return;
        var selected = slots.Where(slot => slot.SelectedIndex > 0).Select(slot => options[slot.SelectedIndex - 1]).ToArray();
        if (selected.Distinct().Count() != selected.Length)
        {
            ShowStatus("Choose a different nutrient for each row.");
            return;
        }
        saving = true;
        SaveButton.IsEnabled = false;
        try
        {
            await Task.Run(() => diary.SaveDiaryNutrients(selected));
            if (ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this))
                await Navigation.PopAsync();
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            ShowStatus("The diary nutrients could not be saved. Try again.");
        }
        finally
        {
            saving = false;
            SaveButton.IsEnabled = true;
        }
    }

    private void ShowStatus(string message)
    {
        Status.Text = message;
        Status.IsVisible = true;
    }
}
