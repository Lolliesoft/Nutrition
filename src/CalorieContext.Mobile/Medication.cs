namespace CalorieContext.Mobile;

internal sealed record SavedMedication(Guid Id, string Name, string? Amount)
{
    internal const string SectionTitle = "Medications & supplements";
    internal const int MaxNameLength = 120;
    internal const int MaxAmountLength = 100;

    internal static bool HasValidFields(string? name, string? amount) =>
        !string.IsNullOrWhiteSpace(name) && name.Length <= MaxNameLength && (amount?.Length ?? 0) <= MaxAmountLength;

    public bool HasAmount => !string.IsNullOrEmpty(Amount);
}

internal sealed record MedicationLog(Guid Id, Guid MedicationId, DateOnly Day, string Name, string? Amount, TimeOnly? TimeTaken)
{
    public string? Details => TimeTaken is TimeOnly time
        ? string.IsNullOrEmpty(Amount) ? time.ToString("t") : $"{Amount} · {time:t}"
        : Amount;
    public bool HasDetails => Details is not null;
    public string EditDescription => $"Edit diary log for {Name}";
}
