using Android.Views;

namespace CalorieContext.Mobile;

internal static class ProfileKeyboard
{
    // Each editor owns its sequence. Hidden unit fields and disabled checks are skipped.
    internal static void SetOrder(params Entry[] visible)
    {
        for (int i = 0; i < visible.Length; i++)
        {
            Entry? next = i + 1 < visible.Length ? visible[i + 1] : null;
            visible[i].ReturnType = next is null ? ReturnType.Done : ReturnType.Next;
            visible[i].ReturnCommand = next is null ? null : new Command(() => next.Focus());
        }
    }

    // Return the same focus handler for fields created after the form opens.
    internal static Action<Entry> Attach(ContentPage page, ScrollView scroll)
    {
        SoftInput? previous = null;
        Entry? active = null;
        page.Appearing += (_, _) =>
        {
            if (Platform.CurrentActivity?.Window is { Attributes: { } attributes } window)
            {
                previous ??= attributes.SoftInputMode;
                window.SetSoftInputMode((attributes.SoftInputMode & ~SoftInput.MaskAdjust) | SoftInput.AdjustResize);
            }
        };
        page.Disappearing += (_, _) =>
        {
            if (previous is { } mode) Platform.CurrentActivity?.Window?.SetSoftInputMode(mode);
            previous = null;
        };

        foreach (var field in scroll.GetVisualTreeDescendants().OfType<Entry>())
            Register(field);
        scroll.SizeChanged += (_, _) => Reveal();
        return Register;

        void Register(Entry field)
        {
            field.Focused += (_, _) => { active = field; Reveal(); };
            field.Unfocused += (_, _) => { if (active == field) active = null; };
        }

        // Android reports the smaller viewport after the IME starts opening.
        void Reveal()
        {
            if (active is not { } field) return;
            scroll.Dispatcher.Dispatch(async () =>
            {
                if (active == field && field.IsFocused && field.Handler is not null && scroll.Handler is not null)
                    await scroll.ScrollToAsync(field, ScrollToPosition.Center, animated: false);
            });
        }
    }
}
