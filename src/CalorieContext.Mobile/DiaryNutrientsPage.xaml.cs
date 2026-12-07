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
