using System.Globalization;
using CalorieContext.Core;
using Microsoft.Data.Sqlite;
using static NutritionDiary.Wpf.DiaryEntryStorage;

namespace NutritionDiary.Wpf;

public sealed partial class Store
{
    private const string MealPlanTable = WindowsMealDraftStorage.Table;

    internal List<DiaryEntry> PlannedEntries(string date) => ReadDayEntries(MealPlanTable, date);

    internal List<DateTime> MealPlanDates()
    {
        using var command = Cmd(local, $"SELECT DISTINCT day FROM {MealPlanTable} ORDER BY day");
        using var rows = command.ExecuteReader();
        var dates = new List<DateTime>();
        while (rows.Read())
            dates.Add(DateTime.ParseExact(rows.GetString(0), "yyyy-MM-dd", CultureInfo.InvariantCulture));
        return dates;
    }

    internal void AddPlannedFood(string date, string meal, Food food, Serving serving, double quantity,
        Nutrients referenceNutrition)
    {
        var entry = SnapshotFood(date, meal, food, serving, quantity, referenceNutrition);
        using var transaction = local.BeginTransaction();
        InsertEntry(transaction, entry, MealPlanTable);
        transaction.Commit();
    }

    internal int AddPlannedMeal(long mealId, string date, string destination, double portions)
    {
        using var transaction = local.BeginTransaction();
        var entries = SavedMealPortions(mealId, date, destination, portions, transaction);
        foreach (var entry in entries) InsertEntry(transaction, entry, MealPlanTable);
        transaction.Commit();
        return entries.Count;
    }

    internal void ChangePlannedFood(DiaryServingEdit edit, string meal, Serving serving, double quantity)
    {
        using var transaction = local.BeginTransaction();
        RequireCurrentPlannedFood(transaction, edit.Original);
        UpdateEntryPortion(MealPlanTable, edit, meal, serving, quantity, transaction);
        transaction.Commit();
    }

    internal void RemovePlannedFood(DiaryEntry entry)
    {
        using var transaction = local.BeginTransaction();
        RequireCurrentPlannedFood(transaction, entry);
        using var remove = Cmd(local, $"DELETE FROM {MealPlanTable} WHERE id=$id", ("$id", entry.Id));
        remove.Transaction = transaction;
        remove.ExecuteNonQuery();
        transaction.Commit();
    }

    private void RequireCurrentPlannedFood(SqliteTransaction transaction, DiaryEntry expected)
    {
        using var command = Cmd(local, $"SELECT {EntryFields} FROM {MealPlanTable} WHERE id=$id", ("$id", expected.Id));
        command.Transaction = transaction;
        using var row = command.ExecuteReader();
        if (!row.Read() || ReadEntry(row) != expected)
            throw new InvalidOperationException("This draft food has changed. Review the current draft and try again.");
    }

    internal int LogMealPlan(string date, IReadOnlyList<DiaryEntry> reviewedEntries)
    {
        using var transaction = local.BeginTransaction();
        var current = ReadDayEntries(MealPlanTable, date, transaction);
        if (!current.SequenceEqual(reviewedEntries))
            throw new InvalidOperationException("This draft has changed. Review the current draft before adding it to the diary.");
        if (current.Count == 0) return 0;

        MonthlyFoodStorage.RecordWindowsPlan(transaction, date);
        // Appending and consuming the reviewed draft are a single operation.
        using var append = Cmd(local, $"""
            INSERT INTO entries({EntryColumns})
            SELECT {EntryColumns} FROM {MealPlanTable} WHERE day=$day ORDER BY id
            """, ("$day", date));
        append.Transaction = transaction;
        int logged = append.ExecuteNonQuery();
        using var clear = Cmd(local, $"DELETE FROM {MealPlanTable} WHERE day=$day", ("$day", date));
        clear.Transaction = transaction;
        if (logged != current.Count || clear.ExecuteNonQuery() != logged)
            throw new InvalidOperationException("The draft could not be moved into the diary. Try again.");
        MealDraftSyncStorage.RecordLoggedDraft(transaction, DateOnly.ParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture));
        transaction.Commit();
        return logged;
    }
}
