using System.Globalization;
using System.IO.Compression;
using System.Text;

// Run after build_android_branded.py. Product rows are sorted by numeric GTIN.
// Each block is independently decompressible for barcode lookups.
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
if (args.Length == 3 && args[0] == "--verify")
{
    VerifyCatalog.Compare(args[1], args[2]);
    return;
}
if (args.Length is < 2 or > 3) throw new ArgumentException("Expected branded.tsv, output file and optional quality.");
int quality = args.Length > 2 ? int.Parse(args[2]) : 11;
using var output = new BinaryWriter(File.Create(args[1]));
output.Write("CCB2"u8);
int count = 0;
long nameBytes = 0, factBytes = 0, ingredientBytes = 0;
var blocks = File.ReadLines(args[0]).Chunk(16384).AsParallel().AsOrdered()
    .WithDegreeOfParallelism(Math.Min(Environment.ProcessorCount, 8)).Select(Encode);
foreach (var block in blocks)
{
    output.Write(block.Count);
    output.Write(block.First);
    output.Write(block.Last);
    foreach (var data in new[] { block.Names, block.Facts, block.Ingredients })
    {
        output.Write(data.Raw);
        output.Write(data.Bytes.Length);
        output.Write(data.Bytes);
    }
    count += block.Count;
    nameBytes += block.Names.Bytes.Length;
    factBytes += block.Facts.Bytes.Length;
    ingredientBytes += block.Ingredients.Bytes.Length;
}
output.Write(0);
Console.WriteLine($"{count:N0} rows, {nameBytes:N0} name bytes, {factBytes:N0} fact bytes, {ingredientBytes:N0} ingredient bytes, {output.BaseStream.Position:N0} total");

(int Count, long First, long Last, (int Raw, byte[] Bytes) Names, (int Raw, byte[] Bytes) Facts, (int Raw, byte[] Bytes) Ingredients) Encode(string[] rows)
{
    using var names = new MemoryStream();
    using var text = new StreamWriter(names, new UTF8Encoding(false));
    using var labels = new MemoryStream();
    using var labelWriter = new BinaryWriter(labels);
    using var data = new MemoryStream();
    using var facts = new BinaryWriter(data);
    long last = 0, first = -1;
    int previousId = 0;
    foreach (string row in rows)
    {
        var fields = row.Split('\t');
        if (fields.Length != 11) throw new FormatException();
        long code = long.Parse(fields[0]);
        if (first < 0) first = code;
        if (code < last) throw new FormatException("Unsorted GTIN");
        facts.Write7BitEncodedInt64(code - last);
        last = code;
        int id = int.Parse(fields[1]);
        int delta = id - previousId;
        facts.Write7BitEncodedInt((delta << 1) ^ (delta >> 31));
        previousId = id;
        text.Write(fields[2]);
        text.Write('\t');
        text.Write(fields[3]);
        text.Write('\n');
        int unit = fields[4] switch { "g" => 1, "mL" => 2, _ => 0 };
        facts.Write((byte)(unit | (fields[6] == "1" ? 4 : 0)));
        Number(facts, fields[5]);
        facts.Write7BitEncodedInt(DateOnly.TryParseExact(fields[8], "yyyy-MM-dd", out var date) ? date.DayNumber : 0);
        facts.Write(fields[9]);
        labelWriter.Write(fields[10]);
        var values = fields[7].Split(',');
        if (values.Length > 25) throw new FormatException("Unexpected nutrient");
        facts.Write((byte)values.Length);
        foreach (var value in values) Number(facts, value);
    }
    text.Flush();
    return (rows.Length, first, last, Compress(names), Compress(data), Compress(labels));
}

static void Number(BinaryWriter writer, string input)
{
    if (input == "") { writer.Write((byte)0); return; }
    double value = double.Parse(input);
    double scaled = Math.Round(value * 100);
    if (scaled <= int.MaxValue - 2 && scaled / 100 == value) writer.Write7BitEncodedInt((int)scaled + 2);
    else { writer.Write((byte)1); writer.Write(value); }
}

(int, byte[]) Compress(MemoryStream stream)
{
    int size = checked((int)stream.Length);
    var packed = new byte[BrotliEncoder.GetMaxCompressedLength(size)];
    if (!BrotliEncoder.TryCompress(stream.GetBuffer().AsSpan(0, size), packed, out int bytes, quality, 22))
        throw new InvalidOperationException("Compression failed");
    return (size, packed[..bytes]);
}
