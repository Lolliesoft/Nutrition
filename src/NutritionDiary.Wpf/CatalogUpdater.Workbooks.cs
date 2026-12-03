using System.Globalization;
using System.IO;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;

namespace NutritionDiary.Wpf;

public static partial class CatalogUpdater
{
    private static string[] WorkbookStrings(WorkbookPart workbook) =>
        workbook.SharedStringTablePart?.SharedStringTable.Elements<SharedStringItem>().Select(item => item.InnerText).ToArray() ?? [];

    private static string[] WorkbookColumns(Dictionary<string, string> header, string source, params string[] names) =>
        names.Select(name => header.SingleOrDefault(column =>
            string.Join(" ", column.Value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
                .Equals(name, StringComparison.OrdinalIgnoreCase)).Key
            ?? throw new InvalidDataException($"The {source} workbook is missing the '{name}' column.")).ToArray();

    private static IEnumerable<Dictionary<string, string>> WorkbookRows(WorkbookPart workbook, string sheetName,
        string source, string[] strings, CancellationToken cancellation)
    {
        var sheet = workbook.Workbook.Sheets?.Elements<Sheet>().SingleOrDefault(s => s.Name?.Value == sheetName);
        if (sheet?.Id?.Value is not string relationship || workbook.GetPartById(relationship) is not WorksheetPart part ||
            part.Worksheet.GetFirstChild<SheetData>() is not SheetData data)
            throw new InvalidDataException($"The {source} workbook is missing the '{sheetName}' worksheet.");

        foreach (var row in data.Elements<Row>())
        {
            cancellation.ThrowIfCancellationRequested();
            var values = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var cell in row.Elements<Cell>())
            {
                if (cell.CellReference?.Value is not string address) continue;
                var type = cell.DataType?.Value;
                if (type == CellValues.Error || type == CellValues.Boolean) continue;
                string? value = cell.CellValue?.Text;
                if (type == CellValues.InlineString) value = cell.InlineString?.InnerText;
                if (type == CellValues.SharedString)
                {
                    if (!int.TryParse(value, NumberStyles.None, Inv, out int index) || index >= strings.Length)
                        throw new InvalidDataException($"The {source} workbook contains an invalid string reference at {address}.");
                    value = strings[index];
                }
                if (value is not null)
                    values.Add(new string(address.TakeWhile(char.IsAsciiLetterUpper).ToArray()), value.Trim());
            }
            yield return values;
        }
    }
}
