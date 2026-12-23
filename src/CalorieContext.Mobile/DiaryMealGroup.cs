using System.Collections.ObjectModel;
using System.ComponentModel;

namespace CalorieContext.Mobile;

internal sealed class DiaryMealGroup : ObservableCollection<DiaryEntry>
{
    private readonly DiaryMeal meal;
    private readonly string? planEnergy;
    private bool showNutrients;

    internal DiaryMealGroup(DiaryMeal meal, bool expanded, bool showNutrients, bool hasYesterday)
        : base(expanded ? meal : Enumerable.Empty<DiaryEntry>())
    {
        this.meal = meal;
        HasYesterday = hasYesterday;
        planEnergy = meal.Draft.Count > 0 ? DiaryMeal.PlanEnergy(meal.Draft) : null;
        IsExpanded = expanded;
        this.showNutrients = showNutrients;
    }

    public string Name => meal.Name;
    public IReadOnlyList<DiaryEntry> Draft => meal.Draft;
    public bool HasPlan => Draft.Count > 0;
    public bool ShowPlan => IsExpanded && HasPlan;
    public IReadOnlyList<DiaryEntry> VisibleDraft => ShowPlan ? Draft : [];
    public bool ShowEnergy => HasEntries || HasPlan;
    public string? LoggedEnergy => HasEntries ? $"{meal.Energy} logged" : null;
    public string? PlannedEnergy => HasPlan ? $"{planEnergy} planned" : null;
    public string DraftCaption => $"{Draft.Count} {(Draft.Count == 1 ? "food" : "foods")} planned" +
        (Draft.Any(f => f.HasLeftover) ? " · Leftovers reserved" : "");
    public string LogLabel => Name is "Breakfast" or "Lunch" or "Dinner" or "Snacks" ? "Log " + Name.ToLowerInvariant() : "Log meal";
    public string AddDescription => meal.AddDescription;
    public string SaveDescription => meal.SaveDescription;
    public string ToggleDescription => $"{(IsExpanded ? "Collapse" : "Expand")} {Name} {LoggedEnergy} {PlannedEnergy}".TrimEnd();
    public bool HasEntries => meal.HasEntries;
    public bool CanSave => IsExpanded && HasEntries;
    private bool HasYesterday { get; }
    public bool CanCopy => IsExpanded && HasYesterday && !HasEntries;
    public string CopyLabel => $"Copy yesterday’s {Name.ToLowerInvariant()}";
    public bool IsExpanded { get; private set; }
    public AppGlyph Chevron => IsExpanded ? AppGlyph.ChevronUp : AppGlyph.ChevronDown;
    public IReadOnlyList<DiaryNutrientTotal> Totals => CanSave ? showNutrients ? meal.ExtraNutrients : meal.Macros : [];

    internal bool Matches(DiaryMeal current, bool expanded, bool hasYesterday) =>
        IsExpanded == expanded && HasYesterday == hasYesterday && meal.HasSameRows(current);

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
        OnPropertyChanged(new PropertyChangedEventArgs(nameof(CanCopy)));
        OnPropertyChanged(new PropertyChangedEventArgs(nameof(VisibleDraft)));
        OnPropertyChanged(new PropertyChangedEventArgs(nameof(ShowPlan)));
        OnPropertyChanged(new PropertyChangedEventArgs(nameof(ToggleDescription)));
        OnPropertyChanged(new PropertyChangedEventArgs(nameof(Chevron)));
        OnPropertyChanged(new PropertyChangedEventArgs(nameof(Totals)));
    }

    internal void SetNutritionMode(bool nutrients)
    {
        if (showNutrients == nutrients) return;
        showNutrients = nutrients;
        if (CanSave) OnPropertyChanged(new PropertyChangedEventArgs(nameof(Totals)));
    }
}
