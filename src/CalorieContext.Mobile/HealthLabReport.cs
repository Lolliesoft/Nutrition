namespace CalorieContext.Mobile;

internal sealed record HealthLabReport(DateOnly From, DateOnly Through, IReadOnlyList<HealthLabResult> Results,
    IReadOnlyList<MedicationChange> Changes, bool IncludeMedicationChanges)
{
    internal static HealthLabReport Create(DateOnly from, DateOnly through, IReadOnlySet<string> tests, bool includeChanges,
        IEnumerable<HealthLabResult> results, IEnumerable<MedicationChange> changes)
    {
        if (through < from)
            throw new ArgumentException("The end date must be on or after the start date.");
        return new(from, through,
            results.Where(row => InRange(row.Day) && tests.Contains(row.Test))
                .OrderByDescending(row => row.Day).ThenBy(row => row.Test, StringComparer.CurrentCultureIgnoreCase)
                .ThenByDescending(row => row.Id).ToArray(),
            includeChanges ? changes.Where(row => InRange(row.Day)).OrderByDescending(row => row.Day)
                .ThenByDescending(row => row.Id).ToArray() : [], includeChanges);

        bool InRange(DateOnly day) => day >= from && day <= through;
    }

    internal string DateRange => From == Through ? $"{From:MMM d, yyyy}" : $"{From:MMM d, yyyy} to {Through:MMM d, yyyy}";
}
