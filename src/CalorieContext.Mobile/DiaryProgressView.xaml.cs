namespace CalorieContext.Mobile;

public partial class DiaryProgressView : ContentView
{
    private readonly ProgressRing ring = new();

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
        CalorieRing.IsVisible = balance.HasValue;
        if (balance is double remaining)
        {
            CaloriesRemaining.Text = $"{Math.Abs(remaining):0.#}";
            RemainingCaption.Text = remaining < 0 ? "kcal over" : "kcal left";
            ring.Fraction = calories!.Value.Fraction!.Value;
            ring.OverTarget = remaining < 0;
            RingCanvas.Invalidate();
        }

        ShowMacro(ProteinTotal, ProteinNote, ProteinBar, day?.Protein);
        ShowMacro(CarbsTotal, CarbsNote, CarbsBar, day?.Carbs);
        ShowMacro(FatTotal, FatNote, FatBar, day?.Fat);
    }

    private static void ShowMacro(Label value, Label note, ProgressBar bar, DiaryProgress? metric)
    {
        value.Text = Nutrition.FormatGrams(metric?.Logged.Subtotal);
        double? fraction = metric?.Fraction;
        bar.IsVisible = fraction.HasValue;
        bar.Progress = fraction.GetValueOrDefault();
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
        private static readonly Color Track = Color.FromArgb("#38948197");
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
