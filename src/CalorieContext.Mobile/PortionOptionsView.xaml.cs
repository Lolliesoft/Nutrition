namespace CalorieContext.Mobile;

public partial class PortionOptionsView : ContentView
{
    public PortionOptionsView() => InitializeComponent();

    internal event Action<PortionUnit>? UnitSelected;
    internal event EventHandler? WholePackageSelected;

    internal void Configure(bool canSwitchUnits, bool hasPackageCount, string unitIdPrefix, string packageId)
    {
        UnitButtons.IsVisible = canSwitchUnits;
        PackageButton.IsVisible = hasPackageCount;
        IsVisible = canSwitchUnits || hasPackageCount;
        if (canSwitchUnits)
        {
            Grid.SetColumnSpan(UnitButtons, hasPackageCount ? 1 : 2);
            ServingsButton.AutomationId = unitIdPrefix + "Servings";
            GramsButton.AutomationId = unitIdPrefix + "Grams";
        }
        if (hasPackageCount)
        {
            PackageButton.AutomationId = packageId;
            Grid.SetColumn(PackageButton, canSwitchUnits ? 1 : 0);
            Grid.SetColumnSpan(PackageButton, canSwitchUnits ? 1 : 2);
        }
    }

    internal void ShowUnit(PortionUnit unit)
    {
        StyleButton(ServingsButton, unit == PortionUnit.Servings);
        StyleButton(GramsButton, unit == PortionUnit.Grams);

        static void StyleButton(Button button, bool selected)
        {
            button.SetDynamicResource(BackgroundColorProperty, selected ? "Accent" : "AccentSurface");
            button.SetDynamicResource(Button.TextColorProperty, selected ? "AccentText" : "Accent");
            SemanticProperties.SetDescription(button, selected ? $"{button.Text}, selected" : button.Text);
        }
    }

    private void UnitClicked(object? sender, EventArgs e) =>
        UnitSelected?.Invoke(ReferenceEquals(sender, GramsButton) ? PortionUnit.Grams : PortionUnit.Servings);

    private void PackageClicked(object? sender, EventArgs e) => WholePackageSelected?.Invoke(this, e);
}
