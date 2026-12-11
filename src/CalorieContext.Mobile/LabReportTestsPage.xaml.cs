using System.ComponentModel;

namespace CalorieContext.Mobile;

internal sealed class LabReportTestChoice(string name, bool isSelected) : INotifyPropertyChanged
{
    private bool selected = isSelected;
    public string Name => name;
    public event PropertyChangedEventHandler? PropertyChanged;

    public bool IsSelected
    {
        get => selected;
        set
        {
            if (value == selected)
                return;
            selected = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSelected)));
        }
    }
}

public partial class LabReportTestsPage : ContentPage
{
    private readonly LabReportTestChoice[] choices;
    private readonly Action<IReadOnlySet<string>> apply;

    internal LabReportTestsPage(IEnumerable<string> tests, IReadOnlySet<string> selected, Action<IReadOnlySet<string>> apply)
    {
        this.apply = apply;
        choices = tests.Select(test => new LabReportTestChoice(test, selected.Contains(test))).ToArray();
        InitializeComponent();
        Tests.ItemsSource = choices;
    }

    private void SelectAllClicked(object? sender, EventArgs e) => SetAll(true);
    private void ClearClicked(object? sender, EventArgs e) => SetAll(false);

    private void SetAll(bool selected)
    {
        foreach (var choice in choices)
            choice.IsSelected = selected;
    }

    private async void ApplyClicked(object? sender, EventArgs e)
    {
        if (!ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this))
            return;
        apply(choices.Where(choice => choice.IsSelected).Select(choice => choice.Name).ToHashSet(StringComparer.OrdinalIgnoreCase));
        await Navigation.PopAsync();
    }
}
