using System.Globalization;
using CalorieContext.Core;
using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

public partial class CheckInEditorPage
{
    private WorkoutEntry? original;
    private readonly Action<string>? reuseWorkout;
    private WorkoutEntry[] sessions = [];
    private ActivityPace[] paces = [];
    private Task<ActivityLibrary>? activityLibrary;
    private ActivityChoice[] shortcuts = [];
    private Button selected = null!;
    private WeightUnit estimateUnit;
    private WeightCheckIn? basisWeight;
    private bool configuring;
    private WorkoutEntry? SelectedSession => sessions.ElementAtOrDefault(WatchPicker.SelectedIndex);
    private ActivityPace? SelectedPace => paces.ElementAtOrDefault(PacePicker.SelectedIndex);
    private bool UsingWatch => selected == Watch;
    private bool Estimating => selected == Estimate;

    private void ConfigureActivity(CheckInDay context, WorkoutEntry? entry)
    {
        original = entry;
        var energy = activity?.Energy;
        var savedPace = ActivityCalories.SavedPace(activity);
        // Leave room for large type and longer data source names without stretching the illustration.
        Banner.SizeChanged += (_, _) => BannerText.MaximumWidthRequest = Math.Max(0, Banner.Width * .74);
        BannerText.SizeChanged += (_, _) => Banner.SetTextWidth(BannerText.Width);
        ActivityHint.IsVisible = true;
        ActivityName.MaxLength = Math.Max(ActivityCheckIn.MaxNameLength, activity?.Name.Length ?? 0);
        ActivityName.Text = activity?.Name;
        DisplayDuration(activity?.Minutes ?? 30);

        ChoosePace(savedPace ?? ActivityLibrary.DefaultWalk);
        basisWeight = savedPace != null && energy?.Weight is > 0
            ? new WeightCheckIn(day, energy.Weight.Value, WeightUnit.Pounds) : context.EstimateWeight;
        estimateUnit = context.PreferredUnit;
        EstimateUnit.ItemsSource = new[] { "lb", "kg" };
        EstimateUnit.SelectedIndex = estimateUnit == WeightUnit.Pounds ? 0 : 1;
        DisplayWeight();
        EstimateNote.Text = basisWeight == null ? "Enter a weight for this activity only. Your profile will stay the same."
            : savedPace != null && energy?.Weight is > 0 ? "Using the weight saved with this activity."
            : $"Weight from {basisWeight.Day:D}. Changes here apply to this activity only.";

        BasisPicker.ItemsSource = new[] { "Active calories", "Total calories", "Unsure of type", "Duration only" };
        BasisPicker.SelectedIndex = energy?.Method switch
        {
            "manual-total" => 1,
            null => activity == null ? 0 : 3,
            var method when EnergyBalance.IsActive(method) => 0,
            _ => 2
        };
        var calories = energy?.Calories.ToString(CultureInfo.CurrentCulture);
        ManualCalories.MaxLength = Math.Max(ManualCalories.MaxLength, calories?.Length ?? 0);
        ManualCalories.Text = calories;

        // A saved workout already owns its check-in. Selecting it never inserts another row.
        sessions = context.Workouts.Where(s => s.Key != null && (entry?.Key == null || entry.Key == s.Key)).ToArray();
        WatchPicker.ItemsSource = sessions.Select(s => $"{s.Name} · {s.Start?.LocalDateTime:t} · {s.Source}").ToArray();
        WatchPicker.SelectedIndex = sessions.Length == 0 ? -1 : 0;
        Watch.IsEnabled = entry == null || entry.Key != null;
        ModePanel.IsVisible = entry?.Details?.ActiveKcal == null;
        selected = entry?.Key != null && (entry.Details?.ActiveKcal != null || energy == null)
            ? Watch : activity == null || savedPace != null ? Estimate : Manual;

        EstimateUnit.SelectedIndexChanged += WeightUnitChanged;
        EstimateWeight.TextChanged += (_, _) =>
        {
            if (configuring) return;
            basisWeight = Nutrition.TryParseAmount(EstimateWeight.Text, out var value) ? new(day, value, estimateUnit) : null;
            EstimateNote.Text = "This weight applies to this activity only.";
            UpdateActivity();
        };
        foreach (var picker in new[] { PacePicker, WatchPicker, BasisPicker })
            picker.SelectedIndexChanged += (_, _) => UpdateActivity();
        foreach (var field in new[] { ActivityName, ActivityMinutes, ManualCalories })
            field.TextChanged += (_, _) => UpdateActivity();
        UpdateActivity();
    }

    private void DisplayDuration(double minutes)
    {
        var text = minutes.ToString(CultureInfo.CurrentCulture);
        ActivityMinutes.MaxLength = Math.Max(ActivityMinutes.MaxLength, text.Length);
        ActivityMinutes.Text = text;
    }

    // One date-bound snapshot per editor. Search shares the model so a changed star
    // is reflected on return without opening the database a second time.
    private Task<ActivityLibrary> ActivityLibraryAsync()
    {
        if (activityLibrary is not { IsFaulted: false })
            activityLibrary = Task.Run(() =>
            {
                var items = diary.ReadActivityShortcuts(day);
                return new ActivityLibrary(items.Recent, items.Favorites, items.ManualFavorites);
            });
        return activityLibrary;
    }

    private async Task ShowShortcutsAsync()
    {
        try
        {
            var library = await ActivityLibraryAsync();
            if (!IsTopPage) return;
            var choices = library.Shortcuts();
            if (shortcuts.SequenceEqual(choices)) return;
            shortcuts = choices;
            BindableLayout.SetItemsSource(QuickActivities, shortcuts);
            ShortcutPanel.IsVisible = !UsingWatch && shortcuts.Length > 0;
        }
        catch (Exception ex) when (ex is SqliteException or IOException or InvalidDataException)
        {
            // History is optional. Search can retry and the editor still works.
            if (IsTopPage) ShowError("Recent activities and favorites couldn’t load. Tap Search to retry.");
        }
    }

    private void ShortcutClicked(object? sender, EventArgs args)
    {
        if (working || !IsTopPage || UsingWatch || activity != null ||
            sender is not Button { CommandParameter: ActivityChoice row }) return;
        ApplyActivity(row.Name, row.Pace, row.Minutes);
        SemanticScreenReader.Default.Announce($"{row.Name}. {row.ShortcutDetail}. {ActivityEnergy.Text}. {ActivityHint.Text}");
    }

    private void ChoosePace(ActivityPace choice)
    {
        configuring = true;
        SportName.Text = choice.Sport;
        SemanticProperties.SetDescription(CurrentSport, $"{choice.Sport}. Search activities, recent and favorites");
        paces = ActivityCalories.Paces.Where(p => p.Sport == choice.Sport).ToArray();
        PacePicker.ItemsSource = paces.Select(p => p.Pace).ToArray();
        PacePicker.SelectedIndex = Array.IndexOf(paces, choice);
        configuring = false;
    }

    private async void BrowseActivities(object? sender, EventArgs args)
    {
        if (working || !IsTopPage || UsingWatch || !await PremiumAccess.RequireAsync(this, PremiumFeature.Activity)) return;
        working = true;
        try
        {
            await Navigation.PushAsync(new ActivityLibraryPage(diary, day, ActivityLibraryAsync(), selected == Manual, ApplyActivity));
        }
        finally { working = false; }
    }

    private void ApplyActivity(string name, ActivityPace? pace, double? minutes)
    {
        // Only repeat into a new draft. Keep the original duration during edits
        // and the typed duration for a new sport picked from All.
        configuring = true;
        if (activity == null && minutes is double duration) DisplayDuration(duration);
        if (pace != null)
        {
            selected = Estimate;
            ChoosePace(pace);
        }
        else
        {
            selected = Manual;
            ActivityName.Text = name;
            ManualCalories.Text = null;
            BasisPicker.SelectedIndex = 3;
            configuring = false;
        }
        FormError.IsVisible = false;
        UpdateActivity();
    }

    private void DisplayWeight()
    {
        configuring = true;
        // Keep the underlying check-in precision across lb/kg changes.
        EstimateWeight.Text = basisWeight?.AmountIn(estimateUnit).ToString("0.###", CultureInfo.CurrentCulture);
        configuring = false;
    }

    private void WeightUnitChanged(object? sender, EventArgs args)
    {
        if (EstimateUnit.SelectedIndex < 0) return;
        estimateUnit = EstimateUnit.SelectedIndex == 0 ? WeightUnit.Pounds : WeightUnit.Kilograms;
        DisplayWeight();
        UpdateActivity();
    }

    private void SourceClicked(object? sender, EventArgs args)
    {
        if (sender is not Button source || source == selected || working) return;
        selected = source;
        if (selected == Manual && string.IsNullOrWhiteSpace(ActivityName.Text))
            ActivityName.Text = SelectedPace?.Sport;
        UpdateActivity();
    }

    private void MinutesCompleted(object? sender, EventArgs args)
    {
        if (Estimating) EstimateWeight.Focus();
        else if (CaloriesFields.IsVisible) ManualCalories.Focus();
        else AmountCompleted(sender, args);
    }

    private void ActivityInputsChanged(object? sender, EventArgs args)
    {
        if (ActivityInputs.Width <= 0) return;
        var scale = Android.App.Application.Context.Resources?.Configuration?.FontScale ?? 1f;
        var stack = ActivityInputs.Width < 312 * Math.Max(1f, scale);
        Grid.SetColumnSpan(DurationFields, stack ? 2 : 1);
        foreach (var fields in new[] { EstimateFields, CaloriesFields })
        {
            Grid.SetRow(fields, stack ? 1 : 0);
            Grid.SetColumn(fields, stack ? 0 : 1);
            Grid.SetColumnSpan(fields, stack ? 2 : 1);
            fields.Margin = stack ? new Thickness(0, 8, 0, 0) : default;
        }
    }

    private ActivityCheckIn? Draft(out string? error)
    {
        error = null;
        if (UsingWatch && activity == null) return SelectedSession?.Activity;
        if (!Nutrition.TryParseOptionalAmount(ActivityMinutes.Text, activity?.Minutes, out var duration) ||
            duration is not double minutes || !ActivityCheckIn.IsValidDuration(minutes) && activity?.Minutes != minutes)
        {
            error = "Enter a duration above zero, up to 1,440 minutes.";
            return null;
        }
        var name = ActivityName.Text?.Trim();
        DiaryActivityEnergy? energy = activity?.Energy;
        if (Estimating)
        {
            if (SelectedPace is not { } pace) { error = "Choose a pace or intensity."; return null; }
            bool samePace = pace == ActivityCalories.SavedPace(activity);
            name = samePace ? activity!.Name : pace.Name;
            if (basisWeight == null || (energy = ActivityCalories.Estimate(pace.Met, basisWeight, minutes)) == null)
            {
                error = "Check your weight and unit.";
                return null;
            }
            // Retain the original precision when reviewing a Windows estimate without changing inputs.
            if (samePace && activity?.Minutes == minutes && activity.Energy?.Weight == energy.Weight)
                energy = activity.Energy;
        }
        else if (!UsingWatch)
        {
            if (BasisPicker.SelectedIndex == 3) energy = null;
            else
            {
                if (!Nutrition.TryParseOptionalAmount(ManualCalories.Text, energy?.Calories, out var value) ||
                    value is not double kcal || kcal > 50000 && kcal != energy?.Calories)
                {
                    error = "Enter 0–50,000 kcal or choose Duration only.";
                    return null;
                }
                string method = BasisPicker.SelectedIndex switch { 0 => "manual-active", 1 => "manual-total", _ => "unspecified" };
                // Preserve the recorded basis for unmodified synced values, including custom rates.
                if (energy == null || energy.Calories != kcal || method != OriginalBasis(energy.Method) ||
                    minutes != activity?.Minutes || name != activity?.Name)
                    energy = new(kcal, method);
            }
        }
        if (string.IsNullOrWhiteSpace(name)) { error = "Enter an activity name."; return null; }
        return new ActivityCheckIn(activity?.Id ?? 0, day, name, minutes) { Energy = energy };

        static string OriginalBasis(string method) => EnergyBalance.IsActive(method) ? "manual-active"
            : method == "manual-total" ? "manual-total" : "unspecified";
    }

    private void UpdateActivity()
    {
        if (configuring || working) return;
        foreach (var button in new[] { Estimate, Watch, Manual })
        {
            button.SetDynamicResource(BackgroundColorProperty, button == selected ? "CardSurface" : "AccentSurface");
            button.SetDynamicResource(Button.TextColorProperty, button == selected ? "Accent" : "InactiveTabText");
            SemanticProperties.SetDescription(button, button.Text + (button == selected ? ", selected" : ""));
        }
        var noCalories = selected == Manual && BasisPicker.SelectedIndex == 3;
        var useExisting = UsingWatch && activity == null;
        var sport = UsingWatch ? SelectedSession?.Details?.Kind ?? SelectedSession?.Name
            : Estimating ? SelectedPace?.Sport : ActivityName.Text;
        Banner.Show(ActivityIllustration.For(sport));
        ShortcutPanel.IsVisible = !UsingWatch && shortcuts.Length > 0;
        WatchCard.IsVisible = UsingWatch;
        WatchPicker.IsVisible = sessions.Length > 1;
        NameFields.IsVisible = !Estimating && !useExisting;
        BrowseManual.IsVisible = selected == Manual;
        ActivityInputs.IsVisible = !useExisting;
        EstimateFields.IsVisible = PaceFields.IsVisible = EstimateNote.IsVisible = Estimating;
        CaloriesFields.IsVisible = selected == Manual && !noCalories;
        BasisFields.IsVisible = selected == Manual;
        ActivityMinutes.ReturnType = UsingWatch || noCalories ? ReturnType.Done : ReturnType.Next;
        var draft = Draft(out var error);
        var value = draft?.Energy;
        var amount = UsingWatch ? SelectedSession?.Details?.ActiveKcal : noCalories ? draft?.Minutes : value?.Calories;
        EnergyKind.Text = noCalories ? "Duration" : selected == Manual && BasisPicker.SelectedIndex == 1 ? "Total calories"
            : selected == Manual && BasisPicker.SelectedIndex == 2 ? "Reported calories" : "Active calories";
        ActivityEnergy.Text = amount == null ? "—" : noCalories ? ActivityCheckIn.FormatMinutes(amount.Value) : $"{amount:N0} kcal";
        EnergySource.Text = UsingWatch ? SelectedSession?.Source ?? "Health Connect"
            : Estimating ? "Estimated · Above rest" : noCalories ? "No calorie estimate"
            : value?.Method is "met" or "custom-active" ? "Saved estimate"
            : value?.Method == "device-active" ? "Device reading" : "Entered manually";
        if (UsingWatch)
        {
            var session = SelectedSession;
            WatchTitle.Text = session?.Name ?? "No saved workout for this date";
            WatchDetails.Text = session == null
                ? "To import or link a workout, open Dashboard → Workouts → View all workouts → Review workouts."
                : $"{session.TimeRange} · {session.Duration}\n{session.Source} via Health Connect\n" +
                    (session.Details?.ActiveKcal == null ? "No active calories shared for this session. " : "") +
                    "This workout already has a check-in. It counts once.";
        }
        CalculationDetail.IsVisible = !UsingWatch;
        SourceDetails.IsVisible = Estimating;
        CalculationDetail.Text = Estimating && SelectedPace is { } pace
            ? $"2024 Adult Compendium · {pace.Met:0.#} MET · {pace.Code}" + (pace.Sport == "Walking" ? " · Level ground" : "")
            : noCalories ? "Save time without recording calories." : BasisPicker.SelectedIndex == 0
                ? "Choose active calories for energy above rest."
                : "Total and unknown calories stay separate from active calories.";
        ActivityHint.Text = error ?? "Your food target stays the same.";
        SaveButton.Text = useExisting ? draft == null ? "Back to check-ins" : "Use saved workout" : "Save activity";
        SaveButton.IsEnabled = draft != null || useExisting;
    }

    private async void CalculationClicked(object? sender, EventArgs e)
    {
        if (SelectedPace is not { } pace || working) return;
        var text = $"{pace.Name}\n2024 Adult Compendium · {pace.Met:0.#} MET · Code {pace.Code}\n\n" +
            "This reference covers adults aged 19–59. The estimate subtracts one resting MET to show energy above rest. Actual energy use varies.\n\n" +
            "Active kcal = (MET − 1) × 3.5 × weight in kg × minutes ÷ 200.";
        if (!await DisplayAlertAsync("How we estimate calories", text, "Open source", "Close")) return;
        try
        {
            if (await Browser.Default.OpenAsync(new Uri(pace.Reference), BrowserLaunchMode.External)) return;
        }
        catch (Exception ex) when (ex is FeatureNotSupportedException or Android.Content.ActivityNotFoundException) { }
        if (IsTopPage) await DisplayAlertAsync("Couldn’t open the source", pace.Reference, "Close");
    }

    private async Task SaveActivityAsync()
    {
        var candidate = Draft(out var error);
        if (UsingWatch && activity == null)
        {
            if (IsTopPage)
            {
                working = true;
                try
                {
                    if (SelectedSession?.Key is { } key) reuseWorkout?.Invoke(key);
                    await Navigation.PopAsync();
                }
                finally { working = false; }
            }
            return;
        }
        if (candidate == null)
        {
            ShowError(error ?? "Check the activity details.");
            return;
        }
        // Review any new match before adding or changing a manual check-in. Editing
        // only the calories on an intentionally separate activity needs no reminder.
        var matches = original?.Key == null ? ActivityCalories.SimilarWatches(sessions, candidate) : null;
        if (matches is { Length: > 0 } && (activity?.Name != candidate.Name || activity.Minutes != candidate.Minutes))
        {
            working = true;
            try
            {
                string Summary(WorkoutEntry entry) => $"{entry.Name} · {entry.Duration} · {entry.Source} · {entry.Start?.LocalDateTime:t}";
                if (activity != null)
                {
                    var text = string.Join("\n", matches.Select(Summary));
                    if (!await DisplayAlertAsync("Similar workout saved", $"{text}\n\nSave these changes only if this was a separate activity.",
                        "Keep separate", "Cancel")) return;
                }
                else
                {
                    const string separate = "Add separate activity";
                    string[] options = [.. matches.Select((m, i) => $"Use {i + 1} · {Summary(m)}"), separate];
                    var choice = await DisplayActionSheetAsync("Already recorded? Use a saved workout to count it once.", "Cancel", null, options);
                    if (choice != separate)
                    {
                        int index = Array.IndexOf(options, choice);
                        if (index >= 0 && IsTopPage && matches[index].Key is { } key)
                        {
                            reuseWorkout?.Invoke(key);
                            await Navigation.PopAsync();
                        }
                        return;
                    }
                }
            }
            finally { working = false; }
        }
        if (IsTopPage) await PersistAsync(() => { diary.SaveActivity(candidate, original, matches); return null; });
    }
}
