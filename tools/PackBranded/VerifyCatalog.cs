using System.IO.Compression;
using System.Text;

internal static class VerifyCatalog
{
    // Compare each field of each decoded block with the staged rows. This can
    // run without Android, and keeps the large source file out of the test suite.
    internal static void Compare(string source, string path)
    {
        using var rows = File.OpenText(source);
        using var packed = new BinaryReader(File.OpenRead(path));
        int total = 0, withData = 0, withLabel = 0;
        void Require(bool ok)
        {
            if (!ok) throw new InvalidDataException($"Catalog mismatch near row {total + 1}.");
        }

        Require(packed.ReadBytes(4).AsSpan().SequenceEqual("CCB2"u8));
        while (true)
        {
            int count = packed.ReadInt32();
            if (count == 0) break;
            long first = packed.ReadInt64(), last = packed.ReadInt64();
            using var names = new StreamReader(Expand(packed), Encoding.UTF8);
            using var facts = new BinaryReader(Expand(packed));
            using var ingredients = new BinaryReader(Expand(packed));
            long code = 0;
            int id = 0;
            for (int i = 0; i < count; i++)
            {
                var f = (rows.ReadLine() ?? throw new EndOfStreamException()).Split('\t');
                code += facts.Read7BitEncodedInt64();
                int delta = facts.Read7BitEncodedInt();
                id += (delta & 1) == 0 ? delta / 2 : -(1 + delta / 2);
                Require(code == long.Parse(f[0]) && id == int.Parse(f[1]));
                if (i == 0) Require(code == first);
                Require(names.ReadLine() == f[2] + "\t" + f[3]);
                int flags = facts.ReadByte();
                Require(f[4] == ((flags & 3) switch { 1 => "g", 2 => "mL", _ => "" }));
                Require(Amount(facts) == Value(f[5]) && (flags >> 2) == int.Parse(f[6]));
                int day = facts.Read7BitEncodedInt();
                Require(f[8] == (day == 0 ? "" : DateOnly.FromDayNumber(day).ToString("yyyy-MM-dd")));
                Require(f[9] == facts.ReadString() && f[10] == ingredients.ReadString());
                if (f[10].Length > 0) withLabel++;
                var values = f[7].Split(',');
                if (f[7].Length > 0) withData++;
                Require(values.Length == facts.ReadByte());
                foreach (var value in values) Require(Value(value) == Amount(facts));
                total++;
            }
            Require(code == last && names.EndOfStream && facts.BaseStream.Position == facts.BaseStream.Length &&
                ingredients.BaseStream.Position == ingredients.BaseStream.Length);
        }
        Require(rows.EndOfStream && packed.BaseStream.Position == packed.BaseStream.Length);
        Console.WriteLine($"Verified {total:N0} records, {withData:N0} with nutrient data and {withLabel:N0} with ingredient text.");
    }

    private static double? Value(string text) => text == "" ? null : double.Parse(text);
    private static double? Amount(BinaryReader facts) => facts.Read7BitEncodedInt() switch
    {
        0 => null, 1 => facts.ReadDouble(), int amount => (amount - 2) / 100d
    };

    private static Stream Expand(BinaryReader input)
    {
        int raw = input.ReadInt32(), length = input.ReadInt32();
        var data = new byte[raw];
        using var decoder = new BrotliStream(new MemoryStream(input.ReadBytes(length)), CompressionMode.Decompress);
        decoder.ReadExactly(data);
        if (decoder.ReadByte() != -1) throw new InvalidDataException();
        return new MemoryStream(data, writable: false);
    }
}
