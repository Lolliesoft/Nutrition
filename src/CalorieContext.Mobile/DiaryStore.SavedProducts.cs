using CalorieContext.Core;
using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

internal enum ProductSource { MyLabels, OpenFoodFacts }

internal sealed record ProductProvenance(ProductSource Source, string Barcode, bool Edited = false)
{
    public bool CanadianManufacturingListed { get; init; }

    internal string Label => Describe(Source) + (Edited ? " · edited" : "");

    internal static string Describe(ProductSource source) => source == ProductSource.OpenFoodFacts ? "Open Food Facts" : "My labels";
}

internal sealed record SavedProduct(string Barcode, string Name, string Serving, Nutrition Nutrition)
{
    internal ProductSource Source { get; init; }
    public string SourceName => ProductProvenance.Describe(Source);
    public string Energy => Nutrition.FormatCalories(Nutrition.Calories);
    public bool HasCanadianManufacturing => Source == ProductSource.OpenFoodFacts &&
        Nutrition.Details.ProductSource is { CanadianManufacturingListed: true };
    public string? ManufacturingBadge => HasCanadianManufacturing ? "🇨🇦 Canada · listed manufacturing location" : null;

    internal ProductProvenance Provenance => new(Source, Barcode) { CanadianManufacturingListed = HasCanadianManufacturing };

    internal DiaryEntry ForDiary(DateOnly date, string meal, double servings)
    {
        var portion = Nutrition.Scale(servings);
        return new DiaryEntry(0, date, meal, Name, null, null, portion with
        {
            Details = portion.Details with { ProductSource = Provenance }
        })
        {
            Serving = Serving,
            Quantity = servings
        };
    }
}

internal sealed partial class DiaryStore
{
    private const string MyProductTable = "saved_products";
    private const string OffProductTable = "open_food_facts_products";
    private const string ProductColumns = "barcode, name, serving, calories, protein, carbs, fat, nutrition_details";

    private static string ProductTable(ProductSource source) => source == ProductSource.OpenFoodFacts ? OffProductTable : MyProductTable;

    private static void CreateSavedProductTable(SqliteCommand command, ProductSource source)
    {
        command.CommandText = $"""
            CREATE TABLE {ProductTable(source)} (
                barcode TEXT NOT NULL PRIMARY KEY,
                name TEXT NOT NULL,
                serving TEXT NOT NULL,
                calories REAL NOT NULL,
                protein REAL,
                carbs REAL,
                fat REAL,
                nutrition_details TEXT
            );
            """;
        command.ExecuteNonQuery();
    }

    internal SavedProduct? ReadSavedProduct(string value)
    {
        if (GlobalTradeItemNumber.Normalize(value) is not string barcode)
            return null;

        using var db = Open();
        using var command = db.CreateCommand();
        command.CommandText = $"SELECT {ProductColumns}, 0 FROM {MyProductTable} WHERE barcode = $barcode;";
        command.Parameters.AddWithValue("$barcode", barcode);
        using var row = command.ExecuteReader();
        return row.Read() ? ReadProduct(row) : null;
    }

    internal IReadOnlyList<SavedProduct> ReadBarcodeProducts(string value) =>
        GlobalTradeItemNumber.Normalize(value) is string barcode ? ReadProducts(barcode) : [];

    internal IReadOnlyList<SavedProduct> ReadProducts() => ReadProducts(barcode: null);

    private IReadOnlyList<SavedProduct> ReadProducts(string? barcode)
    {
        using var db = Open();
        using var command = db.CreateCommand();
        string filter = barcode is null ? "" : "WHERE barcode = $barcode";
        command.CommandText = $"""
            SELECT {ProductColumns}, 0 AS source FROM {MyProductTable} {filter}
            UNION ALL SELECT {ProductColumns}, 1 AS source FROM {OffProductTable} {filter}
            ORDER BY source, name COLLATE NOCASE;
            """;
        if (barcode is not null)
            command.Parameters.AddWithValue("$barcode", barcode);
        using var reader = command.ExecuteReader();
        var products = new List<SavedProduct>();
        while (reader.Read())
            products.Add(ReadProduct(reader));
        return products;
    }

    private static SavedProduct ReadProduct(SqliteDataReader row) =>
        new(row.GetString(0), row.GetString(1), row.GetString(2), ReadNutrition(row, 3, 7))
        {
            Source = (ProductSource)row.GetInt32(8)
        };

    internal bool SaveProduct(SavedProduct product, bool editing)
    {
        if (GlobalTradeItemNumber.Normalize(product.Barcode) is not string barcode)
            throw new ArgumentException("The product needs a valid barcode.", nameof(product));
        if (string.IsNullOrWhiteSpace(product.Name) || string.IsNullOrWhiteSpace(product.Serving) ||
            EnergyBalance.Known(product.Nutrition.Calories) is not >= 0)
            throw new ArgumentException("The product needs a name, a serving size, and calories.", nameof(product));

        using var db = Open();
        using var command = db.CreateCommand();
        string table = ProductTable(product.Source);
        command.CommandText = editing ? $"""
            UPDATE {table} SET name = $name, serving = $serving, calories = $calories,
                protein = $protein, carbs = $carbs, fat = $fat, nutrition_details = $details
            WHERE barcode = $barcode;
            """ : $"""
            INSERT INTO {table} ({ProductColumns})
            VALUES ($barcode, $name, $serving, $calories, $protein, $carbs, $fat, $details)
            ON CONFLICT (barcode) DO NOTHING;
            """;
        command.Parameters.AddWithValue("$barcode", barcode);
        command.Parameters.AddWithValue("$name", product.Name.Trim());
        command.Parameters.AddWithValue("$serving", product.Serving.Trim());
        BindNutrition(command, product.Nutrition);
        return command.ExecuteNonQuery() != 0;
    }

    internal void DeleteProduct(string barcode, ProductSource source = ProductSource.MyLabels)
    {
        using var db = Open();
        using var transaction = db.BeginTransaction();
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"DELETE FROM {ProductTable(source)} WHERE barcode = $barcode;";
        command.Parameters.AddWithValue("$barcode", barcode);
        command.ExecuteNonQuery();
        WriteFavorite(db, transaction, FoodFavorite.ForProduct(source, barcode), enabled: false);
        transaction.Commit();
    }
}
