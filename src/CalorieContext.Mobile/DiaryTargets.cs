using System.Globalization;
using CalorieContext.Core;
using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

internal readonly record struct DiaryTargets(double? Calories, double? Protein, double? Carbs, double? Fat)
{
    internal bool HasValues => Calories.HasValue || Protein.HasValue || Carbs.HasValue || Fat.HasValue;

    internal bool WouldChange(DiaryTargets current) =>
        (Calories.HasValue && Calories != current.Calories) ||
        (Protein.HasValue && Protein != current.Protein) ||
        (Carbs.HasValue && Carbs != current.Carbs) ||
        (Fat.HasValue && Fat != current.Fat);

    internal static string Format(double value, string unit) =>
        value is > 0 and < 0.01 ? $"<{0.01:0.##} {unit}" : $"{value:0.##} {unit}";

    internal static bool TryParseOptional(string? text, double? saved, out double? target)
    {
        target = null;
        if (string.IsNullOrWhiteSpace(text))
            return true;
        if (saved is double existing && text.Trim() == existing.ToString(CultureInfo.CurrentCulture))
        {
            target = existing;
            return true;
        }
        if (!Nutrition.TryParseAmount(text, out var amount) || amount <= 0)
            return false;

        target = amount;
        return true;
    }

    internal static DiaryTargets Read(SqliteConnection db, SqliteTransaction? transaction = null)
    {
        var values = DiaryTargetStorage.Read(db, transaction);
        return new(values.Calories, values.Protein, values.Carbs, values.Fat);
    }

    internal void Save(SqliteTransaction transaction, DiaryTargets? beforeEdit = null)
    {
        (string Key, double? Amount, double? Previous)[] values =
        [
            (DiaryTargetTransfer.CaloriesKey, Calories, beforeEdit?.Calories),
            (DiaryTargetTransfer.ProteinKey, Protein, beforeEdit?.Protein),
            (DiaryTargetTransfer.CarbsKey, Carbs, beforeEdit?.Carbs),
            (DiaryTargetTransfer.FatKey, Fat, beforeEdit?.Fat)
        ];
        var changed = values.Where(item => beforeEdit.HasValue ? item.Amount != item.Previous : item.Amount.HasValue)
            .Select(item => (item.Key, item.Amount));
        DiaryTargetStorage.Write(transaction, changed);
    }
}
