using Microsoft.Data.Sqlite;
using NutritionDiary.Wpf;

namespace CalorieContext.Mobile;

internal sealed record VisitOptions(DateOnly From, DateOnly Through, bool Nutrition = true, bool Weight = true,
    bool Activity = true, bool Biometrics = true, bool Labs = true, bool Medicines = true, bool History = true,
    bool Notes = false, bool Advisor = false, string Name = "")
{
    internal int Days => Through.DayNumber - From.DayNumber + 1;
    internal string? Error => Days is < 1 or > 366 ? "Choose a range of 1 to 366 days."
        : !(Nutrition || Weight || Activity || Biometrics || Labs || Medicines || History || Notes || Advisor)
        ? "Choose at least one section." : Name.Length > 64 || Name.Any(char.IsControl)
        ? "Use a single line of up to 64 characters for the name." : null;
    internal bool Includes(DateOnly date) => date >= From && date <= Through;
}

// Android PDF and on-screen preview share these immutable, already filtered rows.
// No live provider readings, document contents or references to the diary are passed to the exporter.
internal sealed record VisitRow(string Label, string Value, string Detail);
internal sealed record VisitSection(string Name, string Explanation, VisitRow[] Rows);
internal sealed record VisitReport(string Dates, string Person, VisitSection[] Sections)
{
    internal int Count => Sections.Sum(s => s.Rows.Length);
}

internal sealed partial class DiaryStore
{
    internal VisitReport ReadVisitReport(VisitOptions options, CancellationToken token = default)
    {
        if (options.Error is string error) throw new ArgumentException(error);
        token.ThrowIfCancellationRequested();
        using var db = Open();
        using var tx = db.BeginTransaction(deferred: true);
        using var command = db.CreateCommand();
        command.Transaction = tx;
        var sections = new List<VisitSection>();
        var start = options.From;
        var end = options.Through;
        static string Date(DateOnly day) => day.ToString("MMM d, yyyy");
        string Details(params string?[] values) => string.Join(" · ", values.Where(v => !string.IsNullOrWhiteSpace(v)));
        void Add(string heading, string info, IEnumerable<VisitRow> rows)
        {
            token.ThrowIfCancellationRequested();
            var list = rows.ToArray();
            if (list.Length != 0) sections.Add(new(heading, info, list));
        }

        if (options.Nutrition)
        {
            var byDay = ReadDiaryRange(db, tx, start, end).GroupBy(f => f.Day).ToArray();
            var rows = new List<VisitRow>();
            foreach (var field in NutritionQuality.Fields)
            {
                token.ThrowIfCancellationRequested();
                var complete = byDay.Select(g => LoggedNutrient.ForDay(g, field.Read))
                    .Where(n => n.IsComplete && n.Subtotal.HasValue).Select(n => n.Subtotal!.Value).ToArray();
                if (complete.Length == 0) continue;
                rows.Add(new(field.Name, DiaryTargets.Format(complete.Average(), field.Unit),
                    $"{complete.Length} of {byDay.Length} food days"));
            }
            var water = ReadWeekWater(db, tx, start, end);
            if (water.Count > 0) rows.Add(new("Water", $"{water.Average(w => w.Millilitres):N0} mL",
                $"{water.Count} days with water"));
            Add("Nutrition and water", $"Daily averages over recorded days. Food logged on {byDay.Length} of {options.Days} dates. Each nutrient needs values for every logged food that day. Unreported nutrients are omitted.", rows);
        }

        if (options.Weight)
        {
            var unit = ReadPreferredWeightUnit(db, tx);
            var weights = ReadWeights(db, tx, start, end);
            string change = weights.Count < 2 ? "" :
                $" Change from first to last check-in · {weights[^1].AmountIn(unit) - weights[0].AmountIn(unit):+0.##;-0.##;0} {WeightCheckIn.Symbol(unit)}.";
            Add("Weight", $"Recorded check-ins in the preferred unit.{change}",
                weights.Select(w => new VisitRow(Date(w.Day), w.Format(unit), $"Recorded as {w.Format(w.Unit)}")));
        }
        if (options.Activity)
        {
            var totals = ReadWeekCheckIns(db, tx, start, end).ActivityDays;
            Add("Activity", "Daily totals from saved activity check-ins, including imported workouts.",
                totals.Select(a => new VisitRow(Date(a.Day), $"{a.Minutes:0.##} min", "Logged activity")));
        }
        if (options.Biometrics)
        {
            var values = ReadBiometrics(db, tx, end, options.Days).Readings;
            Add("Biometrics", "Saved readings in their recorded units. Weight is listed separately when selected.",
                values.Where(b => b.Metric != BioMetric.Weight).Select(b => new VisitRow(
                    Date(b.Day) + "\n" + b.Time, $"{Measurement.For(b.Metric).Name}\n{b.Amount} {b.Unit}",
                    Details(b.Context, b.Pulse is double pulse ? $"Pulse {pulse:0} bpm" : null, options.Notes ? b.Note : null))));
        }
        if (options.Labs)
        {
            Add("Lab results", "Values and reference ranges as entered. Critical flags come from the recorded lab result.",
                ReadLabResults(command).Where(l => options.Includes(l.Day)).Select(l => new VisitRow(
                    Date(l.Day) + "\n" + l.Test, l.DisplayValue, Details(l.HasReferenceRange ? l.ReferenceText : null, l.Source))));
        }
        if (options.Medicines)
        {
            Add("Medication changes", "Recorded changes during the selected period.",
                ReadMedicationChanges(command).Where(c => options.Includes(c.Day)).Select(c => new VisitRow(
                    Date(c.Day), c.Name, Details(MedicationChange.KindLabel(c.Kind), options.Notes ? c.Notes : null))));
            var doses = new List<VisitRow>();
            for (int d = end.DayNumber; d >= start.DayNumber; d--)
            {
                token.ThrowIfCancellationRequested();
                doses.AddRange(ReadMedicationLogs(db, tx, DateOnly.FromDayNumber(d)).Select(m => new VisitRow(
                    Details(Date(m.Day), m.TimeTaken?.ToString("t")), m.Name, m.Amount ?? "Amount unspecified")));
            }
            Add("Medications and supplements", "Diary entries only. These records do not establish a current prescription list.", doses);
        }
        if (options.History)
        {
            var events = HealthSchedule.Occurrences(ReadHealthEvents(command), new(start, end), TimeZoneInfo.Local);
            Add("Health schedule", "Scheduled events in local time. Attendance is unconfirmed.",
                events.Where(e => options.Includes(e.FirstDate)).Select(e => new VisitRow(
                    Date(e.FirstDate) + "\n" + e.TimeLabel, e.Title, Details(e.KindLabel, options.Notes ? e.Event.Notes : null))));
            Add("Health documents", "Titles only. Attachments are excluded.",
                ReadHealthDocuments(command).Where(d => options.Includes(d.Day)).Select(d =>
                    new VisitRow(Date(d.Day), d.Title, "Saved document")));
        }
        if (options.Advisor)
        {
            var current = ReadHealthAdvisorSettings(db, tx);
            var rows = new List<VisitRow>();
            if (current.Sodium.Enabled) rows.Add(new("Sodium", "Enabled", current.Sodium.Target is double salt ? $"{salt:G} mg" : ""));
            if (current.SaturatedFat.Enabled) rows.Add(new("Saturated fat", "Enabled", current.SaturatedFat.Target is double fat ? $"{fat:G} g" : ""));
            if (current.MealCarbs.Enabled) rows.Add(new("Carbs by meal", "Enabled", current.MealCarbs.Target is double carbs ? $"{carbs:G} g" : ""));
            if (current.Kidney.Enabled) rows.Add(new("Kidney checks", "Enabled", string.Join("\n",
                current.Kidney.Nutrients.Where(n => n.Maximum.HasValue).Select(n => $"{n.Nutrient.DisplayName} {n.Maximum:G} {n.Nutrient.Unit}"))));
            if (current.Care.Conditions != CareCondition.None) rows.Add(new("Care plans", "Selected", current.Care.Conditions.ToString()));
            if (current.Labels.Allergens != 0) rows.Add(new("Allergen checks", "Selected", current.Labels.Allergens.ToString()));
            if (current.Labels.Gluten) rows.Add(new("Gluten checks", "Enabled", ""));
            Add("Current Health Advisor checks", "Current user selections, independent of report dates. These are not confirmed diagnoses.", rows);
        }
        if (options.Notes)
        {
            var notes = new List<VisitRow>();
            for (int d = end.DayNumber; d >= start.DayNumber; d--)
            {
                token.ThrowIfCancellationRequested();
                var date = DateOnly.FromDayNumber(d);
                if (ReadDiaryNote(db, tx, date) is string text) notes.Add(new(Date(date), "Diary", text));
            }
            Add("Diary notes", "Personal comments from the selected dates.", notes);
        }
        return new(start == end ? Date(end) : $"{Date(start)} - {Date(end)}", options.Name.Trim(), sections.ToArray());
    }
}
