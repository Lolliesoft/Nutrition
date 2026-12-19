namespace CalorieContext.Mobile;

internal sealed record ReviewTable(string Name, string Note, string[] Labels, int[] Widths, string[][] Rows);

// Build the document from allowed sections only. The renderer never receives
// the original diary, a raw watch reading or any unselected data.
internal sealed record ReviewDocument(string Title, string Dates, string Subtitle, ReviewTable[] Tables)
{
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
}
