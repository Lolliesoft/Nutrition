using Android.Views;
using AndroidX.Core.View;
using NativeView = Android.Views.View;

namespace CalorieContext.Mobile;

public partial class EntryPage
{
    private readonly int[] layoutPosition = new int[2];
    private NativeView? footerLayout;
    private ViewTreeObserver? footerObserver;
    private FooterInsetListener? footerListener;

    private void StartTrackingFooterInsets()
    {
        EntryLayout.HandlerChanged -= EntryLayoutHandlerChanged;
        EntryLayout.HandlerChanged += EntryLayoutHandlerChanged;
        EntryLayoutHandlerChanged(null, EventArgs.Empty);
    }

    protected override void OnDisappearing()
    {
        EntryLayout.HandlerChanged -= EntryLayoutHandlerChanged;
        StopTrackingFooterInsets();
        base.OnDisappearing();
    }

    private void EntryLayoutHandlerChanged(object? sender, EventArgs e)
    {
        StopTrackingFooterInsets();
        if (EntryLayout.Handler?.PlatformView is not NativeView layout ||
            layout.ViewTreeObserver is not { IsAlive: true } observer)
            return;
        footerLayout = layout;
        footerObserver = observer;
        footerListener ??= new FooterInsetListener(UpdateFooterInsets);
        footerObserver.AddOnGlobalLayoutListener(footerListener);
        UpdateFooterInsets();
    }

    private void StopTrackingFooterInsets()
    {
        var observer = footerObserver is { IsAlive: true } ? footerObserver : footerLayout?.ViewTreeObserver;
        if (observer is { IsAlive: true } && footerListener is not null)
            observer.RemoveOnGlobalLayoutListener(footerListener);
        footerObserver = null;
        footerLayout = null;
    }

    private async void PortionCompleted(object? sender, EventArgs e)
    {
        await Portion.HideSoftInputAsync(CancellationToken.None);
        Portion.Unfocus();
        UpdateFooterInsets();
    }

    private void UpdateFooterInsets()
    {
        if (EntryLayout.Handler?.PlatformView is not NativeView { IsAttachedToWindow: true, Height: > 0 } layout)
            return;
        int bottom;
        if (OperatingSystem.IsAndroidVersionAtLeast(30)
            && Platform.CurrentActivity?.WindowManager?.CurrentWindowMetrics?.Bounds is { } window &&
            ViewCompat.GetRootWindowInsets(layout) is { } insets)
        {
            int navigation = insets.GetInsetsIgnoringVisibility(WindowInsetsCompat.Type.NavigationBars() |
                WindowInsetsCompat.Type.DisplayCutout())?.Bottom ?? 0;
            int keyboard = insets.GetInsets(WindowInsetsCompat.Type.Ime())?.Bottom ?? 0;
            bottom = window.Bottom - Math.Max(navigation, keyboard);
        }
        else
        {
            using var visible = new Android.Graphics.Rect();
            layout.GetWindowVisibleDisplayFrame(visible);
            bottom = visible.Bottom;
        }

        layout.GetLocationOnScreen(layoutPosition);
        float density = layout.Resources?.DisplayMetrics?.Density ?? 1;
        // The page can already reserve the inset. Add only the area underneath system controls.
        double gap = Math.Max(0, layoutPosition[1] + layout.Height - bottom) / density;
        if (Math.Abs(SystemBarGap.Height.Value - gap) >= 0.5)
            SystemBarGap.Height = new GridLength(gap);
    }

    private sealed class FooterInsetListener(Action update) : Java.Lang.Object, ViewTreeObserver.IOnGlobalLayoutListener
    {
        public void OnGlobalLayout() => update();
    }
}
