namespace CalorieContext.Mobile;

internal sealed class WindowsDiaryReviewRow
{
    private static readonly string[] Choices = ["Keep Android", "Use Windows"];

    internal WindowsDiaryReviewRow(WindowsDiaryChange change, bool useWindows)
    {
        Change = change;
        SelectedIndex = useWindows ? 1 : 0;
        var local = change.Android.Nutrition;
        var incoming = change.Windows.Nutrition;
        NutrientDifferences = string.Join("\n", DiaryNutrient.Macros.Concat(DiaryNutrient.Optional)
            .Where(nutrient => nutrient.Read(local) != nutrient.Read(incoming))
            .Select(nutrient => $"{nutrient.Name}  {Amount(nutrient.Read(local), nutrient.Unit)} → {Amount(nutrient.Read(incoming), nutrient.Unit)}"));
    }

    internal WindowsDiaryChange Change { get; }
    public int SelectedIndex { get; set; }
    public string[] Options => Choices;
    public string Name => Change.Android.Name == Change.Windows.Name
        ? Change.Android.Name : $"{Change.Android.Name} → {Change.Windows.Name}";
    public string ChoiceDescription => $"Version to keep for {Name}, {Change.Android.Day:d} {Change.Android.Meal}";
    public string AndroidSummary => Summary(Change.Android);
    public string WindowsSummary => Summary(Change.Windows);
    public string NutrientDifferences { get; }
    public bool HasNutrientDifferences => NutrientDifferences.Length > 0;

    private static string Summary(DiaryEntry entry) => $"{entry.Day:d}\n{entry.Meal}\n" +
        $"{entry.PortionDescription ?? "Portion unavailable"}\n{Amount(entry.Nutrition.Calories, "kcal")}";

    private static string Amount(double? value, string unit) => value is double amount ? $"{amount:0.####} {unit}" : "—";
}

public partial class WindowsDiaryReviewPage : ContentPage
{
    private readonly WindowsDiaryReviewRow[] rows;
    private readonly Action<IReadOnlyDictionary<Guid, WindowsDiaryChoice>> apply;
    private bool closing;

    internal WindowsDiaryReviewPage(IReadOnlyList<WindowsDiaryChange> changes, IReadOnlyDictionary<Guid, WindowsDiaryChoice>? selected,
        Action<IReadOnlyDictionary<Guid, WindowsDiaryChoice>> apply)
    {
        this.apply = apply;
        InitializeComponent();
        rows = changes.Select(change => new WindowsDiaryReviewRow(change,
            selected?.GetValueOrDefault(change.TransferId)?.UseWindows == true)).ToArray();
        Differences.ItemsSource = rows;
    }

    private async void ApplyClicked(object? sender, EventArgs e)
    {
        if (closing)
            return;
        closing = true;
        try
        {
            apply(rows.ToDictionary(row => row.Change.TransferId, row => new WindowsDiaryChoice(row.Change, row.SelectedIndex == 1)));
            await Navigation.PopAsync();
        }
        finally { closing = false; }
    }
}
