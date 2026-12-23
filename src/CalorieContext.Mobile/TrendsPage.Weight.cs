using Android.Views;
using NativeView = Android.Views.View;

namespace CalorieContext.Mobile;

public partial class TrendsPage
{
    private DatedReading[] weightReadings = [];
    private WeightUnit weightUnit;
    private bool syncingPickers;
    private int activePoint = -1;
    private float startX, startY;
    private bool dragging;

    private void ToggleGoalSteps(object? sender, EventArgs e) => ShowGoalSteps(!GoalStepsDetail.IsVisible);

    private void ShowGoalSteps(bool visible)
    {
        GoalStepsDetail.IsVisible = visible;
        GoalStepsToggle.Text = visible ? "Hide milestones" : "Show all milestones";
    }

    private async void WeightCheckInClicked(object? sender, EventArgs e)
    {
        if (closing) return;
        closing = true;
        try { await Navigation.PushAsync(new CheckInPage(diary, end)); }
        finally { closing = false; }
    }

    private void WeightResetClicked(object? sender, EventArgs e) =>
        SelectWeights(0, weightReadings.Length - 1);

    private void WeightDateChanged(object? sender, EventArgs e)
    {
        if (!syncingPickers && FromWeight.SelectedIndex >= 0 && ToWeight.SelectedIndex >= 0)
            SelectWeights(FromWeight.SelectedIndex, ToWeight.SelectedIndex);
    }

    private void SelectWeights(int a, int b)
    {
        if (a < 0 || b < 0 || a >= weightReadings.Length || b >= weightReadings.Length) return;
        var selection = WeightComparison.Between(weightReadings[a], weightReadings[b]);
        syncingPickers = true;
        try
        {
            FromWeight.SelectedIndex = Math.Min(a, b);
            ToWeight.SelectedIndex = Math.Max(a, b);
        }
        finally { syncingPickers = false; }
        WeightReset.IsVisible = weightReadings.Length > 1 &&
            (FromWeight.SelectedIndex != 0 || ToWeight.SelectedIndex != weightReadings.Length - 1);
        if (selection == weightPlot.Selection) return;
        weightPlot.Selection = selection;
        WeightChange.Text = selection.Single
            ? $"{selection.From.Day:MMM d} · {selection.From.Value:0.##} {WeightCheckIn.Symbol(weightUnit)}"
            : selection.ChangeText(weightUnit);
        DeltaBadge.IsVisible = !selection.Single;
        ChangePercent.Text = selection.PercentageText;
        if (weightReadings.Length > 1)
            WeightNote.Text = selection.Single ? $"Selected check-in · {weightReadings.Length} check-ins"
                : $"Change · {selection.From.Day:MMM d} – {selection.To.Day:MMM d} · {weightReadings.Length} check-ins";
        WeightChart.Invalidate();
    }

    private void WeightHandlerChanged(object? sender, EventArgs e)
    {
        if (WeightChart.Handler?.PlatformView is NativeView view) view.Touch += ChartTouch;
    }

    private void WeightHandlerChanging(object? sender, HandlerChangingEventArgs e)
    {
        if (e.OldHandler?.PlatformView is NativeView view) view.Touch -= ChartTouch;
    }

    // Keep a horizontal comparison drag on the chart, but let vertical gestures scroll Progress.
    private void ChartTouch(object? sender, NativeView.TouchEventArgs e)
    {
        if (sender is not NativeView view || e.Event is not MotionEvent motion || weightReadings.Length < 2)
        {
            e.Handled = false;
            return;
        }
        float density = view.Resources?.DisplayMetrics?.Density ?? 1;
        float x = motion.GetX() / density, y = motion.GetY() / density;
        int index = weightPlot.NearestReading(x);
        if (motion.ActionMasked == MotionEventActions.Down)
        {
            activePoint = index;
            startX = x;
            startY = y;
            dragging = false;
            if (index >= 0) view.Parent?.RequestDisallowInterceptTouchEvent(true);
        }
        e.Handled = activePoint >= 0;
        if (!e.Handled) return;
        switch (motion.ActionMasked)
        {
            case MotionEventActions.Move:
                if (!dragging && Math.Abs(y - startY) > Math.Max(6, Math.Abs(x - startX)))
                {
                    Release();
                    return;
                }
                dragging |= Math.Abs(x - startX) > 5;
                if (dragging) SelectWeights(activePoint, index);
                break;
            case MotionEventActions.Up:
                int anchorPoint = !dragging && weightPlot.Selection is { Single: true }
                    ? FromWeight.SelectedIndex : activePoint;
                SelectWeights(anchorPoint, index);
                Release();
                break;
            case MotionEventActions.PointerDown:
            case MotionEventActions.Cancel:
                Release();
                break;
        }

        void Release()
        {
            activePoint = -1;
            view.Parent?.RequestDisallowInterceptTouchEvent(false);
        }
    }
}
