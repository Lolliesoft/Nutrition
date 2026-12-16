using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

internal sealed partial class DiaryStore
{
    private const string PlanTemplateTable = "plan_templates";
    private const string PlanTemplateColumns = "id, name, is_week";
    private const string PlanTemplateItems = "plan_template_foods";
    private const string PlanTemplateFoodColumns = "position, day, meal, " + FoodColumns + ", template_id";

    private static void CreatePlanTemplateTables(SqliteCommand command)
    {
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS plan_templates (
                id TEXT PRIMARY KEY NOT NULL,
                name TEXT NOT NULL UNIQUE COLLATE NOCASE,
                is_week INTEGER NOT NULL CHECK(is_week IN (0,1))
            );
            CREATE TABLE IF NOT EXISTS plan_template_foods (
                template_id TEXT NOT NULL REFERENCES plan_templates(id) ON DELETE CASCADE,
                position INTEGER NOT NULL CHECK(position >= 0),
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
                quantity REAL,
                nutrition_details TEXT,
                PRIMARY KEY(template_id, position)
            );
            """;
        command.ExecuteNonQuery();
    }

    internal ReusablePlan[] ReadPlanTemplates()
    {
        using var db = Open();
        using var transaction = db.BeginTransaction(deferred: true);
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        return ReadPlanTemplates(command);
    }

    private static ReusablePlan[] ReadPlanTemplates(SqliteCommand command)
    {
        var templates = new Dictionary<string, (string Name, bool IsWeek, List<DiaryEntry> Items)>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        command.CommandText = $"SELECT {PlanTemplateColumns} FROM main.{PlanTemplateTable} ORDER BY name COLLATE NOCASE;";
        using (var rows = command.ExecuteReader())
        {
            while (rows.Read())
            {
                if (rows.GetValue(0) is not string id || !Guid.TryParseExact(id, "N", out _)
                    || rows.GetValue(1) is not string name || !ReusablePlan.ValidName(name) || !names.Add(name)
                    || rows.GetValue(2) is not (0L or 1L) || !templates.TryAdd(id, (name, rows.GetBoolean(2), [])))
                    throw new InvalidDataException("A plan template has an invalid name or ID.");
            }
        }
        command.CommandText = $"SELECT {PlanTemplateFoodColumns} FROM main.{PlanTemplateItems} ORDER BY template_id, position;";
        using (var rows = command.ExecuteReader())
        {
            while (rows.Read())
            {
                if (rows.GetValue(13) is not string id || !templates.TryGetValue(id, out var template)
                    || rows.GetValue(0) is not long index || index != template.Items.Count
                    || rows.GetValue(1) is not string || rows.GetValue(2) is not string || rows.GetValue(3) is not string
                    || rows.GetValue(5) is not (DBNull or long and >= int.MinValue and <= int.MaxValue)
                    || rows.GetValue(10) is not (DBNull or string) || rows.GetValue(12) is not (DBNull or string))
                    throw new InvalidDataException("A plan template has an unreadable meal.");
                foreach (int column in new[] { 4, 6, 7, 8, 9, 11 })
                    if (rows.GetValue(column) is not (DBNull or double or long))
                        throw new InvalidDataException("A plan template has an unreadable amount.");
                template.Items.Add(ReadEntry(rows) with { Id = 0 });
            }
        }
        return templates.Select(pair =>
        {
            var (name, isWeek, items) = pair.Value;
            ValidateTemplateFoods(items, isWeek);
            return new ReusablePlan(items.Min(food => food.Day), isWeek, PlanOrigin.Template, items.ToArray(), pair.Key, name);
        }).ToArray();
    }

    private static void ValidateTemplateFoods(IReadOnlyList<DiaryEntry> foods, bool isWeek)
    {
        static bool Valid(double? value) => value is null || (double.IsFinite(value.Value) && value >= 0);
        if (foods.Count == 0 || foods.Max(f => f.Day.DayNumber) - foods.Min(f => f.Day.DayNumber) > (isWeek ? 6 : 0)
            || foods.Any(f => string.IsNullOrWhiteSpace(f.Name) || string.IsNullOrWhiteSpace(f.Meal)
                || !Valid(f.Grams) || !Valid(f.Quantity) || !Valid(f.Nutrition.Calories)
                || !Valid(f.Nutrition.Protein) || !Valid(f.Nutrition.Carbs) || !Valid(f.Nutrition.Fat)))
            throw new InvalidDataException("A plan template has invalid foods or dates.");
    }

    internal ReusablePlan ReadPlanSource(DateOnly day, bool isWeek, PlanOrigin origin)
    {
        using var db = Open();
        using var transaction = db.BeginTransaction(deferred: true);
        return ReadPlanSource(transaction, day, isWeek, origin);
    }

    private static ReusablePlan ReadPlanSource(SqliteTransaction transaction, DateOnly day, bool isWeek, PlanOrigin origin)
    {
        var range = isWeek ? MealPlanWeek.Containing(day) : new MealPlanWeek(day, day);
        var foods = new List<DiaryEntry>();
        if (origin is PlanOrigin.Drafts or PlanOrigin.Both)
            foods.AddRange(ReadDiaryRange(transaction.Connection!, transaction, range.First, range.Last, EntryDestination.Draft));
        if (origin is PlanOrigin.Logged or PlanOrigin.Both)
            foods.AddRange(ReadDiaryRange(transaction.Connection!, transaction, range.First, range.Last));
        return new(day, isWeek, origin, foods.OrderBy(food => food.Day).ToArray());
    }

    private static bool SourceUnchanged(SqliteCommand command, ReusablePlan reviewed)
    {
        var current = reviewed.Origin == PlanOrigin.Template
            ? ReadPlanTemplates(command).SingleOrDefault(plan => plan.TemplateId == reviewed.TemplateId)
            : ReadPlanSource(command.Transaction!, reviewed.Anchor, reviewed.IsWeek, reviewed.Origin);
        return reviewed.Foods.Length > 0 && reviewed.StillMatches(current);
    }

    internal void SavePlanTemplate(string name, ReusablePlan source)
    {
        name = name.Trim();
        if (!ReusablePlan.ValidName(name))
            throw new InvalidOperationException($"Enter a name up to {ReusablePlan.MaxName} characters.");
        ValidateTemplateFoods(source.Foods, source.IsWeek);
        using var db = Open();
        using var transaction = db.BeginTransaction();
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        if (!SourceUnchanged(command, source))
            throw new InvalidOperationException("The source meals changed. Review them again.");
        if (ReadPlanTemplates(command).Any(item => string.Equals(item.Name, name, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("That name is already in use. Choose a different template name.");

        string id = Guid.NewGuid().ToString("N");
        command.CommandText = $"INSERT INTO {PlanTemplateTable} ({PlanTemplateColumns}) VALUES ($id, $name, $week);";
        command.Parameters.AddWithValue("$id", id);
        command.Parameters.AddWithValue("$name", name);
        command.Parameters.AddWithValue("$week", source.IsWeek);
        command.ExecuteNonQuery();
        command.CommandText = $"""
            INSERT INTO {PlanTemplateItems} ({PlanTemplateFoodColumns})
            VALUES ($position,$day,$meal,$name,$grams,$food,$calories,$protein,$carbs,$fat,$serving,$quantity,$details,$id);
            """;
        for (int i = 0; i < source.Foods.Length; i++)
        {
            command.Parameters.Clear();
            command.Parameters.AddWithValue("$id", id);
            command.Parameters.AddWithValue("$position", i);
            BindDatedFood(command, source.Foods[i]);
            command.ExecuteNonQuery();
        }
        transaction.Commit();
    }

    internal bool TryDeletePlanTemplate(ReusablePlan reviewed)
    {
        if (reviewed.Origin != PlanOrigin.Template)
            return false;
        using var db = Open();
        using var transaction = db.BeginTransaction();
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        var saved = ReadPlanTemplates(command).SingleOrDefault(template => template.TemplateId == reviewed.TemplateId);
        if (saved is null || !reviewed.StillMatches(saved) || reviewed.Foods.Length != saved.Foods.Length)
            return false;
        command.CommandText = """
            DELETE FROM plan_template_foods WHERE template_id=$id;
            DELETE FROM plan_templates WHERE id=$id;
            """;
        command.Parameters.AddWithValue("$id", saved.TemplateId);
        command.ExecuteNonQuery();
        transaction.Commit();
        return true;
    }

    internal PlanCopyPreview PreviewPlanCopy(ReusablePlan source, DateOnly destination, bool updateShopping)
    {
        using var db = Open();
        using var transaction = db.BeginTransaction(deferred: true);
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        if (!SourceUnchanged(command, source))
            throw new InvalidOperationException("The source changed. Go back and select the meals again.");
        return BuildPlanCopy(command, source, destination, updateShopping);
    }

    private static PlanCopyPreview BuildPlanCopy(SqliteCommand command, ReusablePlan source, DateOnly destination, bool shopping)
    {
        var db = command.Connection!;
        var transaction = command.Transaction!;
        var week = MealPlanWeek.Containing(destination);
        var mapped = source.MapTo(destination, week);
        var plans = PlansFor(db, transaction, week.First, week.Last);
        var targets = plans(destination).Targets;
        var logged = ReadDiaryRange(db, transaction, week.First, week.Last);
        var draft = ReadDiaryRange(db, transaction, week.First, week.Last, EntryDestination.Draft);
        var current = logged.Concat(draft).ToLookup(item => item.Day);
        var days = mapped.GroupBy(food => food.Day).OrderBy(group => group.Key)
            .Select(group => PlanCopyDay.Create(group.Key, group, current[group.Key], plans(group.Key).Targets)).ToArray();

        PlanShoppingUpdate? update = null;
        if (shopping)
        {
            var combined = draft.Concat(days.SelectMany(day => day.Added)).OrderBy(food => food.Day).ToArray();
            var planned = ShoppingList.Build(combined, combined.Any(d => d.Nutrition.Details.RecipeId is not null)
                ? ReadRecipes(command) : []);
            update = new(ReadSavedItems(command, week), planned);
        }
        return new(source, destination, week, targets, logged, draft, days, update);
    }

    internal bool TryApplyPlanCopy(PlanCopyPreview reviewed)
    {
        if (reviewed.Count == 0)
            return false;
        using var db = Open();
        using var transaction = db.BeginTransaction();
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        if (!SourceUnchanged(command, reviewed.Source))
            return false;
        var fresh = BuildPlanCopy(command, reviewed.Source, reviewed.Destination, reviewed.Shopping is not null);
        if (!reviewed.Matches(fresh))
            return false;

        command.CommandText = InsertEntry(EntryDestination.Draft);
        foreach (var food in fresh.Days.SelectMany(day => day.Added))
            WriteEntry(command, food);
        if (fresh.Shopping is not null)
            ReplaceShoppingItems(command, fresh.Week, fresh.Shopping.After);
        transaction.Commit();
        return true;
    }
}
