namespace CalorieContext.Mobile;

// Touch and the two accessible step buttons select the same points on both history charts.
internal sealed class HistoryPlot
{
    private readonly GraphicsView view;
    private readonly DatedValueChart chart;
    private readonly Button previous, next;
    private DatedReading[] points = [];
    private Action<int>? selected;
    private int current;

    internal HistoryPlot(GraphicsView view, Button previous, Button next, bool connect, bool bridgeGaps = true)
    {
        this.view = view;
        this.previous = previous;
        this.next = next;
        chart = new(connect, bridgeGaps);
        view.Drawable = chart;
        view.StartInteraction += (_, e) => Touch(e.Touches);
        view.DragInteraction += (_, e) => Touch(e.Touches);
        previous.Clicked += (_, _) => Select(current - 1);
        next.Clicked += (_, _) => Select(current + 1);
    }

    internal void Show(DateOnly start, DateOnly end, DatedReading[] values, Action<int> selection, Func<double, string>? axis = null)
    {
        points = values;
        selected = selection;
        chart.CustomAxis = axis;
        chart.Show(start, end, values);
        Select(points.Length - 1);
    }

    internal void Clear()
    {
        points = [];
        selected = null;
        chart.Show(default, default, []);
        view.Invalidate();
    }

    private void Touch(PointF[] pointsTouched)
    {
        if (pointsTouched.Length > 0) Select(chart.NearestReading(pointsTouched[0].X));
    }

    private void Select(int index)
    {
        if (index < 0 || index >= points.Length) return;
        current = index;
        previous.IsEnabled = index > 0;
        next.IsEnabled = index < points.Length - 1;
        chart.Selection = WeightComparison.Between(points[index], points[index]);
        view.Invalidate();
        selected?.Invoke(index);
    }
}
