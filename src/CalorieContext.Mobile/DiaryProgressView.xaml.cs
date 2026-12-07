namespace CalorieContext.Mobile;

public partial class DiaryProgressView : ContentView
{
    private readonly ProgressRing ring = new();
    internal event EventHandler? ProfileRequested;
    internal event EventHandler? NutrientsRequested;

    public DiaryProgressView()
    {
        InitializeComponent();
        RingCanvas.Drawable = ring;
    }

    internal void Show(DiaryDaySummary? day, bool projected = false)
    {
        var calories = day?.Calories;
        bool partial = calories is { Logged.IsComplete: false };
        CaloriesCaption.Text = (projected, partial) switch
        {
            (true, true) => "Known projected calories",
            (true, false) => "Projected calories",
            (false, true) => "Known calories",
            _ => "Calories logged"
        };
        CaloriesTotal.Text = Nutrition.FormatCalories(calories?.Logged.Subtotal);
        SetNote(CaloriesTarget, TargetNote(calories?.Target, "kcal"));
        SetNote(CaloriesCoverage, CoverageNote(calories));
        var balance = calories?.Remaining;
        CalorieRing.IsVisible = calories.HasValue;
        SetTargetButton.IsVisible = !projected && calories is { HasTarget: false } && ProfileRequested is not null;
        RingLabels.IsVisible = !SetTargetButton.IsVisible;
        CaloriesRemaining.IsVisible = balance.HasValue;
        CaloriesRemaining.Text = balance is double remaining ? $"{Math.Abs(remaining):0.#}" : null;
        RemainingCaption.Text = balance switch
        {
            < 0 => "kcal over",
            not null => "kcal left",
            _ when calories is { HasTarget: true } => "Partial data",
            _ => "No target"
        };
        ring.Fraction = calories?.Fraction ?? 0;
        ring.OverTarget = balance < 0;
        RingCanvas.Invalidate();

        ShowMacro(ProteinTotal, ProteinNote, ProteinBar, ProteinFill, day?.Protein);
        ShowMacro(CarbsTotal, CarbsNote, CarbsBar, CarbsFill, day?.Carbs);
        ShowMacro(FatTotal, FatNote, FatBar, FatFill, day?.Fat);
        NutrientOptions.IsVisible = day is not null && NutrientsRequested is not null;
        AdditionalTotals.Totals = day?.ExtraNutrients;
    }

    private void SetTargetClicked(object? sender, EventArgs e) => ProfileRequested?.Invoke(this, e);
    private void CustomizeNutrientsClicked(object? sender, EventArgs e) => NutrientsRequested?.Invoke(this, e);

    private static void ShowMacro(Label value, Label note, Grid bar, BoxView fill, DiaryProgress? metric)
    {
        value.Text = Nutrition.FormatGrams(metric?.Logged.Subtotal);
        double fraction = Math.Clamp(metric?.Fraction ?? 0, 0, 1);
        bar.IsVisible = metric.HasValue;
        fill.IsVisible = fraction > 0;
        bar.ColumnDefinitions[0].Width = new GridLength(fraction, GridUnitType.Star);
        bar.ColumnDefinitions[1].Width = new GridLength(1 - fraction, GridUnitType.Star);
        var notes = new[] { CoverageNote(metric), TargetNote(metric?.Target, "g") };
        SetNote(note, string.Join('\n', notes.OfType<string>()));
    }

    private static string? CoverageNote(DiaryProgress? metric) => metric is { Logged.IsComplete: false } partial
        ? $"{partial.Logged.KnownEntries:N0} of {partial.Logged.EntryCount:N0} entries" : null;

    private static string? TargetNote(double? target, string unit) => target is double amount
        ? $"Target {DiaryTargets.Format(amount, unit)}" : null;

    private static void SetNote(Label label, string? note)
    {
        label.Text = note;
        label.IsVisible = !string.IsNullOrEmpty(note);
    }

    private sealed class ProgressRing : IDrawable
    {
        private static readonly Color Track = Color.FromArgb("#608A8690");
        private static readonly Color Fill = Color.FromArgb("#668971");
        private static readonly Color Over = Color.FromArgb("#BC7451");

        internal double Fraction { get; set; }
        internal bool OverTarget { get; set; }

        public void Draw(ICanvas canvas, RectF dirtyRect)
        {
            const float stroke = 8;
            float diameter = Math.Min(dirtyRect.Width, dirtyRect.Height) - stroke - 2;
            if (diameter <= 0)
                return;

            float x = dirtyRect.Center.X;
            float y = dirtyRect.Center.Y;
            float radius = diameter / 2;
            canvas.Antialias = true;
            canvas.StrokeSize = stroke;
            canvas.StrokeLineCap = LineCap.Round;
            canvas.StrokeColor = Track;
            canvas.DrawCircle(x, y, radius);

            canvas.StrokeColor = OverTarget ? Over : Fill;
            if (Fraction >= 1)
                canvas.DrawCircle(x, y, radius);
            else if (Fraction > 0)
                canvas.DrawArc(x - radius, y - radius, diameter, diameter, 90, 90 - (float)(360 * Fraction),
                    clockwise: true, closed: false);
        }
    }
}
