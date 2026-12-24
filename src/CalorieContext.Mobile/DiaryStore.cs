using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using CalorieContext.Core;
using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

internal readonly record struct ProfileSettings(DiaryTargets Targets, HealthAdvisorSettings Advisor,
    PersonalGoals Goals = default, int? WaterGoal = null, MacroSplit? Split = null, WaterUnit Unit = default,
    TargetAdjustmentMode? Adjustment = null)
{
    internal TargetAdjustmentMode Mode => Adjustment ??
        (Goals.UseEstimates ? TargetAdjustmentMode.Ask : TargetAdjustmentMode.Fixed);
}

internal sealed partial class DiaryStore(string databasePath)
{
    private const long WaterSchemaVersion = 7;
    private const long ProductSourceSchemaVersion = 8;
    private const long FoodLibrarySchemaVersion = 9;
    private const long RecipeSchemaVersion = 10;
    private const long JournalSchemaVersion = 11;
    private const long HealthScheduleSchemaVersion = 12;
    private const long CalendarTransferSchemaVersion = 13;
    private const long HealthRecordsSchemaVersion = 14;
    private const long MedicationChangesSchemaVersion = 15;
    private const long HealthDocumentsSchemaVersion = 16;
    private const long DatedFastSchemaVersion = 17;
    private const long WindowsHealthImportSchemaVersion = 18;
    private const long DiaryTransferSchemaVersion = 19;
    private const long WaterTransferSchemaVersion = 20;
    private const long NoteTransferSchemaVersion = 21;
    private const long WeightTransferSchemaVersion = 22;
    private const long ActivityTransferSchemaVersion = 23;
    private const long CustomFoodTransferSchemaVersion = 24;
    private const long SavedMealTransferSchemaVersion = 25;
    private const long MealDraftTransferSchemaVersion = 26;
    private const long BrandedProductSchemaVersion = 27;
    private const long ShoppingListSchemaVersion = 28;
    private const long ShoppingEditsSchemaVersion = 29;
    private const long PantrySchemaVersion = 30;
    private const long PlanTemplateSchemaVersion = 31;
    private const long PantryCookSchemaVersion = 32;
    private const long LeftoverSchemaVersion = 33;
    private const long LeftoverPlanSchemaVersion = 34;
    private const long MealUndoSchemaVersion = 35;
    private const long BiometricsSchemaVersion = 36;
    private const long WorkoutSchemaVersion = 37;
    private const long WorkoutDetailsSchemaVersion = 38;
    private const long ScanListsSchemaVersion = 39;
    private const long PantryBarcodeSchemaVersion = 40;
    private const long PlanComparisonSchemaVersion = 41;
    private const long ReportSchemaVersion = 42;
    private const long SchemaVersion = ReportSchemaVersion;
    private const int RecentFoodLimit = 30;
    private const string DayFormat = "yyyy-MM-dd";
    private const string FoodColumns = "name, grams, food_id, calories, protein, carbs, fat, serving, quantity, nutrition_details";
    private const string EntryColumns = "id, day, meal, " + FoodColumns;
    private const string DraftColumns = EntryColumns + ", leftover_id";
    // The launch path only needs to know whether a diary exists. Defer SQLite
    // initialization to the first actual reader (normally the background day load).
    internal bool DatabaseExists => File.Exists(databasePath);
    private readonly Lazy<string> settingsCache = new(() => new SqliteConnectionStringBuilder
    {
        DataSource = databasePath,
        ForeignKeys = true
    }.ToString());

    internal IReadOnlyList<DiaryEntry> ReadDay(DateOnly day)
    {
        using var db = Open();
        return ReadDay(db, day);
    }

    internal int CopyDayFoods(DateOnly source, DateOnly destination)
    {
        if (source == destination)
            throw new ArgumentException("Choose a date different from the destination.", nameof(source));
        using var db = Open();
        using var tx = db.BeginTransaction();
        using var command = db.CreateCommand();
        command.Transaction = tx;
        command.CommandText = $"""
            INSERT INTO entries (day, meal, {FoodColumns})
            SELECT $destination, meal, {FoodColumns} FROM entries WHERE day = $source ORDER BY id;
            """;
        command.Parameters.AddWithValue("$destination", DayKey(destination));
        command.Parameters.AddWithValue("$source", DayKey(source));
        int added = command.ExecuteNonQuery();
        CommitFoodLog(tx, destination, added);
        return added;
    }

    internal (IReadOnlyList<DiaryEntry> Entries, DiaryTargets Targets) ReadDayWithTargets(DateOnly day)
    {
        using var db = Open();
        using var transaction = db.BeginTransaction(deferred: true);
        return (ReadDay(db, day, transaction), PlanFor(db, transaction, day).Targets);
    }

    internal DiaryWeek ReadWeek(DateOnly end)
    {
        using var db = Open();
        using var transaction = db.BeginTransaction(deferred: true);
        return ReadWeek(db, transaction, end);
    }

    internal (DiaryWeek Week, BodyProfileStatus Body, WeightMilestones? Milestones, WorkoutEnergy? Workouts,
        WorkoutDayInsights? Insights)
        ReadWeekWithBodyProfile(DateOnly end)
    {
        using var db = Open();
        using var transaction = db.BeginTransaction(deferred: true);
        var today = PlanDay();
        var body = new BodyProfileStatus(ReadBodySettings(db, transaction), ReadLatestWeight(db, transaction, today));
        var first = DateOnly.FromDayNumber(Math.Max(0, today.DayNumber - 27));
        var milestones = body.Settings.TargetKg.HasValue
            ? WeightMilestones.Describe(body, ReadWeights(db, transaction, first, today), today) : null;
        var week = ReadWeek(db, transaction, end);
        var (energy, insights) = ReadWeekEnergy(db, transaction, week, today);
        return (week, body, milestones, energy, insights);
    }

    private static (WorkoutEnergy? Energy, WorkoutDayInsights? Insights) ReadWeekEnergy(
        SqliteConnection db, SqliteTransaction transaction, DiaryWeek week, DateOnly today)
    {
        if (week.CheckIns.ActivityDays.Count == 0) return (null, null);
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        var workouts = ReadWorkoutHistory(command, week.Days[0].Date, week.Days[^1].Date);
        return (WorkoutEnergy.Create(workouts.Entries), WorkoutDayInsights.Create(week, workouts.Entries, today));
    }

    internal WeeklyReport ReadWeeklyReport(DateOnly end)
    {
        using var db = Open();
        using var transaction = db.BeginTransaction(deferred: true);
        end = DiaryWeek.ClampEnd(end);
        var first = DiaryWeek.FirstDay(end);
        var entries = ReadDiaryRange(db, transaction,
            first.DayNumber >= DiaryWeek.DaysInWeek ? first.AddDays(-DiaryWeek.DaysInWeek) : first, end);
        var week = BuildWeek(db, transaction, end, entries);
        var history = ReadBiometrics(db, transaction, end, 14);
        var activity = ReadWeekCheckIns(db, transaction, history.First, end).ActivityDays;
        var performance = ReadWorkoutPerformance(db, transaction, end);
        var (energy, insights) = ReadWeekEnergy(db, transaction, week, PlanDay());
        int? previousLogged = first.DayNumber >= 7 ? entries.Where(e => e.Day < first).Select(e => e.Day).Distinct().Count() : null;
        return WeeklyReport.Create(week, entries, ReadDiaryNutrients(db, transaction), ReadBodySettings(db, transaction))
            with
            {
                Health = HealthComparisonRow.Create(end, history, activity),
                Workouts = performance,
                Energy = energy,
                Insights = insights,
                Recap = WeeklyRecap.Create(week, previousLogged, performance.Current)
            };
    }

    private static DiaryWeek ReadWeek(SqliteConnection db, SqliteTransaction transaction, DateOnly end)
    {
        end = DiaryWeek.ClampEnd(end);
        return BuildWeek(db, transaction, end, ReadDiaryRange(db, transaction, DiaryWeek.FirstDay(end), end));
    }

    private static DiaryWeek BuildWeek(SqliteConnection db, SqliteTransaction transaction, DateOnly end,
        IReadOnlyList<DiaryEntry> entries)
    {
        var first = DiaryWeek.FirstDay(end);
        return DiaryWeek.Create(end, entries, default,
            ReadWeekCheckIns(db, transaction, first, end), ReadWeekWater(db, transaction, first, end),
            PlansFor(db, transaction, first, end), ReadWaterUnit(db, transaction));
    }

    private static IReadOnlyList<DiaryEntry> ReadDiaryRange(SqliteConnection db, SqliteTransaction transaction,
        DateOnly first, DateOnly last, EntryDestination destination = EntryDestination.Diary)
    {
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"""
            SELECT {(destination == EntryDestination.Draft ? DraftColumns : EntryColumns)}
            FROM {EntryTable(destination)} WHERE day BETWEEN $first AND $last ORDER BY day, id;
            """;
        BindDateRange(command, first, last);
        return ReadEntries(command, destination);
    }

    internal IReadOnlySet<DateOnly> ReadLoggedDays(DateOnly month) => ReadEntryDays(month, EntryDestination.Diary);

    private IReadOnlySet<DateOnly> ReadEntryDays(DateOnly month, EntryDestination destination)
    {
        var first = new DateOnly(month.Year, month.Month, 1);
        var last = new DateOnly(month.Year, month.Month, DateTime.DaysInMonth(month.Year, month.Month));
        using var db = Open();
        using var command = db.CreateCommand();
        command.CommandText = $"SELECT DISTINCT day FROM {EntryTable(destination)} WHERE day BETWEEN $first AND $last;";
        BindDateRange(command, first, last);
        return ReadDayKeys(command);
    }

    private static void BindDateRange(SqliteCommand command, DateOnly first, DateOnly last)
    {
        command.Parameters.AddWithValue("$first", DayKey(first));
        command.Parameters.AddWithValue("$last", DayKey(last));
    }

    private static IReadOnlySet<DateOnly> ReadDayKeys(SqliteCommand command)
    {
        using var reader = command.ExecuteReader();
        var days = new HashSet<DateOnly>();
        while (reader.Read())
            days.Add(ReadDayKey(reader.GetString(0)));
        return days;
    }

    private static IReadOnlyList<DiaryEntry> ReadDay(SqliteConnection db, DateOnly day, SqliteTransaction? transaction = null,
        EntryDestination destination = EntryDestination.Diary)
    {
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"""
            SELECT {(destination == EntryDestination.Draft ? DraftColumns : EntryColumns)}
            FROM {EntryTable(destination)} WHERE day = $day ORDER BY id;
            """;
        command.Parameters.AddWithValue("$day", DayKey(day));
        return ReadEntries(command, destination);
    }

    internal IReadOnlyList<DiaryEntry> ReadRecentFoods()
    {
        using var db = Open();
        using var command = db.CreateCommand();
        // Walk entries_day backwards (rowid breaks ties). Stop as soon as the visible
        // list is complete instead of ranking and sorting the entire diary on startup.
        command.CommandText = $"""
            SELECT {EntryColumns},
                CASE WHEN json_valid(nutrition_details) THEN json_extract(nutrition_details, '$.ProductSource.FdcId') END
            FROM entries
            ORDER BY day DESC, id DESC;
            """;
        using var reader = command.ExecuteReader();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var recent = new List<DiaryEntry>(RecentFoodLimit);
        while (recent.Count < RecentFoodLimit && reader.Read())
        {
            string source = reader.IsDBNull(13) ? "" : reader.GetString(13);
            string key = reader.IsDBNull(5) ? $"name/{source}/{reader.GetString(3).Trim(' ')}"
                : $"food/{source}/{reader.GetInt32(5)}";
            if (seen.Add(key)) recent.Add(ReadEntry(reader));
        }
        return recent;
    }

    private static IReadOnlyList<DiaryEntry> ReadEntries(SqliteCommand command, EntryDestination destination = EntryDestination.Diary)
    {
        using var reader = command.ExecuteReader();
        var entries = new List<DiaryEntry>();
        while (reader.Read())
        {
            var entry = ReadEntry(reader);
            entries.Add(destination == EntryDestination.Draft && !reader.IsDBNull(13)
                ? entry with { LeftoverId = reader.GetString(13) } : entry);
        }
        return entries;
    }

    private static DiaryEntry ReadEntry(SqliteDataReader reader) =>
        new(reader.GetInt64(0), ReadDayKey(reader.GetString(1)), reader.GetString(2), reader.GetString(3),
            Amount(reader, 4), reader.IsDBNull(5) ? null : reader.GetInt32(5), ReadNutrition(reader, 6, 12))
        {
            Serving = reader.IsDBNull(10) ? null : reader.GetString(10),
            Quantity = Amount(reader, 11)
        };

    internal void Save(DiaryEntry entry, EntryDestination destination = EntryDestination.Diary)
    {
        if (entry.HasLeftover)
            throw new InvalidOperationException("Edit this portion through Leftovers in the meal planner.");
        using var db = Open();
        if (destination != EntryDestination.Diary || entry.Id != 0 || entry.Day != PlanDay())
        {
            Save(db, null, entry, destination);
            return;
        }
        using var tx = db.BeginTransaction();
        Save(db, tx, entry, destination);
        CommitFoodLog(tx, entry.Day, 1);
    }

    private static void Save(SqliteConnection db, SqliteTransaction? transaction, DiaryEntry entry, EntryDestination destination)
    {
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = entry.Id == 0 ? InsertEntry(destination) : UpdateEntry(destination);
        WriteEntry(command, entry);
    }

    internal DiaryTargets ReadTargets()
    {
        using var db = Open();
        return DiaryTargets.Read(db);
    }

    internal void SaveTargetEdits(DiaryTargets original, DiaryTargets edited)
    {
        if (edited == original)
            return;

        using var db = Open();
        using var transaction = db.BeginTransaction();
        var before = CurrentPlan(db, transaction);
        edited.Save(transaction, beforeEdit: original);
        RecordPlan(db, transaction, before, TargetChange.Manual, absolute: true);
        transaction.Commit();
    }

    internal HealthAdvisorSettings ReadHealthAdvisorSettings()
    {
        using var db = Open();
        using var transaction = db.BeginTransaction(deferred: true);
        return ReadHealthAdvisorSettings(db, transaction);
    }

    internal ProfileSettings ReadProfileSettings()
    {
        using var db = Open();
        using var transaction = db.BeginTransaction(deferred: true);
        return ReadProfileSettings(db, transaction);
    }

    internal (ProfileSettings Settings, BodyProfileStatus Body) ReadProfile()
    {
        using var db = Open();
        using var transaction = db.BeginTransaction(deferred: true);
        return (ReadProfileSettings(db, transaction), ReadBodyProfile(db, transaction));
    }

    private static ProfileSettings ReadProfileSettings(SqliteConnection db, SqliteTransaction transaction)
    {
        return new ProfileSettings(DiaryTargets.Read(db, transaction), ReadHealthAdvisorSettings(db, transaction),
            ReadPersonalGoals(db, transaction), ReadWaterGoal(db, transaction), ReadSplit(db, transaction), ReadWaterUnit(db, transaction),
            ReadAdjustment(db, transaction));
    }

    internal TargetProposal? SaveProfileSettings(ProfileSettings original, ProfileSettings edited, BodyProfileEdit? body = null,
        BodyProfileStatus? estimateBasis = null, TargetChange? explicitChange = null, DateOnly? weightStart = null)
    {
        if (edited == original && body is not { Changed: true })
            return null;

        using var db = Open();
        using var transaction = db.BeginTransaction();
        if (weightStart is DateOnly start && (start.DayNumber != PlanDay().DayNumber + 1 ||
            explicitChange != TargetChange.ReviewedWeight || original.Goals.Method != TargetMethod.Recommended ||
            estimateBasis is null))
            throw new InvalidOperationException("The review date changed. Reopen Daily targets to review your estimate.");
        if (estimateBasis is not null && (ReadBodyProfile(db, transaction) != estimateBasis ||
            ReadProfileSettings(db, transaction) != original))
            throw new InvalidOperationException("Your profile or check-ins changed. Reopen setup to review the estimate.");
        var before = CurrentPlan(db, transaction);
        if (edited.Split != original.Split || edited.Targets != original.Targets)
        {
            if (before.Split != original.Split || ((edited.Split ?? original.Split) != null && before.Targets != original.Targets))
                throw new InvalidOperationException("Targets changed. Reopen Profile to review them.");
            if (edited.Split is MacroSplit ratio && ratio.Calculate(edited.Targets.Calories) != edited.Targets)
                throw new InvalidOperationException("Review the percentages and daily calories.");
            if (edited.Split != original.Split)
                WriteNumberSetting(db, transaction, SplitKey, edited.Split?.Code);
        }
        if (original.Unit != edited.Unit)
        {
            if (!Enum.IsDefined(edited.Unit)) throw new ArgumentOutOfRangeException(nameof(edited));
            if (ReadWaterUnit(db, transaction) != original.Unit)
                throw new InvalidOperationException("The water unit changed. Reopen setup to review it.");
            WriteNumberSetting(db, transaction, WaterUnitKey, (int)edited.Unit);
        }
        if (original.Adjustment != edited.Adjustment)
        {
            if (edited.Adjustment is { } mode && !Enum.IsDefined(mode))
                throw new ArgumentOutOfRangeException(nameof(edited));
            if (ReadAdjustment(db, transaction) != original.Adjustment)
                throw new InvalidOperationException("Your target update preference changed. Reopen Profile to review it.");
            WriteNumberSetting(db, transaction, AdjustmentKey, (int?)edited.Adjustment);
        }
        WriteGoalEdits(db, transaction, original, edited);
        if (edited.Targets != original.Targets)
            edited.Targets.Save(transaction, beforeEdit: original.Targets);
        if (body is { Changed: true })
            WriteBodyProfile(db, transaction, body);
        SaveAdvisorEdits(db, transaction, original.Advisor, edited.Advisor);
        TargetProposal? review = null;
        bool inputsChanged = TargetAdjustments.InputsChanged(original.Goals, edited.Goals, body);
        if (inputsChanged && explicitChange is null && original.Targets == edited.Targets &&
            original.Split == edited.Split && original.Goals.Method == edited.Goals.Method)
            review = AdjustPlan(db, transaction, before, fromWeight: false);
        else
            RecordPlan(db, transaction, before, explicitChange ?? (inputsChanged ? TargetChange.Profile : TargetChange.Manual),
                startTomorrow: weightStart.HasValue);
        transaction.Commit();
        return review;
    }

    internal void SaveHealthAdvisorEdits(HealthAdvisorSettings original, HealthAdvisorSettings edited)
    {
        if (edited == original)
            return;
        using var db = Open();
        using var transaction = db.BeginTransaction();
        SaveAdvisorEdits(db, transaction, original, edited);
        transaction.Commit();
    }

    private static void SaveAdvisorEdits(SqliteConnection db, SqliteTransaction transaction, HealthAdvisorSettings original,
        HealthAdvisorSettings edited)
    {
        if (edited == original)
            return;
        var current = ReadHealthAdvisorSettings(db, transaction);
        var advisor = new HealthAdvisorSettings(
            MergeCheck(current.Sodium, original.Sodium, edited.Sodium),
            MergeCheck(current.SaturatedFat, original.SaturatedFat, edited.SaturatedFat),
            MergeCheck(current.MealCarbs, original.MealCarbs, edited.MealCarbs),
            new KidneyCarePlan(
                Edit(current.Kidney.Enabled, original.Kidney.Enabled, edited.Kidney.Enabled),
                Edit(current.Kidney.PotassiumMaximum, original.Kidney.PotassiumMaximum, edited.Kidney.PotassiumMaximum),
                Edit(current.Kidney.PhosphorusMaximum, original.Kidney.PhosphorusMaximum, edited.Kidney.PhosphorusMaximum),
                Edit(current.Kidney.ProteinMaximum, original.Kidney.ProteinMaximum, edited.Kidney.ProteinMaximum)),
            new LabelCheckSettings(
                Edit(current.Labels.Allergens, original.Labels.Allergens, edited.Labels.Allergens),
                Edit(current.Labels.Gluten, original.Labels.Gluten, edited.Labels.Gluten)),
            Edit(current.Care, original.Care, edited.Care));
        SaveHealthAdvisorSettings(db, advisor, transaction);

        static NutrientCheckSettings MergeCheck(NutrientCheckSettings current, NutrientCheckSettings original,
            NutrientCheckSettings edited) => new(Edit(current.Enabled, original.Enabled, edited.Enabled),
                Edit(current.Target, original.Target, edited.Target));

        static T Edit<T>(T current, T original, T edited) =>
            EqualityComparer<T>.Default.Equals(original, edited) ? current : edited;
    }

    private static HealthAdvisorSettings ReadHealthAdvisorSettings(SqliteConnection db, SqliteTransaction? transaction = null)
    {
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            SELECT MAX(CASE WHEN key = 'health_advisor_enabled' THEN value END),
                   MAX(CASE WHEN key = 'health_sodium_target_mg' THEN value END),
                   MAX(CASE WHEN key = 'health_saturated_fat_enabled' THEN value END),
                   MAX(CASE WHEN key = 'health_saturated_fat_target_g' THEN value END),
                   MAX(CASE WHEN key = 'health_meal_carbs_enabled' THEN value END),
                   MAX(CASE WHEN key = 'health_meal_carb_target_g' THEN value END),
                   MAX(CASE WHEN key = 'health_kidney_care_enabled' THEN value END),
                   MAX(CASE WHEN key = 'health_potassium_maximum_mg' THEN value END),
                   MAX(CASE WHEN key = 'health_phosphorus_maximum_mg' THEN value END),
                   MAX(CASE WHEN key = 'health_kidney_protein_maximum_g' THEN value END),
                   MAX(CASE WHEN key = 'health_label_allergens' THEN value END),
                   MAX(CASE WHEN key = 'health_label_gluten_enabled' THEN value END)
            FROM settings
            WHERE key IN ('health_advisor_enabled', 'health_sodium_target_mg',
                          'health_saturated_fat_enabled', 'health_saturated_fat_target_g',
                          'health_meal_carbs_enabled', 'health_meal_carb_target_g',
                          'health_kidney_care_enabled', 'health_potassium_maximum_mg',
                          'health_phosphorus_maximum_mg', 'health_kidney_protein_maximum_g',
                          'health_label_allergens', 'health_label_gluten_enabled')
                AND typeof(value) IN ('integer', 'real');
            """;
        using var row = command.ExecuteReader();
        row.Read();
        double? mask = Amount(row, 10);
        var allergens = mask is double flags && flags >= 0 && flags <= (int)LabelCheckSettings.AvailableAllergens
            && Math.Truncate(flags) == flags ? (FoodAllergens)(int)flags : FoodAllergens.None;
        var settings = new HealthAdvisorSettings(ReadCheck(0, 1), ReadCheck(2, 3), ReadCheck(4, 5),
            new KidneyCarePlan(Amount(row, 6) == 1, ReadTarget(7), ReadTarget(8), ReadTarget(9)),
            new LabelCheckSettings(allergens, Amount(row, 11) == 1));
        row.Close();
        return settings with { Care = ReadAdvisorCare(db, transaction) };

        NutrientCheckSettings ReadCheck(int enabledColumn, int targetColumn) =>
            new(Amount(row, enabledColumn) == 1, ReadTarget(targetColumn));
        double? ReadTarget(int column) => EnergyBalance.Known(Amount(row, column)) is double value && value > 0 ? value : null;
    }

    internal void SaveHealthAdvisorSettings(HealthAdvisorSettings settings)
    {
        using var db = Open();
        using var transaction = db.BeginTransaction();
        SaveHealthAdvisorSettings(db, settings, transaction);
        transaction.Commit();
    }

    private static void SaveHealthAdvisorSettings(SqliteConnection db, HealthAdvisorSettings settings,
        SqliteTransaction transaction)
    {
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO settings (key, value)
            VALUES ('health_advisor_enabled', $sodiumEnabled), ('health_sodium_target_mg', $sodiumTarget),
                   ('health_saturated_fat_enabled', $saturatedFatEnabled), ('health_saturated_fat_target_g', $saturatedFatTarget),
                   ('health_meal_carbs_enabled', $mealCarbsEnabled), ('health_meal_carb_target_g', $mealCarbTarget),
                   ('health_kidney_care_enabled', $kidneyEnabled), ('health_potassium_maximum_mg', $potassium),
                   ('health_phosphorus_maximum_mg', $phosphorus), ('health_kidney_protein_maximum_g', $protein),
                   ('health_label_allergens', $allergens), ('health_label_gluten_enabled', $glutenEnabled)
            ON CONFLICT (key) DO UPDATE SET value = excluded.value;
            """;
        command.Parameters.AddWithValue("$sodiumEnabled", settings.Sodium.Enabled ? 1 : 0);
        command.Parameters.AddWithValue("$sodiumTarget", settings.Sodium.Target.GetValueOrDefault());
        command.Parameters.AddWithValue("$saturatedFatEnabled", settings.SaturatedFat.Enabled ? 1 : 0);
        command.Parameters.AddWithValue("$saturatedFatTarget", settings.SaturatedFat.Target.GetValueOrDefault());
        command.Parameters.AddWithValue("$mealCarbsEnabled", settings.MealCarbs.Enabled ? 1 : 0);
        command.Parameters.AddWithValue("$mealCarbTarget", settings.MealCarbs.Target.GetValueOrDefault());
        command.Parameters.AddWithValue("$kidneyEnabled", settings.Kidney.Enabled ? 1 : 0);
        command.Parameters.AddWithValue("$potassium", settings.Kidney.PotassiumMaximum.GetValueOrDefault());
        command.Parameters.AddWithValue("$phosphorus", settings.Kidney.PhosphorusMaximum.GetValueOrDefault());
        command.Parameters.AddWithValue("$protein", settings.Kidney.ProteinMaximum.GetValueOrDefault());
        command.Parameters.AddWithValue("$allergens", (int)(settings.Labels.Allergens & LabelCheckSettings.AvailableAllergens));
        command.Parameters.AddWithValue("$glutenEnabled", settings.Labels.Gluten ? 1 : 0);
        command.ExecuteNonQuery();
        SaveAdvisorCare(db, transaction, settings.Care);
    }

    internal ImportPreview PreviewImport(WindowsBackup backup, string? sharedFileFingerprint = null)
    {
        using var db = Open();
        using var transaction = db.BeginTransaction(deferred: sharedFileFingerprint is null);
        var imported = ReadImportHistory(db, transaction);
        var plan = PlanWindowsDiaryImport(db, transaction, backup.Entries, imported);
        var customFoodPlan = PlanCustomFoods(transaction, backup.CustomFoods);
        var savedMealPlan = PlanSavedMeals(transaction, backup.SavedMeals);
        var mealDraftPlan = MealDraftSyncStorage.Plan(transaction, backup.MealDrafts, ReadDraftTransfers);
        var preview = new ImportPreview(plan.Count(item => item.Status == WindowsDiaryStatus.Add),
            plan.Count(item => item.Status == WindowsDiaryStatus.AlreadyPresent), DiaryTargets.Read(db, transaction))
        {
            DiaryChanges = plan.Select(item => item.Change).OfType<WindowsDiaryChange>().ToArray(),
            WaterChanges = PlanWaterImport(db, transaction, backup.Water),
            NoteChanges = PlanNoteImport(db, transaction, backup.Notes),
            WeightChanges = PlanWeightImport(db, transaction, backup.Weights),
            ActivityChanges = ActivityDiaryStorage.Plan(transaction, ActivityTable, backup.Activities),
            TargetChanges = DiaryTargetStorage.Plan(transaction, backup.TransferTargets),
            CustomFoodChanges = customFoodPlan.Changes,
            SavedMealChanges = savedMealPlan.Changes,
            MealDraftChanges = mealDraftPlan.Changes,
            CalendarChanges = TargetCalendarStorage.Compare(transaction, backup.Calendar),
            EntriesToLink = plan.Count(item => item.Status == WindowsDiaryStatus.Link),
            Labs = Count(backup.Labs),
            MedicationNotes = Count(backup.MedicationNotes),
            Documents = Count(backup.Documents)
        };
        if (sharedFileFingerprint is not null && preview.CalendarChanges.Length == 0 && preview.WaterChanges.Count == 0 && preview.NoteChanges.Count == 0 &&
            preview.WeightChanges.Count == 0 && preview.ActivityChanges.Count == 0 && preview.TargetChanges.Count == 0 &&
            customFoodPlan.Changes.Length == 0 && savedMealPlan.Changes.Length == 0 && mealDraftPlan.Changes.Length == 0 &&
            plan.All(item => item.Status == WindowsDiaryStatus.AlreadyPresent))
        {
            CustomFoodSyncStorage.RememberMatches(transaction, customFoodPlan);
            SavedMealSyncStorage.RememberMatches(transaction, savedMealPlan);
            MealDraftSyncStorage.RememberMatches(transaction, mealDraftPlan);
            using var remember = CreateImportHistoryWriter(db, transaction);
            remember.Parameters["$fingerprint"].Value = SharedFileHistoryKey(sharedFileFingerprint);
            remember.ExecuteNonQuery();
            transaction.Commit();
        }
        return preview;

        ImportCounts Count<T>(IReadOnlyList<BackupRecord<T>> records)
        {
            int existing = records.Count(record => imported.Contains(record.Fingerprint));
            return new(records.Count - existing, existing);
        }
    }

    private static HashSet<string> ReadImportHistory(SqliteConnection db, SqliteTransaction transaction)
    {
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT fingerprint FROM windows_imports;";
        var imported = new HashSet<string>(StringComparer.Ordinal);
        using var rows = command.ExecuteReader();
        while (rows.Read()) imported.Add(rows.GetString(0));
        return imported;
    }

    private const string SharedFileHistoryPrefix = "shared-diary:";

    private static string SharedFileHistoryKey(string fingerprint) => SharedFileHistoryPrefix + fingerprint;

    internal IReadOnlySet<string> ReadReviewedSharedFiles(CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        using var db = Open();
        using var command = db.CreateCommand();
        command.CommandText = "SELECT fingerprint FROM windows_imports WHERE fingerprint GLOB $pattern;";
        command.Parameters.AddWithValue("$pattern", SharedFileHistoryPrefix + "*");
        var reviewed = new HashSet<string>(StringComparer.Ordinal);
        using var rows = command.ExecuteReader();
        while (rows.Read())
        {
            token.ThrowIfCancellationRequested();
            reviewed.Add(rows.GetString(0)[SharedFileHistoryPrefix.Length..]);
        }
        return reviewed;
    }

    internal bool HasReviewedSharedFile(string fingerprint)
    {
        using var db = Open();
        using var command = db.CreateCommand();
        command.CommandText = "SELECT 1 FROM windows_imports WHERE fingerprint=$fingerprint;";
        command.Parameters.AddWithValue("$fingerprint", SharedFileHistoryKey(fingerprint));
        return command.ExecuteScalar() is not null;
    }

    private static SqliteCommand CreateImportHistoryWriter(SqliteConnection db, SqliteTransaction transaction)
    {
        var remember = db.CreateCommand();
        remember.Transaction = transaction;
        remember.CommandText = """
            INSERT INTO windows_imports (fingerprint) VALUES ($fingerprint)
            ON CONFLICT (fingerprint) DO NOTHING;
            """;
        remember.Parameters.Add("$fingerprint", SqliteType.Text);
        return remember;
    }

    internal ImportResult Import(WindowsBackup backup, bool useTargets, WindowsImportSections sections = WindowsImportSections.Diary,
        IReadOnlyDictionary<Guid, WindowsDiaryChoice>? choices = null, string? sharedFileFingerprint = null,
        IReadOnlyDictionary<DateOnly, WaterDiaryChoice>? waterChoices = null,
        IReadOnlyDictionary<DateOnly, DiaryNoteChoice>? noteChoices = null,
        IReadOnlyDictionary<DateOnly, WeightDiaryChoice>? weightChoices = null,
        IReadOnlyDictionary<Guid, ActivityDiaryChoice>? activityChoices = null,
        IReadOnlyDictionary<DiaryTargetKind, TargetDiaryChoice>? targetChoices = null,
        IReadOnlyDictionary<Guid, CustomFoodChoice>? customFoodChoices = null,
        IReadOnlyDictionary<Guid, SavedMealChoice>? savedMealChoices = null,
        IReadOnlyDictionary<DateOnly, MealDraftChoice>? mealDraftChoices = null,
        IReadOnlyList<CalendarChoice>? calendarChoices = null)
    {
        using var db = Open();
        using var transaction = db.BeginTransaction();
        using var remember = CreateImportHistoryWriter(db, transaction);
        var fingerprint = remember.Parameters["$fingerprint"];
        var waterPlan = PlanWaterImport(db, transaction, backup.Water);
        bool importWater = sections.HasFlag(WindowsImportSections.Water);
        var notePlan = PlanNoteImport(db, transaction, backup.Notes);
        bool importNotes = sections.HasFlag(WindowsImportSections.Notes);
        var weightPlan = PlanWeightImport(db, transaction, backup.Weights);
        bool importWeights = sections.HasFlag(WindowsImportSections.Weights);
        var activityPlan = ActivityDiaryStorage.Plan(transaction, ActivityTable, backup.Activities);
        bool importActivities = sections.HasFlag(WindowsImportSections.Activities);
        var targetPlan = DiaryTargetStorage.Plan(transaction, backup.TransferTargets);
        bool importDailyTargets = sections.HasFlag(WindowsImportSections.DailyTargets);
        var customFoodPlan = PlanCustomFoods(transaction, backup.CustomFoods);
        bool importCustomFoods = sections.HasFlag(WindowsImportSections.CustomFoods) && backup.CustomFoods.Count > 0;
        var savedMealPlan = PlanSavedMeals(transaction, backup.SavedMeals);
        bool importSavedMeals = sections.HasFlag(WindowsImportSections.SavedMeals) && backup.SavedMeals.Count > 0;
        var mealDraftPlan = MealDraftSyncStorage.Plan(transaction, backup.MealDrafts, ReadDraftTransfers);
        var calendar = TargetCalendarStorage.Compare(transaction, backup.Calendar);
        bool importCalendar = sections.HasFlag(WindowsImportSections.Calendar);
        bool importMealDrafts = sections.HasFlag(WindowsImportSections.MealDrafts) && backup.MealDrafts.Count > 0;
        if (importCalendar && !TargetCalendarStorage.Matches(calendar, calendarChoices) ||
            importWater && !WaterDiaryTransfer.ChoicesMatch(waterPlan, waterChoices) ||
            importNotes && !DiaryNoteTransfer.ChoicesMatch(notePlan, noteChoices) ||
            importWeights && !WeightDiaryTransfer.ChoicesMatch(weightPlan, weightChoices) ||
            importActivities && !ActivityDiaryTransfer.ChoicesMatch(activityPlan, activityChoices) ||
            importDailyTargets && !DiaryTargetTransfer.ChoicesMatch(targetPlan, targetChoices) ||
            importCustomFoods && !customFoodPlan.ChoicesMatch(customFoodChoices) ||
            importSavedMeals && !savedMealPlan.ChoicesMatch(savedMealChoices) ||
            importMealDrafts && !mealDraftPlan.ChoicesMatch(mealDraftChoices))
            throw new DiaryReviewRequiredException();
        using var insert = db.CreateCommand();
        insert.Transaction = transaction;
        insert.CommandText = InsertEntry(EntryDestination.Diary, fromWindows: true);

        int added = 0;
        int alreadyPresent = 0;
        int linked = 0;
        int updated = 0;
        int kept = 0;
        DateOnly? latestDay = null;
        DateOnly? latestUpdated = null;
        bool importDiary = sections.HasFlag(WindowsImportSections.Diary);
        var plan = backup.Entries.Count > 0 && (importDiary || sharedFileFingerprint is not null)
            ? PlanWindowsDiaryImport(db, transaction, backup.Entries, ReadImportHistory(db, transaction)) : [];
        if (importDiary)
        {
            var changes = plan.Select(item => item.Change).OfType<WindowsDiaryChange>().ToDictionary(change => change.TransferId);
            if (changes.Count != (choices?.Count ?? 0) || choices is not null &&
                choices.Any(pair => !changes.TryGetValue(pair.Key, out var change) || change != pair.Value.Change))
                throw new DiaryReviewRequiredException();

            using var update = db.CreateCommand();
            update.Transaction = transaction;
            update.CommandText = UpdateEntry(EntryDestination.Diary, changeDay: true);
            using var link = db.CreateCommand();
            link.Transaction = transaction;
            link.CommandText = "UPDATE entries SET transfer_id = $transfer WHERE id = $row;";
            var transfer = link.Parameters.Add("$transfer", SqliteType.Text);
            var rowId = link.Parameters.Add("$row", SqliteType.Integer);
            foreach (var item in plan)
            {
                var source = item.Source;
                bool firstSeen = Remember(DiaryHistoryKey(source));
                if (source.TransferId.HasValue)
                    Remember(source.Fingerprint);
                if (item.LinkRow is long existing)
                {
                    transfer.Value = source.TransferId!.Value.ToString("N");
                    rowId.Value = existing;
                    link.ExecuteNonQuery();
                    linked++;
                }
                if (item.VersionKey is string version)
                    Remember(version);
                switch (item.Status)
                {
                    case WindowsDiaryStatus.Add when firstSeen:
                        WriteEntry(insert, source.Entry, source.Origin, source.TransferId);
                        added++;
                        latestDay = source.Entry.Day;
                        break;
                    case WindowsDiaryStatus.Add:
                    case WindowsDiaryStatus.AlreadyPresent:
                        alreadyPresent++;
                        break;
                    case WindowsDiaryStatus.Link:
                        break;
                    case WindowsDiaryStatus.Review:
                        var change = item.Change!;
                        if (choices![change.TransferId].UseWindows)
                        {
                            WriteEntry(update, MergeWindowsDiaryChange(change));
                            updated++;
                            latestUpdated = change.Windows.Day;
                        }
                        else kept++;
                        break;
                }
            }
        }

        int waterUpdated = 0;
        int waterKept = 0;
        DateOnly? latestWaterDay = null;
        if (importWater)
        {
            foreach (var change in waterPlan)
            {
                if (waterChoices![change.Day].UseIncoming)
                {
                    ReplaceWaterTotal(db, transaction, change);
                    waterUpdated++;
                    latestWaterDay = change.Day;
                }
                else waterKept++;
            }
        }
        int notesUpdated = 0;
        int notesKept = 0;
        DateOnly? latestNoteDay = null;
        if (importNotes)
        {
            foreach (var note in notePlan)
            {
                if (noteChoices![note.Day].UseIncoming)
                {
                    WriteDiaryNote(db, transaction, note.Day, note.IncomingText, recordClear: true);
                    notesUpdated++;
                    latestNoteDay = note.Day;
                }
                else notesKept++;
            }
        }
        int weightsUpdated = 0;
        int weightsKept = 0;
        DateOnly? latestWeightDay = null;
        if (importWeights)
        {
            foreach (var weight in weightPlan)
            {
                if (weightChoices![weight.Day].UseIncoming)
                {
                    if (weight.Incoming.Value is DiaryWeight entry)
                        WriteWeightWithGoalBaseline(db, transaction, new(weight.Day, entry.Amount, ReadWeightUnit(entry.Unit)));
                    else
                        ClearWeight(db, transaction, weight.Day, recordClear: true);
                    weightsUpdated++;
                    latestWeightDay = weight.Day;
                }
                else weightsKept++;
            }
        }
        var activities = importActivities && activityChoices is not null
            ? ActivityDiaryStorage.Apply(transaction, ActivityTable, activityPlan, activityChoices) : default;
        var previousPlan = CurrentPlan(db, transaction);
        var targets = importDailyTargets && targetChoices is not null
            ? DiaryTargetStorage.Apply(transaction, targetPlan, targetChoices) : default;
        var customFoods = importCustomFoods && customFoodChoices is not null
            ? CustomFoodSyncStorage.Apply(transaction, customFoodPlan, customFoodChoices,
                change => WriteTransferredCustomFood(transaction, change)) : default;
        if (!importCustomFoods && customFoodPlan.Changes.Length == 0)
            CustomFoodSyncStorage.RememberMatches(transaction, customFoodPlan);
        var savedMeals = importSavedMeals && savedMealChoices is not null
            ? SavedMealSyncStorage.Apply(transaction, savedMealPlan, savedMealChoices,
                change => WriteTransferredSavedMeal(transaction, change)) : default;
        if (!importSavedMeals && savedMealPlan.Changes.Length == 0)
            SavedMealSyncStorage.RememberMatches(transaction, savedMealPlan);
        var mealDrafts = importMealDrafts && mealDraftChoices is not null
            ? MealDraftSyncStorage.Apply(transaction, mealDraftPlan, mealDraftChoices, WriteTransferredDraft) : default;
        if (mealDraftChoices is null)
            MealDraftSyncStorage.RememberMatches(transaction, mealDraftPlan);
        var calendarResult = importCalendar && calendarChoices != null ? TargetCalendarStorage.Apply(transaction, calendarChoices) : default;
        if (sharedFileFingerprint is not null && (importCalendar || calendar.Length == 0) && (importDiary || plan.All(item => item.Status == WindowsDiaryStatus.AlreadyPresent)) &&
            (importWater || waterPlan.Length == 0) && (importNotes || notePlan.Length == 0) && (importWeights || weightPlan.Length == 0) &&
            (importActivities || activityPlan.Length == 0) && (importDailyTargets || targetPlan.Length == 0) &&
            (importCustomFoods || customFoodPlan.Changes.Length == 0) && (importSavedMeals || savedMealPlan.Changes.Length == 0) &&
            (importMealDrafts || mealDraftPlan.Changes.Length == 0))
            Remember(SharedFileHistoryKey(sharedFileFingerprint));

        var labs = ImportRecords(WindowsImportSections.Labs, backup.Labs, lab =>
        {
            insert.CommandText = InsertLabResult;
            insert.Parameters.Clear();
            BindLabResult(insert, lab);
            insert.ExecuteScalar();
        });
        var notes = ImportRecords(WindowsImportSections.MedicationNotes, backup.MedicationNotes, note =>
        {
            insert.CommandText = InsertMedicationChange;
            insert.Parameters.Clear();
            BindMedicationChange(insert, note);
            insert.ExecuteScalar();
        });
        ImportCounts documents;
        SqliteConnection? documentSource = null;
        try
        {
            documents = ImportRecords(WindowsImportSections.Documents, backup.Documents, document =>
            {
                documentSource ??= backup.OpenDocumentSource();
                using var contents = new SqliteBlob(documentSource, WindowsBackupReader.DocumentsTable, "contents",
                    document.Id, readOnly: true);
                InsertHealthDocument(insert, document, contents);
            });
        }
        finally { documentSource?.Dispose(); }

        bool appliedTargets = useTargets && backup.TransferTargets is null && backup.Targets.WouldChange(DiaryTargets.Read(db, transaction));
        if (appliedTargets)
            backup.Targets.Save(transaction);
        RecordPlan(db, transaction, previousPlan, TargetChange.Imported, absolute: true);
        transaction.Commit();
        return new ImportResult(added, alreadyPresent, appliedTargets, latestDay)
        {
            LinkedEntries = linked,
            UpdatedEntries = updated,
            KeptAndroid = kept,
            LatestUpdatedDay = latestUpdated,
            WaterUpdated = waterUpdated,
            WaterKept = waterKept,
            LatestWaterDay = latestWaterDay,
            NotesUpdated = notesUpdated,
            NotesKept = notesKept,
            LatestNoteDay = latestNoteDay,
            WeightsUpdated = weightsUpdated,
            WeightsKept = weightsKept,
            LatestWeightDay = latestWeightDay,
            ActivitiesUpdated = activities.Updated,
            ActivitiesKept = activities.Kept,
            LatestActivityDay = activities.LatestDay,
            TargetsUpdated = targets.Updated,
            TargetsKept = targets.Kept,
            CustomFoods = customFoods,
            SavedMeals = savedMeals,
            Calendar = calendarResult,
            MealDrafts = mealDrafts,
            Labs = labs,
            MedicationNotes = notes,
            Documents = documents
        };

        bool Remember(string key)
        {
            fingerprint.Value = key;
            return remember.ExecuteNonQuery() != 0;
        }

        ImportCounts ImportRecords<T>(WindowsImportSections section, IReadOnlyList<BackupRecord<T>> records, Action<T> write)
        {
            if (!sections.HasFlag(section))
                return default;
            int inserted = 0;
            foreach (var item in records)
            {
                if (!Remember(item.Fingerprint))
                    continue;
                write(item.Record);
                inserted++;
            }
            return new(inserted, records.Count - inserted);
        }
    }

    private static void WriteEntry(SqliteCommand command, DiaryEntry entry, string? windowsOrigin = null, Guid? transferId = null)
    {
        command.Parameters.Clear();
        if (entry.Id != 0)
            command.Parameters.AddWithValue("$id", entry.Id);
        BindDatedFood(command, entry);
        if (windowsOrigin is not null || transferId.HasValue)
        {
            command.Parameters.AddWithValue("$origin", (object?)windowsOrigin ?? DBNull.Value);
            command.Parameters.AddWithValue("$transfer", (object?)transferId?.ToString("N") ?? DBNull.Value);
        }
        command.ExecuteNonQuery();
    }

    private static void BindDatedFood(SqliteCommand command, DiaryEntry entry)
    {
        command.Parameters.AddWithValue("$day", DayKey(entry.Day));
        command.Parameters.AddWithValue("$meal", entry.Meal);
        BindFood(command, entry);
    }

    private static void BindFood(SqliteCommand command, DiaryEntry entry)
    {
        command.Parameters.AddWithValue("$name", entry.Name);
        command.Parameters.AddWithValue("$grams", (object?)entry.Grams ?? DBNull.Value);
        command.Parameters.AddWithValue("$food", (object?)entry.FoodId ?? DBNull.Value);
        command.Parameters.AddWithValue("$serving", (object?)entry.Serving ?? DBNull.Value);
        command.Parameters.AddWithValue("$quantity", (object?)entry.Quantity ?? DBNull.Value);
        BindNutrition(command, entry.Nutrition);
    }

    private static void BindNutrition(SqliteCommand command, Nutrition nutrition)
    {
        command.Parameters.AddWithValue("$calories", (object?)nutrition.Calories ?? DBNull.Value);
        command.Parameters.AddWithValue("$protein", (object?)nutrition.Protein ?? DBNull.Value);
        command.Parameters.AddWithValue("$carbs", (object?)nutrition.Carbs ?? DBNull.Value);
        command.Parameters.AddWithValue("$fat", (object?)nutrition.Fat ?? DBNull.Value);
        var details = nutrition.Details;
        command.Parameters.AddWithValue("$details", details == default
            ? DBNull.Value
            : JsonSerializer.Serialize(details, DiaryJsonContext.Default.NutritionDetails));
    }

    private static Nutrition ReadNutrition(SqliteDataReader reader, int start, int details) =>
        new(Amount(reader, start), Amount(reader, start + 1), Amount(reader, start + 2), Amount(reader, start + 3))
        {
            Details = ReadDetails(reader, details)
        };

    private static NutritionDetails ReadDetails(SqliteDataReader reader, int column)
    {
        if (reader.IsDBNull(column))
            return default;
        try
        {
            return JsonSerializer.Deserialize(reader.GetString(column), DiaryJsonContext.Default.NutritionDetails);
        }
        catch (JsonException error)
        {
            throw new InvalidDataException("The diary contains unreadable nutrition details.", error);
        }
    }

    internal void Delete(DiaryEntry entry, EntryDestination destination = EntryDestination.Diary)
    {
        using var db = Open();
        DeleteEntry(db, null, entry, destination);
    }

    private static bool DeleteEntry(SqliteConnection db, SqliteTransaction? transaction, DiaryEntry entry, EntryDestination destination)
    {
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"DELETE FROM {EntryTable(destination)} WHERE id = $id AND day = $day;";
        command.Parameters.AddWithValue("$id", entry.Id);
        command.Parameters.AddWithValue("$day", DayKey(entry.Day));
        return command.ExecuteNonQuery() == 1;
    }

    private static string EntryTable(EntryDestination destination) => destination == EntryDestination.Draft
        ? "planned_entries" : "entries";

    private static string InsertEntry(EntryDestination destination, bool fromWindows = false) => $"""
        INSERT INTO {EntryTable(destination)} (day, meal, {FoodColumns}{(fromWindows ? ", windows_origin, transfer_id" : "")})
        VALUES ($day, $meal, $name, $grams, $food, $calories, $protein, $carbs, $fat, $serving, $quantity, $details{(fromWindows ? ", $origin, $transfer" : "")});
        """;

    private static string UpdateEntry(EntryDestination destination, bool changeDay = false) => $"""
        UPDATE {EntryTable(destination)} SET {(changeDay ? "day = $day, " : "")}meal = $meal, name = $name, grams = $grams, food_id = $food,
            calories = $calories, protein = $protein, carbs = $carbs, fat = $fat,
            serving = $serving, quantity = $quantity, nutrition_details = $details
        WHERE id = $id{(changeDay ? "" : " AND day = $day")};
        """;

    private SqliteConnection Open(bool pooling = true)
    {
        string settings = pooling ? settingsCache.Value : new SqliteConnectionStringBuilder(settingsCache.Value) { Pooling = false }.ToString();
        var db = new SqliteConnection(settings);
        try
        {
            db.Open();
            EnsureSchema(db);
            return db;
        }
        catch
        {
            db.Dispose();
            throw;
        }
    }

    private static void EnsureSchema(SqliteConnection db)
    {
        using var command = db.CreateCommand();
        command.CommandText = "PRAGMA user_version;";
        if (Equals(command.ExecuteScalar(), SchemaVersion))
            return;

        using var transaction = db.BeginTransaction();
        command.Transaction = transaction;
        var version = (long)command.ExecuteScalar()!;
        if (version is < 0 or > SchemaVersion)
            throw new InvalidDataException("This diary requires a newer version of CalorieContext.");
        if (version == 0)
            UpgradeLegacyDiary(command);
        if (version < 2)
        {
            command.CommandText = "ALTER TABLE entries ADD COLUMN nutrition_details TEXT;";
            command.ExecuteNonQuery();
        }
        if (version < 3)
            CreateSavedMealTables(command);
        if (version < 4)
            CreateSavedProductTable(command, ProductSource.MyLabels);
        if (version < 5)
            CreatePlannedEntryTable(command);
        if (version < 6)
            CreateCheckInTables(command);
        if (version < WaterSchemaVersion)
            CreateWaterTable(command);
        if (version < ProductSourceSchemaVersion)
            CreateSavedProductTable(command, ProductSource.OpenFoodFacts);
        if (version < FoodLibrarySchemaVersion)
        {
            CreateFoodLibrary(command);
            CreateFastingTable(command);
            CreateAdvisorCareTable(command);
        }
        if (version < RecipeSchemaVersion)
            CreateRecipeTables(command);
        if (version < JournalSchemaVersion)
            CreateJournalTables(command);
        if (version < HealthScheduleSchemaVersion)
            CreateHealthSchedule(command);
        else if (version < CalendarTransferSchemaVersion)
            UpgradeHealthScheduleForCalendarFiles(command);
        if (version < HealthRecordsSchemaVersion)
        {
            CreateLabResults(command);
            CreateProblemFoods(command);
        }
        if (version < MedicationChangesSchemaVersion)
            CreateMedicationChanges(command);
        else if (version < WindowsHealthImportSchemaVersion)
            AllowMedicationNotes(command);
        if (version < HealthDocumentsSchemaVersion)
            CreateHealthDocuments(command);
        if (version < DatedFastSchemaVersion)
            AddFastingDates(command);
        if (version < WindowsHealthImportSchemaVersion)
            AddLabResultMetadata(command);
        if (version < DiaryTransferSchemaVersion)
            AddDiaryTransferIdentity(command);
        if (version < WaterTransferSchemaVersion)
            CreateWaterTransferTable(command);
        if (version < NoteTransferSchemaVersion)
            CreateNoteClearsTable(command);
        if (version < WeightTransferSchemaVersion)
            CreateWeightClearsTable(command);
        if (version < ActivityTransferSchemaVersion)
            UpgradeActivityDiary(command);
        if (version < CustomFoodTransferSchemaVersion)
        {
            if (version >= FoodLibrarySchemaVersion)
                UpgradeCustomFoodTable(command);
            CustomFoodSyncStorage.EnsureSharedSchema(command);
        }
        if (version < SavedMealTransferSchemaVersion)
            SavedMealSyncStorage.EnsureSchema(command);
        if (version < MealDraftTransferSchemaVersion)
            MealDraftSyncStorage.EnsureSchema(command);
        if (version < BrandedProductSchemaVersion)
        {
            CreateBrandedProductTable(command);
            if (version >= FoodLibrarySchemaVersion)
                UpgradeFavoriteFoodSources(command);
        }
        if (version < ShoppingListSchemaVersion)
            CreateShoppingListTable(command);
        else if (version < ShoppingEditsSchemaVersion)
            UpgradeShoppingListTable(command);
        if (version < PantrySchemaVersion)
            CreatePantryTable(command);
        if (version < PlanTemplateSchemaVersion)
            CreatePlanTemplateTables(command);
        if (version < PantryCookSchemaVersion)
            CreatePantryCookTable(command);
        if (version < LeftoverSchemaVersion)
            CreateLeftoverTable(command);
        if (version < LeftoverPlanSchemaVersion)
            UpgradeLeftoverPlans(command);
        if (version < MealUndoSchemaVersion)
            CreateMealUndo(command);
        if (version < BiometricsSchemaVersion)
            CreateBiometrics(command);
        if (version < WorkoutSchemaVersion)
            CreateWorkoutLinks(command);
        if (version < WorkoutDetailsSchemaVersion)
            CreateWorkoutDetails(command);
        if (version < ScanListsSchemaVersion)
            EnsureScanStorage(command);
        if (version < PantryBarcodeSchemaVersion)
            AddPantryBarcodes(command);
        if (version < PlanComparisonSchemaVersion)
            CreatePlanReferences(command);
        if (version < ReportSchemaVersion)
        {
            command.CommandText = ReportStorage.Schema;
            command.ExecuteNonQuery();
        }
        // Do not label a partial upgrade as current. The schema and version roll
        // back together if a required column or a parent record is missing.
        ValidateDiaryStructure(command);
        command.CommandText = $"PRAGMA user_version = {SchemaVersion};";
        command.ExecuteNonQuery();
        transaction.Commit();
    }

    private static void UpgradeLegacyDiary(SqliteCommand command)
    {
        command.CommandText = "SELECT 1 FROM sqlite_schema WHERE type = 'table' AND name = 'entries';";
        bool hasDiary = command.ExecuteScalar() is not null;
        if (hasDiary)
        {
            command.CommandText = "ALTER TABLE entries RENAME TO entries_v0;";
            command.ExecuteNonQuery();
        }

        command.CommandText = """
            CREATE TABLE entries (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                day TEXT NOT NULL,
                meal TEXT NOT NULL,
                name TEXT NOT NULL,
                grams REAL,
                food_id INTEGER,
                calories REAL,
                protein REAL,
                carbs REAL,
                fat REAL,
                serving TEXT,
                quantity REAL
            );
            CREATE TABLE settings (key TEXT PRIMARY KEY, value REAL NOT NULL);
            CREATE TABLE windows_imports (fingerprint TEXT PRIMARY KEY);
            """;
        command.ExecuteNonQuery();

        if (hasDiary)
        {
            command.CommandText = """
                INSERT INTO entries (id, day, meal, name, grams, food_id, calories, protein, carbs, fat)
                SELECT id, day, meal, name, grams, food_id, calories, protein, carbs, fat FROM entries_v0;
                INSERT INTO sqlite_sequence (name, seq)
                    SELECT 'entries', seq FROM sqlite_sequence WHERE name = 'entries_v0'
                    AND NOT EXISTS (SELECT 1 FROM sqlite_sequence WHERE name = 'entries');
                UPDATE sqlite_sequence SET seq = MAX(seq, COALESCE((SELECT seq FROM sqlite_sequence WHERE name = 'entries_v0'), 0))
                    WHERE name = 'entries';
                DROP TABLE entries_v0;
                """;
            command.ExecuteNonQuery();
        }

        command.CommandText = "CREATE INDEX entries_day ON entries (day);";
        command.ExecuteNonQuery();
    }

    private static string DayKey(DateOnly day) => day.ToString(DayFormat, CultureInfo.InvariantCulture);
    private static DateOnly ReadDayKey(string value) =>
        DateOnly.TryParseExact(value, DayFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)
            ? day : throw new InvalidDataException("The diary contains an unreadable date.");
    private static double? Amount(SqliteDataReader reader, int column) => reader.IsDBNull(column) ? null : reader.GetDouble(column);
}

[JsonSourceGenerationOptions(DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(NutritionDetails))]
[JsonSerializable(typeof(PendingLabel[]))]
[JsonSerializable(typeof(AdvisorCareSettings))]
[JsonSerializable(typeof(BodyProfile))]
[JsonSerializable(typeof(DayPlan))]
[JsonSerializable(typeof(TargetRevision))]
[JsonSerializable(typeof(TargetNotice))]
[JsonSerializable(typeof(RecipeReference))]
[JsonSerializable(typeof(RecipeInfo))]
[JsonSerializable(typeof(RecipeImportDraft))]
[JsonSerializable(typeof(RecipeMatches))]
[JsonSerializable(typeof(PersonalGoals))]
[JsonSerializable(typeof(DashboardSettings))]
[JsonSerializable(typeof(WidgetOptions))]
[JsonSerializable(typeof(FoodPreferences))]
[JsonSerializable(typeof(OverviewSettings))]
[JsonSerializable(typeof(ActivityGoals))]
[JsonSerializable(typeof(DayPreference))]
[JsonSerializable(typeof(WeekOptions))]
[JsonSerializable(typeof(AdditionalDiaryNutrients))]
internal sealed partial class DiaryJsonContext : JsonSerializerContext;
