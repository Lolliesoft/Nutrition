using System.Globalization;
using System.IO.Compression;
using System.Text;
using CalorieContext.Core;

namespace CalorieContext.Mobile;

// CCB2 stores separately compressed names, nutrition and ingredients. A text
// search needs only the first column. Barcode ranges also cross block boundaries.
internal sealed record BrandedHit(string Name, string Brand, int Rank)
{
    internal List<(int Block, int Row)> Labels { get; } = [];
    internal BrandedVersion[]? CodeMatches { get; init; }
}

internal sealed record BrandedVersion(int Block, int Row, SavedProduct Product)
{
    internal string Description => $"{Product.Provenance.Edition} · {Product.Serving} · {Product.Energy}"
        + (Product.Barcode is { } code ? $" · {code}" : "") + $" · FDC {Product.Key}";
}

internal sealed class BrandedCatalog
{
    internal const string FileName = "usda-branded.ccb";
    internal const string Digest = "71E7E21426300437E0A2550A96EDF9ABB4F75B230DD2558712EB6C81C3FA736B";
    internal const string SourceOption = "USDA · Branded (offline)";
    internal const int MaxResults = 40;
    internal int Count { get; }
    private readonly string path;
    private readonly List<Block> blocks = [];
    private sealed record Candidate(string Text, int Block, int Row);
    private sealed record RecentSearch(string Phrase, string[] Words, BrandedHit[] Results, Candidate[]? Candidates);
    private readonly List<RecentSearch> recent = [];

    // Ranking limits the display to 40 groups. Refine only a complete set of
    // matching rows, never those 40, or a more specific search can lose foods.
    private RecentSearch? Reusable(string phrase, string[] words)
    {
        lock (recent)
        {
            return recent.FirstOrDefault(search => search.Phrase.Equals(phrase, StringComparison.OrdinalIgnoreCase))
                ?? recent.FirstOrDefault(search => search.Candidates != null && search.Words.All(previous =>
                    words.Any(word => word.Contains(previous, StringComparison.OrdinalIgnoreCase))));
        }
    }

    internal bool CanReuse(string query) => Reusable(query.Trim(), query.Split((char[]?)null,
        StringSplitOptions.RemoveEmptyEntries)) != null;
    private sealed record Block(int Count, long First, long Last, Chunk Names, Chunk Facts, Chunk Ingredients);
    private readonly record struct Chunk(long Offset, int Raw, int Packed)
    {
        internal static Chunk Read(BinaryReader input)
        {
            int raw = input.ReadInt32(), size = input.ReadInt32();
            var stream = input.BaseStream;
            if (raw is <= 0 or > 16777216 || size <= 0 || size > raw + 1024 || stream.Position + size > stream.Length)
                throw new InvalidDataException("Invalid USDA data block.");
            var chunk = new Chunk(stream.Position, raw, size);
            stream.Position += size;
            return chunk;
        }

        internal void Unpack(Stream input, ref byte[] packed, ref byte[] buffer)
        {
            if (packed.Length < Packed) packed = new byte[Packed];
            if (buffer.Length < Raw) buffer = new byte[Raw];
            input.Position = Offset;
            input.ReadExactly(packed.AsSpan(0, Packed));
            if (!BrotliDecoder.TryDecompress(packed.AsSpan(0, Packed), buffer, out int length) || length != Raw)
                throw new InvalidDataException("Damaged USDA data block.");
        }
    }

    internal BrandedCatalog(string file, long start = 0, long? length = null)
    {
        path = file;
        using var input = new BinaryReader(File.OpenRead(path));
        input.BaseStream.Position = start;
        if (!input.ReadBytes(4).AsSpan().SequenceEqual("CCB2"u8))
            throw new InvalidDataException("Unknown USDA catalog.");
        int count;
        while ((count = input.ReadInt32()) != 0)
        {
            long first = input.ReadInt64(), last = input.ReadInt64();
            if (count is < 1 or > 16384 || first < 0 || first > last || blocks.Count > 0 && first < blocks[^1].Last)
                throw new InvalidDataException("Invalid USDA barcode index.");
            blocks.Add(new(count, first, last, Chunk.Read(input), Chunk.Read(input), Chunk.Read(input)));
            Count += count;
        }
        if (Count == 0 || input.BaseStream.Position != (length.HasValue ? start + length : input.BaseStream.Length)) throw new InvalidDataException();
    }

    // Keep a bounded, ranked set of name + brand groups. This avoids creating
    // millions of managed strings or expanding a database on the user's phone.
    internal BrandedHit[] Search(string query, CancellationToken token = default)
    {
        var words = query.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase).OrderByDescending(w => w.Length).ToArray();
        if (words.Length == 0) return [];
        string phrase = query.Trim();
        token.ThrowIfCancellationRequested();
        var prior = Reusable(phrase, words);
        if (prior != null && prior.Phrase.Equals(phrase, StringComparison.OrdinalIgnoreCase)) return prior.Results;
        List<Candidate>? candidates = [];
        int characters = 0;
        var hits = new Dictionary<string, BrandedHit>(StringComparer.OrdinalIgnoreCase);
        int worst = int.MaxValue;

        void Consider(ReadOnlySpan<char> line, int block, int row)
        {
            for (int w = 1; w < words.Length; w++)
                if (!line.Contains(words[w], StringComparison.OrdinalIgnoreCase)) return;
            int split = line.IndexOf('\t');
            if (split < 0) throw new InvalidDataException();
            var name = line[..split];
            int rank = name.Equals(phrase, StringComparison.OrdinalIgnoreCase) ? 0
                : name.StartsWith(phrase, StringComparison.OrdinalIgnoreCase) ? 1
                : name.Contains(phrase, StringComparison.OrdinalIgnoreCase) ? 2
                : line[(split + 1)..].StartsWith(phrase, StringComparison.OrdinalIgnoreCase) ? 3 : 4;
            int score = rank * 1000 + Math.Min(name.Length, 999);
            if (candidates != null && (candidates.Count >= 4096 || (characters += line.Length) > 192_000))
                candidates = null;
            if (score > worst && candidates == null) return;
            string key = line.ToString();
            candidates?.Add(new(key, block, row));
            if (score > worst) return;
            if (!hits.TryGetValue(key, out var hit))
            {
                if (score >= worst) return;
                hit = new(key[..split], key[(split + 1)..], score);
                hits.Add(key, hit);
                if (hits.Count > MaxResults)
                {
                    hits.Remove(hits.MaxBy(x => x.Value.Rank).Key);
                    worst = hits.Values.Max(x => x.Rank);
                }
            }
            hit.Labels.Add((block, row));
        }

        if (prior?.Candidates is { } rows)
        {
            foreach (var match in rows)
            {
                token.ThrowIfCancellationRequested();
                if (match.Text.Contains(words[0], StringComparison.OrdinalIgnoreCase))
                    Consider(match.Text, match.Block, match.Row);
            }
        }
        else
        {
            using var input = File.OpenRead(path);
            // The directory already has all block sizes. Allocate once instead of
            // leaving a succession of large arrays for the GC during each scan.
            int maxRaw = blocks.Max(block => block.Names.Raw);
            byte[] packed = new byte[blocks.Max(block => block.Names.Packed)], buffer = new byte[maxRaw];
            char[] chars = new char[maxRaw];
            for (int index = 0; index < blocks.Count; index++)
            {
                token.ThrowIfCancellationRequested();
                var chunk = blocks[index].Names;
                chunk.Unpack(input, ref packed, ref buffer);
                int length = Encoding.UTF8.GetChars(buffer, 0, chunk.Raw, chars, 0);
                ReadOnlySpan<char> remaining = chars.AsSpan(0, length);
                int row = 0;
                while (!remaining.IsEmpty)
                {
                    int found = remaining.IndexOf(words[0], StringComparison.OrdinalIgnoreCase);
                    if (found < 0) break;
                    int start = remaining[..found].LastIndexOf('\n') + 1;
                    row += remaining[..start].Count('\n');
                    int end = found + remaining[found..].IndexOf('\n');
                    if (end < found) throw new InvalidDataException();
                    Consider(remaining[start..end], index, row++);
                    remaining = remaining[(end + 1)..];
                }
            }
        }
        token.ThrowIfCancellationRequested();
        var results = hits.Values.OrderBy(h => h.Rank).ThenBy(h => h.Name).ThenBy(h => h.Brand).ToArray();
        lock (recent)
        {
            recent.Insert(0, new(phrase, words, results, candidates?.ToArray()));
            if (recent.Count > 4) recent.RemoveAt(recent.Count - 1);
        }
        return results;
    }

    internal BrandedVersion[] Versions(BrandedHit hit, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        return hit.CodeMatches?.ToArray() ?? Find(hit, null, null, token);
    }

    // Only the immutable, packaged editions are reusable. Saved labels, scan
    // preferences and network results must be read afresh on each lookup.
    private readonly Queue<(string Code, BrandedVersion[] Labels)> recentCodes = new();

    internal BrandedVersion[] Barcode(string input, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        if (GlobalTradeItemNumber.Normalize(input) is not string code) return [];
        lock (recentCodes)
            foreach (var item in recentCodes)
                if (item.Code == code) return item.Labels.ToArray();

        var labels = Find(null, long.Parse(code, CultureInfo.InvariantCulture), null, token);
        token.ThrowIfCancellationRequested();
        // An empty result is also definitive for this immutable edition. The caller
        // still checks saved labels and the current network preference every time.
        if (labels.Length <= 32)
        {
            lock (recentCodes)
            {
                if (recentCodes.Count >= 8) recentCodes.Dequeue();
                recentCodes.Enqueue((code, labels.ToArray()));
            }
        }
        return labels;
    }

    internal BrandedVersion? ById(int id, CancellationToken token = default) =>
        id <= 0 ? null : Find(null, null, id, token).SingleOrDefault();

    private BrandedVersion[] Find(BrandedHit? hit, long? gtin, int? fdcId, CancellationToken token)
    {
        var rows = hit?.Labels.ToLookup(p => p.Block, p => p.Row);
        using var input = File.OpenRead(path);
        var results = new List<BrandedVersion>();
        byte[] packed = [], buffer = [];
        var values = new double?[25];
        for (int index = 0; index < blocks.Count; index++)
        {
            token.ThrowIfCancellationRequested();
            var block = blocks[index];
            if (gtin < block.First || gtin > block.Last || rows?.Contains(index) == false) continue;
            var targets = rows?[index].ToHashSet();
            block.Facts.Unpack(input, ref packed, ref buffer);
            using var facts = new BinaryReader(new MemoryStream(buffer, 0, block.Facts.Raw, writable: false));
            ReadOnlySpan<byte> names = default;
            int nextName = 0;
            long code = 0;
            int id = 0;
            for (int i = 0; i < block.Count; i++)
            {
                if ((i & 1023) == 0) token.ThrowIfCancellationRequested();
                code += facts.Read7BitEncodedInt64();
                if (gtin.HasValue && code > gtin.Value) break;
                int delta = facts.Read7BitEncodedInt();
                id += (delta >> 1) ^ -(delta & 1);
                bool take = targets?.Contains(i) ?? (gtin.HasValue ? code == gtin : id == fdcId);
                byte flags = facts.ReadByte();
                double? size = Number(facts);
                int date = facts.Read7BitEncodedInt();
                string household = "";
                if (take) household = facts.ReadString();
                else SkipText(facts);
                int count = facts.ReadByte();
                if (count > values.Length) throw new InvalidDataException();
                if (!take)
                {
                    for (int n = 0; n < count; n++)
                        if (facts.Read7BitEncodedInt() == 1) facts.ReadDouble();
                    continue;
                }
                for (int n = 0; n < count; n++) values[n] = Number(facts);
                Array.Clear(values, count, values.Length - count);
                string name, brand;
                if (hit != null) (name, brand) = (hit.Name, hit.Brand);
                else
                {
                    // Barcode and ID lookups usually need one label. Avoid decoding
                    // thousands of unrelated UTF-8 strings from the same block.
                    if (nextName == 0)
                    {
                        byte[] text = [];
                        block.Names.Unpack(input, ref packed, ref text);
                        names = text.AsSpan(0, block.Names.Raw);
                    }
                    ReadOnlySpan<byte> line;
                    do
                    {
                        int end = names.IndexOf((byte)'\n');
                        if (end < 0) throw new InvalidDataException("Missing USDA name.");
                        line = names[..end];
                        names = names[(end + 1)..];
                    } while (nextName++ < i);
                    int tab = line.IndexOf((byte)'\t');
                    if (tab < 0) throw new InvalidDataException("Invalid USDA name.");
                    name = Encoding.UTF8.GetString(line[..tab]);
                    brand = Encoding.UTF8.GetString(line[(tab + 1)..]);
                }
                var product = Product(name, brand, id, code, flags, size, date, household, values);
                results.Add(new(index, i, product));
                if (fdcId.HasValue) return results.ToArray();
            }
        }
        return results.OrderBy(v => v.Product.Provenance.Discontinued)
            .ThenByDescending(v => v.Product.Provenance.Published)
            .ThenByDescending(v => v.Product.Provenance.FdcId).ToArray();
    }

    private static double? Number(BinaryReader input) => input.Read7BitEncodedInt() switch
    {
        0 => null, 1 => input.ReadDouble(), int n => (n - 2) / 100d
    };

    private static void SkipText(BinaryReader input)
    {
        int length = input.Read7BitEncodedInt();
        input.BaseStream.Position += length;
    }

    internal SavedProduct Load(BrandedVersion version)
    {
        using var input = File.OpenRead(path);
        byte[] packed = [], buffer = [];
        blocks[version.Block].Ingredients.Unpack(input, ref packed, ref buffer);
        using var labels = new BinaryReader(new MemoryStream(buffer, writable: false));
        for (int i = 0; i < version.Row; i++) SkipText(labels);
        var nutrition = version.Product.Nutrition;
        var details = nutrition.Details with { Ingredients = NutritionDetails.NormalizeIngredients(labels.ReadString()) };
        return version.Product with { Nutrition = nutrition with { Details = details } };
    }

    private static SavedProduct Product(string name, string brand, int id, long code, byte flags,
        double? size, int date, string household, double?[] values)
    {
        var unit = (flags & 3) switch { 1 => "g", 2 => "mL", _ => null };
        bool measured = unit != null && size > 0;
        string serving = measured ? FormattableString.Invariant($"{size:G} {unit}")
            : unit == null ? "USDA reference amount (100 units)" : $"100 {unit}";
        if (measured && household.Length > 0)
        {
            string amount = serving.Replace(" ", "");
            string print = household.Replace(" ", "");
            if (!print.Equals(amount, StringComparison.OrdinalIgnoreCase))
                serving = print.Contains($"({amount})", StringComparison.OrdinalIgnoreCase) && household.Length <= 120
                    ? household : $"{UsdaBrandedClient.Limit(household, 86)} ({serving})";
        }
        string? barcode = code == 0 ? null : GlobalTradeItemNumber.Normalize(code.ToString("D14", CultureInfo.InvariantCulture));
        var source = new ProductProvenance(ProductSource.UsdaBranded, barcode)
        {
            FdcId = id, Brand = brand.Length == 0 ? null : UsdaBrandedClient.Limit(brand, 120),
            ReportedServing = !measured && household.Length > 0 ? UsdaBrandedClient.Limit(household, 120) : null,
            Published = date == 0 ? null : DateOnly.FromDayNumber(date),
            Discontinued = (flags & 4) != 0, OfflineEdition = true,
            MillilitresPerServing = unit == "mL" ? measured ? size : 100 : null
        };
        double scale = measured ? size!.Value / 100 : 1;
        double? N(int i) => EnergyBalance.Known(values[i] * scale);
        var nutrition = new Nutrition(N(0) ?? N(24) / 4.184, N(1), N(2), N(3))
        {
            Details = new NutritionDetails(N(4), N(5), N(6), N(7), N(8), N(9), N(10), N(11),
                N(12), N(13), N(14), N(15), N(16), N(17), N(18))
            {
                VitaminC = N(19), VitaminB12 = N(20), TotalFolate = N(21), Copper = N(22), Manganese = N(23),
                ProductSource = source,
                ServingMeasurements = unit == "g" ? new(measured ? size : 100, null) : null
            }
        };
        return new(id.ToString(CultureInfo.InvariantCulture), UsdaBrandedClient.Limit(name.Length == 0 ? $"FDC {id}" : name, 150),
            serving, nutrition) { Source = ProductSource.UsdaBranded };
    }
}
