namespace CalorieContext.Mobile;

public partial class BodyProfileSummary : ContentView
{
    public BodyProfileSummary() => InitializeComponent();

    public event EventHandler? EditRequested;
    private void EditBodyClicked(object? sender, EventArgs e) => EditRequested?.Invoke(this, e);

    internal void Show(BodyProfileStatus body)
    {
        CurrentWeight.Text = body.Current?.Format(body.Unit) ?? "—";
        WeightDate.IsVisible = body.Current is not null;
        WeightDate.Text = body.Current?.Day.ToString("d");
        TargetWeight.Text = body.TargetText ?? "—";
        HeightValue.Text = body.Settings.HeightText ?? "—";
        Bmi.Text = body.Bmi?.ToString("0.0") ?? "—";
        SexValue.Text = body.Settings.Sex?.ToString() ?? "—";
    }
}
