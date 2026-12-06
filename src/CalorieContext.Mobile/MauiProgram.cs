using Microsoft.Maui.Handlers;
using Microsoft.Maui.Platform;
using ZXing.Net.Maui.Controls;

namespace CalorieContext.Mobile;

public static class MauiProgram
{
    public static MauiApp CreateMauiApp()
    {
        var app = MauiApp.CreateBuilder().UseMauiApp<App>().UseBarcodeReader().Build();

        ToolbarHandler.Mapper.AppendToMapping(nameof(Toolbar.ToolbarItems), TintOverflow);
        ToolbarHandler.Mapper.AppendToMapping(nameof(Toolbar.BarTextColor), TintOverflow);

        return app;
    }

    private static void TintOverflow(IToolbarHandler handler, IToolbar view)
    {
        if (view is Toolbar { BarTextColor: { } textColor } && handler.PlatformView.OverflowIcon is { } icon)
            icon.Mutate().SetTint(textColor.ToPlatform());
    }
}
