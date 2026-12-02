using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;
namespace NutritionDiary.Wpf;

// GTIN identifiers are strings: leading zeroes are significant for display.
public static class ProductIdentity
{
    public static string? Gtin(string? value)
    {
        var s=Regex.Replace(value??"",@"[\s-]", "");
        if(s.Length is not (8 or 12 or 13 or 14)||s.Any(c=>c<'0'||c>'9')||s.All(c=>c=='0'))return null;
        int sum=0;for(int i=s.Length-2,weight=3;i>=0;i--,weight=4-weight)sum+=(s[i]-'0')*weight;
        return (10-sum%10)%10==s[^1]-'0'?s.PadLeft(14,'0'):null;
    }
    public static string? Publication(string? value)=>DateTime.TryParseExact(value?.Trim(),"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out var date)?date.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture):null;
    static readonly string[] MetadataFields = ["gtin", "published", "ingredients", "market_country"];

    internal static HashSet<string> MetadataColumns(SqliteConnection connection, SqliteTransaction? transaction = null)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT name FROM pragma_table_info('product_metadata')";
        using var rows = command.ExecuteReader();
        var columns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        while (rows.Read()) columns.Add(rows.GetString(0));
        return columns;
    }

    internal static string? MetadataProjection(SqliteConnection connection, string prefix = "")
    {
        var columns = MetadataColumns(connection);
        return columns.Count == 0 ? null : string.Join(",", MetadataFields.Select(field => columns.Contains(field) ? prefix + field : "NULL"));
    }

    internal static Food ReadMetadata(Food food, SqliteDataReader row, int start)
    {
        string? Value(int offset) => row.IsDBNull(start + offset) ? null : row.GetString(start + offset);
        return food with { Barcode = Value(0), Published = Value(1), Ingredients = Value(2), MarketCountry = Value(3) };
    }

    public static Food WithMetadata(Food food, SqliteConnection connection)
    {
        var fields = MetadataProjection(connection);
        if (fields is null) return food;
        using var command = connection.CreateCommand();
        command.CommandText = $"SELECT {fields} FROM product_metadata WHERE food_id=$id";
        command.Parameters.AddWithValue("$id", food.Id);
        using var row = command.ExecuteReader();
        return row.Read() ? ReadMetadata(food, row, 0) : food;
    }
    static string Key(Food f)
    {
        if(f.Kind!="Branded")return $"id:{f.Kind}:{f.Id}";
        if(Gtin(f.Barcode) is string code)return "gtin:"+code;
        // Without a barcode, do not group merely similar names or differing nutritional values.
        // Include all ten values (including unknowns) and the reference basis.
        if(f.Nutrition.Calories is null||f.Nutrition.Carbs is null||f.Nutrition.Fat is null||f.Nutrition.Protein is null)return $"id:{f.Kind}:{f.Id}";
        return "possible:"+Regex.Replace(f.Name.Trim(),@"\s+"," ").ToUpperInvariant()+"\u001f"+f.Unit.ToUpperInvariant()+"\u001f"+f.Reference.ToString("R",CultureInfo.InvariantCulture)+"\u001f"+string.Join("|",f.Nutrition.Values().Select(x=>x?.ToString("R",CultureInfo.InvariantCulture)??"?"));
    }
    public static List<List<Food>> Groups(IEnumerable<Food> foods)=>foods.GroupBy(Key).Select(g=>g.OrderByDescending(f=>f.Published??"",StringComparer.Ordinal).ToList()).ToList();
}
