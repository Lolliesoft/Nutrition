using System.Globalization;
using Microsoft.Data.Sqlite;

namespace NutritionDiary.Wpf;

public sealed partial class Store
{
    private const string LabFields = "id,day,test_name,result,unit,reference_range,source,decimal_separator,reported_critical";
    private const string OriginalLabResult = """
        id=$id AND day=$oldDay AND test_name=$oldTest AND result=$oldResult AND unit=$oldUnit
        AND reference_range=$oldRange AND source=$oldSource AND decimal_separator=$oldSeparator AND reported_critical=$oldCritical
        """;

    internal List<LabResult> LabResults(DateOnly date) => ReadLabs(
        $"SELECT {LabFields} FROM lab_results WHERE day=$day ORDER BY id", ("$day", ReportRange.Key(date)));

    internal List<LabResult> AllLabResults() =>
        ReadLabs($"SELECT {LabFields} FROM lab_results ORDER BY day DESC,id DESC");

    private List<LabResult> ReadLabs(string sql, params (string, object?)[] parameters)
    {
        using var command = Cmd(local, sql, parameters);
        using var row = command.ExecuteReader();
        var results = new List<LabResult>();
        while (row.Read())
            results.Add(new(row.GetInt64(0), HealthRecordDate(row.GetString(1)), row.GetString(2), row.GetString(3),
                row.GetString(4), row.GetString(5))
            {
                Source = row.GetString(6), DecimalSeparator = row.GetString(7), ReportedCritical = row.GetBoolean(8)
            });
        return results;
    }

    internal long SaveLabResult(LabResult lab, LabResult? original = null)
    {
        if (original is null) return SaveLabPanel([lab])[0];
        var clean = CleanLabResult(lab);
        if (Execute(local, $"""
            UPDATE lab_results SET day=$day,test_name=$test,result=$result,unit=$unit,
                reference_range=$range,source=$source,decimal_separator=$separator,reported_critical=$critical
            WHERE {OriginalLabResult}
            """, [.. LabParameters(clean), .. PreviousLabParameters(original)]) != 1)
            throw new InvalidOperationException("This lab result has changed or was removed. Reopen the record to refresh it.");
        return original.Id;
    }

    internal long[] SaveLabPanel(IReadOnlyList<LabResult> results)
    {
        var clean = results.Select(CleanLabResult).ToArray();
        using var transaction = local.BeginTransaction();
        var ids = new long[clean.Length];
        for (int i = 0; i < clean.Length; i++)
        {
            using var insert = Cmd(local, """
                INSERT INTO lab_results(day,test_name,result,unit,reference_range,source,decimal_separator,reported_critical)
                VALUES($day,$test,$result,$unit,$range,$source,$separator,$critical) RETURNING id
                """, LabParameters(clean[i]));
            insert.Transaction = transaction;
            ids[i] = (long)insert.ExecuteScalar()!;
        }
        transaction.Commit();
        return ids;
    }

    internal void RemoveLabResult(LabResult lab)
    {
        if (Execute(local, $"DELETE FROM lab_results WHERE {OriginalLabResult}", PreviousLabParameters(lab)) != 1)
            throw new InvalidOperationException("This lab result has changed or was removed. Reopen the record to refresh it.");
    }

    private static LabResult CleanLabResult(LabResult lab)
    {
        var clean = lab with
        {
            Test = lab.Test.Trim(), Result = lab.Result.Trim(), Unit = lab.Unit.Trim(), ReferenceRange = lab.ReferenceRange.Trim(),
            Source = lab.Source.Trim(),
            DecimalSeparator = lab.DecimalSeparator.Length == 0
                ? CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator : lab.DecimalSeparator
        };
        if (clean.Test.Length == 0 || clean.Result.Length == 0)
            throw new ArgumentException("Enter the lab test name and result.");
        if (clean.Test.Length > 120 || clean.Result.Length > 120 || clean.Unit.Length > 40 ||
            clean.ReferenceRange.Length > 160 || clean.Source.Length > 160)
            throw new ArgumentException("Use up to 120 characters for the test and result, 40 for the unit, and 160 for the range and source.");
        return clean;
    }

    private static (string, object?)[] LabParameters(LabResult lab) =>
    [
        ("$day", ReportRange.Key(lab.Date)), ("$test", lab.Test), ("$result", lab.Result), ("$unit", lab.Unit),
        ("$range", lab.ReferenceRange), ("$source", lab.Source), ("$separator", lab.DecimalSeparator), ("$critical", lab.ReportedCritical)
    ];

    private static (string, object?)[] PreviousLabParameters(LabResult lab) =>
    [
        ("$id", lab.Id), ("$oldDay", ReportRange.Key(lab.Date)), ("$oldTest", lab.Test), ("$oldResult", lab.Result),
        ("$oldUnit", lab.Unit), ("$oldRange", lab.ReferenceRange), ("$oldSource", lab.Source), ("$oldSeparator", lab.DecimalSeparator),
        ("$oldCritical", lab.ReportedCritical)
    ];
}
