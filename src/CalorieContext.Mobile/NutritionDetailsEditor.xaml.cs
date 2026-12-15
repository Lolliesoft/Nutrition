using System.Globalization;

namespace CalorieContext.Mobile;

public partial class NutritionDetailsEditor : ContentView
{
    private readonly List<(NutritionFact Fact, Entry Field)> inputs = [];
    private Nutrition original;
    private string inputPrefix = "";
    private string[] shownSeparately = [];
    private bool applyingScan;

    public NutritionDetailsEditor() => InitializeComponent();

    internal event EventHandler? AmountsChanged;

    internal bool HasAmounts => inputs.Count > 0
        ? inputs.Any(input => !string.IsNullOrWhiteSpace(input.Field.Text))
        : NutritionFact.Main.Concat(NutritionFact.VitaminsAndMinerals).Any(fact => IsEditableHere(fact) && fact.Read(original).HasValue);

    internal void Load(Nutrition nutrition, string prefix, params string[] shownSeparately)
    {
        original = nutrition;
        inputPrefix = prefix;
        this.shownSeparately = shownSeparately;
    }

    internal NutritionDetails ReadDetails(out string? error)
    {
        error = null;
        var details = original.Details;
        foreach (var (fact, field) in inputs)
        {
            if (!fact.ApplyInput(field.Text, original, ref details))
                error ??= $"Enter zero or more for {fact.Name} ({fact.Unit}), or leave it blank.";
        }
        return details;
    }

    internal void Expand() => SetExpanded(true);

    internal void ApplyScannedAmounts(IReadOnlyDictionary<string, double> amounts, bool clearUnscanned)
    {
        bool hasNewDetails = NutritionFact.Main.Concat(NutritionFact.VitaminsAndMinerals)
            .Any(fact => IsEditableHere(fact) && fact.Input is { } input && amounts.ContainsKey(input.Key));
        if (!hasNewDetails && !clearUnscanned)
            return;

        BuildFields();
        applyingScan = true;
        try
        {
            foreach (var (fact, field) in inputs)
            {
                if (fact.Input is { } input && amounts.TryGetValue(input.Key, out double amount))
                    field.Text = amount.ToString(CultureInfo.CurrentCulture);
                else if (clearUnscanned)
                    field.Text = null;
            }
        }
        finally { applyingScan = false; }
        if (hasNewDetails)
            Expand();
        AmountsChanged?.Invoke(this, EventArgs.Empty);
    }

    private async void ToggleClicked(object? sender, EventArgs e)
    {
        bool expand = !Fields.IsVisible;
        if (!expand && inputs.FirstOrDefault(item => item.Field.IsFocused).Field is Entry focused)
        {
            await focused.HideSoftInputAsync(CancellationToken.None);
            focused.Unfocus();
        }
        SetExpanded(expand);
    }

    private void SetExpanded(bool expanded)
    {
        if (expanded)
            BuildFields();
        Fields.IsVisible = expanded;
        Chevron.Symbol = expanded ? AppGlyph.ChevronUp : AppGlyph.ChevronDown;
        SemanticProperties.SetDescription(ToggleButton, expanded ? "Collapse more nutrients" : "Expand more nutrients");
    }

    private void BuildFields()
    {
        if (inputs.Count > 0)
            return;
        AddFields(MainFields, NutritionFact.Main);
        AddFields(VitaminFields, NutritionFact.VitaminsAndMinerals);
    }

    private bool IsEditableHere(NutritionFact fact) => fact.Input is { } input && !shownSeparately.Contains(input.Key);

    private void AddFields(Grid grid, IEnumerable<NutritionFact> facts)
    {
        int index = 0;
        foreach (var fact in facts)
        {
            if (!IsEditableHere(fact) || fact.Input is not { } input)
                continue;

            var label = new Label { Text = $"{fact.Name} ({fact.Unit})" };
            label.SetDynamicResource(StyleProperty, "Caption");
            string? value = fact.Read(original)?.ToString(CultureInfo.CurrentCulture);
            var field = new Entry
            {
                AutomationId = $"{inputPrefix}{input.Key}Input",
                Keyboard = Keyboard.Numeric,
                MinimumHeightRequest = 48,
                MaxLength = Math.Max(16, value?.Length ?? 0),
                Text = value
            };
            SemanticProperties.SetDescription(field, $"{fact.Name} per serving ({fact.Unit}), optional");
            field.TextChanged += (_, _) =>
            {
                if (!applyingScan)
                    AmountsChanged?.Invoke(this, EventArgs.Empty);
            };

            int column = index % 2;
            int row = index / 2;
            if (column == 0)
                grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            grid.Add(new VerticalStackLayout { Spacing = 2, Children = { label, field } }, column, row);
            inputs.Add((fact, field));
            index++;
        }
    }
}
