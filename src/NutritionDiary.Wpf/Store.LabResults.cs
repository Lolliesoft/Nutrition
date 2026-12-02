namespace NutritionDiary.Wpf;

internal sealed record LabResult(long Id, DateOnly Date, string Test, string Result, string Unit, string ReferenceRange);

public sealed partial class Store
{
    internal List<LabResult> LabResults(DateOnly date)
    {
        using var command = Cmd(local, """
            SELECT id,test_name,result,unit,reference_range FROM lab_results WHERE day=$day ORDER BY id
            """, ("$day", ReportRange.Key(date)));
        using var row = command.ExecuteReader();
        var results = new List<LabResult>();
        while (row.Read()) results.Add(new(row.GetInt64(0), date, row.GetString(1), row.GetString(2), row.GetString(3), row.GetString(4)));
        return results;
    }

    internal long SaveLabResult(LabResult lab)
    {
        string test = lab.Test.Trim(), result = lab.Result.Trim(), unit = lab.Unit.Trim(), range = lab.ReferenceRange.Trim();
        if (test.Length == 0 || result.Length == 0) throw new ArgumentException("Enter the lab test name and result.");
        if (test.Length > 120 || result.Length > 120 || unit.Length > 40 || range.Length > 160)
            throw new ArgumentException("Use up to 120 characters for the test and result, 40 for the unit, and 160 for the lab’s reference range.");

        (string, object?)[] parameters = [("$day", ReportRange.Key(lab.Date)), ("$test", test), ("$result", result),
            ("$unit", unit), ("$range", range)];
        if (lab.Id == 0)
        {
            using var insert = Cmd(local, """
                INSERT INTO lab_results(day,test_name,result,unit,reference_range)
                VALUES($day,$test,$result,$unit,$range) RETURNING id
                """, parameters);
            return (long)insert.ExecuteScalar()!;
        }

        if (Execute(local, """
            UPDATE lab_results SET test_name=$test,result=$result,unit=$unit,reference_range=$range
            WHERE day=$day AND id=$id
            """, [.. parameters, ("$id", lab.Id)]) != 1)
            throw new InvalidOperationException("This lab result is no longer available.");
        return lab.Id;
    }

    internal void RemoveLabResult(LabResult lab) => Execute(local,
        "DELETE FROM lab_results WHERE id=$id AND day=$day", ("$id", lab.Id), ("$day", ReportRange.Key(lab.Date)));
}
