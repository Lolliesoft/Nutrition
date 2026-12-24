using Microsoft.Maui.Controls.Shapes;
using SoftInput = Android.Views.SoftInput;

namespace CalorieContext.Mobile;

// The draft stays local to this sheet. Only the confirmation button changes the diary.
internal sealed class WaterAdjustmentSheet : Grid
{
    internal Label Heading { get; } = new() { Text = "Log water", FontAttributes = FontAttributes.Bold, FontSize = 21 };
    private readonly WaterDay water;
    private readonly long logged;
    private readonly string dayLabel;
    private readonly Label current = Caption("");
    private readonly WaterDropView drop = new() { WidthRequest = 54, HeightRequest = 68, HorizontalOptions = LayoutOptions.Center };
    private readonly Label percent = new() { FontSize = 19, FontAttributes = FontAttributes.Bold, HorizontalTextAlignment = TextAlignment.Center };
    private readonly Label result = Caption("", "WaterSheetPreview");
    private readonly Button add = Choice("Add", "WaterSheetAdd");
    private readonly Button subtract = Choice("Subtract", "WaterSheetSubtract");
    private readonly Entry amount = new()
    {
        AutomationId = "WaterSheetAmount", Keyboard = Keyboard.Numeric, ReturnType = ReturnType.Done,
        FontSize = 19, FontAttributes = FontAttributes.Bold, MaxLength = 10, MinimumHeightRequest = 48
    };
    private readonly Picker units = new()
    {
        AutomationId = "WaterSheetUnit", Title = "Unit", FontSize = 15, MinimumHeightRequest = 48,
        ItemsSource = Enum.GetValues<WaterUnit>().Select(unit => unit.Symbol()).ToArray()
    };
    private readonly Slider slider = new() { AutomationId = "WaterSheetSlider", MinimumHeightRequest = 48 };
    private readonly Button[] presets = [Choice("", "WaterSheetPreset1"), Choice("", "WaterSheetPreset2"), Choice("", "WaterSheetPreset3")];
    private readonly Button save = new() { AutomationId = "WaterSheetSave", LineBreakMode = LineBreakMode.WordWrap };
    private readonly FooterInsets footer;
    private SoftInput? previousMode;
    private WaterUnit unit;
    private bool adding = true;
    private bool syncing;

    internal WaterAdjustmentSheet(DateOnly day, WaterDay water, int quickMl, Action close,
        Action<bool, int> submit, Action openLog, Action setGoal)
    {
        this.water = water;
        logged = water.Millilitres;
        unit = water.Unit;
        bool today = day == DailyNavigation.Today;
        SemanticProperties.SetHeadingLevel(Heading, SemanticHeadingLevel.Level2);
        SemanticProperties.SetDescription(Heading, $"Log water for {day:D}");
        dayLabel = today ? "Today" : day.ToString("ddd, MMM d");
        var cancel = new Button { Text = "×", AutomationId = "WaterSheetCancel", Style = StyleFor("DateStep"), CornerRadius = 24 };
        SemanticProperties.SetDescription(cancel, "Cancel water adjustment");
        cancel.Clicked += (_, _) => close();
        var header = new Grid { ColumnDefinitions = [new(GridLength.Star), new(48)] };
        header.Add(new VerticalStackLayout { VerticalOptions = LayoutOptions.Center, Children = { Heading, current } });
        header.Add(cancel, 1);

        var modes = new Grid { ColumnDefinitions = [new(GridLength.Star), new(GridLength.Star)], ColumnSpacing = 6 };
        modes.Add(add);
        modes.Add(subtract, 1);
        add.Clicked += (_, _) => ChangeMode(true);
        subtract.Clicked += (_, _) => ChangeMode(false);
        subtract.IsEnabled = logged > 0;
        subtract.Opacity = logged > 0 ? 1 : .5;
        var draft = MakeDraft(today, setGoal);

        var log = Choice("Water log & settings", "WaterSheetLog");
        log.Clicked += (_, _) => openLog();
        result.HorizontalTextAlignment = TextAlignment.Center;
        save.Clicked += (_, _) =>
        {
            if (ReadAmount() is int ml && water.CanAdjust(adding, ml)) submit(adding, ml);
        };
        var body = new VerticalStackLayout
        {
            Padding = new Thickness(16, 12, 16, 6), Spacing = 8, VerticalOptions = LayoutOptions.Start,
            Children = { header, modes, draft, result, save, log }
        };
        var dismiss = new Button { BackgroundColor = Colors.Transparent };
        AutomationProperties.SetIsInAccessibleTree(dismiss, false);
        dismiss.Clicked += (_, _) => close();
        var scroll = new ScrollView { Content = body };
        var panel = new Border
        {
            Content = scroll, VerticalOptions = LayoutOptions.End, StrokeThickness = 0, Margin = new Thickness(12, 0),
            StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(22, 22, 0, 0) }
        };
        panel.SetDynamicResource(BackgroundColorProperty, "CardSurface");
        BackgroundColor = Color.FromArgb("#72061423");
        var gap = new RowDefinition(0);
        RowDefinitions = [new(GridLength.Star), gap];
        this.Add(dismiss);
        this.Add(panel);
        footer = new FooterInsets(this, gap);
        Loaded += (_, _) =>
        {
            if (Platform.CurrentActivity?.Window is { Attributes: { } attributes } window)
            {
                previousMode = attributes.SoftInputMode;
                window.SetSoftInputMode((attributes.SoftInputMode & ~SoftInput.MaskAdjust) | SoftInput.AdjustResize);
            }
            footer.Start();
        };
        Unloaded += (_, _) => DismissKeyboard();
        // Fit content until the keyboard, screen height or larger text requires scrolling.
        body.SizeChanged += (_, _) => FitPanel();
        dismiss.SizeChanged += (_, _) => FitPanel();
        void FitPanel()
        {
            if (body.Height > 0 && dismiss.Height > 0)
                panel.HeightRequest = Math.Min(Math.Ceiling(body.Height) + 2, dismiss.Height);
        }
        scroll.SizeChanged += (_, _) => RevealInput();
        amount.HandlerChanged += (_, _) =>
        {
            if (amount.Handler?.PlatformView is Android.Widget.EditText input)
                input.SetSelectAllOnFocus(true);
        };
        amount.Focused += (_, _) => RevealInput();
        amount.Completed += (_, _) => amount.Unfocus();
        void RevealInput()
        {
            if (!amount.IsFocused) return;
            Dispatcher.Dispatch(async () =>
            {
                if (amount.IsFocused && amount.Handler != null && scroll.Handler != null)
                    await scroll.ScrollToAsync(amount, ScrollToPosition.Center, false);
            });
        }
        units.SelectedIndex = (int)unit;
        amount.Text = unit.Input(quickMl);
        amount.TextChanged += (_, _) => { if (!syncing) UpdatePreview(); };
        units.SelectedIndexChanged += (_, _) => ChangeUnit();
        slider.ValueChanged += (_, e) =>
        {
            if (syncing) return;
            int ml = Math.Max(1, (int)Math.Round(e.NewValue));
            if (ReadAmount() != ml) SetAmount(ml, fromSlider: true);
        };
        ChangeMode(true);
    }

    internal void DismissKeyboard()
    {
        amount.Unfocus();
        footer.Stop();
        if (previousMode is { } mode) Platform.CurrentActivity?.Window?.SetSoftInputMode(mode);
        previousMode = null;
    }

    private Grid MakeDraft(bool today, Action setGoal)
    {
        var status = Caption(water.Goal is > 0 ? "After saving" : "No goal set");
        status.HorizontalTextAlignment = TextAlignment.Center;
        percent.SetDynamicResource(Label.TextColorProperty, "HydrationInk");
        percent.IsVisible = water.Goal is > 0;
        var level = new VerticalStackLayout { Spacing = 3, VerticalOptions = LayoutOptions.Center, Children = { status, percent } };
        if (water.Goal is not > 0 && today)
        {
            var goal = Choice("Set goal", "WaterSheetGoal");
            goal.Clicked += (_, _) => setGoal();
            level.Add(goal);
        }
        else if (water.Goal is not > 0)
            status.Text = "No goal set. Set one on Today.";
        var graphic = new Grid
        {
            RowDefinitions = [new(GridLength.Auto), new(GridLength.Auto)],
            ColumnDefinitions = [new(GridLength.Star), new(0)], VerticalOptions = LayoutOptions.Center
        };
        graphic.Add(drop);
        graphic.Add(level, 0, 1);
        var preview = new Border
        {
            StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = 16 }, Padding = new Thickness(4, 6),
            Content = graphic
        };
        preview.SetDynamicResource(BackgroundColorProperty, "HydrationSurface");

        SemanticProperties.SetDescription(units, "Unit for this entry");
        var line = new Grid { ColumnDefinitions = [new(GridLength.Star), new(GridLength.Auto)], ColumnSpacing = 6 };
        units.MinimumWidthRequest = 72;
        line.Add(amount);
        line.Add(units, 1);
        slider.SetDynamicResource(Slider.MinimumTrackColorProperty, "Accent");
        slider.SetDynamicResource(Slider.MaximumTrackColorProperty, "ProgressTrack");
        slider.SetDynamicResource(Slider.ThumbColorProperty, "Accent");
        var choices = new Grid { ColumnDefinitions = [new(GridLength.Star), new(GridLength.Star), new(GridLength.Star)], ColumnSpacing = 5 };
        for (int i = 0; i < presets.Length; i++)
        {
            var preset = presets[i];
            preset.SetDynamicResource(BackgroundColorProperty, "AccentSurface");
            preset.Clicked += (_, _) => { if (preset.CommandParameter is int ml) SetAmount(ml); };
            choices.Add(preset, i);
        }
        var label = Caption("Amount");
        label.FontAttributes = FontAttributes.Bold;
        var fields = new VerticalStackLayout { VerticalOptions = LayoutOptions.Center, Children = { label, line, slider, choices } };
        var draft = new Grid
        {
            RowDefinitions = [new(GridLength.Auto), new(GridLength.Auto)],
            ColumnDefinitions = [new(GridLength.Star), new(new GridLength(2, GridUnitType.Star))],
            ColumnSpacing = 12
        };
        draft.Add(preview);
        draft.Add(fields, 1);
        draft.SizeChanged += (_, _) =>
        {
            var scale = Android.App.Application.Context.Resources?.Configuration?.FontScale ?? 1;
            bool stacked = draft.Width < 260 * scale;
            if (stacked == (Grid.GetRow(fields) == 1)) return;
            Grid.SetColumnSpan(preview, stacked ? 2 : 1);
            Grid.SetRow(fields, stacked ? 1 : 0);
            Grid.SetColumn(fields, stacked ? 0 : 1);
            Grid.SetColumnSpan(fields, stacked ? 2 : 1);
            graphic.ColumnDefinitions[1].Width = stacked ? GridLength.Star : new GridLength(0);
            Grid.SetRow(level, stacked ? 0 : 1);
            Grid.SetColumn(level, stacked ? 1 : 0);
        };
        return draft;
    }

    private void ChangeMode(bool next)
    {
        adding = next;
        foreach (var button in new[] { add, subtract })
        {
            bool active = (button == add) == adding;
            button.SetDynamicResource(BackgroundColorProperty, active ? "Accent" : "AccentSurface");
            button.SetDynamicResource(Button.TextColorProperty, active ? "AccentText" : "Accent");
            SemanticProperties.SetDescription(button, active ? $"{button.Text}, selected" : button.Text);
        }
        // Keep the draft intact when switching modes. Only the quick minus button clamps.
        UpdatePreview();
        UpdatePresets();
    }

    private void ChangeUnit()
    {
        if (units.SelectedIndex < 0 || units.SelectedIndex == (int)unit) return;
        int? ml = ReadAmount();
        if (!ml.HasValue && !string.IsNullOrWhiteSpace(amount.Text))
        {
            units.SelectedIndex = (int)unit;
            result.Text = "Correct or clear the amount before changing units.";
            return;
        }
        unit = (WaterUnit)units.SelectedIndex;
        SetAmount(ml);
        UpdatePresets();
    }

    private void UpdatePresets()
    {
        current.Text = $"{dayLabel} · {unit.Format(logged)} logged";
        SemanticProperties.SetHint(amount, $"Water amount in {unit.Symbol()}");
        int[] sizes = unit is WaterUnit.Cups or WaterUnit.FluidOunces ? [118, 237, 473] : [125, 250, 500];
        for (int i = 0; i < presets.Length; i++)
        {
            var preset = presets[i];
            preset.Text = unit.Input(sizes[i]);
            preset.CommandParameter = sizes[i];
            preset.IsEnabled = water.CanAdjust(adding, sizes[i]);
            preset.Opacity = preset.IsEnabled ? 1 : .5;
            SemanticProperties.SetDescription(preset, $"Use {unit.Format(sizes[i])}");
        }
    }

    private int? ReadAmount() => unit.TryRead(amount.Text, WaterEntry.MaxMillilitres, out long ml) ? (int)ml : null;

    private void SetAmount(int? ml, bool fromSlider = false)
    {
        syncing = true;
        amount.Text = ml is int value ? unit.Input(value) : "";
        syncing = false;
        UpdatePreview(fromSlider);
    }

    private void UpdatePreview(bool fromSlider = false)
    {
        int ml = ReadAmount() ?? 0;
        bool valid = water.CanAdjust(adding, ml);
        long after = valid ? logged + (adding ? ml : -ml) : logged;
        bool hasGoal = water.Goal is > 0;
        drop.SetLevel(hasGoal ? (double)after / water.Goal!.Value : null);
        percent.Text = water.PercentageFor(after);
        result.Text = valid
            ? $"New total · {unit.Format(after)}" + (hasGoal ? $" of {unit.Format(water.Goal!.Value)}" : "")
            : !adding && ml > logged ? $"You can subtract up to {unit.Format(logged)}."
            : ml > 0 ? "Choose a smaller amount."
            : unit == WaterUnit.Millilitres ? "Enter 1 to 9,999 whole mL."
            : $"Enter a positive amount up to {unit.Input(WaterEntry.MaxMillilitres)} {unit.Symbol()}.";
        result.SetDynamicResource(Label.TextColorProperty, valid ? "HydrationInk" : "HealthAlert");
        save.Text = (adding ? "Add " : "Subtract ") + (valid ? unit.Format(ml) : "water");
        save.IsEnabled = valid;
        save.Opacity = valid ? 1 : .5;

        syncing = true;
        // Exact input may extend the range. Hold it steady while the thumb is moving.
        if (!fromSlider)
            slider.Maximum = adding ? Math.Max(1000, ml) : Math.Clamp(logged, 1, WaterEntry.MaxMillilitres);
        slider.Value = Math.Min(ml, slider.Maximum);
        SemanticProperties.SetDescription(slider, $"Adjust water amount, {unit.Format((long)slider.Value)}");
        syncing = false;
    }

    private static Style StyleFor(string key) => (Style)Application.Current!.Resources[key];
    private static Label Caption(string text, string? id = null) => new() { Text = text, FontSize = 13, Style = StyleFor("Caption"), AutomationId = id };
    private static Button Choice(string title, string id) => new() { Text = title, AutomationId = id, Style = StyleFor("FilterButton") };
}
