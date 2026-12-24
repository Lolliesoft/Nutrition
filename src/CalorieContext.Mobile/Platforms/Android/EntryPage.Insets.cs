using Android.Views;
using AndroidX.Core.View;
using NativeView = Android.Views.View;

namespace CalorieContext.Mobile;

public partial class EntryPage
{
    private FooterInsets? footer;

    private void StartTrackingFooterInsets() =>
        (footer ??= new FooterInsets(EntryLayout, SystemBarGap)).Start();

    protected override void OnDisappearing()
    {
        previewVersion++;
        footer?.Stop();
        base.OnDisappearing();
    }

    private async void PortionCompleted(object? sender, EventArgs e)
    {
        await Portion.HideSoftInputAsync(CancellationToken.None);
        Portion.Unfocus();
        footer?.Update();
    }
}

// Reserve only the part of a fixed action bar obscured by Android navigation or the IME.
internal sealed class FooterInsets(Grid root, RowDefinition spacer)
{
    private readonly int[] layoutPosition = new int[2];
    private NativeView? footerLayout;
    private ViewTreeObserver? footerObserver;
    private FooterInsetListener? footerListener;

    internal void Start()
    {
        root.HandlerChanged -= HandlerChanged;
        root.HandlerChanged += HandlerChanged;
        HandlerChanged(null, EventArgs.Empty);
    }

    internal void Stop()
    {
        root.HandlerChanged -= HandlerChanged;
        Detach();
    }

    private void HandlerChanged(object? sender, EventArgs e)
    {
        Detach();
        if (root.Handler?.PlatformView is not NativeView layout ||
            layout.ViewTreeObserver is not { IsAlive: true } observer)
            return;
        footerLayout = layout;
        footerObserver = observer;
        footerListener ??= new FooterInsetListener(Update);
        footerObserver.AddOnGlobalLayoutListener(footerListener);
        Update();
    }

    private void Detach()
    {
        var observer = footerObserver is { IsAlive: true } ? footerObserver : footerLayout?.ViewTreeObserver;
        if (observer is { IsAlive: true } && footerListener is not null)
            observer.RemoveOnGlobalLayoutListener(footerListener);
        footerObserver = null;
        footerLayout = null;
    }

    internal void Update()
    {
        if (root.Handler?.PlatformView is not NativeView { IsAttachedToWindow: true, Height: > 0 } layout)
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
        if (Math.Abs(spacer.Height.Value - gap) >= 0.5)
            spacer.Height = new GridLength(gap);
    }

    private sealed class FooterInsetListener(Action update) : Java.Lang.Object, ViewTreeObserver.IOnGlobalLayoutListener
    {
        public void OnGlobalLayout() => update();
    }
}
