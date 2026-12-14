using System.Printing;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using CalorieContext.Core;

namespace NutritionDiary.Wpf;

internal sealed class DiaryPrintDay(DateOnly date)
{
    public DateOnly Date { get; } = date;
    public List<DiaryEntry> Entries { get; } = [];
    public List<Exercise> Exercises { get; } = [];
    public double? Water { get; set; }
}

internal sealed record DiaryPrintOptions(
    ReportRange Range, IReadOnlyList<DiaryNutrient> Columns, SnackLayout Snacks, bool SummaryOnly,
    bool SkipEmpty, bool Exercise, bool Water, bool Landscape, bool A4)
{
    static double Millimeters(double size) => size * 96 / 25.4;
    public Size PaperSize
    {
        get
        {
            var size = A4 ? new Size(Millimeters(210), Millimeters(297)) : new Size(8.5 * 96, 11 * 96);
            return Landscape ? new Size(size.Height, size.Width) : size;
        }
    }

    public void Apply(PrintTicket ticket)
    {
        ticket.PageMediaSize = new PageMediaSize(A4 ? PageMediaSizeName.ISOA4 : PageMediaSizeName.NorthAmericaLetter);
        ticket.PageOrientation = Landscape ? PageOrientation.Landscape : PageOrientation.Portrait;
    }

    public bool HasData(DiaryPrintDay day) =>
        day.Entries.Count > 0 || (Exercise && day.Exercises.Count > 0) || (Water && day.Water.HasValue);
}

internal sealed class DiaryPrintDocument : DocumentPaginator
{
    const double Margin = 44;
    const double MastheadHeight = 96;
    const double FooterHeight = 30;
    const double TableHeaderHeight = 38;
    static readonly FontFamily PrintFont = new("Segoe UI");
    static readonly Brush Muted = Gray(78), Rule = Gray(190), Tint = Gray(241);

    enum LineKind { Total, Section, Item, Detail }
    sealed record Line(LineKind Kind, string Label, string Detail, Nutrients? Values = null, string? Group = null,
        DiaryFibreTotal? Fibre = null);
    sealed record PageSpan(int Start, DateOnly Date, bool Continued = false, IReadOnlyList<Line>? Lines = null);

    readonly DiaryPrintOptions options;
    readonly List<PageSpan> spans = [];
    readonly double[] columnWidths;
    readonly double contentWidth, bodyHeight;
    int pageCount;

    public DiaryPrintDocument(DiaryPrintOptions options, IReadOnlyList<DiaryPrintDay> days)
    {
        this.options = options;
        contentWidth = PageSize.Width - 2 * Margin;
        bodyHeight = PageSize.Height - 2 * Margin - MastheadHeight - FooterHeight - TableHeaderHeight;
        var weight = options.Columns.Sum(nutrient => nutrient.MinimumWidth);
        columnWidths = options.Columns.Select(nutrient =>
            Math.Min(98, (contentWidth - 180) * nutrient.MinimumWidth / weight)).ToArray();

        int nextDate = options.Range.Start.DayNumber;
        foreach (var day in days.Where(day => options.Range.Contains(day.Date) && options.HasData(day)).OrderBy(day => day.Date))
        {
            AddEmptyDays(nextDate, day.Date.DayNumber);
            AddDay(day);
            nextDate = day.Date.DayNumber + 1;
        }
        AddEmptyDays(nextDate, options.Range.End.DayNumber + 1);
    }

    public override bool IsPageCountValid => true;
    public override int PageCount => pageCount;
    public override Size PageSize
    {
        get => options.PaperSize;
        set { } // The paper settings fix the page dimensions and pagination.
    }
    public override IDocumentPaginatorSource? Source => null;

    void AddEmptyDays(int start, int end)
    {
        if (options.SkipEmpty || start >= end) return;
        spans.Add(new(pageCount, DateOnly.FromDayNumber(start)));
        pageCount += end - start;
    }

    void AddDay(DiaryPrintDay day)
    {
        var lines = DayLines(day);
        double[] heights = lines.Select(MeasureLine).ToArray();
        var page = new List<Line>();
        double remaining = bodyHeight;
        bool continued = false;

        for (int i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            bool keepWithNext = line.Kind == LineKind.Section && i + 1 < lines.Count &&
                lines[i + 1].Group == line.Label;
            double needed = heights[i] + (keepWithNext ? heights[i + 1] : 0);
            if (page.Count > 0 && needed > remaining)
            {
                spans.Add(new(pageCount++, day.Date, continued, page));
                page = [];
                remaining = bodyHeight;
                continued = true;
                if (line.Group is { } group)
                {
                    var heading = new Line(LineKind.Section, group + " (continued)", "");
                    page.Add(heading);
                    remaining -= MeasureLine(heading);
                }
            }
            page.Add(line);
            remaining -= heights[i];
        }
        spans.Add(new(pageCount++, day.Date, continued, page));
    }

    List<Line> DayLines(DiaryPrintDay? day)
    {
        var entries = day?.Entries ?? [];
        var total = entries.Count > 0 ? Nutrients.Sum(entries.Select(entry => entry.Nutrition)) : null;
        var lines = new List<Line> { new(LineKind.Total, "Daily total", entries.Count == 0 ? "No food entries" : "", total,
            Fibre: total is null ? null : DiaryFibreTotal.From(entries)) };

        if (!options.SummaryOnly)
        {
            foreach (var section in DiaryMeals.Group(entries, options.Snacks).Where(section => section.Entries.Count > 0))
            {
                lines.Add(new(LineKind.Section, section.Name, "", section.Total, Fibre: section.Fibre));
                foreach (var entry in section.Entries)
                {
                    string portion = $"{DiaryNutrient.Format(entry.Quantity)} × {entry.Serving}";
                    if (section.Combined) portion += $"  ·  {entry.Meal}";
                    lines.Add(new(LineKind.Item, entry.Name, portion, entry.Nutrition, section.Name));
                }
            }
        }

        if (options.Exercise)
        {
            var exercises = day?.Exercises ?? [];
            double? logged = exercises.Count > 0 ? Exercise.TotalLoggedCalories(exercises) : null;
            string summary = logged.HasValue
                ? $"{DiaryNutrient.Format(exercises.Sum(exercise => exercise.Minutes))} min  ·  {DiaryNutrient.Format(logged)} Calories logged"
                : "No exercise entries";
            var net = EnergyBalance.Net(total?.Calories, logged ?? 0);
            lines.Add(new(LineKind.Section, "Exercise",
                $"{summary}  ·  {DiaryNutrient.Format(net)} net logged Calories"));
            if (!options.SummaryOnly)
                foreach (var exercise in exercises)
                    lines.Add(new(LineKind.Detail, exercise.Name,
                        $"{DiaryNutrient.Format(exercise.Minutes)} min  ·  {DiaryNutrient.Format(exercise.LoggedCalories)} Cal  ·  {exercise.SourceLabel}",
                        Group: "Exercise"));
        }

        if (options.Water)
            lines.Add(new(LineKind.Section, "Water", day?.Water is double cups ? $"{cups:0.###} {(cups == 1 ? "cup" : "cups")}" : "—"));
        return lines;
    }

    public override DocumentPage GetPage(int pageNumber)
    {
        if (pageNumber < 0 || pageNumber >= PageCount) return DocumentPage.Missing;
        var span = FindSpan(pageNumber);
        DateOnly date = span.Date.AddDays(pageNumber - span.Start);
        var size = PageSize;
        var page = new Grid { Width = size.Width, Height = size.Height, Background = Brushes.White };
        TextElement.SetFontFamily(page, PrintFont);
        TextElement.SetForeground(page, Brushes.Black);
        var content = new Grid { Margin = new Thickness(Margin) };
        page.Children.Add(content);
        content.RowDefinitions.Add(new RowDefinition { Height = new GridLength(MastheadHeight) });
        content.RowDefinitions.Add(new RowDefinition { Height = new GridLength(TableHeaderHeight) });
        content.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        content.RowDefinitions.Add(new RowDefinition { Height = new GridLength(FooterHeight) });

        var masthead = new StackPanel();
        masthead.Children.Add(Text("CalorieContext", 11, FontWeights.SemiBold, Muted));
        var title = Text("Food diary", 29, FontWeights.SemiBold);
        title.Margin = new Thickness(0, 4, 0, 4);
        masthead.Children.Add(title);
        masthead.Children.Add(Text(date.ToString("D") + (span.Continued ? "  ·  Continued" : ""), 13, FontWeights.Normal));
        content.Children.Add(masthead);

        var header = TableHeader();
        Grid.SetRow(header, 1);
        content.Children.Add(header);

        var body = new StackPanel { ClipToBounds = true };
        Grid.SetRow(body, 2);
        var lines = span.Lines ?? DayLines(null);
        foreach (var line in lines) body.Children.Add(RenderLine(line));
        content.Children.Add(body);

        var footer = new DockPanel { LastChildFill = true };
        var counter = Text($"Page {pageNumber + 1:N0} of {PageCount:N0}", 10, FontWeights.Normal, Muted);
        DockPanel.SetDock(counter, Dock.Right);
        footer.Children.Add(counter);
        string legend = options.Columns.Count > 0 || options.Water || options.Exercise ? "—  Value unavailable" : "";
        if (options.Columns.Any(column => column.Index == DiaryNutrient.FibreIndex) && lines.Any(line => line.Fibre?.IsPartial == true))
            legend += "   * Partial fibre subtotal";
        footer.Children.Add(Text(legend, 10, FontWeights.Normal, Muted));
        var rule = new Border
        {
            BorderBrush = Rule, BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(0, 9, 0, 0), Child = footer
        };
        Grid.SetRow(rule, 3);
        content.Children.Add(rule);

        page.Measure(size);
        page.Arrange(new Rect(size));
        page.UpdateLayout();
        return new DocumentPage(page, size, new Rect(size), new Rect(Margin, Margin, contentWidth, size.Height - 2 * Margin));
    }

    PageSpan FindSpan(int pageNumber)
    {
        int low = 0, high = spans.Count - 1;
        while (low < high)
        {
            int middle = low + (high - low + 1) / 2;
            if (spans[middle].Start <= pageNumber) low = middle;
            else high = middle - 1;
        }
        return spans[low];
    }

    Border TableHeader()
    {
        var grid = TableGrid();
        grid.Children.Add(Text(options.SummaryOnly ? "Summary" : "Food / serving", 11, FontWeights.SemiBold));
        for (int i = 0; i < options.Columns.Count; i++)
        {
            var nutrient = options.Columns[i];
            string label = nutrient.ShortName;
            if (nutrient.Unit.Length > 0) label += $"\n({nutrient.Unit})";
            AddNumber(grid, i + 1, label, 10, FontWeights.SemiBold);
        }
        return new Border { Background = Tint, Padding = new Thickness(7, 4, 3, 4), Child = grid };
    }

    double MeasureLine(Line line)
    {
        var visual = RenderLine(line);
        TextElement.SetFontFamily(visual, PrintFont);
        visual.Measure(new Size(contentWidth, double.PositiveInfinity));
        return Math.Ceiling(visual.DesiredSize.Height);
    }

    Border RenderLine(Line line)
    {
        bool detail = line.Kind is LineKind.Item or LineKind.Detail;
        var weight = detail ? FontWeights.Normal : FontWeights.SemiBold;
        var label = new StackPanel { Margin = new Thickness(detail ? 7 : 0, 0, 0, 0) };
        label.Children.Add(Text(line.Label, 12, weight, maxHeight: 82));
        if (line.Detail.Length > 0)
            label.Children.Add(Text(line.Detail, 10, FontWeights.Normal, Muted, 58));

        var grid = TableGrid();
        grid.Children.Add(label);
        if (line.Values != null || line.Kind == LineKind.Total)
        {
            var values = line.Values?.DiaryValues();
            for (int i = 0; i < options.Columns.Count; i++)
            {
                int index = options.Columns[i].Index;
                string amount = index == DiaryNutrient.FibreIndex && line.Fibre is { } fibre
                    ? fibre.Display : DiaryNutrient.Format(values?[index]);
                AddNumber(grid, i + 1, amount, 11, weight);
            }
        }
        else Grid.SetColumnSpan(label, grid.ColumnDefinitions.Count);

        return new Border
        {
            Child = grid, Padding = new Thickness(7, 5, 3, 5), BorderThickness = new Thickness(0, 0, 0, 0.5),
            BorderBrush = Rule, Background = line.Kind == LineKind.Total ? Tint : Brushes.White
        };
    }

    Grid TableGrid()
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        foreach (double width in columnWidths)
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(width) });
        return grid;
    }

    static void AddNumber(Grid grid, int column, string value, double size, FontWeight weight)
    {
        var text = Text(value, size, weight, maxHeight: 48);
        text.TextAlignment = TextAlignment.Right;
        text.Margin = new Thickness(2, 0, 5, 0);
        Grid.SetColumn(text, column);
        grid.Children.Add(text);
    }

    static TextBlock Text(string value, double size, FontWeight weight, Brush? brush = null, double maxHeight = double.PositiveInfinity) =>
        new()
        {
            Text = value, FontSize = size, FontWeight = weight, Foreground = brush ?? Brushes.Black,
            TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis, MaxHeight = maxHeight
        };

    static Brush Gray(byte shade)
    {
        var brush = new SolidColorBrush(Color.FromRgb(shade, shade, shade));
        brush.Freeze();
        return brush;
    }
}
