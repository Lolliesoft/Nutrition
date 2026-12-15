using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

internal sealed partial class DiaryStore
{
    private const string ShoppingTable = "shopping_list_items";
    private const string LegacyShoppingColumns = "week_start, week_end, position, food_key, name, amount, serving, review, is_checked";
    private const string ShoppingColumns = LegacyShoppingColumns + ", already_have, category, purchase_amount, purchase_unit";
    private const string HaveColumn = "already_have INTEGER NOT NULL DEFAULT 0 CHECK (already_have IN (0, 1) AND already_have + is_checked <= 1)";
    private const string CategoryColumn = "category INTEGER CHECK (category BETWEEN 0 AND 5)";
    private const string PurchaseAmountColumn = "purchase_amount REAL CHECK (purchase_amount > 0)";
    private const string PurchaseUnitColumn = "purchase_unit TEXT CHECK ((purchase_unit IS NULL) = (purchase_amount IS NULL))";

    private static void UpgradeShoppingListTable(SqliteCommand command)
    {
        foreach (string column in new[] { HaveColumn, CategoryColumn, PurchaseAmountColumn, PurchaseUnitColumn })
        {
            command.CommandText = $"ALTER TABLE {ShoppingTable} ADD COLUMN {column};";
            command.ExecuteNonQuery();
        }
    }

    private static void CreateShoppingListTable(SqliteCommand command)
    {
        command.CommandText = $"""
            CREATE TABLE IF NOT EXISTS {ShoppingTable} (
                week_start TEXT NOT NULL,
                week_end TEXT NOT NULL,
                position INTEGER NOT NULL CHECK (position >= 0),
                food_key TEXT NOT NULL,
                name TEXT NOT NULL,
                amount REAL CHECK (amount > 0),
                serving TEXT,
                review TEXT,
                is_checked INTEGER NOT NULL CHECK (is_checked IN (0, 1)),
                {HaveColumn},
                {CategoryColumn},
                {PurchaseAmountColumn},
                {PurchaseUnitColumn},
                CHECK ((amount IS NULL) = (review IS NOT NULL)),
                PRIMARY KEY (week_start, week_end, position)
            );
            """;
        command.ExecuteNonQuery();
    }

    internal ShoppingList ReadShoppingList(MealPlanWeek week, bool refresh = false)
    {
        using var db = Open();
        using var transaction = db.BeginTransaction();
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        var planned = PlannedGroceries(command, week);
        var saved = ReadSavedItems(command, week);
        // Compare only the original draft amounts. A shopping edit is never a plan change.
        bool changed = !saved.Where(item => !item.IsManual).Select(item => item.PlanItem).SequenceEqual(planned);
        if (!changed || (saved.Count != 0 && !refresh))
            return new(saved, changed, planned.Length);

        var refreshed = ShoppingList.Refresh(saved, planned);
        ReplaceShoppingItems(command, week, refreshed);
        transaction.Commit();
        return new(refreshed, false, planned.Length);
    }

    private static ShoppingItem[] PlannedGroceries(SqliteCommand command, MealPlanWeek week)
    {
        var drafts = ReadDiaryRange(command.Connection!, command.Transaction!, week.First, week.Last, EntryDestination.Draft);
        return ShoppingList.Build(drafts, drafts.Any(draft => draft.Nutrition.Details.RecipeId is not null)
            ? ReadRecipes(command) : []);
    }

    private static List<ShoppingItem> ReadSavedItems(SqliteCommand command, MealPlanWeek week)
    {
        command.CommandText = $"""
            SELECT {ShoppingColumns} FROM {ShoppingTable}
            WHERE week_start = $first AND week_end = $last ORDER BY position;
            """;
        BindShoppingWeek(command, week);
        var saved = new List<ShoppingItem>();
        using var rows = command.ExecuteReader();
        while (rows.Read())
            saved.Add(ReadShoppingItem(rows, saved.Count));
        return saved;
    }

    private static void ReplaceShoppingItems(SqliteCommand command, MealPlanWeek week, IReadOnlyList<ShoppingItem> items)
    {
        command.Parameters.Clear();
        BindShoppingWeek(command, week);
        command.CommandText = $"DELETE FROM {ShoppingTable} WHERE week_start = $first AND week_end = $last;";
        command.ExecuteNonQuery();
        command.CommandText = $"""
            INSERT INTO {ShoppingTable} ({ShoppingColumns})
            VALUES ($first, $last, $position, $key, $name, $amount, $serving, $review, $checked, $have, $category, $buy, $unit);
            """;
        for (int i = 0; i < items.Count; i++)
        {
            command.Parameters.Clear();
            BindShoppingWeek(command, week);
            BindShoppingItem(command, i, items[i]);
            command.ExecuteNonQuery();
        }
    }

    internal bool TryToggleShoppingItem(MealPlanWeek week, int position, ShoppingItem reviewed) =>
        TrySaveShoppingItem(week, position, reviewed, reviewed.Toggled);

    internal bool TrySaveShoppingItem(MealPlanWeek week, int position, ShoppingItem? reviewed, ShoppingItem? replacement)
    {
        if (replacement is { IsValid: false })
            throw new ArgumentException("Check the item name, amount and unit.", nameof(replacement));
        using var db = Open();
        using var transaction = db.BeginTransaction();
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        var saved = ReadSavedItems(command, week);
        if (reviewed is null)
        {
            if (replacement is not { IsManual: true } || saved.Any(item => item.FoodKey == replacement.FoodKey))
                return false;
            saved.Add(replacement);
            ReplaceShoppingItems(command, week, saved);
        }
        else if (position < 0 || position >= saved.Count || saved[position] != reviewed)
            return false;
        else if (replacement is null)
        {
            if (!reviewed.IsManual)
                return false;
            saved.RemoveAt(position);
            ReplaceShoppingItems(command, week, saved);
        }
        else
        {
            if (reviewed.FoodKey != replacement.FoodKey || (!reviewed.IsManual && reviewed.PlanItem != replacement.PlanItem))
                return false;
            command.CommandText = $"""
                UPDATE {ShoppingTable} SET name = $name, amount = $amount, serving = $serving, review = $review,
                    is_checked = $checked, already_have = $have, category = $category,
                    purchase_amount = $buy, purchase_unit = $unit
                WHERE week_start = $first AND week_end = $last AND position = $position AND food_key = $key;
                """;
            BindShoppingItem(command, position, replacement);
            if (command.ExecuteNonQuery() != 1)
                return false;
        }
        transaction.Commit();
        return true;
    }

    private static void BindShoppingWeek(SqliteCommand command, MealPlanWeek week)
    {
        command.Parameters.AddWithValue("$first", DayKey(week.First));
        command.Parameters.AddWithValue("$last", DayKey(week.Last));
    }

    private static void BindShoppingItem(SqliteCommand command, int position, ShoppingItem item)
    {
        command.Parameters.AddWithValue("$position", position);
        command.Parameters.AddWithValue("$key", item.FoodKey);
        command.Parameters.AddWithValue("$name", item.Name);
        command.Parameters.AddWithValue("$amount", (object?)item.Amount ?? DBNull.Value);
        command.Parameters.AddWithValue("$serving", (object?)item.Serving ?? DBNull.Value);
        command.Parameters.AddWithValue("$review", (object?)item.Review ?? DBNull.Value);
        command.Parameters.AddWithValue("$checked", item.IsChecked);
        command.Parameters.AddWithValue("$have", item.State == ShoppingState.Have);
        command.Parameters.AddWithValue("$category", item.CategoryOverride is { } category ? (int)category : DBNull.Value);
        command.Parameters.AddWithValue("$buy", (object?)item.Adjustment?.Amount ?? DBNull.Value);
        command.Parameters.AddWithValue("$unit", (object?)item.Adjustment?.Unit ?? DBNull.Value);
    }

    private static ShoppingItem ReadShoppingItem(SqliteDataReader row, int position)
    {
        bool extended = row.FieldCount > 9;
        if (row.GetValue(2) is not long index || index != position ||
            row.GetValue(3) is not string key || row.GetValue(4) is not string name ||
            row.GetValue(8) is not (0L or 1L) ||
            (extended && (row.GetValue(9) is not (0L or 1L) || (row.GetBoolean(9) && row.GetBoolean(8)) ||
                row.GetValue(10) is not (DBNull or long and >= 0L and <= 5L) ||
                row.IsDBNull(11) != row.IsDBNull(12) || row.GetValue(12) is not (DBNull or string))))
            throw new InvalidDataException("A shopping list contains an unreadable item.");
        var state = row.GetBoolean(8) ? ShoppingState.Purchased
            : extended && row.GetBoolean(9) ? ShoppingState.Have : ShoppingState.ToBuy;
        var item = new ShoppingItem(key, name, Amount(row, 5), row.IsDBNull(6) ? null : row.GetString(6),
            row.IsDBNull(7) ? null : row.GetString(7), state,
            extended && !row.IsDBNull(10) ? (ShoppingCategory)row.GetInt32(10) : null,
            extended && !row.IsDBNull(11) ? new ShoppingQuantity(row.GetDouble(11), row.GetString(12)) : null);
        return item.IsValid ? item : throw new InvalidDataException("A shopping list contains invalid quantities or details.");
    }

    private static long ReadBackupShoppingLists(SqliteCommand command, bool extended)
    {
        string columns = extended ? ShoppingColumns : LegacyShoppingColumns;
        command.CommandText = $"SELECT {columns} FROM main.{ShoppingTable} ORDER BY week_start, week_end, position;";
        using var rows = command.ExecuteReader();
        var seen = new HashSet<(string, string?, string?)>();
        MealPlanWeek? previous = null;
        long count = 0;
        while (rows.Read())
        {
            var week = new MealPlanWeek(ReadDayKey(rows.GetString(0)), ReadDayKey(rows.GetString(1)));
            if (week != previous)
            {
                int span = week.Last.DayNumber - week.First.DayNumber;
                if (span is < 0 or > 6 || (span != 6 && week.First != DateOnly.MinValue && week.Last != DateOnly.MaxValue))
                    throw new InvalidDataException("A shopping list has an invalid week.");
                previous = week;
                seen.Clear();
                count++;
            }
            if (!seen.Add(ReadShoppingItem(rows, seen.Count).Identity))
                throw new InvalidDataException("A shopping list contains duplicate items.");
        }
        return count;
    }
}
