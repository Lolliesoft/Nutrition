using System.Globalization;
using System.Text;

namespace CalorieContext.Mobile;

internal enum ActivityShelf { All, Recent, Favorites }

// Reuse an activity and its duration, never the original weight, calories or workout identity.
internal sealed record ActivityChoice(string Name, ActivityPace? Pace, string Detail, bool Favorite, double? Minutes = null)
{
    public string Title => Name;
    public string Subtitle => DurationPrefix + Detail;
    public string Star => Favorite ? "★" : "☆";
    public string FavoriteAction => Favorite ? $"Remove {Name} from favorites" : $"Add {Name} to favorites";
    public string Description => $"{Name}. {Subtitle}";
    public string ShortcutTitle => Favorite ? $"★ {Name}" : Name;
    public string ShortcutDetail => DurationPrefix + (Pace?.Pace ?? "Duration only");
    public string ShortcutDescription => $"{(Favorite ? "Favorite" : "Recent")} activity. {Name}. {ShortcutDetail}. Review before saving.";
    private string DurationPrefix => Minutes is double minutes ? ActivityCheckIn.FormatMinutes(minutes) + " · " : "";
}

internal sealed class ActivityLibrary
{
    private sealed record Sport(string Name, ActivityPace[] Paces)
    {
        internal string Title { get; } = Fold(Name);
        internal string Terms { get; } = Fold($"{Name} {Paces[0].Keywords}");
        internal string[] Intensities { get; } = Paces.Select(p => Fold(p.Pace)).ToArray();
        internal ActivityPace Default => Paces.FirstOrDefault(p => p.Code == "17190") ?? Paces[0];
    }

    private static readonly StringComparer Names = StringComparer.OrdinalIgnoreCase;
    private static readonly Dictionary<string, Sport> Sports = ActivityCalories.Paces.GroupBy(p => p.Sport, Names)
        .ToDictionary(g => g.Key, g => new Sport(g.Key, g.ToArray()), Names);
    internal static readonly string[] Categories = Sports.Values.Select(s => s.Paces[0].Category)
        .Distinct().OrderBy(s => s, Names).ToArray();
    internal static ActivityPace DefaultWalk => Sports["Walking"].Default;

    private sealed record Previous(string Name, ActivityPace? Pace, DateOnly Day, double? Minutes);
    private readonly List<Previous> recent = [];
    private readonly Dictionary<string, Previous> estimates = new(Names);
    private readonly Dictionary<string, Previous> manualEntries = new(Names);
    private readonly HashSet<string> favorites;
    private readonly HashSet<string> manualFavorites;

    internal ActivityLibrary(IEnumerable<ActivityCheckIn> history, IEnumerable<string> starred, IEnumerable<string> manual)
    {
        favorites = new(starred, Names);
        manualFavorites = new(manual, Names);
        foreach (var row in history)
        {
            var pace = ActivityCalories.SavedPace(row);
            var name = pace?.Sport ?? row.Name.Trim();
            if (name.Length is 0 or > ActivityCheckIn.MaxNameLength || name.Any(char.IsControl)) continue;
            // History is newest first. A manual "Walking" and the Walking preset can
            // coexist without swapping their last duration or inventing an intensity.
            var previous = new Previous(name, pace, row.Day, ActivityCheckIn.IsValidDuration(row.Minutes) ? row.Minutes : null);
            if ((pace == null ? manualEntries : estimates).TryAdd(name, previous))
                recent.Add(previous);
        }
    }

    internal void SetFavorite(string name, bool value, bool manual)
    {
        var set = manual ? manualFavorites : favorites;
        if (value) set.Add(name);
        else set.Remove(name);
    }

    internal ActivityChoice[] Shortcuts()
    {
        // Leave space for favorites even if there are many recent activities and vice versa.
        const int limit = 6;
        var latest = new Queue<ActivityChoice>(Search(ActivityShelf.Recent, null));
        var starred = new Queue<ActivityChoice>(Search(ActivityShelf.Favorites, null));
        List<ActivityChoice> result = [];
        while (result.Count < limit && (latest.Count > 0 || starred.Count > 0))
        {
            AddNext(latest);
            if (result.Count < limit) AddNext(starred);
        }
        return result.ToArray();

        void AddNext(Queue<ActivityChoice> choices)
        {
            while (choices.TryDequeue(out var row))
            {
                if (result.Any(r => Names.Equals(r.Name, row.Name) && (r.Pace == null) == (row.Pace == null))) continue;
                result.Add(row);
                break;
            }
        }
    }

    internal ActivityChoice[] Search(ActivityShelf shelf, string? query, string? category = null)
    {
        var phrase = Fold(query ?? "");
        var terms = phrase.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        List<ActivityChoice> rows = [];
        if (shelf == ActivityShelf.Recent)
        {
            foreach (var (name, pace, day, minutes) in recent)
            {
                var text = Fold($"{name} {pace?.Pace} {pace?.Keywords} {pace?.Category}");
                if (terms.All(t => Matches(text, t)))
                    rows.Add(new(name, pace, $"{day:MMM d} · {pace?.Pace ?? "Manual entry"}",
                        (pace == null ? manualFavorites : favorites).Contains(name), minutes));
            }
            return rows.ToArray();
        }

        foreach (var sport in Sports.Values)
        {
            var name = sport.Name;
            bool star = favorites.Contains(name);
            if (shelf == ActivityShelf.Favorites && !star) continue;
            if (shelf == ActivityShelf.All && category != null && category != sport.Paces[0].Category) continue;
            // Match all remaining words to one pace. "Competitive hockey"
            // should open that pace even if the last session was recreational.
            // Some synonyms also name intensities, e.g. "butterfly" for Swimming.
            // Prefer the named intensity to a broad match on the sport's keywords.
            var paceTerms = terms.Where(t => !Matches(sport.Title, t) &&
                (!Matches(sport.Terms, t) || sport.Intensities.Any(label => Matches(label, t)))).ToArray();
            int index = Array.FindIndex(sport.Intensities, label => paceTerms.All(t => Matches(label, t)));
            if (index < 0) continue;
            var byPace = paceTerms.Length != 0;
            var previous = estimates.GetValueOrDefault(name);
            var selected = byPace ? sport.Paces[index] : previous?.Pace ?? sport.Default;
            var description = byPace || sport.Paces.Length == 1 || previous != null
                ? selected.Pace : $"{sport.Paces.Length} intensities";
            var minutes = shelf == ActivityShelf.Favorites && previous?.Pace == selected ? previous.Minutes : null;
            rows.Add(new(name, selected, $"{selected.Category} · {description}", star, minutes));
        }
        if (shelf == ActivityShelf.Favorites)
            foreach (var name in manualFavorites)
                if (terms.All(t => Matches(Fold(name), t)))
                    rows.Add(new(name, null, "Manual entry", true, manualEntries.GetValueOrDefault(name)?.Minutes));

        return rows.OrderBy(r => Rank(r.Name)).ThenBy(r => r.Name, Names).ToArray();

        int Rank(string name)
        {
            if (phrase.Length == 0) return 0;
            var title = Sports.TryGetValue(name, out var match) ? match.Title : Fold(name);
            if (title.Equals(phrase, StringComparison.Ordinal)) return 0;
            if (title.StartsWith(phrase, StringComparison.Ordinal)) return 1;
            return title.Contains(phrase, StringComparison.Ordinal) ? 2 : 3 - terms.Count(t => Matches(title, t));
        }
    }

    // Keep 5, 5.5 and 15 mph distinct. Words still match as the user types.
    private static bool Matches(string text, string term) =>
        char.IsDigit(term[0]) ? text.Split(' ').Contains(term) : text.Contains(term, StringComparison.Ordinal);

    private static string Fold(string value)
    {
        value = value.Normalize(NormalizationForm.FormD);
        var text = new StringBuilder(value.Length);
        for (int i = 0; i < value.Length; i++)
        {
            var c = value[i];
            if (char.IsLetterOrDigit(c)) text.Append(char.ToLowerInvariant(c));
            else if (c is '.' or ',' && i > 0 && i + 1 < value.Length && char.IsDigit(value[i - 1]) &&
                     char.IsDigit(value[i + 1])) text.Append('.');
            else if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark &&
                text.Length != 0 && text[^1] != ' ') text.Append(' ');
        }
        return text.ToString().TrimEnd();
    }
}
