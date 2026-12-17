namespace CalorieContext.Mobile;

public partial class BarcodeCameraPage : ContentPage
{
    private readonly Func<string, Task> useBarcode;
    private bool closing;

    internal BarcodeCameraPage(Func<string, Task> useBarcode)
    {
        this.useBarcode = useBarcode;
        InitializeComponent();
        FrameView.Detected += async code => await CloseAsync(code);
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        FrameView.Start();
    }

    protected override void OnDisappearing()
    {
        FrameView.Close();
        base.OnDisappearing();
    }

    private async void CancelClicked(object? sender, EventArgs e) => await CloseAsync(null);

    private async Task CloseAsync(string? code)
    {
        if (closing || !ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this))
            return;
        closing = true;
        FrameView.Pause();
        await Navigation.PopAsync();
        if (code is not null)
            await useBarcode(code);
    }
}
