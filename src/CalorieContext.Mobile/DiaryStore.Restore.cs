using System.Globalization;
using CalorieContext.Core;
using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

internal sealed record AndroidBackupSummary(DateTimeOffset CreatedAt, DateOnly? FirstDay, DateOnly? LastDay,
    long Entries, long SavedMeals, long DraftDays, long Products, long Weights, long Activities,
    DiaryTargets Targets, bool HasAdvisorSettings, long WaterEntries, DateOnly? LastWaterDay, int? WaterGoal,
    long OpenFoodFactsLabels = 0, long Recipes = 0, long DiaryNotes = 0, long SavedMedications = 0,
    long MedicationLogs = 0, DateOnly? LastJournalDay = null, long HealthEvents = 0, long LabResults = 0,
    long ProblemFoods = 0, long MedicationChanges = 0, long HealthDocuments = 0, bool HasBodyMeasurements = false,
    long BrandedProducts = 0, long ShoppingLists = 0, long PantryItems = 0, long PlanTemplates = 0,
    bool HasPantryCook = false, long Leftovers = 0, long PlannedLeftovers = 0, bool HasMealUndo = false,
    bool HasPersonalGoals = false, int PlanCount = 0, WaterUnit Unit = default, MacroSplit? Split = null,
    TargetAdjustmentMode? Adjustment = null, bool HasTargetUpdate = false,
    int RecipeDrafts = 0, int RecipeMatches = 0, bool RememberMatches = false, int RecipePhotos = 0, int RecipeFavorites = 0,
    int BiometricReadings = 0, int ScanLists = 0, int BarcodeChoices = 0, int ComparisonDays = 0,
    int FoodSettings = 0, int ActivityGoalChanges = 0, int WorkoutGoalChanges = 0, int PlannedWeeks = 0,
    int CustomTargetDays = 0, int TargetTemplates = 0, int NutrientGoals = 0, int CorrectionRules = 0, int CorrectionEdits = 0)
{
    internal int ActivityFavorites { get; init; }
    internal long LinkedWorkouts { get; init; }
    internal DateOnly? LastCheckInDay { get; init; }
    internal DateOnly? LatestDiaryDay => new[] { LastDay, LastWaterDay, LastJournalDay, LastCheckInDay }.Max();
}

internal static class BackupInput
{
    internal static long AvailableBytes(string folder)
    {
#if ANDROID
        using var storage = new Android.OS.StatFs(folder);
        return storage.AvailableBytes;
#else
        return new DriveInfo(folder).AvailableFreeSpace;
#endif
    }

    // The document provider may stream from a cloud folder without reporting a
    // length. Stage just that case, then recheck space for the uncompressed diary.
    internal static DateTimeOffset Extract(Stream source, Stream database, string folder, bool android,
        Func<long>? freeSpace = null)
    {
        long Available() => freeSpace?.Invoke() ?? AvailableBytes(folder);
        DateTimeOffset Unpack(Stream zip) => android
            ? DiaryBackupArchive.ExtractAndroid(zip, database, Available())
            : DiaryBackupArchive.Extract(zip, database, Available());

        if (source.CanSeek) return Unpack(source);
        using var staged = new FileStream(Path.Combine(folder, "backup.zip"), FileMode.CreateNew,
            FileAccess.ReadWrite, FileShare.None, bufferSize: 65536, options: FileOptions.DeleteOnClose);
        Stage(source, staged, Available);
        return Unpack(staged);
    }

    internal static void Stage(Stream source, Stream staged, Func<long> available)
    {
        var buffer = new byte[128 * 1024];
        long remaining = 0;
        int read;
        while ((read = source.Read(buffer, 0, buffer.Length)) > 0)
        {
            if (remaining < read) remaining = Math.Min(available(), 8 * 1024 * 1024);
            if (remaining < read)
                throw new InvalidDataException("There isn’t enough storage to preview this backup. Free space and try again.");
            staged.Write(buffer, 0, read);
            remaining -= read;
        }
        staged.Position = 0;
    }
}

internal sealed class PreparedAndroidBackup(DirectoryInfo workspace, long schemaVersion, AndroidBackupSummary summary) : IDisposable
{
    internal string DatabasePath => Path.Combine(workspace.FullName, "diary.sqlite");
    internal long SchemaVersion { get; } = schemaVersion;
    internal AndroidBackupSummary Summary { get; } = summary;
    private readonly byte[] previewDigest = Digest(Path.Combine(workspace.FullName, "diary.sqlite"));

    private static byte[] Digest(string path)
    {
        using var input = File.OpenRead(path);
        return System.Security.Cryptography.SHA256.HashData(input);
    }

    internal void CheckPreview()
    {
        if (!previewDigest.AsSpan().SequenceEqual(Digest(DatabasePath)))
            throw new InvalidDataException("The backup changed after preview. Select it again to review its contents.");
    }

    public void Dispose() => DeleteWorkspace(workspace);

    internal static void DeleteWorkspace(DirectoryInfo workspace)
    {
        try { workspace.Delete(recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}

internal sealed partial class DiaryStore
{
    private const long OldestAndroidBackupSchemaVersion = 6;
    private const string BackupIdTables = "'entries', 'saved_meals', 'planned_entries', 'activity_checkins'";
    private const string BackupIdTablesWithWater = BackupIdTables + ", '" + WaterTable + "'";
    private const string BackupIdTablesWithLabs = BackupIdTablesWithWater + ", '" + LabResultsTable + "'";
    private const string BackupIdTablesWithMedicationChanges = BackupIdTablesWithLabs + ", '" + MedicationChangesTable + "'";
    private const string BackupIdTablesWithHealthDocuments = BackupIdTablesWithMedicationChanges + ", '" + HealthDocumentsTable + "'";
    private const string BackupIdTablesWithBiometrics = BackupIdTablesWithHealthDocuments + ", '" + BiometricsTable + "'";

    private const string BackupIdTablesWithReports = BackupIdTablesWithBiometrics + ", 'nutrient_correction_history'";

    // The parent table precedes its items so both inserts and reverse-order deletes satisfy foreign keys.
    private static readonly (string Name, string Columns)[] BackupTables =
    [
        ("entries", DiaryTransferColumns),
        (ReferenceTable, EntryColumns),
        ("nutrient_report_preferences", "id,payload"),
        ("nutrient_correction_history", "id,batch,edited,day,meal,description"),
        ("settings", "key, value"),
        ("windows_imports", "fingerprint"),
        ("saved_meals", SavedMealSyncStorage.TransferColumns),
        ("saved_meal_items", "meal_id, position, " + FoodColumns),
        (LibraryTransferRevisions.SavedMealReviews, LibraryTransferRevisions.ReviewColumns),
        (MyProductTable, ProductColumns),
        (LeftoverTable, LeftoverColumns),
        ("planned_entries", DraftColumns),
        (MealUndoBatches, LeftoverColumns),
        (MealUndoEntries, "entry_id, draft_id, batch_id, token"),
        (PlanTemplateTable, PlanTemplateColumns),
        (PlanTemplateItems, PlanTemplateFoodColumns),
        (ShoppingTable, ShoppingColumns),
        (PantryTable, PantryColumns),
        (PantryCookTable, PantryCookColumns),
        (MealDraftSyncStorage.VersionsTable, MealDraftSyncStorage.VersionColumns),
        (MealDraftSyncStorage.ReviewsTable, MealDraftSyncStorage.ReviewColumns),
        ("weight_checkins", "day, amount, unit"),
        (WeightClearsTable, "day"),
        (ActivityTable, ActivityBackupColumns),
        (ActivityDiaryStorage.Table, ActivityDiaryStorage.LinkColumns),
        (WaterTable, WaterColumns),
        (WaterTransferTable, WaterTransferColumns),
        (OffProductTable, ProductColumns),
        (BrandedProductTable, BrandedProductColumns),
        (CustomFoodTable, CustomFoodColumns),
        (CustomFoodSyncStorage.ReviewsTable, CustomFoodSyncStorage.ReviewColumns),
        (FavoriteFoodTable, FavoriteFoodColumns),
        (FastingTable, FastingColumns),
        (AdvisorCareTable, AdvisorCareColumns),
        (RecipeTable, RecipeColumns),
        (IngredientTable, IngredientColumns),
        (NotesTable, NoteColumns),
        (NoteClearsTable, "day"),
        (MedicationTable, MedicationColumns),
        (MedicationLogTable, MedicationLogColumns),
        (HealthEventTable, HealthEventColumns),
        (LabResultsTable, LabResultColumns),
        (ProblemFoodsTable, ProblemFoodColumns),
        (MedicationChangesTable, MedicationChangeColumns),
        (HealthDocumentsTable, HealthDocumentColumns),
        (BiometricsTable, "id, " + BiometricFields),
        (BiometricPins, "position, metric"),
        (WorkoutLinks, "activity_id, workout_key, start_ms, end_ms"),
        (WorkoutDetailsTable, WorkoutDetailsFields),
        ("scan_pending", "destination, token, day, meal, items"),
        ("scan_defaults", "sequence, barcode, source, product, serving, amount, unit")
    ];

    private static IEnumerable<(string Name, string Columns)> BackupSourceTables(long version) =>
        BackupTables.Where(table => (table.Name != WaterTable || version >= WaterSchemaVersion)
            && (table.Name is not ("nutrient_report_preferences" or "nutrient_correction_history") || version >= ReportSchemaVersion)
            && (table.Name != ReferenceTable || version >= PlanComparisonSchemaVersion)
            && (table.Name is not ("scan_pending" or "scan_defaults") || version >= ScanListsSchemaVersion)
            && (table.Name is not (BiometricsTable or BiometricPins) || version >= BiometricsSchemaVersion)
            && (table.Name != WorkoutLinks || version >= WorkoutSchemaVersion)
            && (table.Name != WorkoutDetailsTable || version >= WorkoutDetailsSchemaVersion)
            && (table.Name != ShoppingTable || version >= ShoppingListSchemaVersion)
            && (table.Name != PantryTable || version >= PantrySchemaVersion)
            && (table.Name != PantryCookTable || version >= PantryCookSchemaVersion)
            && (table.Name != LeftoverTable || version >= LeftoverSchemaVersion)
            && (table.Name is not (MealUndoEntries or MealUndoBatches) || version >= MealUndoSchemaVersion)
            && (table.Name is not (PlanTemplateTable or PlanTemplateItems) || version >= PlanTemplateSchemaVersion)
            && (table.Name != WaterTransferTable || version >= WaterTransferSchemaVersion)
            && (table.Name != NoteClearsTable || version >= NoteTransferSchemaVersion)
            && (table.Name != WeightClearsTable || version >= WeightTransferSchemaVersion)
            && (table.Name != ActivityDiaryStorage.Table || version >= ActivityTransferSchemaVersion)
            && (table.Name != CustomFoodSyncStorage.ReviewsTable || version >= CustomFoodTransferSchemaVersion)
            && (table.Name != LibraryTransferRevisions.SavedMealReviews || version >= SavedMealTransferSchemaVersion)
            && (table.Name is not (MealDraftSyncStorage.VersionsTable or MealDraftSyncStorage.ReviewsTable) || version >= MealDraftTransferSchemaVersion)
            && (table.Name != OffProductTable || version >= ProductSourceSchemaVersion)
            && (table.Name != BrandedProductTable || version >= BrandedProductSchemaVersion)
            && (table.Name is not (CustomFoodTable or FavoriteFoodTable or FastingTable or AdvisorCareTable)
                || version >= FoodLibrarySchemaVersion)
            && (table.Name is not (RecipeTable or IngredientTable) || version >= RecipeSchemaVersion)
            && (table.Name is not (NotesTable or MedicationTable or MedicationLogTable) || version >= JournalSchemaVersion)
            && (table.Name != HealthEventTable || version >= HealthScheduleSchemaVersion)
            && (table.Name is not (LabResultsTable or ProblemFoodsTable) || version >= HealthRecordsSchemaVersion)
            && (table.Name != MedicationChangesTable || version >= MedicationChangesSchemaVersion)
            && (table.Name != HealthDocumentsTable || version >= HealthDocumentsSchemaVersion))
        .Select(table => table.Name switch
        {
            "entries" when version < DiaryTransferSchemaVersion => ("entries", EntryColumns),
            "planned_entries" when version < LeftoverPlanSchemaVersion => ("planned_entries", EntryColumns),
            "saved_meals" when version < SavedMealTransferSchemaVersion => ("saved_meals", SavedMealSyncStorage.BaseColumns),
            ActivityTable when version < ActivityTransferSchemaVersion => (ActivityTable, HistoricActivityColumns),
            CustomFoodTable when version < CustomFoodTransferSchemaVersion => (CustomFoodTable, CustomFoodValueColumns),
            PantryTable when version < PantryBarcodeSchemaVersion => (PantryTable, LegacyPantryColumns),
            PantryCookTable when version < PantryBarcodeSchemaVersion => (PantryCookTable, LegacyPantryColumns + CookFields),
            ShoppingTable when version < ShoppingEditsSchemaVersion => (ShoppingTable, LegacyShoppingColumns),
            FastingTable when version < DatedFastSchemaVersion => (FastingTable, LegacyFastingColumns),
            LabResultsTable when version < WindowsHealthImportSchemaVersion => (LabResultsTable, LegacyLabResultColumns),
            _ => table
        });

    internal static PreparedAndroidBackup PrepareAndroidBackup(Stream archive, string cacheDirectory)
    {
        var workspace = Directory.CreateDirectory(Path.Combine(cacheDirectory, $"android-restore-{Guid.NewGuid():N}"));
        string snapshotPath = Path.Combine(workspace.FullName, "diary.sqlite");
        try
        {
            DateTimeOffset createdAt;
            using (var snapshot = new FileStream(snapshotPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                createdAt = BackupInput.Extract(archive, snapshot, workspace.FullName, android: true);
            }
            var (version, summary) = PreviewAndroidBackup(snapshotPath, createdAt);
            return new PreparedAndroidBackup(workspace, version, summary);
        }
        catch
        {
            PreparedAndroidBackup.DeleteWorkspace(workspace);
            throw;
        }
    }

    private static (long Version, AndroidBackupSummary Summary) PreviewAndroidBackup(string path, DateTimeOffset createdAt)
    {
        using var source = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false
        }.ToString());
        source.Open();
        using var command = source.CreateCommand();
        command.CommandText = "PRAGMA trusted_schema=OFF;";
        command.ExecuteNonQuery();
        command.CommandText = "PRAGMA user_version;";
        if (command.ExecuteScalar() is not long version || version is < OldestAndroidBackupSchemaVersion or > SchemaVersion)
            throw new InvalidDataException("This Android backup uses a diary format this version of CalorieContext cannot restore.");

        command.CommandText = "PRAGMA quick_check(1);";
        if (!Equals(command.ExecuteScalar(), "ok"))
            throw new InvalidDataException("The diary database in this backup is damaged.");

        command.CommandText = "SELECT name FROM pragma_table_list WHERE schema = 'main' AND type = 'table';";
        var tables = new HashSet<string>(StringComparer.Ordinal);
        using (var rows = command.ExecuteReader())
            while (rows.Read()) tables.Add(rows.GetString(0));
        var sourceTables = BackupSourceTables(version);
        if (!tables.Contains("sqlite_sequence") || sourceTables.Any(table => !tables.Contains(table.Name)))
            throw new InvalidDataException("This backup is missing Android diary or settings tables.");

        foreach (var (table, columns) in sourceTables)
        {
            command.CommandText = $"SELECT {columns} FROM main.{table} LIMIT 0;";
            command.ExecuteNonQuery();
        }
        var (nutrientGoals, correctionRules, correctionEdits) = version >= ReportSchemaVersion
            ? new ReportStorage(source).ValidateBackup() : (0, 0, 0);
        ValidateBackupRecords(command);
        if (version >= DiaryTransferSchemaVersion) ValidateBackupDiaryLinks(command);
        int foodSettings = ReadFoodPreferences(command).Items.Count;
        _ = ReadOverviewSettings(command);
        var scans = version >= ScanListsSchemaVersion ? ValidateScanBackup(command) : default;
        int comparisonDays = version >= PlanComparisonSchemaVersion ? ValidatePlanReferences(command) : 0;
        if (version >= WorkoutSchemaVersion) ValidateWorkoutLinks(command);
        if (version >= WorkoutDetailsSchemaVersion) ValidateWorkoutDetails(command);
        if (version >= MealDraftTransferSchemaVersion)
            MealDraftSyncStorage.ValidateBackup(command);
        if (version >= SavedMealTransferSchemaVersion)
        {
            command.CommandText = $"SELECT {LibraryTransferRevisions.MetadataColumns} FROM main.saved_meals;";
            using var meals = command.ExecuteReader();
            while (meals.Read()) LibraryTransferRevisions.ReadIdentity(meals, 0);
        }
        if (version >= WeightTransferSchemaVersion)
            ValidateBackupClearedDates(command, WeightClearsTable, "weight_checkins", "The backup contains an unreadable cleared weight.");
        if (version >= ActivityTransferSchemaVersion)
            ActivityDiaryStorage.ValidateBackup(command, ActivityTable);
        if (version >= FoodLibrarySchemaVersion)
        {
            ValidateFoodLibrary(command, version);
            bool dated = version >= DatedFastSchemaVersion;
            command.CommandText = $"SELECT {(dated ? FastingColumns : LegacyFastingColumns)} FROM main.{FastingTable};";
            using (var fasting = command.ExecuteReader())
                while (fasting.Read())
                    ReadFastingRow(fasting, dated);
            command.CommandText = $"SELECT preferences FROM main.{AdvisorCareTable};";
            using var advisor = command.ExecuteReader();
            while (advisor.Read())
                ParseAdvisorCare(advisor.GetString(0));
        }

        var targets = DiaryTargets.Read(source);
        var bodyProfile = ReadBodySettings(source);
        var personalGoals = ReadPersonalGoals(source);
        var currentPlan = CurrentPlan(source, null);
        var mode = ReadAdjustment(source);
        var notice = ReadNotice(source);
        int history = ValidateHistory(source, currentPlan, notice);
        int plannedWeeks = ReadWeekTargets(source, null, DateOnly.MinValue, DateOnly.MaxValue, validate: true).Length;
        int customDays = ReadDateTargets(source, null, DateOnly.MinValue, DateOnly.MaxValue, validate: true).Count;
        int templates = ReadTargetTemplates(source, null).Length;
        _ = ReadTargetUndo(source, null);
        var unit = ReadWaterUnit(source);
        var water = version >= WaterSchemaVersion ? ReadBackupWater(command, version >= WaterTransferSchemaVersion) : default;
        long openFoodFactsLabels = version >= ProductSourceSchemaVersion ? ReadBackupFoodFacts(command) : 0;
        long brandedProducts = version >= BrandedProductSchemaVersion ? ReadBackupBrandedProducts(command) : 0;
        IReadOnlyList<Recipe> book = version >= RecipeSchemaVersion ? ReadRecipes(command) : [];
        long recipes = book.Count;
        int photos = ValidateRecipePhotos(source, book);
        int recipeDrafts = ReadRecipeDrafts(source).Count;
        var matches = ReadRecipeMatches(source);
        long shoppingLists = version >= ShoppingListSchemaVersion
            ? ReadBackupShoppingLists(command, version >= ShoppingEditsSchemaVersion) : 0;
        var pantry = version >= PantrySchemaVersion ? ReadPantry(command, version >= PantryBarcodeSchemaVersion) : [];
        var leftovers = version >= LeftoverSchemaVersion
            ? ReadLeftovers(command, includePlans: version >= LeftoverPlanSchemaVersion) : [];
        bool hasMealUndo = version >= MealUndoSchemaVersion && ValidateMealLog(command).Entries.Count > 0;
        var lastCook = version >= PantryCookSchemaVersion
            ? ReadLastCook(command, version >= LeftoverSchemaVersion, version >= LeftoverPlanSchemaVersion, version >= PantryBarcodeSchemaVersion) : null;
        if (lastCook is not null && !lastCook.MatchesStock(pantry))
            throw new InvalidDataException("The last cook does not match the pantry in this backup.");
        int planTemplates = version >= PlanTemplateSchemaVersion ? ReadPlanTemplates(command).Length : 0;
        var journal = version >= JournalSchemaVersion ? ReadBackupJournal(command, version >= NoteTransferSchemaVersion) : default;
        ValidateMedicationBarcodes(command, version >= JournalSchemaVersion);
        int healthEvents = version >= HealthScheduleSchemaVersion ? ReadHealthEvents(command).Count : 0;
        int labResults = version >= HealthRecordsSchemaVersion
            ? ReadLabResults(command, hasMetadata: version >= WindowsHealthImportSchemaVersion).Count : 0;
        int problemFoods = version >= HealthRecordsSchemaVersion ? ReadProblemFoods(command).Count : 0;
        int medicationChanges = version >= MedicationChangesSchemaVersion ? ReadMedicationChanges(command).Count : 0;
        int healthDocuments = version >= HealthDocumentsSchemaVersion ? ReadHealthDocuments(command).Count : 0;
        int biometrics = version >= BiometricsSchemaVersion ? ValidateBiometrics(command) : 0;
        _ = ReadWeekSettings(command, null);
        CalorieContext.Core.GroceryStorage.Validate(command);
        int activityFavorites = ReadActivityFavorites(command).Count + ReadActivityFavorites(command, manual: true).Count;
        long linked = 0;
        if (version >= WorkoutSchemaVersion)
        {
            command.CommandText = "SELECT count(*) FROM connected_workouts;";
            linked = Convert.ToInt64(command.ExecuteScalar());
        }
        var activityHistory = ReadActivityHistory(command, DateOnly.MinValue, DateOnly.MaxValue, validate: true);
        int? waterGoal = version >= WaterSchemaVersion ? ReadWaterGoal(source) : null;
        command.CommandText = """
            SELECT COUNT(*), MIN(day), MAX(day),
                   (SELECT COUNT(*) FROM saved_meals),
                   (SELECT COUNT(DISTINCT day) FROM planned_entries),
                   (SELECT COUNT(*) FROM saved_products),
                   (SELECT COUNT(*) FROM weight_checkins),
                   (SELECT COUNT(*) FROM activity_checkins),
                   EXISTS(SELECT 1 FROM settings WHERE key GLOB 'health_*'),
                   (SELECT MAX(day) FROM (SELECT MAX(day) AS day FROM activity_checkins
                                         UNION ALL SELECT MAX(day) FROM weight_checkins))
            FROM entries;
            """;
        using var summary = command.ExecuteReader();
        summary.Read();
        return (version, new AndroidBackupSummary(createdAt,
            summary.IsDBNull(1) ? null : ReadDayKey(summary.GetString(1)),
            summary.IsDBNull(2) ? null : ReadDayKey(summary.GetString(2)),
            summary.GetInt64(0), summary.GetInt64(3), summary.GetInt64(4), summary.GetInt64(5),
            summary.GetInt64(6), summary.GetInt64(7), targets, summary.GetBoolean(8), water.Count, water.LastDay, waterGoal,
            openFoodFactsLabels, recipes, journal.Notes, journal.Saved, journal.Logs, journal.LastDay,
            healthEvents, labResults, problemFoods, medicationChanges, healthDocuments, bodyProfile != new BodyProfile(), brandedProducts,
            shoppingLists, pantry.Count, planTemplates, lastCook is { UndoBlocked: false }, leftovers.Count,
            leftovers.Sum(batch => batch.PlanCount), hasMealUndo, personalGoals != default, history, unit, currentPlan.Split,
            mode ?? (personalGoals.UseEstimates ? TargetAdjustmentMode.Ask : null), notice is not null,
            recipeDrafts, matches.Foods.Count, matches.Remember, photos, book.Count(r => r.Info.Favorite), biometrics,
            scans.Lists, scans.Choices, comparisonDays, foodSettings, activityHistory.Changes.Length, activityHistory.Workouts.Length,
            plannedWeeks, customDays, templates, nutrientGoals, correctionRules, correctionEdits)
        {
            ActivityFavorites = activityFavorites,
            LinkedWorkouts = linked,
            LastCheckInDay = summary.IsDBNull(9) ? null : ReadDayKey(summary.GetString(9))
        });
    }

    private static (long Notes, long Saved, long Logs, DateOnly? LastDay) ReadBackupJournal(SqliteCommand command, bool hasNoteClears)
    {
        command.CommandText = $"SELECT {NoteColumns} FROM main.{NotesTable};";
        using (var notes = command.ExecuteReader())
        {
            while (notes.Read())
            {
                if (notes.GetValue(0) is not string day || notes.GetValue(1) is not string note
                    || string.IsNullOrWhiteSpace(note) || note.Length > MaxNoteLength)
                    throw new InvalidDataException("The backup contains an unreadable diary note.");
                ReadDayKey(day);
            }
        }
        if (hasNoteClears)
            ValidateBackupClearedDates(command, NoteClearsTable, NotesTable, "The backup contains an unreadable cleared diary note.");
        command.CommandText = $"""
            SELECT {MedicationColumns}, NULL, NULL, NULL, 0 FROM main.{MedicationTable}
            UNION ALL
            SELECT {MedicationColumns}, medication_id, day, minute_taken, 1 FROM main.{MedicationLogTable};
            """;
        using (var items = command.ExecuteReader())
        {
            while (items.Read())
            {
                if (items.GetValue(0) is not string id || items.GetValue(1) is not string name
                    || items.GetValue(2) is not (DBNull or string) || !SavedMedication.HasValidFields(name, OptionalText(items, 2)))
                    throw new InvalidDataException("The backup contains an unreadable medication or supplement.");
                ReadMedicationId(id);
                if (!items.GetBoolean(6))
                    continue;
                if (items.GetValue(3) is not string savedId || items.GetValue(4) is not string day
                    || items.GetValue(5) is not (DBNull or long and >= 0 and < 1440))
                    throw new InvalidDataException("The backup contains an unreadable medication log.");
                ReadMedicationId(savedId);
                ReadDayKey(day);
            }
        }

        command.CommandText = $"""
            SELECT (SELECT COUNT(*) FROM main.{NotesTable}), (SELECT COUNT(*) FROM main.{MedicationTable}),
                   (SELECT COUNT(*) FROM main.{MedicationLogTable}),
                   (SELECT MAX(day) FROM (SELECT day FROM main.{NotesTable} UNION ALL SELECT day FROM main.{MedicationLogTable}));
            """;
        using var summary = command.ExecuteReader();
        summary.Read();
        return (summary.GetInt64(0), summary.GetInt64(1), summary.GetInt64(2),
            summary.IsDBNull(3) ? null : ReadDayKey(summary.GetString(3)));
    }

    private static long ReadBackupFoodFacts(SqliteCommand command)
    {
        command.CommandText = $"""
            SELECT barcode, name, serving, calories, nutrition_details FROM main.{OffProductTable};
            """;
        using var rows = command.ExecuteReader();
        long count = 0;
        while (rows.Read())
        {
            if (rows.IsDBNull(0) || rows.IsDBNull(1) || rows.IsDBNull(2) || rows.IsDBNull(3)
                || GlobalTradeItemNumber.Normalize(rows.GetString(0)) != rows.GetString(0)
                || string.IsNullOrWhiteSpace(rows.GetString(1)) || string.IsNullOrWhiteSpace(rows.GetString(2))
                || EnergyBalance.Known(rows.GetDouble(3)) is not >= 0)
                throw new InvalidDataException("The backup contains an unreadable Open Food Facts label.");
            ReadDetails(rows, 4);
            count++;
        }
        return count;
    }

    private static long ReadBackupBrandedProducts(SqliteCommand command)
    {
        command.CommandText = $"SELECT CAST(fdc_id AS TEXT), {ProductValueColumns}, 2 FROM main.{BrandedProductTable};";
        using var rows = command.ExecuteReader();
        long count = 0;
        while (rows.Read())
        {
            if (rows.GetValue(1) is not string || rows.GetValue(2) is not string || rows.GetValue(7) is not string
                || Enumerable.Range(3, 4).Any(column => rows.GetValue(column) is not (DBNull or long or double))
                || !ValidBrandedProduct(ReadProduct(rows)))
                throw new InvalidDataException("The backup contains an unreadable USDA Branded product.");
            count++;
        }
        return count;
    }

    private static void ValidateFoodLibrary(SqliteCommand command, long version)
    {
        bool hasTransferIdentity = version >= CustomFoodTransferSchemaVersion;
        command.CommandText = $"SELECT {(hasTransferIdentity ? CustomFoodColumns : CustomFoodValueColumns)} FROM main.{CustomFoodTable};";
        using (var foods = command.ExecuteReader())
        {
            while (foods.Read())
            {
                var calories = Amount(foods, 3);
                if (!Guid.TryParseExact(foods.GetString(0), "N", out _)
                    || string.IsNullOrWhiteSpace(foods.GetString(1)) || string.IsNullOrWhiteSpace(foods.GetString(2))
                    || ((calories.HasValue || !hasTransferIdentity) && EnergyBalance.Known(calories) is not >= 0))
                    throw new InvalidDataException("The backup contains an unreadable custom food.");
                ReadDetails(foods, 7);
                if (hasTransferIdentity)
                    CustomFoodSyncStorage.ReadIdentity(foods, 8);
            }
        }
        command.CommandText = $"SELECT {FavoriteFoodColumns} FROM main.{FavoriteFoodTable};";
        using var favorites = command.ExecuteReader();
        while (favorites.Read())
        {
            var source = (FavoriteSource)favorites.GetInt32(0);
            string key = favorites.GetString(1);
            bool valid = source switch
            {
                FavoriteSource.Usda => int.TryParse(key, NumberStyles.None, CultureInfo.InvariantCulture, out int id) && id > 0,
                FavoriteSource.UsdaBranded when version >= BrandedProductSchemaVersion =>
                    int.TryParse(key, NumberStyles.None, CultureInfo.InvariantCulture, out int brandedId) && brandedId > 0,
                FavoriteSource.Custom => Guid.TryParseExact(key, "N", out _),
                FavoriteSource.MyLabels or FavoriteSource.OpenFoodFacts => GlobalTradeItemNumber.Normalize(key) == key,
                _ => false
            };
            if (!valid)
                throw new InvalidDataException("The backup contains an unreadable food favorite.");
        }
    }

    private static (long Count, DateOnly? LastDay) ReadBackupWater(SqliteCommand command, bool includesDailyTotals)
    {
        command.CommandText = $"""
            SELECT 1 FROM main.{WaterTable}
            WHERE typeof(id) <> 'integer' OR id <= 0 OR typeof(day) <> 'text'
                OR day NOT BETWEEN '0001-01-01' AND '9999-12-31' OR date(day, '+0 days') IS NOT day
                OR typeof(millilitres) <> 'integer' OR millilitres NOT BETWEEN 1 AND {WaterEntry.MaxMillilitres}
                OR typeof(minute_added) <> 'integer' OR minute_added NOT BETWEEN 0 AND 1439
            LIMIT 1;
            """;
        if (command.ExecuteScalar() is not null)
            throw new InvalidDataException("The backup contains an unreadable water entry.");

        if (includesDailyTotals)
        {
            command.CommandText = $"""
                SELECT 1 FROM main.{WaterTransferTable}
                WHERE typeof(day) <> 'text' OR day NOT BETWEEN '0001-01-01' AND '9999-12-31'
                    OR date(day, '+0 days') IS NOT day OR typeof(millilitres) <> 'integer'
                    OR millilitres NOT BETWEEN 0 AND {CalorieContext.Core.WaterDiaryTransfer.MaxMillilitres}
                LIMIT 1;
                """;
            if (command.ExecuteScalar() is not null)
                throw new InvalidDataException("The backup contains an unreadable daily water total.");
        }

        command.CommandText = includesDailyTotals
            ? $"SELECT COUNT(*), MAX(day) FROM (SELECT day FROM main.{WaterTable} UNION ALL SELECT day FROM main.{WaterTransferTable} WHERE millilitres > 0);"
            : $"SELECT COUNT(*), MAX(day) FROM main.{WaterTable};";
        using var row = command.ExecuteReader();
        row.Read();
        return (row.GetInt64(0), row.IsDBNull(1) ? null : ReadDayKey(row.GetString(1)));
    }

    private static void ValidateBackupClearedDates(SqliteCommand command, string clearedTable, string recordsTable, string message)
    {
        command.CommandText = $"""
            SELECT 1 FROM main.{clearedTable} AS cleared
            WHERE typeof(cleared.day) <> 'text' OR cleared.day NOT BETWEEN '0001-01-01' AND '9999-12-31'
                OR date(cleared.day, '+0 days') IS NOT cleared.day
                OR EXISTS (SELECT 1 FROM main.{recordsTable} AS record WHERE record.day = cleared.day)
            LIMIT 1;
            """;
        if (command.ExecuteScalar() is not null)
            throw new InvalidDataException(message);
    }

    // A missing ID would be silently regenerated on insert and a Windows replay
    // could import the same food twice. Check links before offering to restore.
    private static void ValidateBackupDiaryLinks(SqliteCommand command)
    {
        // A large diary need not hold a managed set of all its IDs. Sort in
        // SQLite using the same case-insensitive identity as Guid parsing.
        command.CommandText = "SELECT transfer_id FROM main.entries ORDER BY transfer_id COLLATE NOCASE;";
        using var rows = command.ExecuteReader();
        Guid previous = Guid.Empty;
        while (rows.Read())
        {
            var id = ReadDiaryLink(rows, 0);
            if (id == previous)
                throw new InvalidDataException("The backup contains repeated diary transfer IDs. Choose another backup.");
            previous = id;
        }
    }

    private static void ValidateBackupRecords(SqliteCommand command)
    {
        command.CommandText = "PRAGMA foreign_key_check;";
        if (command.ExecuteScalar() is not null)
            throw new InvalidDataException("Some saved meal foods in this backup are missing their meal.");

        command.CommandText = """
            SELECT 1 FROM (
                SELECT day FROM entries
                UNION ALL SELECT day FROM planned_entries
                UNION ALL SELECT day FROM weight_checkins
                UNION ALL SELECT day FROM activity_checkins
            )
            WHERE day IS NULL OR day NOT BETWEEN '0001-01-01' AND '9999-12-31' OR date(day, '+0 days') IS NOT day
            LIMIT 1;
            """;
        if (command.ExecuteScalar() is not null)
            throw new InvalidDataException("The backup contains an unreadable diary, plan, or check-in date.");

        command.CommandText = "SELECT amount, unit FROM weight_checkins;";
        using (var weights = command.ExecuteReader())
            while (weights.Read())
                if (!WeightCheckIn.IsValidAmount(weights.GetDouble(0), ReadWeightUnit(weights.GetString(1))))
                    throw new InvalidDataException("The backup contains an unreadable weight.");

        command.CommandText = """
            SELECT nutrition_details FROM entries WHERE nutrition_details IS NOT NULL
            UNION ALL SELECT nutrition_details FROM planned_entries WHERE nutrition_details IS NOT NULL
            UNION ALL SELECT nutrition_details FROM saved_meal_items WHERE nutrition_details IS NOT NULL
            UNION ALL SELECT nutrition_details FROM saved_products WHERE nutrition_details IS NOT NULL;
            """;
        using var details = command.ExecuteReader();
        while (details.Read())
            ReadDetails(details, 0);
    }

    internal bool HasBackupData()
    {
        using var db = Open();
        using var command = db.CreateCommand();
        return HasBackupData(command);
    }

    private static bool HasBackupData(SqliteCommand command)
    {
        command.CommandText = "SELECT " + string.Join(" OR ", BackupTables.Select(table => $"EXISTS(SELECT 1 FROM main.{table.Name})")) + ";";
        return Equals(command.ExecuteScalar(), 1L);
    }

    internal void RestoreAndroidBackup(PreparedAndroidBackup backup, string cacheDirectory, Action<Stream>? saveRecovery,
        char[]? recoveryPassword = null)
    {
        backup.CheckPreview();
        // Attached databases must leave with this connection, including on a failed restore.
        using var db = Open(pooling: false);
        using var command = db.CreateCommand();
        command.CommandText = "PRAGMA trusted_schema=OFF;";
        command.ExecuteNonQuery();
        command.CommandText = "ATTACH DATABASE $snapshot AS backup;";
        command.Parameters.AddWithValue("$snapshot", backup.DatabasePath);
        command.ExecuteNonQuery();
        command.Parameters.Clear();

        // Reserve the writer while the existing export code reads the committed diary on a separate connection.
        using var transaction = db.BeginTransaction(deferred: false);
        command.Transaction = transaction;
        if (saveRecovery is not null)
        {
            using var archive = AndroidBackupFile.Temporary(cacheDirectory);
            StageVerifiedBackup(archive, cacheDirectory, DateTimeOffset.UtcNow, recoveryPassword);
            archive.Position = 0;
            saveRecovery(archive);
        }
        else if (HasBackupData(command))
        {
            throw new InvalidDataException("Save a recovery copy of the current diary before restoring.");
        }

        ClearScanUndo(command);
        foreach (var (table, _) in BackupTables.Reverse())
        {
            command.CommandText = $"DELETE FROM main.{table};";
            command.ExecuteNonQuery();
        }

        // Keep the original counters for deleted records as well as those still in the archive.
        string sourceIdTables = backup.SchemaVersion switch
        {
            >= ReportSchemaVersion => BackupIdTablesWithReports,
            >= BiometricsSchemaVersion => BackupIdTablesWithBiometrics,
            >= HealthDocumentsSchemaVersion => BackupIdTablesWithHealthDocuments,
            >= MedicationChangesSchemaVersion => BackupIdTablesWithMedicationChanges,
            >= HealthRecordsSchemaVersion => BackupIdTablesWithLabs,
            >= WaterSchemaVersion => BackupIdTablesWithWater,
            _ => BackupIdTables
        };
        command.CommandText = $"""
            DELETE FROM main.sqlite_sequence WHERE name IN ({BackupIdTablesWithReports});
            INSERT INTO main.sqlite_sequence (name, seq)
                SELECT name, MAX(seq) FROM backup.sqlite_sequence
                WHERE name IN ({sourceIdTables})
                    AND typeof(seq) = 'integer' AND seq >= 0
                GROUP BY name;
            """;
        command.ExecuteNonQuery();

        var source = BackupSourceTables(backup.SchemaVersion).ToArray();
        foreach (var (table, columns) in source)
        {
            command.CommandText = $"INSERT INTO main.{table} ({columns}) SELECT {columns} FROM backup.{table};";
            command.ExecuteNonQuery();
        }
        // A review opened before restore must not be able to consume a restored list.
        command.CommandText = "UPDATE main.scan_pending SET token=lower(hex(randomblob(16)));";
        command.ExecuteNonQuery();
        // A trigger can silently ignore an insert. Check the final counts,
        // including tables absent in older versions, while rollback is possible.
        var copied = source.Select(item => item.Name).ToHashSet(StringComparer.Ordinal);
        foreach (var (table, _) in BackupTables)
        {
            string expected = copied.Contains(table) ? $"(SELECT count(*) FROM backup.{table})" : "0";
            command.CommandText = $"SELECT count(*) = {expected} FROM main.{table};";
            if (!Equals(command.ExecuteScalar(), 1L))
                throw new InvalidDataException("Some records were not restored. Your original diary is unchanged.");
        }
        if (backup.SchemaVersion < DiaryTransferSchemaVersion) ValidateBackupDiaryLinks(command);
        ValidateDiaryStructure(command);
        transaction.Commit();
        Interlocked.Increment(ref swapGeneration);
        Volatile.Write(ref lastMealSwap, null);
        Volatile.Write(ref lastSwap, null);
    }
}
