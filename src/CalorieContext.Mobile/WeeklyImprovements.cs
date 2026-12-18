namespace CalorieContext.Mobile;

internal enum WeekFocus { Balanced, Calories, Protein, Fibre, Sodium, SaturatedFat }

internal sealed record WeekSuggestion(PlannedMeal Meal, MealAlternative Choice, string Reason, double Score)
{
    public string Heading => Meal.Heading;
    internal bool IsAdjustment => Choice.Key == PortionAdjustment.Key;
    public bool Included { get; init; }
    public string From => IsAdjustment ? "Adjust portions" : $"Replace {Meal.Summary}";
    public string Action => IsAdjustment ? "Edit portions" : "Review";
    public string To => IsAdjustment ? Choice.Portion : Choice.Name;
    internal string Summary => $"{Heading} → {(IsAdjustment ? "Adjust portions\n" : "")}{To}";
    public string Benefit => Reason;
    public string Portion => IsAdjustment ? "Same foods" : Choice.Portion + (Choice.Ready ? " · In pantry" : "");
    public string? Warning => Choice.Notice;
    public bool HasWarning => Choice.HasNotice;
}

internal sealed record WeekAverage(DiaryNutrient Field, int? Count, double? Old, double? New, double? Target)
{
    public string Metric => Field.ShortName ?? Field.Name;
    public string Basis => Count == null ? Field.Unit : $"{Field.Unit} · {Count} {(Count == 1 ? "day" : "days")}";
    internal static double? TargetFor(DiaryNutrient field, DiaryTargets targets) => field.Name switch
    {
        "Calories" => targets.Calories, "Protein" => targets.Protein,
        "Carbs" => targets.Carbs, "Fat" => targets.Fat, _ => null
    };
    internal double? Closer => Target is > 0 && Old.HasValue && New.HasValue
        ? Math.Abs(Old.Value - Target.Value) - Math.Abs(New.Value - Target.Value) : null;
    internal string TargetText => Closer is not double gap ? "" : $"Target {DiaryTargets.Format(Target!.Value, Field.Unit)} · " +
        (Math.Abs(gap) < .005 ? "Same distance" : $"{Display(Math.Abs(gap))} {Field.Unit} {(gap > 0 ? "closer" : "further")}");
    public string Before => Display(Old);
    public string After => Display(New);
    public string Change => New - Old is double diff
        ? Math.Abs(diff) < 0.005 ? "0" : (diff > 0 ? "+" : "−") + Display(Math.Abs(diff)) : "—";
    private static string Display(double? value) => value is double n ? NutritionFact.FormatNumber(n) : "—";
}

internal sealed record WeekPreview(WeeklyImprovements Source, WeekSuggestion[] Selected, MealSwapWeek Week)
{
    // Use paired days so a meal with an unreported value cannot artificially lower the average.
    internal WeekAverage[] Averages()
    {
        var pairs = Week.Days.Select(day =>
        {
            var before = day.Plan.ProjectedEntries();
            var after = day.Plan.Logged.Concat(MealSwapChange.ApplyTo(day, Week.Changes)).ToArray();
            return (day.Plan.Targets, Before: before, After: after);
        }).Where(p => p.Before.Count > 0).ToArray();

        return Source.Fields.Select(field =>
        {
            var rows = pairs.Select(p => (p.Targets, Before: LoggedNutrient.ForDay(p.Before, field.Read),
                After: LoggedNutrient.ForDay(p.After, field.Read)))
                .Where(p => p.Before.IsComplete && p.Before.Subtotal.HasValue &&
                    p.After.IsComplete && p.After.Subtotal.HasValue).ToArray();
            var targets = rows.Select(p => WeekAverage.TargetFor(field, p.Targets)).ToArray();
            return new WeekAverage(field, rows.Length, rows.Average(p => p.Before.Subtotal),
                rows.Average(p => p.After.Subtotal), targets.All(t => t > 0) ? targets.Average() : null);
        }).ToArray();
    }
}

internal sealed record WeeklyImprovements(MealPlanWeek Week, MealPlanWeekDay[] Days, ShoppingItem[] Saved,
    MealSwapMenu Menu, WeekFocus Focus, WeekMethod Method)
{
    internal IEnumerable<DiaryNutrient> Fields => SwapLine.Fields(Menu.Tracked, Menu.Advisor);

    private MealSwapMenu Options(MealPlanWeekDay day, PlannedMeal meal) =>
        Menu with { Original = meal, Plan = day.Plan };

    internal PortionAdjustment? Editor(PlannedMeal original)
    {
        var day = Days.SingleOrDefault(d => d.Day == original.Day);
        return Method == WeekMethod.SwapMeals || day == null ? null :
            PortionAdjustment.Create(Options(day, original));
    }

    internal PlannedMeal[] AdjustableMeals() =>
        PlannedMeal.Groups(Days.Where(d => d.Day >= Menu.Today).SelectMany(d => d.Draft))
            .Where(m => Editor(m) != null).ToArray();

    // One change per date keeps each projected day valid for any subset of the suggestions.
    internal WeekSuggestion[] Suggest(CancellationToken token = default)
    {
        var suggestions = new List<WeekSuggestion>();
        var used = Days.SelectMany(d => d.Plan.ProjectedEntries())
            .Where(f => f.HasRecipe).Select(f => "r:" + f.Nutrition.Details.RecipeId).ToHashSet();
        var stock = Menu.Stock.ToDictionary(p => p.Id);
        foreach (var day in Days)
        {
            token.ThrowIfCancellationRequested();
            var current = Recipe.TotalOf(day.Plan.ProjectedEntries(), f => f.Nutrition);
            WeekSuggestion? best = null;
            if (day.Day >= Menu.Today)
            {
                foreach (var meal in PlannedMeal.Groups(day.Draft))
                {
                    var options = Options(day, meal) with { Stock = stock.Values.ToArray() };
                    var pick = BestFor(options, current, used, token);
                    if (pick != null && (best == null || pick.Score > best.Score)) best = pick;
                }
            }
            var drafts = day.Draft;
            if (best != null)
            {
                suggestions.Add(best);
                used.Add(best.Choice.Key);
                drafts = day.Draft.Where(f => f.Meal != best.Meal.Meal).Concat(best.Choice.Foods).ToArray();
            }
            var index = new PantryRecipeIndex(stock.Values, PantryRecipeIndex.StockDate(Menu.Today, day.Day));
            SmartWeek.Allocate(stock, index, index.CheckItems(ShoppingList.BuildIndexed(drafts, Menu.Recipes)));
        }
        return suggestions.ToArray();
    }

    internal static bool MissingRequired(Nutrition after, DiaryTargets targets, HealthAdvisorSettings advisor) =>
        targets.Calories.HasValue && after.Calories == null ||
        advisor.Sodium is { Enabled: true, Target: not null } && after.Details.Sodium == null ||
        advisor.SaturatedFat is { Enabled: true, Target: not null } && after.Details.SaturatedFat == null ||
        advisor.MealCarbs is { Enabled: true, Target: not null } && after.Carbs == null ||
        advisor.Kidney.Nutrients.Any(n => n.Maximum != null && n.Nutrient.Read(after) == null);

    internal static bool MissingNutrition(Nutrition total) =>
        total.Calories == null || total.Protein == null || total.Details.Fiber == null ||
        total.Details.Sodium == null || total.Details.SaturatedFat == null;

    internal WeekSuggestion? BestFor(MealSwapMenu options, Nutrition current, IReadOnlySet<string> used,
        CancellationToken token, IReadOnlySet<long>? locked = null, IReadOnlySet<string>? onMenu = null)
    {
        var meal = options.Original;
        var best = Method == WeekMethod.SwapMeals ? null :
            PortionAdjustment.Create(options)?.Suggest(Focus, token, locked);
        // Replacing the whole meal would also replace any protected side dish.
        if (Method == WeekMethod.AdjustPortions || locked != null && meal.Foods.Any(f => locked.Contains(f.Id)))
            return best;
        var original = meal.Total;
        foreach (var choice in options.Rank(SwapGoal.All[^1], options.InitialServings, token, excludeAlerts: true))
        {
            if (onMenu != null && (onMenu.Contains(choice.Key) ||
                choice.Foods.Any(f => f.HasRecipe && onMenu.Contains("r:" + f.Nutrition.Details.RecipeId)))) continue;
            var pick = Assess(meal, choice, original, current, options.Plan.Targets, used.Contains(choice.Key),
                prioritizeTargets: onMenu != null);
            if (pick != null && (best == null || pick.Score > best.Score)) best = pick;
        }
        return best;
    }

    private WeekSuggestion? Assess(PlannedMeal meal, MealAlternative choice, Nutrition before,
        Nutrition day, DiaryTargets targets, bool repeated, bool prioritizeTargets)
    {
        var after = Recipe.TotalOf(choice.Foods, f => f.Nutrition);
        if (MissingRequired(after, targets, Menu.Advisor)) return null;
        if (MissingNutrition(after))
            choice = choice with { Notice = choice.Notice ?? "Some nutrients are missing" };

        // Compare the change in distance to the user's own goals, not raw meal calories.
        // Other nutrient differences use comparable portions, even if another meal lacks a label.
        var gains = new List<(WeekFocus Kind, double Value, string Reason)>();
        double score = 0;
        Target(WeekFocus.Calories, day.Calories, after.Calories - before.Calories, targets.Calories, "kcal");
        Target(WeekFocus.Protein, day.Protein, after.Protein - before.Protein, targets.Protein, "g");
        score += Fit(day.Carbs, after.Carbs - before.Carbs, targets.Carbs)
            + Fit(day.Fat, after.Fat - before.Fat, targets.Fat);
        // For a daily balance, compare swaps and portion edits on the same scale.
        // A large relative change in a trace amount of fibre or sodium shouldn't
        // outweigh moving away from the person's calorie and macro targets.
        if (prioritizeTargets && Focus == WeekFocus.Balanced && targets.HasValues)
        {
            if (score <= 0) return null;
            return new(meal, choice, "Closer to daily targets", score * (repeated ? .7 : 1) * (choice.HasNotice ? .75 : 1));
        }
        if (targets.Protein == null)
            Portion(WeekFocus.Protein, before.Protein, after.Protein, "protein", "g", true);
        Portion(WeekFocus.Fibre, before.Details.Fiber, after.Details.Fiber, "fibre", "g", true);
        Portion(WeekFocus.Sodium, before.Details.Sodium, after.Details.Sodium, "sodium", "mg", false);
        Portion(WeekFocus.SaturatedFat, before.Details.SaturatedFat, after.Details.SaturatedFat, "saturated fat", "g", false);
        var gain = gains.Where(g => Focus == WeekFocus.Balanced || g.Kind == Focus).OrderByDescending(g => g.Value).FirstOrDefault();
        if (gain.Reason == null || Focus == WeekFocus.Balanced && score <= 0) return null;
        if (Focus != WeekFocus.Balanced) score = gain.Value;
        // Use pantry coverage and variety only to rank options with a measured improvement.
        score *= (repeated ? 0.70 : 1) * (choice.HasNotice ? 0.75 : 1)
            * (1 + 0.20 * choice.Covered / Math.Max(1, choice.Needed));
        return new(meal, choice, gain.Reason, score);

        static double Fit(double? total, double? delta, double? target)
        {
            if (target is not > 0 || total == null || delta == null) return 0;
            double gap = target.Value - total.Value;
            return (Math.Abs(gap) - Math.Abs(gap - delta.Value)) / target.Value;
        }

        void Target(WeekFocus kind, double? total, double? delta, double? target, string unit)
        {
            if (target is not > 0 || total == null || delta == null) return;
            double value = Fit(total, delta, target);
            double closer = value * target.Value;
            score += 2 * value;
            if (closer < 0.005 || kind == WeekFocus.Protein && delta < 0 && Focus == WeekFocus.Protein) return;
            string reason = kind == WeekFocus.Calories
                ? $"{DiaryTargets.Format(closer, unit)} closer to target"
                : $"{Signed(delta.Value, unit)} protein · closer to target";
            gains.Add((kind, 2 * value, reason));
        }

        void Portion(WeekFocus kind, double? old, double? next, string name, string unit, bool more)
        {
            if (old == null || next == null) return;
            double change = next.Value - old.Value;
            double better = more ? change : -change;
            // Scale relative to both portions so increases and decreases have symmetric weights.
            double value = better / Math.Max(1, old.Value + next.Value);
            score += value;
            if (better >= 0.005) gains.Add((kind, value, $"{Signed(change, unit)} {name}"));
        }

        static string Signed(double n, string unit) => (n > 0 ? "+" : "−") + DiaryTargets.Format(Math.Abs(n), unit);
    }

    internal WeekPreview Preview(WeekSuggestion[] selected)
    {
        var changes = selected.Select(s =>
        {
            var day = Days.Single(d => d.Day == s.Meal.Day);
            return new MealSwapChange(s.Meal, s.Choice.Foods,
                Options(day, s.Meal).Check(day.Plan, s.Choice.Ingredients, day.Day));
        }).ToArray();
        return new(this, selected, MealSwapWeek.Build(Menu, Week, Days, changes, Saved,
            Menu.Stock.ToDictionary(p => p.Id)));
    }

    internal string Describe(WeekSuggestion suggestion)
    {
        var meal = suggestion.Meal;
        var choice = suggestion.Choice;
        var day = Days.Single(d => d.Day == meal.Day);
        var checks = Options(day, meal).Check(day.Plan, choice.Ingredients, day.Day);
        var next = new MealSwapChange(meal, choice.Foods, checks);
        var plan = day.Plan with { Draft = next.ReplaceIn(day.Plan) };
        var lines = new List<string>
        {
            $"Planned\n{Portions(meal.Foods)}", $"Proposed · {choice.Name}\n{Portions(choice.Ingredients)}",
            Compare("Meal", meal.Foods, choice.Foods),
            Compare("Projected day", day.Plan.ProjectedEntries(), plan.ProjectedEntries()),
            "* Partial amount. A dash means data is missing."
        };
        if (day.Plan.Targets is { HasValues: true } t)
        {
            var goals = new[] { ("Calories", t.Calories, "kcal"), ("Protein", t.Protein, "g"),
                ("Carbs", t.Carbs, "g"), ("Fat", t.Fat, "g") };
            lines.Add("Daily targets\n" + string.Join(" · ", goals.Where(g => g.Item2 != null)
                .Select(g => $"{g.Item1} {DiaryTargets.Format(g.Item2!.Value, g.Item3)}")));
        }
        if (checks.Report.Length > 0) lines.Add("Health Advisor\n" + checks.Report);
        if (choice.Notice != null) lines.Add(choice.Notice);
        return string.Join("\n\n", lines);

        static string Portions(IEnumerable<DiaryEntry> entries) => string.Join("\n",
            entries.Select(e => $"{e.Name} · {e.PortionDescription ?? Nutrition.FormatCalories(e.Nutrition.Calories)}"));

        string Compare(string name, IEnumerable<DiaryEntry> before, IEnumerable<DiaryEntry> after) =>
            name + "\n" + string.Join("\n", Fields.Select(field =>
            {
                var row = new SwapLine(field.Name, field.Unit, LoggedNutrient.ForDay(before, field.Read),
                    LoggedNutrient.ForDay(after, field.Read));
                return $"{row.Metric}  {row.Before} → {row.After}";
            }));
    }
}
