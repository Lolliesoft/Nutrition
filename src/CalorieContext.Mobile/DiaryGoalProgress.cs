using CalorieContext.Core;
using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

// Display a single daily bar without writing Advisor settings into the user's
// personal goals. Keep a second, distinct rule available for the breakdown.
internal sealed record DailyNutrientTarget(PersonalGoal Target, ReviewSource Source, PersonalGoal? Other = null)
{
    internal string Origin => Source switch
    {
        ReviewSource.Advisor => "Health Advisor",
        ReviewSource.Personal => "Personal",
        _ => "Personal + Advisor"
    };

    internal string OtherOrigin => Source == ReviewSource.Advisor ? "Personal" : "Health Advisor";
    internal string Description
    {
        get
        {
            var primary = $"{Origin} · {Target.Label}";
            if (Other is null) return primary;
            var reason = Other.Maximum ? "The Dashboard uses the lower limit."
                : Other.Amount > Target.Amount ? "The personal minimum exceeds the Advisor limit. Review both settings."
                : "The Dashboard shows the limit. Nutrition review tracks both.";
            return $"{primary}\n{OtherOrigin} · {Other.Label}\n{reason}";
        }
    }

    internal static bool DefaultMaximum(NutritionField field) =>
        field.Name is "Sodium" or "Saturated fat" or "Cholesterol";

    internal static DailyNutrientTarget? Resolve(int field, PersonalGoal? personal, PersonalGoal? advisor)
    {
        // A meal carb check or a protein ceiling must never replace a macro target.
        if (field < 4 || field >= NutritionField.Food.Count) return null;
        if (personal?.Field != field) personal = null;
        if (advisor?.Field != field || !advisor.Maximum) advisor = null;
        if (advisor is null) return personal is null ? null : new(personal, ReviewSource.Personal);
        if (personal is null) return new(advisor, ReviewSource.Advisor);
        if (personal == advisor) return new(personal, ReviewSource.Personal | ReviewSource.Advisor);
        return personal.Maximum && personal.Amount < advisor.Amount
            ? new(personal, ReviewSource.Personal, advisor)
            : new(advisor, ReviewSource.Advisor, personal);
    }

    internal static DailyNutrientTarget[] Combine(PersonalGoal[] personal, PersonalGoal[] advisor) =>
        personal.Concat(advisor).Select(g => g.Field).Distinct()
            .Select(field => Resolve(field, personal.FirstOrDefault(g => g.Field == field),
                advisor.FirstOrDefault(g => g.Field == field)))
            .OfType<DailyNutrientTarget>().ToArray();

    internal static DailyNutrientTarget? ForReview(int field, ReviewRule[] rules)
    {
        PersonalGoal? Read(ReviewSource source) => rules.FirstOrDefault(r =>
            !r.PerMeal && r.Target.Field == field && (r.Source & source) != 0)?.Target;
        return Resolve(field, Read(ReviewSource.Personal), Read(ReviewSource.Advisor));
    }

    internal bool BelowMinimum(NutrientBalance balance)
    {
        var minimum = Target.Maximum ? Other : Target;
        return minimum is { Maximum: false } && minimum.Amount <= Target.Amount
            && balance.Total is double total && HealthAdvisor.TargetRemaining(minimum.Amount, total) > 0;
    }
}

internal sealed record GoalBaseline(DiaryNutrient Nutrient, NutrientBalance Balance)
{
    internal PortionImpact Including(Nutrition portion) => new(Balance, Nutrient.Read(portion));

    internal static DiaryNutrient FieldFor(PersonalGoal goal) =>
        DiaryNutrient.Optional.Concat(DiaryNutrient.Macros).Single(n => n.Name == goal.Nutrient.Name && n.Unit == goal.Nutrient.Unit);

    internal static PersonalGoal[] AdvisorLimits(HealthAdvisorSettings settings) =>
        NutrientGoal.ForAdvisor(settings).Where(g => g.Reference is > 0 && double.IsFinite(g.Reference.Value))
            .Select(g => new PersonalGoal(NutritionField.Food.Single(f => f.Name == g.Nutrient.DisplayName).Index,
                g.Reference!.Value, true)).ToArray();

    internal static GoalBaseline[] For(IEnumerable<PersonalGoal> goals, IReadOnlyList<DiaryEntry> entries) =>
        goals.Select(g =>
        {
            var nutrient = FieldFor(g);
            var total = LoggedNutrient.ForDay(entries, nutrient.Read);
            return new GoalBaseline(nutrient, new(g.Nutrient, g, total.KnownTotal, total.KnownEntries, total.EntryCount));
        }).ToArray();
}

internal sealed record GoalFood(DiaryEntry Entry, bool Planned, double? Amount)
{
    // Draft ids can overlap logged ids. Only pass logged portions to the correction editor.
    internal bool CanCorrect => !Planned && Entry.Id > 0 && Amount == null;
}
internal sealed record GoalMeal(string Name, GoalFood[] Foods, NutrientBalance Balance);
internal sealed record GoalDay(NutrientBalance Balance, GoalMeal[] Meals, DiaryEntry[] Ideas, bool Projected,
    DailyNutrientTarget? DailyTarget);

internal sealed partial class DiaryStore
{
    internal (AdvisorInsights Report, HealthAdvisorSettings Settings, Dictionary<DateOnly, PlanReview> Reviews)
        ReadAdvisorInsights(DateOnly day, int length)
    {
        using var db = Open();
        using var tx = db.BeginTransaction(deferred: true);
        var settings = ReadHealthAdvisorSettings(db, tx);
        var insights = MonthlyFoodStorage.ReadInsights(tx, day, length, true, GoalBaseline.AdvisorLimits(settings),
            settings.MealCarbs.Enabled ? settings.MealCarbs.Target : null);
        if (insights.Outlook.Length == 0) return (insights, settings, []);

        // Keep the existing label, care plan and marked-food checks in the same snapshot as the amounts.
        var last = insights.Outlook[^1].Day;
        var drafts = ReadDiaryRange(db, tx, day, last, EntryDestination.Draft).ToLookup(e => e.Day);
        var logged = ReadDiaryRange(db, tx, day, last).ToLookup(e => e.Day);
        var schedule = ScheduleFor(db, tx, day, last);
        using var command = db.CreateCommand();
        command.Transaction = tx;
        var marked = ReadProblemFoods(command).Select(x => x.Key).ToHashSet(StringComparer.Ordinal);
        return (insights, settings, insights.Outlook.ToDictionary(d => d.Day, d =>
            PlanReview.Create(new(drafts[d.Day].ToArray(), logged[d.Day].ToArray(), schedule(d.Day).Effective.Targets), settings, marked)));
    }

    internal (AdvisorReview Review, HealthAdvisorSettings Settings) ReadAdvisorReview(DateOnly day)
    {
        using var db = Open();
        using var tx = db.BeginTransaction(deferred: true);
        var settings = ReadHealthAdvisorSettings(db, tx);
        return (MonthlyFoodStorage.ReadReview(tx, day, true, GoalBaseline.AdvisorLimits(settings),
            settings.MealCarbs.Enabled ? settings.MealCarbs.Target : null), settings);
    }

    internal PersonalGoal[] ReadDailyGoals() => WithReports(storage => storage.ReadGoals());

    internal PersonalGoal[] ReadDisplayGoals() => ReadNutrientTargets().Select(g => g.Target).ToArray();

    internal DailyNutrientTarget[] ReadNutrientTargets()
    {
        using var db = Open();
        using var tx = db.BeginTransaction(deferred: true);
        return DailyNutrientTarget.Combine(new ReportStorage(db).ReadGoals(tx),
            GoalBaseline.AdvisorLimits(ReadHealthAdvisorSettings(db, tx)));
    }

    // One snapshot for the day, its plan and its settings. History is only read on request.
    internal GoalDay ReadGoalDay(DateOnly day, DiaryNutrient nutrient, bool projected)
    {
        using var db = Open();
        using var tx = db.BeginTransaction(deferred: true);
        var goals = new ReportStorage(db).ReadGoals(tx);
        var field = NutritionField.Additional.Single(f => f.Name == nutrient.Name);
        var personal = goals.FirstOrDefault(g => g.Field == field.Index);
        var advisor = ReadHealthAdvisorSettings(db, tx);
        var limits = GoalBaseline.AdvisorLimits(advisor);
        var daily = DailyNutrientTarget.Resolve(field.Index, personal, limits.FirstOrDefault(g => g.Field == field.Index));
        var plan = ReadMealPlan(db, tx, day);
        var rows = plan.Logged.Select(f => new GoalFood(f, false, nutrient.Read(f.Nutrition)));
        if (projected) rows = rows.Concat(plan.Draft.Select(f => new GoalFood(f, true, nutrient.Read(f.Nutrition))));
        var portions = rows.ToArray();
        var balance = NutrientBalance.From(field, daily?.Target, portions.Select(p => p.Amount));
        var meals = portions.GroupBy(p => p.Entry.Meal)
            .Select(g => new GoalMeal(g.Key, g.ToArray(), NutrientBalance.From(field, null, g.Select(p => p.Amount)))).ToArray();
        DiaryEntry[] ideas = [];
        var minimum = balance with { Target = personal };
        if (daily?.BelowMinimum(balance) == true && day > DateOnly.MinValue)
        {
            using var cmd = db.CreateCommand();
            cmd.Transaction = tx;
            var blocked = ReadProblemFoods(cmd);
            cmd.Parameters.Clear();
            cmd.CommandText = $"""
                SELECT {EntryColumns} FROM entries WHERE day >= $since AND day < $day
                ORDER BY day DESC, id DESC LIMIT 600;
                """;
            cmd.Parameters.AddWithValue("$since", DayKey(day.AddDays(-Math.Min(90, day.DayNumber))));
            cmd.Parameters.AddWithValue("$day", DayKey(day));
            var context = portions.Select(p => p.Entry).ToArray();
            var ceilings = GoalBaseline.For(goals.Where(g => g.Maximum).Union(limits), context);
            var marked = blocked.Select(p => p.Key).ToHashSet(StringComparer.Ordinal);
            var names = blocked.Select(p => p.Name.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
            ideas = ReadEntries(cmd, EntryDestination.Diary)
                .Where(f => f.HasPortion && !f.HasLeftover && f.Nutrition.Details.ProductSource?.Discontinued != true
                    && !names.Contains(f.Name.Trim()) && nutrient.Read(f.Nutrition) is > 0)
                .OrderBy(f => Math.Abs(nutrient.Read(f.Nutrition)!.Value - minimum.Gap!.Value))
                .Where(f => ceilings.All(l => l.Including(f.Nutrition).After.Met == true)
                    && PlanReview.Create(new([f], context, plan.Targets), advisor, marked).Alerts.Count == 0)
                .DistinctBy(f => f.Name.Trim(), StringComparer.OrdinalIgnoreCase).Take(3).ToArray();
        }
        return new(balance, meals, ideas, projected, daily);
    }
}
