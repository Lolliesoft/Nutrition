using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;

namespace NutritionDiary.Wpf;

public sealed class LiveStatusText : TextBlock
{
    static LiveStatusText() => TextProperty.OverrideMetadata(typeof(LiveStatusText),
        new FrameworkPropertyMetadata(OnTextChanged));

    public LiveStatusText() => AutomationProperties.SetLiveSetting(this, AutomationLiveSetting.Polite);

    private static void OnTextChanged(DependencyObject owner, DependencyPropertyChangedEventArgs args)
    {
        var status = (LiveStatusText)owner;
        if (!status.IsLoaded || !status.IsVisible || string.IsNullOrWhiteSpace(status.Text) ||
            !AutomationPeer.ListenerExists(AutomationEvents.LiveRegionChanged)) return;

        UIElementAutomationPeer.CreatePeerForElement(status)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }
}
