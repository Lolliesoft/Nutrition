using CalorieContext.Core;
using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

internal sealed record SavedProduct(string Barcode, string Name, string Serving, Nutrition Nutrition)
{
    internal DiaryEntry ForDiary(DateOnly date, string meal, double servings) =>
        new(0, date, meal, Name, null, null, Nutrition.Scale(servings))
        {
            Serving = Serving,
            Quantity = servings
        };
}

internal sealed partial class DiaryStore
{
    private static void CreateSavedProductTable(SqliteCommand command)
    {
        command.CommandText = """
            CREATE TABLE saved_products (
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
        command.CommandText = """
            SELECT name, serving, calories, protein, carbs, fat, nutrition_details
            FROM saved_products WHERE barcode = $barcode;
            """;
        command.Parameters.AddWithValue("$barcode", barcode);
        using var row = command.ExecuteReader();
        return row.Read() ? new SavedProduct(barcode, row.GetString(0), row.GetString(1), ReadNutrition(row, 2, 6)) : null;
    }

    internal bool SaveProduct(SavedProduct product, bool editing)
    {
        if (GlobalTradeItemNumber.Normalize(product.Barcode) is not string barcode)
            throw new ArgumentException("The product needs a valid barcode.", nameof(product));
        if (string.IsNullOrWhiteSpace(product.Name) || string.IsNullOrWhiteSpace(product.Serving) ||
            EnergyBalance.Known(product.Nutrition.Calories) is not >= 0)
            throw new ArgumentException("The product needs a name, a serving size, and calories.", nameof(product));

        using var db = Open();
        using var command = db.CreateCommand();
        command.CommandText = editing ? """
            UPDATE saved_products SET name = $name, serving = $serving, calories = $calories,
                protein = $protein, carbs = $carbs, fat = $fat, nutrition_details = $details
            WHERE barcode = $barcode;
            """ : """
            INSERT INTO saved_products (barcode, name, serving, calories, protein, carbs, fat, nutrition_details)
            VALUES ($barcode, $name, $serving, $calories, $protein, $carbs, $fat, $details)
            ON CONFLICT (barcode) DO NOTHING;
            """;
        command.Parameters.AddWithValue("$barcode", barcode);
        command.Parameters.AddWithValue("$name", product.Name.Trim());
        command.Parameters.AddWithValue("$serving", product.Serving.Trim());
        BindNutrition(command, product.Nutrition);
        return command.ExecuteNonQuery() != 0;
    }

    internal void DeleteProduct(string barcode)
    {
        using var db = Open();
        using var command = db.CreateCommand();
        command.CommandText = "DELETE FROM saved_products WHERE barcode = $barcode;";
        command.Parameters.AddWithValue("$barcode", barcode);
        command.ExecuteNonQuery();
    }
}
