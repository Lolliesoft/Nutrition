using CalorieContext.Core;
using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

public partial class DiaryNutrientsPage : ContentPage
{
    private readonly DiaryStore diary;
    private readonly Picker[] slots;
    private readonly Button[] links;
    private DailyNutrientTarget[]? targets;
    private int loadVersion;
    private readonly DiaryNutrient[] options = DiaryNutrient.Optional.ToArray();
    private bool saving;

    internal DiaryNutrientsPage(DiaryStore diary, IReadOnlyList<DiaryNutrient> selected)
    {
        this.diary = diary;
        InitializeComponent();
        slots = [First, Second, Third];
        links = [FirstTarget, SecondTarget, ThirdTarget];
        string[] names = ["None", .. options.Select(nutrient => $"{nutrient.Name} ({nutrient.Unit})")];
        for (int index = 0; index < slots.Length; index++)
        {
            var picker = slots[index];
            picker.ItemsSource = names;
            picker.SelectedIndex = Array.IndexOf(options, selected.ElementAtOrDefault(index)) + 1;
            picker.SelectedIndexChanged += (_, _) => ShowLinks();
        }
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        int version = ++loadVersion;
        targets = null;
        ShowLinks();
        try
        {
            var loaded = await Task.Run(diary.ReadNutrientTargets);
            if (version != loadVersion) return;
            targets = loaded;
            ShowLinks();
        }
        catch (Exception ex) when (ex is SqliteException or InvalidDataException)
        {
            if (version == loadVersion) ShowStatus("Couldn’t load daily targets.");
        }
    }

    private void ShowLinks()
    {
        for (int i = 0; i < slots.Length; i++)
        {
            int index = slots[i].SelectedIndex - 1;
            var link = links[i];
            link.IsVisible = index >= 0 && targets != null;
            if (index < 0 || targets == null) continue;
            var field = NutritionField.Additional.Single(f => f.Name == options[index].Name);
            var active = targets.FirstOrDefault(t => t.Target.Field == field.Index);
            string text = active == null ? "Set daily target" : $"{active.Target.Label} · {active.Origin}";
            link.Text = text + "  ›";
            link.CommandParameter = field.Index;
            SemanticProperties.SetDescription(link, $"{field.Name}. {text}. Manage daily target.");
        }
    }

    private async void TargetsClicked(object? sender, EventArgs e)
    {
        if (saving) return;
        saving = true;
        int field = sender is Button { CommandParameter: int value } ? value : 4;
        try { await Navigation.PushAsync(new ReportSettingsPage(diary, field)); }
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
