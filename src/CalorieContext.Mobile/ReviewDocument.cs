namespace CalorieContext.Mobile;

internal sealed record ReviewTable(string Name, string Note, string[] Labels, int[] Widths, string[][] Rows);

// Build the document from allowed sections only. The renderer never receives
// the original diary, a raw watch reading or any unselected data.
internal sealed record ReviewDocument(string Title, string Dates, string Subtitle, ReviewTable[] Tables)
{
    internal static ReviewDocument Monthly(CalorieContext.Core.NutritionComparison report,
        CalorieContext.Core.PersonalGoal[]? goals = null) =>
        new(report.Window.IsCustom ? "Nutrition comparison" : "Monthly nutrition", report.Window.Period, report.Window.Against,
            report.Tables().Concat(goals == null ? [] : CalorieContext.Core.GoalReview.Printable(report, goals))
                .Select(t => new ReviewTable(t.Title, t.Note, t.Headers, t.Widths, t.Rows)).ToArray());

    internal static ReviewDocument Build(RecapData data, RecapSections include, WeeklyReport? weekly = null,
        ReviewWeek mode = ReviewWeek.Rolling, ActivityWeek? connected = null, string? source = null,
        ActivityReportRow[]? activityRows = null)
    {
        List<ReviewTable> tables = [];
        bool Has(RecapSections section) => include.HasFlag(section);
        var stats = data.Stats(connected, include);
        var summary = stats.Where(s => s.Section != RecapSections.Connected).ToArray();
        if (summary.Length > 0)
        {
            string note = "Averages use complete recorded days. Goal counts require a target for that date.";
            if (Has(RecapSections.Workouts))
            {
                note += " Workout minutes are totals.";
                if (weekly == null) note += "\n" + data.Consistency(mode);
                else if (weekly.Workouts?.Current is { Goals: not null } current)
                    note += $"\nWeekly workouts · {current.Met} of {current.Compared} goals met · {current.TargetText}" +
                        (current.UnknownGoal ? " · Distance incomplete" : "");
            }
            tables.Add(Summary(weekly == null ? "Monthly summary" : "Weekly recap", note, summary));
        }
        if (Has(RecapSections.Targets))
            AddTargets(tables, data, weekly != null, mode, Has(RecapSections.Water));
        if (Has(RecapSections.Connected) && connected != null)
        {
            string note = source + "\nSleep uses the wake date. Only available days with a target count toward goals.";
            var watch = stats.Where(s => s.Section == RecapSections.Connected).ToArray();
            if (weekly == null && watch.Length > 0)
                tables.Add(Summary("Connected daily averages", note, watch));
            else if (weekly != null && activityRows is { Length: > 0 })
                tables.Add(new("Activity, sleep & heart rate", note,
                    ["Measurement", "Previous", "Selected", "Selected goals"], [132, 123, 123, 150],
                    activityRows.Select(r => new[] { r.Name, r.Previous, $"{r.Value} · {r.Coverage}", r.Goal }).ToArray()));
        }
        if (weekly != null)
        {
            if (Has(RecapSections.Nutrition | RecapSections.Workouts) && weekly.Insights is { } insights)
            {
                var rows = insights.Days.Select(d => new[] { d.Day.Date.ToString("ddd, MMM d"), d.FoodText,
                    d.ActiveText, Nutrition.FormatCalories(d.Net), d.ProteinText }).ToArray();
                tables.Add(new(WorkoutDayInsights.Title,
                    $"{WorkoutDayInsights.Description}\nAverage net · {insights.Net.Value} · {insights.Net.Coverage}\n" +
                    $"Average protein · {insights.Protein.Value} · {insights.Protein.Coverage}",
                    ["Workout day", "Food", "Active", "Net", "Protein"], [110, 108, 108, 102, 100], rows));
            }
            if (Has(RecapSections.Nutrition))
            {
                tables.Add(new("Daily averages", WeeklyReport.CoverageDescription,
                    ["Nutrient", "Average", "Complete days"], [228, 150, 150],
                    weekly.Nutrients.Select(r => new[] { r.Name, r.Value, r.Coverage }).ToArray()));
                tables.Add(new("Week over week", string.Join("\n", new[] { weekly.TargetSummary, weekly.ComparisonSummary }.OfType<string>()),
                    ["Daily average", "Previous", "Change", "Days"], [184, 130, 132, 82],
                    weekly.Changes.Select(r => new[] { r.Name, r.PreviousValue, r.Change, r.Coverage }).ToArray()));
            }
            var health = weekly.Health.Where(r => r.Name != "Recorded activity" || Has(RecapSections.Workouts)).ToArray();
            if (Has(RecapSections.Health) && health.Length > 0)
                tables.Add(new("Health logs", WeeklyReport.HealthDescription,
                    ["Daily average", "Previous", "Selected", "Days"], [170, 145, 145, 68],
                    health.Select(r => new[] { r.Name, r.Previous, r.Current, r.Coverage }).ToArray()));
            if (Has(RecapSections.Water))
                tables.Add(new("Water", weekly.WaterSummary, ["Date", "Water logged"], [228, 300],
                    weekly.Water.Select(row => new[] { row.Date, row.Value }).ToArray()));
            if (Has(RecapSections.Weight))
                tables.Add(new("Weight", string.Join("\n", new[] { weekly.WeightSummary, weekly.WeightTarget, weekly.WeightGoalProgress }
                    .OfType<string>()), ["Date", "Weight check-in"], [228, 300],
                    weekly.Weights.Select(row => new[] { row.Date, row.Value }).ToArray()));
        }
        if (weekly == null && Has(RecapSections.Workouts))
        {
            var weeks = data.Weeks(mode);
            tables.Add(new("Workout consistency", "Saved sessions within the selected dates, including partial weeks.",
                ["Dates", "Active days", "Sessions", "Minutes"], [180, 120, 110, 118],
                weeks.Select(block =>
                {
                    var first = block.First().Date;
                    var last = block.Last().Date;
                    var saved = data.Workouts.Where(w => w.Day >= first && w.Day <= last).ToArray();
                    return new[] { $"{first:MMM d} – {last:MMM d}", $"{saved.Length}/{block.Count()}",
                        saved.Sum(w => w.Sessions).ToString(), $"{saved.Sum(w => w.Minutes):0.##}" };
                }).ToArray()));
        }
        if (tables.Count == 0) throw new InvalidOperationException("Select a section to include.");
        return new(weekly == null ? "Monthly review" : "Weekly health review", data.Period.Label,
            Has(RecapSections.Nutrition) ? data.FoodSummary : "", tables.ToArray());

        static ReviewTable Summary(string title, string note, RecapStat[] items) =>
            new(title, note, ["Measure", "Daily avg. / total", "Coverage", "Targets / sessions"], [118, 120, 104, 186],
                items.Select(s => new[] { s.Name, s.Value, s.Coverage, s.Goal }).ToArray());
    }

    private static void AddTargets(List<ReviewTable> tables, RecapData data, bool weekly, ReviewWeek mode, bool water)
    {
        var ranges = new List<IReadOnlyList<TrendDay>> { data.Days };
        if (!weekly && data.Days.Count > 7)
            ranges.AddRange(data.Weeks(mode).Select(group => group.ToArray()));
        static string Number(double? value) => value?.ToString("#,##0.##") ?? "—";
        string[] BudgetRow(IReadOnlyList<TrendDay> days)
        {
            var budget = CalorieBudget.ForPeriod(days);
            string coverage = $"{budget.LoggedDays}/{days.Count}";
            string label = days == data.Days ? (weekly ? "Week" : "Month to date") :
                $"{days[0].Date:MMM d} – {days[^1].Date:MMM d}";
            string difference = budget.LoggedDays == 0 ? "No logs" : budget.Target == null ? "Missing targets" :
                budget.Balance is not double left ? "Incomplete" : left == 0 ? "On target" :
                $"{Number(Math.Abs(left))} {(left > 0 ? "under" : "over")}";
            return [label, coverage, Number(budget.Target), budget.PartialDays > 0 ? "Incomplete" : Number(budget.Logged), difference];
        }
        tables.Add(new("Calorie budget", "Values in kcal. The target sums daily targets before activity adjustments. " +
            "Only logged food counts. Check days logged before comparing totals.",
            ["Period", "Days logged", "Target", "Logged", "Difference"], [118, 84, 86, 98, 142],
            ranges.Select(BudgetRow).ToArray()));

        string[] Row(TrendDay day)
        {
            var t = day.Plan.Targets;
            string[] values = [day.Date.ToString("ddd, MMM d"), Number(t.Calories), Number(t.Protein), Number(t.Carbs), Number(t.Fat)];
            return water ? [.. values, day.Plan.Water is int ml ? data.Unit.Format(ml) : "—"] : values;
        }
        string[] columns = ["Date", "Calories", "Protein", "Carbs", "Fat"];
        tables.Add(new("Daily target schedule", "Calories in kcal and macros in grams. A dash means no target for that date.",
            water ? [.. columns, "Water"] : columns, water ? [110, 83, 76, 72, 72, 115] : [132, 112, 98, 96, 90],
            data.Days.Select(Row).ToArray()));
    }
}
