using CalorieContext.Core;
using Microsoft.Data.Sqlite;
using static CalorieContext.Core.DiaryCorrections;

namespace CalorieContext.Mobile;

internal sealed class NutrientCorrectionPage : ContentPage
{
    private readonly DiaryStore diary;
    private readonly long id;
    private readonly VerticalStackLayout form = new() { Padding = new Thickness(18), Spacing = 12 };
    private readonly ScrollView scroll = new();
    private bool busy, loaded;
    private string? measure;

    internal NutrientCorrectionPage(DiaryStore diary, long id, string? measure = null)
    {
        this.diary = diary;
        this.id = id;
        this.measure = measure;
        Title = "Correct nutrients";
        scroll.Content = form;
        Content = new Grid { SafeAreaEdges = SafeAreaEdges.All, Children = { scroll } };
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (loaded) return;
        loaded = true;
        await Run(session => session.Read(id), Edit);
    }

    protected override bool OnBackButtonPressed() => busy || base.OnBackButtonPressed();

    private async Task Run<T>(Func<DiaryCorrections, T> work, Action<T> show)
    {
        if (busy) return;
        busy = true;
        form.IsEnabled = false;
        NavigationPage.SetHasBackButton(this, false);
        try
        {
            var result = await Task.Run(() => diary.WithCorrections(work));
            show(result);
            await scroll.ScrollToAsync(0, 0, false);
        }
        catch (Exception ex) when (ex is SqliteException or InvalidOperationException or ArgumentException or
            InvalidDataException or IOException or System.Text.Json.JsonException)
        {
            await DisplayAlertAsync(Title!, ex is InvalidOperationException or ArgumentException ?
                ex.Message : "Couldn’t read or update this portion. Reopen it and try again.", "OK");
            if (form.Children.Count == 0) Add("Return", async () => await Navigation.PopAsync());
        }
        finally
        {
            NavigationPage.SetHasBackButton(this, true);
            busy = false;
            form.IsEnabled = true;
        }
    }

    private void Header(Row row)
    {
        form.Children.Clear();
        form.Add(new Label { Text = row.Name, FontSize = 23, FontAttributes = FontAttributes.Bold });
        form.Add(new Label { Text = row.Caption });
        if (row.Mask != 0) form.Add(new Label { Text = row.Marker, FontSize = 14 });
    }

    private void Add(string title, Func<Task> action, bool secondary = false)
    {
        var button = new Button { Text = title };
        if (secondary) button.SetDynamicResource(StyleProperty, "SecondaryButton");
        button.Clicked += async (_, _) => { if (!busy) await action(); };
        form.Add(button);
    }

    private CheckBox Option(string title)
    {
        var box = new CheckBox { MinimumHeightRequest = 46 };
        SemanticProperties.SetDescription(box, title);
        var label = new Label { Text = title, VerticalOptions = LayoutOptions.Center, FontSize = 15 };
        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, _) => box.IsChecked = !box.IsChecked;
        label.GestureRecognizers.Add(tap);
        var line = new Grid { ColumnDefinitions = [new(GridLength.Auto), new(GridLength.Star)], ColumnSpacing = 6 };
        line.Add(box);
        line.Add(label, 1);
        form.Add(line);
        return box;
    }

    private void Edit(Row row)
    {
        Header(row);
        var fields = NutritionField.Food.ToArray();
        var field = fields.FirstOrDefault(f => f.Name == measure) ??
            fields.FirstOrDefault(f => Current(row, f) == null) ?? fields[0];
        var picker = new Picker { ItemsSource = fields.Select(f => f.ToString()).ToArray(),
            SelectedIndex = field.Index, Title = "Nutrient" };
        var old = new Label();
        var input = new Entry { Keyboard = Keyboard.Numeric, ReturnType = ReturnType.Done, AutomationId = "CorrectionValue" };
        void Update()
        {
            if (picker.SelectedIndex < 0) return;
            field = fields[picker.SelectedIndex];
            measure = field.Name;
            old.Text = "Recorded · " + Recorded(row, field);
            input.Text = "";
            input.Placeholder = $"Amount for this portion ({field.Unit})";
            SemanticProperties.SetDescription(input, field.Name + ", " + input.Placeholder);
        }
        Update();
        picker.SelectedIndexChanged += (_, _) => Update();
        form.Add(picker);
        form.Add(old);
        form.Add(input);
        form.Add(new Label { FontSize = 14, Text = "Use the amount for the portion above. Enter 0 only for a known zero. This changes diary entries only." });
        var earlier = row.Portion == "Logged portion" ? null : Option("Look for earlier matching portions with this value missing");
        Add("Review correction", async () =>
        {
            if (!TryAmount(input.Text, out double amount))
            {
                await DisplayAlertAsync(Title!, "Enter an amount from 0 to 999999999.", "OK");
                return;
            }
            bool find = earlier?.IsChecked == true;
            await Run(session => session.Review(row, field, amount, find), result => ReviewChanges(result, find));
        });
    }

    private void ReviewChanges(Preview preview, bool searched)
    {
        Header(preview.Original);
        var field = preview.Field;
        form.Add(new Label { Text = $"{field.Name} · {Recorded(preview.Original, field)} → {preview.Amount:G} {field.Unit}",
            FontSize = 18, FontAttributes = FontAttributes.Bold });
        var choices = new List<(long Id, CheckBox Box)>();
        if (searched)
        {
            form.Add(new Label { Text = preview.Candidates.Length == 0 ? "No earlier matches with a missing value." :
                "Also update these earlier portions? Only checked entries will be included." +
                (preview.Limited ? " Showing the latest 100 matches." : "") });
            foreach (var row in preview.Candidates) choices.Add((row.Id, Option(row.Caption)));
        }
        var remember = Template(preview) == null ? null : Option(ReportStorage.RememberHelp);
        Add("Save correction", async () =>
        {
            if (!await PremiumAccess.RequireAsync(this, PremiumFeature.Diary)) return;
            var ids = choices.Where(x => x.Box.IsChecked).Select(x => x.Id).ToArray();
            var saveRule = remember?.IsChecked == true;
            await Run(session => session.Apply(preview, ids, saveRule), Saved);
        });
        Add("Back to editing", () => { Edit(preview.Original); return Task.CompletedTask; }, true);
    }

    private void Saved(Undo action)
    {
        var updated = action.Edits[0].After;
        Header(updated);
        form.Add(new Label { Text = $"{action.Field.Name} · {Recorded(updated, action.Field)}\n" +
            (action.Edits.Length == 1 ? "1 entry updated." : $"{action.Edits.Length} entries updated.") +
            " You can undo this change until you leave this screen." });
        Add("Done", async () => await Navigation.PopAsync());
        Add("Correct another nutrient", () => { Edit(updated); return Task.CompletedTask; }, true);
        Add("Undo correction", async () =>
        {
            if (!await PremiumAccess.RequireAsync(this, PremiumFeature.Diary)) return;
            await Run(session =>
            {
                session.Revert(action);
                return action.Edits[0].Before;
            }, Edit);
        }, true);
    }
}
