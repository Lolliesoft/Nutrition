namespace CalorieContext.Mobile;

public partial class LeftoverStorageView : ContentView
{
    public LeftoverStorageView()
    {
        InitializeComponent();
        Place.ItemsSource = Enum.GetNames<PantryLocation>();
        SetStorage(DateOnly.FromDateTime(DateTime.Today), PantryLocation.Fridge, null);
    }

    internal void SetStorage(DateOnly cooked, PantryLocation location, DateOnly? date)
    {
        Place.SelectedIndex = (int)location;
        BestBefore.MinimumDate = cooked.ToDateTime(TimeOnly.MinValue);
        BestBefore.Date = date?.ToDateTime(TimeOnly.MinValue) ?? DateTime.Today;
        HasDate.IsToggled = date.HasValue;
    }

    internal PantryLocation Location => (PantryLocation)Place.SelectedIndex;
    internal DateOnly? Date => HasDate.IsToggled && BestBefore.Date is DateTime chosen ? DateOnly.FromDateTime(chosen) : null;

    private void DateToggled(object? sender, ToggledEventArgs e) => BestBefore.IsVisible = e.Value;
}
