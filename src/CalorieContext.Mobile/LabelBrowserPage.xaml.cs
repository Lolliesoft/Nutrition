namespace CalorieContext.Mobile;

public partial class LabelBrowserPage : ContentPage
{
    private readonly BrandedCatalog catalog;
    private readonly Func<SavedProduct, Task> choose;
    private readonly LabelEdition[] editions;
    private bool all;
    private bool busy;

    internal LabelBrowserPage(BrandedCatalog catalog, BrandedVersion[] versions, IReadOnlyList<SavedProduct> saved,
        Func<SavedProduct, Task> choose, string action, SavedProduct? baseline = null)
    {
        this.catalog = catalog;
        this.choose = choose;
        var keys = saved.Select(p => p.Favorite).ToHashSet();
        editions = versions.Select(v => new LabelEdition(v, keys.Contains(v.Product.Favorite)) { Action = action }).ToArray();
        InitializeComponent();
        var first = versions[0].Product;
        Heading.Text = baseline is null ? first.Brand ?? first.Name : $"Compare with {baseline.Name}";
        Hint.Text = baseline == null ? "Match the barcode and serving to your package."
            : $"Saved · {baseline.Serving} · {baseline.Energy}. Choose another label for the same barcode.";
        History.Text = $"All labels ({versions.Length})";
        Refresh();
    }

    private void EndSearch(object? sender, EventArgs e) => Filter.Unfocus();
    private void FilterChanged(object? sender, TextChangedEventArgs e) => Refresh();

    private void ViewChanged(object? sender, EventArgs e)
    {
        Filter.Unfocus();
        all = sender == History;
        Refresh();
    }

    private void Refresh()
    {
        var visible = LabelEdition.Filter(editions, Filter.Text, all);
        Labels.ItemsSource = visible;
        Status.Text = visible.Length == 0 ? "No matching labels. Try fewer words."
            : $"{visible.Length} of {editions.Length} · active labels first";
        foreach (var button in new[] { Newest, History })
        {
            bool selected = (button == History) == all;
            button.SetDynamicResource(BackgroundColorProperty, selected ? "Accent" : "AccentSurface");
            button.SetDynamicResource(Button.TextColorProperty, selected ? "AccentText" : "Accent");
            SemanticProperties.SetDescription(button, button.Text + (selected ? ", selected" : ""));
        }
    }

    private async void ChooseClicked(object? sender, EventArgs e)
    {
        if (busy || sender is not Button { CommandParameter: LabelEdition item }) return;
        busy = true;
        Filter.Unfocus();
        try
        {
            var product = await Task.Run(() => catalog.Load(item.Version));
            if (Navigation.NavigationStack.LastOrDefault() == this) await choose(product);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            Status.Text = "This label could not load. Try another label.";
        }
        finally { busy = false; }
    }
}
