using System.Text.Json.Serialization;

namespace CalorieContext.Core;

public readonly record struct DiaryTransferNote([property: JsonRequired] DateOnly Day, [property: JsonRequired] string Text);

public readonly record struct DiaryNoteChange(DateOnly Day, string? LocalText, string IncomingText);

public readonly record struct DiaryNoteChoice(DiaryNoteChange Change, bool UseIncoming);

public static class DiaryNoteTransfer
{
    public const int MaxLength = 4000;

    public static string Normalize(string? note) => string.IsNullOrWhiteSpace(note) ? "" : note.ReplaceLineEndings("\n");

    public static DiaryNoteChange[] Compare(IEnumerable<DiaryTransferNote> incoming, IReadOnlyDictionary<DateOnly, string> local)
    {
        var changes = new List<DiaryNoteChange>();
        foreach (var note in incoming.OrderBy(item => item.Day))
        {
            string? existing = local.TryGetValue(note.Day, out string? text) ? Normalize(text) : null;
            string candidate = Normalize(note.Text);
            if (!string.Equals(existing, candidate, StringComparison.Ordinal))
                changes.Add(new(note.Day, existing, candidate));
        }
        return changes.ToArray();
    }

    public static bool ChoicesMatch(IReadOnlyList<DiaryNoteChange> changes, IReadOnlyDictionary<DateOnly, DiaryNoteChoice>? choices)
    {
        if (changes.Count != (choices?.Count ?? 0))
            return false;
        return choices is null || changes.All(change => choices.TryGetValue(change.Day, out var choice) && choice.Change == change);
    }
}
