using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace CalorieContext.Mobile;

internal readonly record struct NutritionLabelWord(string Text, int Left, int Top, int Right, int Bottom, float Confidence = 1);

internal sealed record NutritionLabelDraft(string? Serving, IReadOnlyDictionary<string, double> Amounts,
    IReadOnlyList<string> NeedsReview, bool HasServingColumn = false, string? Problem = null,
    ServingMeasurements Measurements = default);

internal static class NutritionLabelReader
{
    private sealed record Field(string Key, string Name, string? Unit, string Names);

    private static readonly Dictionary<string, NutritionFact> Details = NutritionFact.Main.Concat(NutritionFact.VitaminsAndMinerals)
        .Where(fact => fact.Input.HasValue).ToDictionary(fact => fact.Input!.Value.Key);

    private static readonly Field[] Fields =
    [
        new(nameof(Nutrition.Calories), "Calories", null, @"calories?|energie"),
        new(nameof(Nutrition.Protein), "Protein", "g", @"proteins?|proteines?"),
        new(nameof(Nutrition.Carbs), "Total carbs", "g", @"(?:total\s+)?carbohydrates?|total\s+carb\.?|glucides?"),
        new(nameof(Nutrition.Fat), "Total fat", "g", @"(?:total\s+)?fat|lipides?|matieres\s+grasses"),
        Detail(nameof(NutritionDetails.SaturatedFat), @"saturated(?:\s+fat)?|satures?"),
        Detail(nameof(NutritionDetails.TransFat), @"trans(?:\s+fat)?"),
        Detail(nameof(NutritionDetails.Cholesterol), @"cholesterol"),
        Detail(nameof(NutritionDetails.Sodium), @"sodium"),
        Detail(nameof(NutritionDetails.Fiber), @"(?:dietary\s+)?(?:fiber|fibre)s?"),
        Detail(nameof(NutritionDetails.TotalSugars), @"(?:total\s+)?sugars?|sucres?(?:\s+totaux)?"),
        Detail(nameof(NutritionDetails.AddedSugars), @"added\s+sugars?|sucres?\s+ajoutes?"),
        Detail(nameof(NutritionDetails.VitaminD), @"vitamin[e]?\s+d"),
        Detail(nameof(NutritionDetails.Calcium), @"calcium"),
        Detail(nameof(NutritionDetails.Iron), @"iron|fer"),
        Detail(nameof(NutritionDetails.Potassium), @"potassium"),
        Detail(nameof(NutritionDetails.Phosphorus), @"phosphorus|phosphore"),
        Detail(nameof(NutritionDetails.Magnesium), @"magnesium"),
        Detail(nameof(NutritionDetails.Zinc), @"zinc"),
        Detail(nameof(NutritionDetails.Selenium), @"selenium"),
        Detail(nameof(NutritionDetails.VitaminC), @"vitamin[e]?\s+c"),
        Detail(nameof(NutritionDetails.VitaminB12), @"vitamin[e]?\s+b\s*12"),
        Detail(nameof(NutritionDetails.TotalFolate), @"(?:total\s+)?folates?(?:\s+totaux)?"),
        Detail(nameof(NutritionDetails.Copper), @"copper|cuivre"),
        Detail(nameof(NutritionDetails.Manganese), @"manganese")
    ];

    // Longer nutrient names take precedence over the fat and sugar aliases contained in them.
    private static readonly Regex FieldName = new(@"\b(?:" + string.Join("|", Fields.Reverse()
        .Select(field => $"(?<{field.Key}>{field.Names})")) + @")\b", RegexOptions.CultureInvariant);
    private static readonly Regex Title = Pattern(@"\b(?:nutrition\s*facts|valeur\s*nutritive)\b");
    private static readonly Regex Footer = Pattern(@"^(?:ingredients?\b|contains\s*:|may\s+contain\s*:)|(?:daily value|valeur quotidienne)\s*\(.*\)\s*(?:tells|indique)|\b2[ ,.]?000\s+calories\b|^\*?\s*5\s*%\s*(?:or|ou)\b");
    private static readonly Regex ServingPrefix = Pattern(@"^(?:serving\s+size\s*:?\s*|(?:per|pour|par)\s+(?=\d))");
    private static readonly Regex ServingDescription = Pattern(@"^(?:about\s+|environ\s+)?\d[\d.,/ ]*[a-z]");
    private static readonly Regex ServingTranslation = Pattern(@"\s*[/;]?\s*(?:pour|par)\s+(?=\d)");
    private static readonly Regex ServingColumn = Pattern(@"\b(?:per\s+(?:serving|portion)|par\s+portion)\b");
    private static readonly Regex OtherColumn = Pattern(@"\b(?:per\s+(?:container|package|bottle)|par\s+(?:contenant|emballage)|as\s+prepared|tel\s+que\s+prepare)\b");
    private static readonly Regex ServingCount = Pattern(@"^(?:(?<approximate>about|approximately|environ)\s+)?(?<number>\d+(?:[.,]\d+)?)\s+(?:servings?\s+per\s+(?:container|package)|portions?\s+par\s+(?:contenant|emballage))\b");
    private static readonly Regex ColumnNames = Pattern(@"^(?:(?<serving>serving|portion)\s+(?<other>container|package|contenant|emballage)|(?<other>container|package|contenant|emballage)\s+(?<serving>serving|portion))$");
    private static readonly Regex AddedSugarPrefix = Pattern(@"^(?:includes?|incl\.?|dont)\b");
    private static readonly Regex FirstNutrientPrefix = Pattern(@"^[\s*+‐–—-]*$");
    private static readonly Regex FolateEquivalent = Pattern(@"\b(?:dfe|efd|folic\s+acid|acide\s+folique)\b");
    private static readonly Regex DailyValueHeading = Pattern(@"\s*%?\s*(?:daily\s+value|valeur\s+quotidienne)\b");
    private static readonly Regex MixedFraction = Pattern(@"(?<=\d)(?=[¼½¾⅐-⅞])");
    private const string ValuePrefix = @"(?<![a-z0-9.,+\-])(?<limit><|≤|-|less\s+than|moins\s+de)?\s*";
    private const string Number = @"\d+(?:[.,]\d+)*|[.,]\d+";
    private static readonly Regex Mass = Pattern(ValuePrefix + @"(?<number>\d{1,3}(?: \d{3})+(?:[.,]\d+)?|" + Number + @")\s*(?<unit>mcg|μg|ug|mg|g)\b");
    private static readonly Regex Energy = Pattern(ValuePrefix + @"(?<number>" + Number + @")(?:\s*kcal\b)?(?![a-z0-9.,]|\s*(?:%|kj\b))");

    internal static NutritionLabelDraft Read(IEnumerable<NutritionLabelWord> words)
    {
        var amounts = new Dictionary<string, double>();
        var rows = GroupRows(words);
        int title = rows.FindIndex(row => Title.IsMatch(row.Text));
        if (title < 0)
            return new(null, amounts, [], Problem: "Include the Nutrition Facts heading and the whole panel in the photo.");

        var area = rows.Skip(title + 1).TakeWhile(row => !Footer.IsMatch(row.Text)).ToArray();
        bool bilingual = rows[title].Text.Contains("valeur nutritive", StringComparison.Ordinal)
            || area.Take(5).Any(row => row.Text.Contains("valeur nutritive", StringComparison.Ordinal)
                || row.Text.StartsWith("pour ", StringComparison.Ordinal) || ServingTranslation.IsMatch(row.Text));
        var (serving, grams) = FindServing(area, bilingual);
        var (columns, unclearColumns) = FindColumns(area);
        if (unclearColumns)
            return new(serving, amounts, [], Problem: "The serving columns were unclear. Photograph the panel again with both column headings in view.");

        var review = new HashSet<string>();
        var conflicts = new HashSet<string>();
        foreach (var row in area)
        {
            var labels = FieldName.Matches(row.Text).Select(match =>
                (Match: match, Field: Fields.First(field => match.Groups[field.Key].Success))).ToArray();
            if (labels.Length == 0)
                continue;
            bool includesSugar = labels[0].Field.Key == nameof(NutritionDetails.AddedSugars) && AddedSugarPrefix.IsMatch(row.Text);
            if (!includesSugar && !FirstNutrientPrefix.IsMatch(row.Text[..labels[0].Match.Index]))
                continue;

            for (int i = 0; i < labels.Length; i++)
            {
                var (label, field) = labels[i];
                int from = i == 0 && includesSugar ? 0 : label.Index + label.Length;
                int j = i + 1;
                while (j < labels.Length && labels[j].Field == field)
                    j++;
                int to = j < labels.Length ? labels[j].Match.Index : row.Text.Length;
                var section = row.Text[from..to];
                i = j - 1;

                if (field.Key == nameof(NutritionDetails.TotalFolate) && FolateEquivalent.IsMatch(section))
                {
                    review.Add(field.Key);
                    continue;
                }
                if (field.Key == nameof(NutritionDetails.SaturatedFat) && section.Trim() == "+"
                    && j < labels.Length && labels[j].Field.Key == nameof(NutritionDetails.TransFat))
                {
                    review.Add(field.Key);
                    review.Add(nameof(NutritionDetails.TransFat));
                    i++;
                    continue;
                }

                if (field.Unit is null && DailyValueHeading.Match(section) is { Success: true } heading)
                    section = section[..heading.Index];

                var pattern = field.Unit is null ? Energy : Mass;
                var candidates = pattern.Matches(section)
                    .Where(match => columns is null || columns.Value.Contains(row.XAt(from + match.Groups["number"].Index)))
                    .Select(match => row.CanRead(from, match) ? ReadAmount(match, field.Unit, bilingual) : null).Distinct().ToArray();
                if (candidates.Length == 1 && candidates[0] is double amount)
                {
                    if (amounts.TryGetValue(field.Key, out double previous) && previous != amount)
                    {
                        amounts.Remove(field.Key);
                        conflicts.Add(field.Key);
                    }
                    if (!conflicts.Contains(field.Key))
                        amounts[field.Key] = amount;
                }
                else if (candidates.Length > 1)
                {
                    amounts.Remove(field.Key);
                    conflicts.Add(field.Key);
                }
                else
                    review.Add(field.Key);
            }
        }

        var missing = Fields.Where(field => conflicts.Contains(field.Key) || review.Contains(field.Key) && !amounts.ContainsKey(field.Key))
            .Select(field => field.Name).ToList();
        if (serving is null)
            missing.Insert(0, "Serving size");
        return amounts.Count == 0
            ? new(serving, amounts, missing, Problem: "No nutrient amounts were readable. Try a closer photo or enter the values by hand.")
            : new(serving, amounts, missing, HasServingColumn: columns is not null,
                Measurements: new(grams, FindPackageCount(area, bilingual)));
    }

    private static Field Detail(string key, string names) => new(key, Details[key].Name, Details[key].Unit, names);

    private static Regex Pattern(string pattern) => new(pattern, RegexOptions.CultureInvariant);

    private static (string? Label, double? Grams) FindServing(LabelRow[] rows, bool bilingual)
    {
        for (int i = 0; i < rows.Length; i++)
        {
            var row = rows[i];
            var prefix = ServingPrefix.Match(row.Text);
            if (!prefix.Success)
                continue;
            int offset = prefix.Length;
            string size = row.Text[offset..];
            if (size.Length == 0 && i + 1 < rows.Length)
            {
                row = rows[i + 1];
                size = row.Text;
                offset = 0;
            }
            var translation = ServingTranslation.Match(size);
            if (translation.Success)
                size = size[..translation.Index];

            string label = Regex.Replace(size.Trim(' ', ':', '/', '*'), @"\s*/\s*", "/");
            label = Regex.Replace(label, @"(?<=\d)\s*(g|ml)\b", match => match.Groups[1].Value == "ml" ? " mL" : " g");
            label = Regex.Replace(label, @"\(\s+|\s+\)", match => match.Value.Contains('(') ? "(" : ")");
            if (label.Length is 0 or > 80 || !ServingDescription.IsMatch(label))
                continue;

            var weights = Mass.Matches(size).Where(match => match.Groups["unit"].Value == "g").ToArray();
            double? grams = null;
            if (weights is [var weight] && row.CanRead(offset, weight)
                && !size[..weight.Index].TrimEnd().EndsWith('/'))
                grams = ServingMeasurements.PositiveAmount(ReadAmount(weight, "g", bilingual));
            return (label, grams);
        }
        return default;
    }

    private static double? FindPackageCount(LabelRow[] rows, bool bilingual)
    {
        var counts = new HashSet<double>();
        foreach (var row in rows.Take(12))
        {
            var count = ServingCount.Match(row.Text);
            if (!count.Success)
                continue;
            if (count.Groups["approximate"].Success)
                return null;
            if (row.CanRead(0, count.Groups["number"]) && ReadAmount(count, expectedUnit: null, bilingual) is > 0 and double value)
                counts.Add(value);
        }
        return counts.Count == 1 ? counts.Single() : null;
    }

    private readonly record struct ServingColumns(double Boundary, bool ServingOnLeft)
    {
        internal bool Contains(double x) => ServingOnLeft ? x < Boundary : x > Boundary;
    }

    private static (ServingColumns? Columns, bool Unclear) FindColumns(LabelRow[] rows)
    {
        bool competing = false;
        for (int i = 0; i < Math.Min(rows.Length, 12); i++)
        {
            var row = rows[i];
            var other = OtherColumn.Match(row.Text);
            var serving = ServingColumn.Match(row.Text);
            if (ServingCount.IsMatch(row.Text))
                continue;
            competing |= other.Success;
            if (other.Success && serving.Success)
                return FromHeaders(row, serving.Index, serving.Length, other.Index, other.Length);

            // Some panels place “Per” above the column names.
            var split = ColumnNames.Match(row.Text);
            if (split.Success && i > 0 && Regex.IsMatch(rows[i - 1].Text, @"^(?:per|par)(?:\s+(?:per|par))?$"))
            {
                var left = split.Groups["serving"];
                var right = split.Groups["other"];
                return FromHeaders(row, left.Index, left.Length, right.Index, right.Length);
            }
        }
        return (null, competing);

        static (ServingColumns?, bool) FromHeaders(LabelRow row, int serving, int servingLength, int other, int otherLength)
        {
            double first = (row.XAt(serving) + row.XAt(serving + servingLength - 1)) / 2;
            double second = (row.XAt(other) + row.XAt(other + otherLength - 1)) / 2;
            return first == second ? (null, true) : (new((first + second) / 2, first < second), false);
        }
    }

    private static double? ReadAmount(Match match, string? expectedUnit, bool bilingual)
    {
        if (match.Groups["limit"].Success)
            return null;
        string text = match.Groups["number"].Value.Replace(" ", "", StringComparison.Ordinal);
        bool commaGroups = Regex.IsMatch(text, @"^[1-9]\d{0,2}(?:,\d{3})+$");
        if (bilingual && commaGroups)
            return null;
        if (text.Contains('.') || commaGroups)
            text = text.Replace(",", "", StringComparison.Ordinal);
        else
            text = text.Replace(',', '.');
        if (!decimal.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out decimal amount)
            || amount < 0 || amount > 1_000_000)
            return null;
        if (expectedUnit is null)
            return (double)amount;
        return (double)(amount * MassFactor(match.Groups["unit"].Value) / MassFactor(expectedUnit));

        static decimal MassFactor(string unit) => unit switch
        {
            "g" => 1_000_000m,
            "mg" => 1_000m,
            _ => 1m
        };
    }

    private static List<LabelRow> GroupRows(IEnumerable<NutritionLabelWord> words)
    {
        var bands = new List<List<NutritionLabelWord>>();
        foreach (var word in words.Where(word => word.Bottom > word.Top && word.Right > word.Left && !string.IsNullOrWhiteSpace(word.Text))
                     .OrderBy(word => (word.Top + word.Bottom) / 2).Take(1600))
        {
            var row = bands.LastOrDefault(band => SameLine(word, band[0]));
            if (row is null)
                bands.Add([word]);
            else
                row.Add(word);
        }
        return bands.Select(wordsInRow => new LabelRow(wordsInRow)).ToList();

        static bool SameLine(NutritionLabelWord a, NutritionLabelWord b) =>
            Math.Min(a.Bottom, b.Bottom) - Math.Max(a.Top, b.Top) >= Math.Min(a.Bottom - a.Top, b.Bottom - b.Top) * 0.55;
    }

    private sealed class LabelRow
    {
        private readonly List<(int Start, int Length, int Left, int Right, float Confidence)> positions = [];

        internal LabelRow(IEnumerable<NutritionLabelWord> words)
        {
            var text = new StringBuilder();
            foreach (var word in words.OrderBy(word => word.Left))
            {
                string separated = MixedFraction.Replace(word.Text, " ");
                var normalized = new string(separated.Normalize(NormalizationForm.FormKD).ToLowerInvariant()
                    .Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark).ToArray())
                    .Replace('⁄', '/').Replace('−', '-').Trim();
                if (normalized.Length == 0)
                    continue;
                if (text.Length > 0)
                    text.Append(' ');
                positions.Add((text.Length, normalized.Length, word.Left, word.Right, word.Confidence));
                text.Append(normalized);
            }
            Text = text.ToString();
        }

        internal string Text { get; }

        internal bool CanRead(int offset, Match match)
            => CanRead(offset, match.Groups["number"], offset + match.Index + match.Length);

        internal bool CanRead(int offset, Group number)
            => CanRead(offset, number, offset + number.Index + number.Length);

        private bool CanRead(int offset, Group number, int end)
        {
            int start = offset + number.Index;
            if (positions.Any(word => word.Start < end && word.Start + word.Length > start && word.Confidence < 0.55f))
                return false;

            // A thousands separator is close to its digits. A table gap can be a different column.
            for (int i = 1; i + 1 < number.Length; i++)
            {
                if (number.Value[i] != ' ')
                    continue;
                var before = positions.Last(word => word.Start <= start + i - 1);
                var after = positions.Last(word => word.Start <= start + i + 1);
                double width = Math.Max((before.Right - before.Left) / (double)before.Length, (after.Right - after.Left) / (double)after.Length);
                if (after.Left - before.Right > width * 1.6)
                    return false;
            }
            return true;
        }

        internal double XAt(int index)
        {
            foreach (var (start, length, left, right, _) in positions)
                if (index < start + length)
                    return left + (right - left) * (Math.Max(0, index - start) + 0.5) / length;
            return positions.Count > 0 ? positions[^1].Right : 0;
        }
    }
}
