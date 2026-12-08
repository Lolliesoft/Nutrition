using System.Collections.ObjectModel;
using System.ComponentModel;

namespace CalorieContext.Mobile;

internal sealed class DiaryMealGroup : ObservableCollection<DiaryEntry>
{
    private readonly DiaryMeal meal;
    private bool showNutrients;

    internal DiaryMealGroup(DiaryMeal meal, bool expanded, bool showNutrients)
        : base(expanded ? meal : Enumerable.Empty<DiaryEntry>())
    {
        this.meal = meal;
        IsExpanded = expanded;
        this.showNutrients = showNutrients;
    }

    public string Name => meal.Name;
    public string? Energy => meal.Energy;
    public string AddDescription => meal.AddDescription;
    public string SaveDescription => meal.SaveDescription;
    public string ToggleDescription => $"{(IsExpanded ? "Collapse" : "Expand")} {Name}";
    public bool HasEntries => meal.HasEntries;
    public bool CanSave => IsExpanded && HasEntries;
    public bool IsExpanded { get; private set; }
    public AppGlyph Chevron => IsExpanded ? AppGlyph.ChevronUp : AppGlyph.ChevronDown;
    public IReadOnlyList<DiaryNutrientTotal> Totals => CanSave ? showNutrients ? meal.ExtraNutrients : meal.Macros : [];

    internal void SetExpanded(bool expanded)
    {
        if (IsExpanded == expanded)
            return;
        IsExpanded = expanded;
        if (expanded)
        {
            foreach (var entry in meal)
                Add(entry);
        }
        else
            Clear();
        OnPropertyChanged(new PropertyChangedEventArgs(nameof(CanSave)));
        OnPropertyChanged(new PropertyChangedEventArgs(nameof(ToggleDescription)));
        OnPropertyChanged(new PropertyChangedEventArgs(nameof(Chevron)));
        OnPropertyChanged(new PropertyChangedEventArgs(nameof(Totals)));
    }

    internal void SetNutritionMode(bool nutrients)
    {
        showNutrients = nutrients;
        OnPropertyChanged(new PropertyChangedEventArgs(nameof(Totals)));
    }
}
