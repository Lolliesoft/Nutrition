using System.Globalization;
using CalorieContext.Core;
using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

internal enum ProductSource { MyLabels, OpenFoodFacts, UsdaBranded }

internal sealed record ProductProvenance(ProductSource Source, string? Barcode, bool Edited = false)
{
    public bool CanadianManufacturingListed { get; init; }
    public int? FdcId { get; init; }
    public DateOnly? Published { get; init; }
    public bool Discontinued { get; init; }
    public bool OfflineEdition { get; init; }
    public double? MillilitresPerServing { get; init; }
    internal string Edition => (Published is { } date ? $"{date:MMM d, yyyy}" : "Offline")
        + (Discontinued ? " · discontinued" : "");
    public string? Brand { get; init; }
    public string? ReportedServing { get; init; }

    internal string Label => Describe(Source) + (OfflineEdition ? " · " + Edition : "") + (Edited ? " · edited" : "");

    internal static string Describe(ProductSource source) => source switch
    {
        ProductSource.OpenFoodFacts => "Open Food Facts",
        ProductSource.UsdaBranded => "USDA · Branded",
        _ => "My labels"
    };
}

internal sealed record SavedProduct(string Key, string Name, string Serving, Nutrition Nutrition)
{
    internal ProductSource Source { get; init; }
    internal string? Barcode => Source == ProductSource.UsdaBranded ? Provenance.Barcode : Key;
    internal string? Brand => Source == ProductSource.UsdaBranded ? Provenance.Brand : null;
    internal FoodFavorite Favorite => FoodFavorite.ForProduct(Source, Key);
    public string SourceName => Provenance.Label;
    public string Energy => Nutrition.FormatCalories(Nutrition.Calories);
    public bool HasCanadianManufacturing => Source == ProductSource.OpenFoodFacts &&
        Nutrition.Details.ProductSource is { CanadianManufacturingListed: true };
    public string? ManufacturingBadge => HasCanadianManufacturing ? "🇨🇦 Canada · listed manufacturing location" : null;

    internal ProductProvenance Provenance => Source == ProductSource.UsdaBranded &&
        Nutrition.Details.ProductSource is { Source: ProductSource.UsdaBranded } provider ? provider
        : new(Source, Source == ProductSource.UsdaBranded ? null : Key) { CanadianManufacturingListed = HasCanadianManufacturing };

    private Nutrition NutritionWithProvenance => Nutrition with { Details = Nutrition.Details with { ProductSource = Provenance } };

    internal DiaryEntry ForDiary(DateOnly date, string meal, double amount, PortionUnit unit = PortionUnit.Servings) =>
        DiaryEntry.FromLibraryServing(date, meal, Name, Serving, NutritionWithProvenance, amount, unit);

    internal RecipeIngredient ForRecipe() => new(Name, 1, Serving, null, NutritionWithProvenance);
}

internal sealed partial class DiaryStore
{
    private const string MyProductTable = "saved_products";
    private const string OffProductTable = "open_food_facts_products";
    private const string BrandedProductTable = "usda_branded_products";
    private const string ProductValueColumns = "name, serving, calories, protein, carbs, fat, nutrition_details";
    private const string ProductColumns = "barcode, " + ProductValueColumns;
    private const string BrandedProductColumns = "fdc_id, " + ProductValueColumns;

    private static string ProductTable(ProductSource source) => source switch
    {
        ProductSource.MyLabels => MyProductTable,
        ProductSource.OpenFoodFacts => OffProductTable,
        ProductSource.UsdaBranded => BrandedProductTable,
        _ => throw new ArgumentOutOfRangeException(nameof(source))
    };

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

    private static void CreateBrandedProductTable(SqliteCommand command)
    {
        command.CommandText = $"""
            CREATE TABLE IF NOT EXISTS {BrandedProductTable} (
                fdc_id INTEGER PRIMARY KEY CHECK (fdc_id BETWEEN 1 AND {int.MaxValue}),
                name TEXT NOT NULL,
                serving TEXT NOT NULL,
                calories REAL,
                protein REAL,
                carbs REAL,
                fat REAL,
                nutrition_details TEXT NOT NULL
            );
            """;
        command.ExecuteNonQuery();
    }

    internal SavedProduct? ReadSavedProduct(string? value)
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
        return ReadProducts(command, barcode);
    }

    private static IReadOnlyList<SavedProduct> ReadProducts(SqliteCommand command, string? barcode)
    {
        string filter = barcode is null ? "" : "WHERE barcode = $barcode";
        const string brandedBarcode = "WHERE (CASE WHEN json_valid(nutrition_details) THEN json_extract(nutrition_details, '$.ProductSource.Barcode') END) = $barcode";
        command.CommandText = $"""
            SELECT {ProductColumns}, 0 AS source FROM {MyProductTable} {filter}
            UNION ALL SELECT {ProductColumns}, 1 AS source FROM {OffProductTable} {filter}
            UNION ALL SELECT CAST(fdc_id AS TEXT), {ProductValueColumns}, 2 FROM {BrandedProductTable} {(barcode is not null ? brandedBarcode : "")}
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
        bool branded = product.Source == ProductSource.UsdaBranded;
        string keyColumn = branded ? "fdc_id" : "barcode";
        string? key = branded ? product.Key : GlobalTradeItemNumber.Normalize(product.Barcode);
        if (key is null)
            throw new ArgumentException("The product needs a valid barcode.", nameof(product));
        if (branded && !ValidBrandedProduct(product))
            throw new ArgumentException("The USDA Branded product could not be read.", nameof(product));
        if (!branded && (string.IsNullOrWhiteSpace(product.Name) || string.IsNullOrWhiteSpace(product.Serving) ||
            EnergyBalance.Known(product.Nutrition.Calories) is not >= 0))
            throw new ArgumentException("The product needs a name, a serving size, and calories.", nameof(product));

        using var db = Open();
        using var command = db.CreateCommand();
        string table = ProductTable(product.Source);
        command.CommandText = editing ? $"""
            UPDATE {table} SET name = $name, serving = $serving, calories = $calories,
                protein = $protein, carbs = $carbs, fat = $fat, nutrition_details = $details
            WHERE {keyColumn} = $key;
            """ : $"""
            INSERT INTO {table} ({keyColumn}, {ProductValueColumns})
            VALUES ($key, $name, $serving, $calories, $protein, $carbs, $fat, $details)
            ON CONFLICT ({keyColumn}) DO NOTHING;
            """;
        command.Parameters.AddWithValue("$key", key);
        command.Parameters.AddWithValue("$name", product.Name.Trim());
        command.Parameters.AddWithValue("$serving", product.Serving.Trim());
        BindNutrition(command, product.Nutrition);
        return command.ExecuteNonQuery() != 0;
    }

    private static bool ValidBrandedProduct(SavedProduct product) =>
        product.Provenance is { FdcId: int id and > 0 } && product.Key == id.ToString(CultureInfo.InvariantCulture)
        && !string.IsNullOrWhiteSpace(product.Name) && !string.IsNullOrWhiteSpace(product.Serving)
        && new[] { product.Nutrition.Calories, product.Nutrition.Protein, product.Nutrition.Carbs, product.Nutrition.Fat }
            .All(amount => amount is null || EnergyBalance.Known(amount) is >= 0);

    internal void DeleteProduct(string key, ProductSource source = ProductSource.MyLabels)
    {
        using var db = Open();
        using var transaction = db.BeginTransaction();
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        string column = source == ProductSource.UsdaBranded ? "fdc_id" : "barcode";
        command.CommandText = $"DELETE FROM {ProductTable(source)} WHERE {column} = $key;";
        command.Parameters.AddWithValue("$key", key);
        command.ExecuteNonQuery();
        WriteFavorite(db, transaction, FoodFavorite.ForProduct(source, key), enabled: false);
        transaction.Commit();
    }
}
