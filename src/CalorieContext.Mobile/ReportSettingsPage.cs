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
    private PersonalGoal[] advisorLimits = [];
    private (int Kind, string Amount)? personalDraft;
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
        await Run(async () =>
        {
            ((data, notes), advisorLimits) = await Task.Run(() =>
                (diary.WithReports(x => (x.Read(), x.History())), GoalBaseline.AdvisorLimits(diary.ReadHealthAdvisorSettings())));
            Render();
            loaded = true;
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
        Note("Choose a nutrient to see its daily target. You can change your personal target and Health Advisor limit separately.");
        var fields = NutritionField.Additional;
        var targets = DailyNutrientTarget.Combine(data.Goals, advisorLimits);
        var nutrient = new Picker { Title = "Nutrient", ItemsSource = fields.Select(f => $"{f.Name} ({f.Unit})").ToArray(),
            AutomationId = "DailyNutrientPicker" };
        var source = new Label { FontSize = 15, AutomationId = "DailyNutrientSource" };
        var kind = new Picker { Title = "Target type", ItemsSource = new[] { "Daily goal · at least", "Daily limit · at most" },
            AutomationId = "DailyNutrientKind" };
        var amount = new Entry { Keyboard = Keyboard.Numeric, ReturnType = ReturnType.Done, AutomationId = "DailyNutrientAmount" };
        var preview = new Label { IsVisible = false, FontSize = 14, AutomationId = "DailyNutrientPreview" };
        preview.SetDynamicResource(Label.TextColorProperty, "Accent");
        form.Add(nutrient);
        form.Add(source);
        var editAdvisor = Add("Edit in Health Advisor", async () =>
        {
            if (!await PremiumAccess.RequireAsync(this, PremiumFeature.Health)) return;
            var settings = await Task.Run(diary.ReadHealthAdvisorSettings);
            if (Navigation.NavigationStack.LastOrDefault() != this) return;
            // Reload both sources on return, retaining an in-progress personal edit.
            personalDraft = amount.IsVisible ? (kind.SelectedIndex, amount.Text ?? "") : null;
            await Navigation.PushAsync(new HealthAdvisorPage(diary, settings));
            loaded = false;
        });
        var addPersonal = new Button { Text = "Add personal target", LineBreakMode = LineBreakMode.WordWrap };
        addPersonal.SetDynamicResource(StyleProperty, "SecondaryButton");
        form.Add(addPersonal);
        var title = new Label { Text = "Personal target", FontAttributes = FontAttributes.Bold };
        form.Add(title);
        form.Add(kind);
        form.Add(amount);
        form.Add(preview);
        var save = Add("Save personal target", () => Save(data.WithGoal(selected, amount.Text, kind.SelectedIndex == 1)), true);
        var remove = Add("Remove personal target", async () =>
        {
            var current = data.Goals.Single(g => g.Field == selected);
            var limit = advisorLimits.FirstOrDefault(g => g.Field == selected);
            string effect = limit == null ? "The Dashboard will show intake only."
                : $"Health Advisor will still apply its {limit.Amount:G} {limit.Nutrient.Unit} limit.";
            if (await DisplayAlertAsync($"Remove your {current.Nutrient.Name.ToLowerInvariant()} target?",
                $"{current.Label}\n{effect}", "Remove", "Cancel"))
                await Save(data.WithoutGoal(selected));
        });

        void Preview()
        {
            preview.IsVisible = false;
            if (!amount.IsVisible || string.IsNullOrWhiteSpace(amount.Text)) return;
            try
            {
                var candidate = data.WithGoal(selected, amount.Text, kind.SelectedIndex == 1)
                    .Goals.Single(g => g.Field == selected);
                if (data.Goals.Contains(candidate)) return;
                var next = DailyNutrientTarget.Resolve(selected, candidate,
                    advisorLimits.FirstOrDefault(g => g.Field == selected));
                preview.Text = $"After saving\n{next!.Description}";
            }
            catch (ArgumentException ex) { preview.Text = ex.Message; }
            preview.IsVisible = true;
        }

        void Select(bool adding = false)
        {
            if (nutrient.SelectedIndex < 0) return;
            var field = fields[nutrient.SelectedIndex];
            selected = field.Index;
            var current = data.Goals.FirstOrDefault(g => g.Field == selected);
            var target = targets.FirstOrDefault(t => t.Target.Field == selected);
            source.Text = target?.Description;
            source.IsVisible = target != null;
            bool inherited = advisorLimits.Any(g => g.Field == selected);
            bool edit = !inherited || current != null || adding || personalDraft != null;
            editAdvisor.IsVisible = inherited;
            addPersonal.IsVisible = !edit;
            title.IsVisible = kind.IsVisible = amount.IsVisible = save.IsVisible = edit;
            // The editable controls only ever contain personal data, even when an Advisor limit is active.
            bool maximum = current?.Maximum ?? DailyNutrientTarget.DefaultMaximum(field);
            kind.SelectedIndex = personalDraft?.Kind ?? (maximum ? 1 : 0);
            amount.Placeholder = $"Daily amount ({field.Unit})";
            SemanticProperties.SetDescription(amount, $"Personal daily amount for {field.Name} in {field.Unit}");
            amount.Text = personalDraft?.Amount ?? current?.Amount.ToString("G") ?? "";
            personalDraft = null;
            remove.IsVisible = current != null;
            Preview();
        }
        nutrient.SelectedIndex = selected - 4;
        Select();
        amount.TextChanged += (_, _) => Preview();
        kind.SelectedIndexChanged += (_, _) => Preview();
        nutrient.SelectedIndexChanged += (_, _) => Select();
        addPersonal.Clicked += (_, _) => Select(adding: true);
        if (targets.Length > 0) Note("Daily targets · tap to review");
        foreach (var target in targets)
            Add($"{target.Target.Nutrient.Name} · {target.Target.Label}\n{target.Origin}" +
                (target.Other == null ? "" : $"\n{target.OtherOrigin} · {target.Other.Label}"), () =>
            {
                nutrient.SelectedIndex = target.Target.Field - 4;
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
        if (!PremiumAccess.Allows(PremiumFeature.Transfer))
        {
            Note("Transferring daily targets and saved corrections between Android and Windows requires Premium.");
            Add("View Premium", async () => await PremiumAccess.RequireAsync(this, PremiumFeature.Transfer), true);
            return;
        }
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
            if (!await PremiumAccess.RequireAsync(this, PremiumFeature.Transfer)) return;
            string pass = Passphrase();
            if (Platform.CurrentActivity is not MainActivity activity) throw new IOException();
            if (await AndroidFileDocument.SaveAsync(activity, "CalorieContext-Android" + ReportPreferences.Extension,
                "application/octet-stream", output => data.Export(output, DiaryTransferSource.Android, pass),
                verify: true, required: PremiumFeature.Transfer))
                await DisplayAlertAsync("Saved", "In Windows, open Goals & corrections and choose Android transfer.", "OK");
        }, true);
        Add("Review Windows file", async () =>
        {
            if (!await PremiumAccess.RequireAsync(this, PremiumFeature.Transfer)) return;
            string pass = Passphrase();
            if (Platform.CurrentActivity is not MainActivity activity) throw new IOException();
            using var uri = await activity.PickDocumentAsync();
            if (uri == null || !await PremiumAccess.RequireAsync(this, PremiumFeature.Transfer)) return;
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
                if (await DisplayAlertAsync("Replace report settings?", ReportStorage.ReplaceHelp, "Replace", "Cancel") &&
                    await PremiumAccess.RequireAsync(this, PremiumFeature.Transfer))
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
