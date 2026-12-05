using System.Globalization;
using CalorieContext.Mobile;
using Microsoft.Data.Sqlite;

internal static class MobileProfileChecks
{
    internal static void Run()
    {
        var folder = Directory.CreateTempSubdirectory("CalorieContext-mobile-profile-");
        try
        {
            CheckTargetEdits(Path.Combine(folder.FullName, "diary.sqlite"));
            CheckTargetParsing();
            Console.WriteLine("Android Profile checks passed for imported targets, local edits, clearing, and rollback.");
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            folder.Delete(recursive: true);
        }
    }

    private static void CheckTargetEdits(string path)
    {
        var diary = new DiaryStore(path);
        Require(diary.ReadTargets() == default, "A new profile has optional daily targets.");

        var day = new DateOnly(2026, 12, 4);
        var entry = new DiaryEntry(0, day, "Lunch", "Imported lunch", null, null, new Nutrition(210, 15, 20, 8));
        var imported = new DiaryTargets(2000, 120, 245, 60);
        diary.Import(new WindowsBackup([new("profile fixture", entry)], imported), useTargets: true);
        var advisor = new HealthAdvisorSettings(new(true, 1800), new(false, 18));
        diary.SaveHealthAdvisorSettings(advisor);

        var original = diary.ReadTargets();
        Require(original == imported, "The editor opens with the imported daily targets.");
        var anotherConnection = new DiaryStore(path);
        anotherConnection.Import(new WindowsBackup([], new DiaryTargets(null, null, 250, null)), useTargets: true);
        diary.SaveTargetEdits(original, original with { Calories = 2150.25, Protein = null });
        var edited = new DiaryTargets(2150.25, null, 250, 60);
        Require(anotherConnection.ReadTargets() == edited && anotherConnection.ReadHealthAdvisorSettings() == advisor,
            "Saving edits clears blanked targets and preserves other targets and Health Advisor settings.");

        Execute(path, """
            CREATE TRIGGER reject_fat_setting BEFORE UPDATE ON settings WHEN NEW.key = 'fat_target'
                BEGIN SELECT RAISE(ABORT, 'Test target write failure'); END;
            """);
        try
        {
            diary.SaveTargetEdits(edited, edited with { Calories = 1950, Carbs = null, Fat = 55 });
            throw new InvalidOperationException("A failed target update should report a storage error.");
        }
        catch (SqliteException) { }
        Require(anotherConnection.ReadTargets() == edited, "A failed save rolls back both target updates and clears.");

        Execute(path, "DROP TRIGGER reject_fat_setting;");
        diary.SaveTargetEdits(edited, default);
        Require(anotherConnection.ReadTargets() == default && anotherConnection.ReadHealthAdvisorSettings() == advisor
            && anotherConnection.ReadDay(day).Single().Name == entry.Name, "Clearing targets leaves the diary and advisor settings intact.");
    }

    private static void CheckTargetParsing()
    {
        var previousCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
            Require(DiaryTargets.TryParseOptional("65,75", null, out var parsed) && parsed == 65.75,
                "The target editor accepts the current locale's decimal separator.");
            Require(DiaryTargets.TryParseOptional(" ", 120, out var cleared) && cleared is null,
                "A blank field clears a previously set target.");
            Require(!DiaryTargets.TryParseOptional("0", 120, out _) && !DiaryTargets.TryParseOptional("-1", null, out _),
                "A target must be positive if entered.");
            const double stored = 1e-10;
            Require(DiaryTargets.TryParseOptional(stored.ToString(CultureInfo.CurrentCulture), stored, out var retained) && retained == stored,
                "An unchanged prefilled target keeps its full stored precision.");
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
        }
    }

    private static void Execute(string path, string sql)
    {
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
        db.Open();
        using var command = db.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private static void Require(bool condition, string description)
    {
        if (!condition)
            throw new InvalidOperationException(description);
    }
}
