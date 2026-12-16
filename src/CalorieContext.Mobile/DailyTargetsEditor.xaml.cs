using System.Globalization;

namespace CalorieContext.Mobile;

public partial class DailyTargetsEditor : ContentView
{
    private DiaryTargets loaded;

    private MacroSplit ratio;
    private bool painting;
    private Entry? waterInput;
    internal MacroSplit? Split => RatioFields.IsVisible ? ratio : null;
    private readonly SplitRing chart = new();

    public DailyTargetsEditor()
    {
        InitializeComponent();
        Ring.Drawable = chart;
        LinkGrams(ProteinInput, ProteinGramsSlider, 300, SplitRing.Palette[0]);
        LinkGrams(CarbsInput, CarbsGramsSlider, 500, SplitRing.Palette[1]);
        LinkGrams(FatInput, FatGramsSlider, 200, SplitRing.Palette[2]);
        var sliders = new[] { ProteinSlider, CarbsSlider, FatSlider };
        for (int i = 0; i < sliders.Length; i++)
        {
            int index = i;
            sliders[i].MinimumTrackColor = SplitRing.Palette[i];
            sliders[i].ThumbColor = SplitRing.Palette[i];
            sliders[i].ValueChanged += (_, e) =>
            {
                if (painting || Split is null) return;
                ratio = ratio.Move(index, (int)Math.Round(e.NewValue));
                RefreshRatio();
                Edited?.Invoke(this, EventArgs.Empty);
            };
        }
        CaloriesInput.TextChanged += (_, _) => RefreshRatio();
        foreach (var input in new[] { CaloriesInput, ProteinInput, CarbsInput, FatInput })
            input.TextChanged += (_, _) => Edited?.Invoke(this, EventArgs.Empty);
    }

    internal event EventHandler? Edited;

    private static void LinkGrams(Entry field, Slider slider, double range, Color color)
    {
        bool syncing = false;
        slider.Maximum = range;
        slider.MinimumTrackColor = slider.ThumbColor = color;
        field.TextChanged += (_, args) =>
        {
            if (syncing) return;
            syncing = true;
            try
            {
                // Preserve decimal text, including incomplete edits, and expand for larger targets.
                bool valid = DiaryTargets.TryParseOptional(args.NewTextValue, null, out var grams);
                double value = valid ? grams ?? 0 : 0;
                slider.Maximum = Math.Max(range, value);
                slider.Value = value;
            }
            finally { syncing = false; }
        };
        slider.ValueChanged += (_, args) =>
        {
            if (syncing) return;
            syncing = true;
            try
            {
                double grams = Math.Round(args.NewValue, MidpointRounding.AwayFromZero);
                field.Text = grams <= 0 ? "" : grams.ToString(CultureInfo.CurrentCulture);
            }
            finally { syncing = false; }
        };
    }

    internal void FollowWith(Entry water) => waterInput = water;

    private void ChooseMode(object? sender, EventArgs e)
    {
        bool link = sender == PercentButton;
        if (link == RatioFields.IsVisible) return;
        if (link && TryRead(out var targets, out _)) ratio = MacroSplit.FromGrams(targets);
        if (!link && LinkedTargets() is { } grams)
        {
            ProteinInput.Text = grams.Protein?.ToString();
            CarbsInput.Text = grams.Carbs?.ToString();
            FatInput.Text = grams.Fat?.ToString();
        }
        ShowMode(link);
        Edited?.Invoke(this, EventArgs.Empty);
    }

    private void ShowMode(bool link)
    {
        ModeHint.Text = link ? "Enter calories and adjust the split. Moving one slider balances the others."
            : "Type grams or use the sliders. Clear a field or slide all the way left to unset a target.";
        GramFields.IsVisible = !link;
        RatioFields.IsVisible = link;
        foreach (var button in new[] { GramsButton, PercentButton })
        {
            bool selected = (button == PercentButton) == link;
            SemanticProperties.SetDescription(button, selected ? $"{button.Text}, selected" : button.Text);
            button.SetDynamicResource(Button.BackgroundColorProperty, selected ? "Accent" : "AccentSurface");
            button.SetDynamicResource(Button.TextColorProperty, selected ? "AccentText" : "Accent");
        }
        List<Entry> order = [CaloriesInput];
        if (!link) order.AddRange([ProteinInput, CarbsInput, FatInput]);
        if (waterInput is not null) order.Add(waterInput);
        ProfileKeyboard.SetOrder(order.ToArray());
        RefreshRatio();
    }

    private DiaryTargets? LinkedTargets() =>
        DiaryTargets.TryParseOptional(CaloriesInput.Text, loaded.Calories, out var kcal) ? ratio.Calculate(kcal) : null;

    private void RefreshRatio()
    {
        if (Split is null || painting) return;
        painting = true;
        try
        {
            var grams = LinkedTargets();
            ProteinSlider.Value = ratio.Protein;
            CarbsSlider.Value = ratio.Carbs;
            FatSlider.Value = ratio.Fat;
            ProteinReadout.Text = Summary("Protein", ratio.Protein, grams?.Protein);
            CarbsReadout.Text = Summary("Carbs", ratio.Carbs, grams?.Carbs);
            FatReadout.Text = Summary("Fat", ratio.Fat, grams?.Fat);
            SemanticProperties.SetDescription(ProteinSlider, $"Protein {ratio.Protein} percent");
            SemanticProperties.SetDescription(CarbsSlider, $"Carbs {ratio.Carbs} percent");
            SemanticProperties.SetDescription(FatSlider, $"Fat {ratio.Fat} percent");
            chart.Split = ratio;
            Ring.Invalidate();
        }
        finally { painting = false; }

        static string Summary(string name, int part, double? amount) =>
            $"{name}  {part}%" + (amount.HasValue ? $"   ·   {amount:0.#} g" : "");
    }

    private sealed class SplitRing : IDrawable
    {
        internal static readonly Color[] Palette = [Color.FromArgb("#398673"), Color.FromArgb("#BC771F"), Color.FromArgb("#A26094")];
        internal MacroSplit Split { get; set; }
        public void Draw(ICanvas canvas, RectF bounds)
        {
            if (!Split.IsValid) return;
            float size = Math.Min(bounds.Width, bounds.Height);
            canvas.StrokeSize = size * .145f;
            float radius = size * .40f;
            float angle = 90;
            int i = 0;
            foreach (int part in new[] { Split.Protein, Split.Carbs, Split.Fat })
            {
                float end = angle - part * 3.6f;
                canvas.StrokeColor = Palette[i++];
                canvas.DrawArc(bounds.Center.X - radius, bounds.Center.Y - radius, radius * 2, radius * 2,
                    angle - .8f, end + .8f, true, false);
                angle = end;
            }
        }
    }

    // Keep separate drafts when the user switches methods, even while typing a decimal.
    internal sealed record Inputs(string? Calories, string? Protein, string? Carbs, string? Fat, MacroSplit? Ratio = null);
    internal Inputs Capture() => new(CaloriesInput.Text, ProteinInput.Text, CarbsInput.Text, FatInput.Text, Split);

    internal void Load(DiaryTargets targets, Inputs? edits = null, MacroSplit? split = null)
    {
        loaded = targets;
        if (edits is not null) split = edits.Ratio;
        ratio = split ?? MacroSplit.FromGrams(targets);
        edits ??= new(targets.Calories?.ToString(CultureInfo.CurrentCulture),
            targets.Protein?.ToString(CultureInfo.CurrentCulture), targets.Carbs?.ToString(CultureInfo.CurrentCulture),
            targets.Fat?.ToString(CultureInfo.CurrentCulture));
        CaloriesInput.Text = edits.Calories;
        ProteinInput.Text = edits.Protein;
        CarbsInput.Text = edits.Carbs;
        FatInput.Text = edits.Fat;
        ShowMode(split.HasValue);
    }

    internal bool TryRead(out DiaryTargets targets, out string error)
    {
        targets = default;
        if (Split.HasValue)
        {
            var result = LinkedTargets();
            targets = result.GetValueOrDefault();
            error = result.HasValue ? "" : "Enter daily calories to calculate all three macros, or switch to Grams.";
            return result.HasValue;
        }
        string nutrient;
        if (!DiaryTargets.TryParseOptional(CaloriesInput.Text, loaded.Calories, out var calories))
            nutrient = "calorie";
        else if (!DiaryTargets.TryParseOptional(ProteinInput.Text, loaded.Protein, out var protein))
            nutrient = "protein";
        else if (!DiaryTargets.TryParseOptional(CarbsInput.Text, loaded.Carbs, out var carbs))
            nutrient = "carb";
        else if (!DiaryTargets.TryParseOptional(FatInput.Text, loaded.Fat, out var fat))
            nutrient = "fat";
        else
        {
            targets = new DiaryTargets(calories, protein, carbs, fat);
            error = "";
            return true;
        }

        error = $"Enter a {nutrient} target greater than zero, or leave it blank.";
        return false;
    }
}
