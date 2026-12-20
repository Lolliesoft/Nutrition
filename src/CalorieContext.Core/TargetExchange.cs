using System.Text.Json.Serialization;

namespace CalorieContext.Core;

// These are the two independent groups in a scheduled override. A missing
// group inherits its value from the receiving calendar, never from the sender.
public sealed record ScheduledMacros(double? Calories, double? Protein, double? Carbs, double? Fat)
{
    public bool Any => Calories != null || Protein != null || Carbs != null || Fat != null;
    public bool Valid => DiaryTargetTransfer.IsValidAmount(Calories) && DiaryTargetTransfer.IsValidAmount(Protein)
        && DiaryTargetTransfer.IsValidAmount(Carbs) && DiaryTargetTransfer.IsValidAmount(Fat);
}

public sealed record ScheduledSplit(int Protein, int Carbs)
{
    internal bool Matches(ScheduledMacros targets)
    {
        if (Protein is < 1 or > 98 || Carbs is < 1 or > 98 || Protein + Carbs >= 100 ||
            targets.Calories is not double calories) return false;
        double Grams(int percent, int factor) =>
            Math.Round(calories / 100 * percent / factor, 1, MidpointRounding.AwayFromZero);
        return targets.Protein == Grams(Protein, 4) && targets.Carbs == Grams(Carbs, 4) &&
            targets.Fat == Grams(100 - Protein - Carbs, 9);
    }
}

public sealed record ScheduledValues([property: JsonRequired] ScheduledMacros Targets, int? Water,
    ScheduledSplit? Split = null)
{
    public bool Valid => Targets is { Valid: true } && (Targets.Any || Water.HasValue) &&
        (Water is null or > 0 and <= 9999) && (Split == null || Split.Matches(Targets));

    public ScheduledValues Over(ScheduledValues fallback) => new(Targets.Any ? Targets : fallback.Targets,
        Water ?? fallback.Water, Targets.Any ? Split : fallback.Split);

    public string Summary
    {
        get
        {
            static string Number(double? value) => value is double n ? $"{n:G}" : "—";
            string nutrition = Targets.Any
                ? $"{Number(Targets.Calories)} kcal · Protein {Number(Targets.Protein)} g · Carbs {Number(Targets.Carbs)} g · Fat {Number(Targets.Fat)} g"
                : "Inherit nutrition";
            string split = Split is null ? "" : $" ({Split.Protein}/{Split.Carbs}/{100 - Split.Protein - Split.Carbs}%)";
            return nutrition + split + (Water is int ml ? $" · {ml:N0} mL" : " · Inherit water");
        }
    }
}

public sealed record ScheduledTarget(DateOnly? Start, bool Week, string? Template, ScheduledValues Values)
{
    public DateOnly? End => Week ? Start?.AddDays(6) : Start;
    public string Label => Template is not null ? $"Template · {Template}" :
        Week ? $"Week · {Start:MMM d, yyyy} – {End:MMM d, yyyy}" : $"Day · {Start:ddd, MMM d, yyyy}";
    public static bool ValidName(string? name) => name is { Length: > 0 and <= 40 } && name.Trim() == name &&
        !name.Any(char.IsControl) && !name.Contains('\u2028') && !name.Contains('\u2029');

    public static void Validate(IReadOnlyList<ScheduledTarget> items, DateOnly first, DateOnly last)
    {
        if (items is null || items.Count > 100_000 || first > last)
            throw new InvalidDataException("Choose a smaller target schedule or check its dates.");
        var templates = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var days = new HashSet<DateOnly>();
        var weeks = new HashSet<DateOnly>();
        foreach (var item in items)
        {
            if (item?.Values is not { Valid: true })
                throw new InvalidDataException("An imported target has missing or invalid values.");
            if (item.Template is { } name)
            {
                if (item.Week || item.Start != null || !ValidName(name) || !templates.Add(name))
                    throw new InvalidDataException("Invalid or repeated target template.");
                continue;
            }
            if (item.Start is not DateOnly date || date < first || date > last ||
                (item.Week ? last.DayNumber - date.DayNumber < 6 : !days.Add(date)))
                throw new InvalidDataException("Check the target dates. Include each custom week in full.");
            if (item.Week)
                for (int i = 0; i < 7; i++)
                    if (!weeks.Add(date.AddDays(i)))
                        throw new InvalidDataException("Two target weeks overlap.");
        }
    }
}

public sealed record CalendarDifference(ScheduledTarget Incoming, ScheduledTarget? Local, DateOnly? Overlap)
{
    public bool Allowed => Overlap is null;
    public string Label => Incoming.Label;
    public string LocalText => Overlap.HasValue ? $"Week starting {Overlap:MMM d, yyyy} overlaps. Keep this week or adjust it before importing."
        : Local?.Values.Summary ?? "No override saved";
    public string IncomingText => Incoming.Values.Summary;
}

public sealed record CalendarChoice(CalendarDifference Difference, bool UseIncoming);
public readonly record struct CalendarResult(int Applied, int Kept)
{
    public string Summary => Applied + Kept == 0 ? "" : $"Target calendar · {Applied} applied · {Kept} kept here";
}

public sealed class CalendarReviewRow(CalendarDifference change, bool take)
{
    public CalendarDifference Change { get; } = change;
    public bool Take { get; set; } = take;

    public static CalendarReviewRow[] Make(CalendarDifference[] changes, IReadOnlyList<CalendarChoice>? prior) =>
        changes.Select((c, i) => new CalendarReviewRow(c, c.Allowed && (prior?[i].UseIncoming ?? (c.Local == null)))).ToArray();

    public static CalendarChoice[] Decisions(IEnumerable<CalendarReviewRow> rows) =>
        rows.Select(row => new CalendarChoice(row.Change, row.Take)).ToArray();

    public static string Counts(int total, IReadOnlyList<CalendarChoice>? choices) => total == 0
        ? "These targets already match."
        : choices == null ? $"{total:N0} to review" : $"{choices.Count(c => c.UseIncoming):N0} to apply · {choices.Count(c => !c.UseIncoming):N0} to keep";
}
