using CalorieContext.Core;
using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

internal sealed class ReportSettingsPage : ContentPage
{
    private readonly DiaryStore diary;
    private readonly VerticalStackLayout form = new() { Spacing = 12, Padding = new Thickness(16, 4, 16, 24) };
    private readonly ScrollView scroll = new();
    private readonly Picker section = new()
    {
        Title = "Report settings",
        ItemsSource = new[] { "Daily nutrient targets", "Saved corrections", "Edit history", "Windows transfer" }
    };
    private ReportPreferences data = ReportPreferences.Empty;
    private CorrectionNote[] notes = [];
    private bool busy, loaded;
    private int selected = 4, offset;

    internal ReportSettingsPage(DiaryStore diary, int field = 4)
    {
        this.diary = diary;
        selected = field;
        Title = "Goals & corrections";
        SemanticProperties.SetDescription(section, "Report settings section");
        section.Margin = new Thickness(16, 4);
        section.SelectedIndex = 0;
        section.SelectedIndexChanged += (_, _) => { offset = 0; Render(); };
        scroll.Content = form;
        var page = new Grid { SafeAreaEdges = SafeAreaEdges.All, RowDefinitions = [new(GridLength.Auto), new(GridLength.Star)] };
        page.Add(section);
        page.Add(scroll, 0, 1);
        Content = page;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (loaded) return;
        loaded = true;
        await Run(async () =>
        {
            (data, notes) = await Task.Run(() => diary.WithReports(x => (x.Read(), x.History())));
            Render();
        });
    }

    protected override bool OnBackButtonPressed() => busy || base.OnBackButtonPressed();

    private async Task Run(Func<Task> work)
    {
        if (busy) return;
        busy = true;
        form.IsEnabled = section.IsEnabled = false;
        NavigationPage.SetHasBackButton(this, false);
        try { await work(); }
        catch (Exception ex) when (ex is SqliteException or IOException or ArgumentException or InvalidDataException or
            InvalidOperationException or UnauthorizedAccessException or System.Text.Json.JsonException or
            System.Security.Cryptography.CryptographicException or Java.Lang.Exception)
        {
            await DisplayAlertAsync("Report settings", ex is ArgumentException or InvalidOperationException or InvalidDataException ?
                ex.Message : "Couldn’t complete this operation. Check the file and reopen settings.", "OK");
        }
        finally
        {
            form.IsEnabled = section.IsEnabled = true;
            NavigationPage.SetHasBackButton(this, true);
            busy = false;
        }
    }

    private Button Add(string text, Func<Task> work, bool primary = false)
    {
        var action = new Button { Text = text, LineBreakMode = LineBreakMode.WordWrap };
        action.SetDynamicResource(StyleProperty, primary ? "ActionButton" : "SecondaryButton");
        action.Clicked += async (_, _) => await Run(work);
        form.Add(action);
        return action;
    }

    private void Note(string text) => form.Add(new Label { Text = text, FontSize = 15 });

    private void Render()
    {
        form.Children.Clear();
        _ = scroll.ScrollToAsync(0, 0, false);
        switch (section.SelectedIndex)
        {
            case 0: Targets(); break;
            case 1: Corrections(); break;
            case 2: History(); break;
            case 3: Transfer(); break;
        }
    }

    private async Task Save(ReportPreferences next)
    {
        data = await Task.Run(() => diary.WithReports(x => x.Save(next, data)));
        Render();
    }

    private void Targets()
    {
        Note("Optional targets for your diary, comparisons and reports. Enter a daily minimum or upper limit in the displayed unit. These won’t change your calorie or Health Advisor settings.");
        var fields = NutritionField.Food.Skip(4).ToArray();
        var nutrient = new Picker { Title = "Nutrient", ItemsSource = fields.Select(f => $"{f.Name} ({f.Unit})").ToArray() };
        var kind = new Picker { Title = "Target type", ItemsSource = new[] { "Daily goal · at least", "Daily limit · at most" } };
        var amount = new Entry { Keyboard = Keyboard.Numeric, ReturnType = ReturnType.Done };
        Button remove;
        void Select()
        {
            if (nutrient.SelectedIndex < 0) return;
            var field = fields[nutrient.SelectedIndex];
            selected = field.Index;
            var current = data.Goals.FirstOrDefault(g => g.Field == selected);
            kind.SelectedIndex = current?.Maximum == true ? 1 : 0;
            amount.Placeholder = $"Daily amount ({field.Unit})";
            amount.Text = current?.Amount.ToString("G") ?? "";
            remove.IsVisible = current != null;
        }
        form.Add(nutrient);
        form.Add(kind);
        form.Add(amount);
        Add("Save target", async () =>
        {
            var updated = data.WithGoal(selected, amount.Text, kind.SelectedIndex == 1);
            await Save(updated);
        }, true);
        remove = Add("Remove this target", () => Save(data.WithoutGoal(selected)));
        nutrient.SelectedIndexChanged += (_, _) => Select();
        nutrient.SelectedIndex = selected - 4;
        if (data.Goals.Length > 0) Note("Your targets · tap to edit");
        foreach (var goal in data.Goals)
            Add($"{goal.Nutrient.Name} · {goal.Label}", () =>
            {
                nutrient.SelectedIndex = goal.Field - 4;
                Select();
                return scroll.ScrollToAsync(0, 0, false);
            });
    }

    private void Page(int count, Action<int> show)
    {
        if (count == 0) { Note("No items yet."); return; }
        offset = Math.Clamp(offset, 0, (count - 1) / 15 * 15);
        int end = Math.Min(count, offset + 15);
        Note($"{offset + 1}–{end} of {count}");
        if (offset > 0) Add("Previous", () => { offset -= 15; Render(); return Task.CompletedTask; });
        for (int i = offset; i < end; i++) show(i);
        if (end < count) Add("Next", () => { offset = end; Render(); return Task.CompletedTask; });
    }

    private void Corrections()
    {
        Note(ReportStorage.SavedHelp);
        Page(data.Saved.Length, i =>
        {
            var fix = data.Saved[i];
            Note(fix.Description);
            Add("Remove saved correction", async () =>
            {
                if (await DisplayAlertAsync("Stop offering this correction?", fix.Description, "Remove", "Cancel"))
                    await Save(data with { Saved = data.Saved.Where(x => x != fix).ToArray() });
            });
        });
    }

    private void History()
    {
        Note(ReportStorage.HistoryHelp);
        Page(notes.Length, i =>
        {
            var item = notes[i];
            Note(item.Caption);
            Add("Remove history item", async () =>
            {
                if (!await DisplayAlertAsync("Remove from history only?", item.Caption, "Remove", "Cancel")) return;
                notes = await Task.Run(() => diary.WithReports(s => { s.Forget(item); return s.History(); }));
                Render();
            });
        });
    }

    private void Transfer()
    {
        Note(ReportStorage.TransferHelp);
        Note(data.Summary());
        var password = new Entry { IsPassword = true, Placeholder = "Passphrase · 12–256 characters",
            IsSpellCheckEnabled = false, IsTextPredictionEnabled = false, MaxLength = 256 };
        form.Add(password);
        string Passphrase()
        {
            string value = password.Text ?? "";
            if (!EncryptedDiaryFile.CanProtect(value)) throw new ArgumentException(EncryptedDiaryFile.PassphraseHint);
            password.Text = "";
            return value;
        }
        Add("Export for Windows", async () =>
        {
            string pass = Passphrase();
            if (Platform.CurrentActivity is not MainActivity activity) throw new IOException();
            if (await AndroidFileDocument.SaveAsync(activity, "CalorieContext-Android" + ReportPreferences.Extension,
                "application/octet-stream", output => data.Export(output, DiaryTransferSource.Android, pass), verify: true))
                await DisplayAlertAsync("Saved", "In Windows, open Goals & corrections and choose Android transfer.", "OK");
        }, true);
        Add("Review Windows file", async () =>
        {
            string pass = Passphrase();
            if (Platform.CurrentActivity is not MainActivity activity) throw new IOException();
            using var uri = await activity.PickDocumentAsync();
            if (uri == null) return;
            var incoming = await Task.Run(() =>
            {
                using var input = AndroidFileDocument.OpenRead(uri);
                return ReportPreferences.Import(input, DiaryTransferSource.Windows, pass);
            });
            form.Children.Clear();
            Note("Incoming settings from Windows");
            Note(ReportStorage.ReplaceHelp);
            Note(incoming.Describe());
            Add("Replace report settings", async () =>
            {
                if (await DisplayAlertAsync("Replace report settings?", ReportStorage.ReplaceHelp, "Replace", "Cancel"))
                {
                    await Save(incoming);
                    await DisplayAlertAsync("Imported", data.Summary(), "OK");
                }
            }, true);
            Add("Cancel", () => { Render(); return Task.CompletedTask; });
            await scroll.ScrollToAsync(0, 0, false);
        });
    }
}
