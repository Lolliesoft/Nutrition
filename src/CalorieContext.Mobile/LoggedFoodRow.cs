using NativeView = Android.Views.View;

namespace CalorieContext.Mobile;

// Native clicks respect Android's long-press timeout, accessibility actions and scroll cancellation.
public sealed class LoggedFoodRow : Grid
{
    public event EventHandler? EditRequested;
    public event EventHandler? OptionsRequested;

    protected override void OnHandlerChanging(HandlerChangingEventArgs args)
    {
        if (args.OldHandler?.PlatformView is NativeView old)
        {
            old.Click -= Edit;
            old.LongClick -= Options;
        }
        base.OnHandlerChanging(args);
    }

    protected override void OnHandlerChanged()
    {
        base.OnHandlerChanged();
        if (Handler?.PlatformView is NativeView view)
        {
            view.Click += Edit;
            view.LongClick += Options;
        }
    }

    protected override void OnBindingContextChanged()
    {
        base.OnBindingContextChanged();
        if (BindingContext is DiaryEntry item)
        {
            SemanticProperties.SetDescription(this, $"{item.Name}, {item.PortionDescription}, {item.Energy}" +
                (item.IsProblemFood ? ", problem food" : ""));
            SemanticProperties.SetHint(this, "Tap to edit or hold for food actions");
        }
    }

    private void Edit(object? sender, EventArgs e) => EditRequested?.Invoke(this, EventArgs.Empty);
    private void Options(object? sender, NativeView.LongClickEventArgs e)
    {
        e.Handled = true;
        OptionsRequested?.Invoke(this, EventArgs.Empty);
    }
}
