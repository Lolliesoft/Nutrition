using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using CalorieContext.Core;
using Microsoft.Data.Sqlite;
using Microsoft.Win32;
using static NutritionDiary.Wpf.CalendarReading;

namespace NutritionDiary.Wpf;

public sealed partial class Store
{
    internal SqliteConnection TargetDatabase => local;
    internal CalendarDay TargetsFor(string key) => WindowsTargetCalendar.ForDate(local,
        DateOnly.ParseExact(key, "yyyy-MM-dd", CultureInfo.InvariantCulture));
}

internal partial class TargetPlannerWindow : Window
{
    private readonly SqliteConnection database;
    private TargetSnapshot snapshot = null!;
    private ScheduledValues? loaded;
    private bool updating;
    private NutritionComparison? monthly;
    internal DateOnly? DiaryDate { get; private set; }
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.Today);
    private CalendarDay Selection => snapshot.Selected;
    private bool Weekly => FullWeek.IsChecked == true;
    private ScheduledTarget? Current => Weekly ? Selection.Week : Selection.Day;
    private DateOnly Start => Current?.Start ?? Selection.Date;
    private int WeekCount => (Duration.SelectedIndex + 1) * 4;

    internal TargetPlannerWindow(Window? owner, SqliteConnection connection, DateOnly initial, bool openBudget = false)
    {
        database = connection;
        InitializeComponent();
        Owner = owner;
        TrendMetric.ItemsSource = WindowsTargetCalendar.Metrics;
        Duration.ItemsSource = new[] { "4 weeks", "8 weeks", "12 weeks" };
        TrendMetric.SelectedIndex = Duration.SelectedIndex = 0;
        var lengths = Enumerable.Range(1, TargetRecurrence.MaxWeeks)
            .Select(i => i == 1 ? "1 week" : $"{i} weeks").ToArray();
        TransferLength.ItemsSource = RepeatCount.ItemsSource = lengths;
        TransferLength.SelectedIndex = RepeatCount.SelectedIndex = 0;
        ShowDate(initial);
        if (openBudget) Sections.SelectedIndex = 1;
    }

    private void ShowDate(DateOnly date, string? message = null, DateOnly? periodStart = null)
    {
        updating = true;
        try
        {
            snapshot = WindowsTargetCalendar.Snapshot(database, date, periodStart);
            Month.Text = date.ToString("MMMM yyyy");
            Back.IsEnabled = date.Year > 1 || date.Month > 1;
            Forward.IsEnabled = date.Year < 9999 || date.Month < 12;
            CalendarCells.Children.Clear();
            foreach (var day in new[] { "M", "T", "W", "T", "F", "S", "S" })
                CalendarCells.Children.Add(new TextBlock { Text = day, HorizontalAlignment = HorizontalAlignment.Center,
                    FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 3, 0, 5) });
            int offset = ((int)snapshot.Month[0].Date.DayOfWeek + 6) % 7;
            for (int i = 0; i < offset; i++) CalendarCells.Children.Add(new Border());
            foreach (var cell in snapshot.Month)
            {
                var button = new Button
                {
                    Content = cell.Date.Day.ToString() + (cell.Day == null ? "" : " •"),
                    ToolTip = $"{cell.Date:D}\n{cell.Effective.Summary}",
                    Padding = new Thickness(0), Margin = new Thickness(1), MinWidth = 0, Height = 32
                };
                System.Windows.Automation.AutomationProperties.SetName(button, button.ToolTip.ToString());
                if (cell.Date == date) button.SetResourceReference(StyleProperty, "Primary");
                else if (cell.Week != null) button.SetResourceReference(BackgroundProperty, "HeadingBackground");
                if (cell.Date == Today) button.FontWeight = FontWeights.Bold;
                button.Click += (_, _) => Run(() => ShowDate(cell.Date));
                CalendarCells.Children.Add(button);
            }
            var values = Selection.Effective;
            var macros = values.Targets;
            SelectedDateLabel.Text = date.ToString("ddd, MMM d, yyyy");
            TotalCalories.Text = $"{Format(macros.Calories)} kcal";
            Macros.Text = $"Protein {Format(macros.Protein)} g · Carbs {Format(macros.Carbs)} g · Fat {Format(macros.Fat)} g";
            Water.Text = $"Water   {Format(values.Water)} mL";
            Sources.Text = $"Nutrition · {Selection.NutritionSource}     Water · {Selection.WaterSource}";
            Templates.ItemsSource = snapshot.Templates;
            if (snapshot.Templates.Length > 0) Templates.SelectedIndex = 0;
            UndoChange.IsEnabled = snapshot.LastChange?.Editable(Today) == true;
            Destination.DisplayDateStart = Today.AddDays(1).ToDateTime(TimeOnly.MinValue);
            Destination.SelectedDate = null;
            MoveDates.IsChecked = false;
            CopyDates.IsChecked = true;
            UpdateTransfer();
            RenderEditor();
            var week = snapshot.Current;
            WeekHeading.Text = week.Period;
            Balance.Text = CalendarWeek.BalanceText(week.Balance);
            BudgetDetail.Text = $"{Format(week.Logged)} kcal logged  /  {Format(week.Budget)} kcal target  ·  {week.LoggedDays}/7 days logged";
            Projection.Text = week.HasDrafts ? $"With {Format(week.Planned)} kcal planned · {CalendarWeek.BalanceText(week.Projection)}" :
                "No unlogged meal drafts";
            WeekNote.Text = (Selection.Week?.Start == week.Start ? "Custom week." :
                week.Start.DayOfWeek == DayOfWeek.Monday ? "Monday through Sunday." : "Selected trend week.") +
                " A dash means missing or incomplete data.";
            DrawBudget(week);
            DrawTrends();
            monthly = null;
            RefreshReport();
            ShowStatus(message ?? "Use File → Encrypted diary transfer to exchange schedules or templates with Android.");
        }
        finally { updating = false; }
    }

    private void RenderEditor()
    {
        var last = Start.DayNumber > DateOnly.MaxValue.DayNumber - 6 ? DateOnly.MaxValue : Start.AddDays(6);
        PlanHeading.Text = Weekly ? $"Week · {Start:MMM d} – {last:MMM d, yyyy}" : $"Day · {Start:ddd, MMM d, yyyy}";
        RepeatCount.SelectedIndex = 0;
        DayPattern.Visibility = Weekly ? Visibility.Collapsed : Visibility.Visible;
        DayChecks.Children.Clear();
        for (int i = 0; !Weekly && i < 7 && Start.DayNumber + i <= DateOnly.MaxValue.DayNumber; i++)
        {
            var date = Start.AddDays(i);
            var box = new CheckBox { Content = date.ToString("ddd"), IsChecked = i == 0, Margin = new Thickness(0, 3, 0, 3) };
            System.Windows.Automation.AutomationProperties.SetName(box, date.ToString("dddd, MMM d"));
            box.Click += PatternChanged;
            DayChecks.Children.Add(box);
        }
        UpdatePattern();
        EditHint.Text = !SaveTargets.IsEnabled ? "You can edit days from today and weeks that start in the future." :
            Current == null ? "Enter an override or use a saved template." :
            Weekly ? "Editing this entire week keeps individual day overrides." : "Editing the selected day leaves the rest of the week unchanged.";
        Populate(Current?.Values);
    }

    private void Populate(ScheduledValues? values)
    {
        loaded = values;
        Calories.Text = values?.Targets.Calories?.ToString() ?? "";
        Protein.Text = values?.Targets.Protein?.ToString() ?? "";
        Carbs.Text = values?.Targets.Carbs?.ToString() ?? "";
        Fat.Text = values?.Targets.Fat?.ToString() ?? "";
        WaterMl.Text = values?.Water?.ToString() ?? "";
    }

    private ScheduledValues ReadForm()
    {
        static double? Amount(TextBox field, string label)
        {
            if (string.IsNullOrWhiteSpace(field.Text)) return null;
            if (double.TryParse(field.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out double amount)
                && DiaryTargetTransfer.IsValidAmount(amount)) return amount;
            throw new ArgumentException($"Enter a positive number for {label} or clear it.");
        }
        int? ml = null;
        if (!string.IsNullOrWhiteSpace(WaterMl.Text))
        {
            if (!int.TryParse(WaterMl.Text, out int value) || value is < 1 or > 9999)
                throw new ArgumentException("Enter whole millilitres from 1 to 9,999.");
            ml = value;
        }
        var targets = new ScheduledMacros(Amount(Calories, "calories"), Amount(Protein, "protein"), Amount(Carbs, "carbs"), Amount(Fat, "fat"));
        if (!targets.Any && ml == null) throw new ArgumentException("Enter nutrition or water targets first.");
        return new(targets, ml, loaded?.Targets == targets ? loaded.Split : null);
    }

    private int Mask => Weekly ? 1 : DayChecks.Children.OfType<CheckBox>()
        .Select((box, i) => box.IsChecked == true ? 1 << i : 0).Sum();

    private void Preset_Click(object sender, RoutedEventArgs e)
    {
        int mask = sender == EveryDay ? 127 : TargetRecurrence.Preset(Start, sender == Weekends);
        for (int i = 0; i < DayChecks.Children.Count; i++)
            ((CheckBox)DayChecks.Children[i]).IsChecked = (mask & 1 << i) != 0;
        UpdatePattern();
    }

    private void PatternChanged(object sender, RoutedEventArgs e)
    {
        if (snapshot != null && !updating) UpdatePattern();
    }

    private void UpdatePattern()
    {
        try
        {
            var dates = TargetRecurrence.Dates(Start, RepeatCount.SelectedIndex + 1, Mask, Weekly);
            var last = Weekly ? dates[^1].AddDays(6) : dates[^1];
            RepeatSummary.Text = $"{dates.Length} {(Weekly ? "week" : "day")}{(dates.Length == 1 ? "" : "s")} · {dates[0]:MMM d, yyyy} – {last:MMM d, yyyy}";
            SaveTargets.IsEnabled = Weekly ? dates[0] > Today : dates[0] >= Today;
            ClearTargets.IsEnabled = SaveTargets.IsEnabled && (dates.Length > 1 || dates[0] != Start || Current != null);
        }
        catch (ArgumentException ex)
        {
            RepeatSummary.Text = ex.Message;
            SaveTargets.IsEnabled = ClearTargets.IsEnabled = false;
        }
    }

    private void Change(bool remove)
    {
        var review = CalendarEdits.Plan(database, Start, Weekly, remove ? null : ReadForm(),
            RepeatCount.SelectedIndex + 1, Mask, Today);
        if (review.Ranges[0].First == Start && review.Ranges[0].Items.SingleOrDefault(t =>
            t.Start == Start && t.Week == Weekly) != Current)
            throw new InvalidOperationException("The selected override changed. Reopen the calendar.");
        Review(review, Selection.Date);
    }

    private void UpdateTransfer()
    {
        int days = 7 * (1 + TransferLength.SelectedIndex);
        var source = Selection.Date;
        OriginalRange.Text = source.DayNumber + days - 1 <= DateOnly.MaxValue.DayNumber
            ? $"From {source:MMM d, yyyy} – {source.AddDays(days - 1):MMM d, yyyy}" : "Choose an earlier start.";
        NewRange.Text = Destination.SelectedDate is DateTime target &&
            DateOnly.FromDateTime(target).DayNumber + days - 1 <= DateOnly.MaxValue.DayNumber
            ? $"To {target:MMM d, yyyy} – {target.AddDays(days - 1):MMM d, yyyy}" : "Choose a valid start date.";
    }

    private void TransferChanged(object sender, SelectionChangedEventArgs e)
    {
        if (snapshot != null && !updating) UpdateTransfer();
    }

    private void Transfer_Click(object sender, RoutedEventArgs e) => Run(() =>
    {
        if (Destination.SelectedDate is not DateTime target) throw new ArgumentException("Choose a destination date.");
        var to = DateOnly.FromDateTime(target);
        Review(CalendarEdits.Transfer(database, Selection.Date, to, TransferLength.SelectedIndex + 1,
            MoveDates.IsChecked == true, Today), to);
    });

    private void Undo_Click(object sender, RoutedEventArgs e) => Run(() =>
        Review(CalendarEdits.Undo(database, Today), Selection.Date));

    private void Review(CalendarEdits change, DateOnly focus)
    {
        if (new ScheduleConfirmWindow(this, change).ShowDialog() != true) return;
        change.Commit(database, Today);
        ShowDate(focus, change.UndoId == null ? "Schedule saved. Use Undo change to restore the previous dates." :
            "Last change undone.");
    }

    private ScheduledTarget SelectedTemplate => Templates.SelectedItem as ScheduledTarget ??
        throw new ArgumentException("Select a template first.");

    private void SaveTemplate_Click(object sender, RoutedEventArgs e) => Run(() =>
    {
        var name = TemplateName.Text.Trim();
        if (!ScheduledTarget.ValidName(name)) throw new ArgumentException("Enter a template name of 1–40 characters.");
        var item = new ScheduledTarget(null, false, name, ReadForm());
        var old = snapshot.Templates.FirstOrDefault(t => name.Equals(t.Template, StringComparison.OrdinalIgnoreCase));
        if (old != null && !Confirm($"Replace “{old.Template}”?")) return;
        WindowsTargetCalendar.Save(database, item, old, false, Today);
        UpdateTemplates(name);
        TemplateName.Clear();
    });

    private void UpdateTemplates(string? selected)
    {
        snapshot = WindowsTargetCalendar.Snapshot(database, Selection.Date, snapshot.Current.Start);
        Templates.ItemsSource = snapshot.Templates;
        ShowStatus("Templates updated. Your scheduled dates are unchanged.");
        Templates.SelectedItem = snapshot.Templates.FirstOrDefault(t => string.Equals(t.Template, selected, StringComparison.OrdinalIgnoreCase))
            ?? snapshot.Templates.FirstOrDefault();
    }

    private bool Confirm(string question) => MessageBox.Show(this, question, "Target templates", MessageBoxButton.YesNo,
        MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;

    private void DeleteTemplate_Click(object sender, RoutedEventArgs e) => Run(() =>
    {
        var item = SelectedTemplate;
        if (!Confirm($"Delete “{item.Template}”? Scheduled dates will remain unchanged.")) return;
        WindowsTargetCalendar.Save(database, item, item, true, Today);
        UpdateTemplates(null);
    });

    private void Use_Click(object sender, RoutedEventArgs e) => Run(() =>
    {
        Populate(SelectedTemplate.Values);
        ShowStatus("Template loaded. Review targets to apply them to the calendar.");
    });

    private void DrawBudget(CalendarWeek week)
    {
        Results.Children.Clear();
        AddRow(null, "Date", "Target", "Logged", "Planned", "Water (mL)");
        foreach (var day in week.Days)
            AddRow(day, day.DayText, day.GoalText, day.LoggedText, day.DraftText, day.WaterText);

        void AddRow(CalendarReading? day, params string[] values)
        {
            var grid = new Grid();
            foreach (var width in new[] { 1.35, .85, .9, .95, 1.65 })
                grid.ColumnDefinitions.Add(new() { Width = new GridLength(width, GridUnitType.Star) });
            for (int i = 0; i < values.Length; i++)
            {
                var label = new TextBlock
                {
                    Text = values[i], TextWrapping = TextWrapping.Wrap,
                    TextAlignment = i == 0 ? TextAlignment.Left : TextAlignment.Right,
                    FontWeight = day == null || i == 0 ? FontWeights.SemiBold : FontWeights.Normal
                };
                Grid.SetColumn(label, i);
                grid.Children.Add(label);
            }
            if (day == null)
            {
                grid.Margin = new Thickness(10, 3, 10, 5);
                Results.Children.Add(grid);
                return;
            }
            var button = new Button { HorizontalContentAlignment = HorizontalAlignment.Stretch, Content = grid,
                Margin = new Thickness(0, 1, 0, 1), Padding = new Thickness(9, 4, 9, 4), ToolTip = day.Plan.Effective.Summary };
            if (day.Date == Selection.Date)
            {
                button.SetResourceReference(BackgroundProperty, "HeadingBackground");
                button.SetResourceReference(ForegroundProperty, "Ink");
                button.SetResourceReference(BorderBrushProperty, "Accent");
            }
            System.Windows.Automation.AutomationProperties.SetName(button,
                $"{day.Date:D}, target {day.GoalText}, logged {day.LoggedText}, planned {day.DraftText}, water {day.WaterText} mL");
            button.Click += (_, _) => Run(() => ShowDate(day.Date, periodStart: week.Start));
            Results.Children.Add(button);
        }
    }

    private void DrawTrends()
    {
        Bars.Children.Clear();
        int count = 0, met = 0;
        foreach (var week in snapshot.Weeks.Take(WeekCount))
        {
            var result = week.Results(TrendMetric.SelectedIndex);
            count += result.Count;
            met += result.Met;
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new() { Width = new GridLength(100) });
            grid.ColumnDefinitions.Add(new());
            grid.ColumnDefinitions.Add(new() { Width = new GridLength(56) });
            var bar = new ProgressBar { Minimum = 0, Maximum = 1, Value = result.Count == 0 ? 0 : (double)result.Met / result.Count,
                Height = 9, VerticalAlignment = VerticalAlignment.Center };
            bar.SetResourceReference(ForegroundProperty, "Accent");
            Grid.SetColumn(bar, 1);
            var total = new TextBlock { Text = result.Count == 0 ? "—" : $"{result.Met}/{result.Count}", TextAlignment = TextAlignment.Right };
            Grid.SetColumn(total, 2);
            grid.Children.Add(new TextBlock { Text = week.End.ToString("MMM d, yyyy") });
            grid.Children.Add(bar);
            grid.Children.Add(total);
            var button = new Button { HorizontalContentAlignment = HorizontalAlignment.Stretch, Content = grid,
                Margin = new Thickness(0, 2, 0, 2), Padding = new Thickness(9, 5, 9, 5), ToolTip = week.Period };
            System.Windows.Automation.AutomationProperties.SetName(button, $"{week.Period}, {total.Text} days met target");
            button.Click += (_, _) => Run(() => { ShowDate(week.Start, periodStart: week.Start); Sections.SelectedIndex = 1; });
            Bars.Children.Add(button);
        }
        TrendSummary.Text = count == 0 ? "No comparable days" : $"{met} of {count} days  ·  {(double)met/count:P1}";
        Rule.Text = (TrendMetric.SelectedIndex == 0 ? "At or below target. " : "At or above target. ") +
            "Only days with a target and complete data count. Select a week ending below to see its budget.";
    }

    private void SectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!updating && snapshot != null && e.OriginalSource == Sections) Run(RefreshReport);
    }

    private void RefreshReport()
    {
        ExportPdf.Content = MonthTab.IsSelected ? "Save monthly _PDF…" : "Save _PDF…";
        ExportPdf.ToolTip = MonthTab.IsSelected ? "Export all four monthly sections" : "Export this week's results and the selected trend chart";
        if (!MonthTab.IsSelected || monthly != null) return;
        MonthlyTables.Children.Clear();
        MonthlyHeading.Text = PriorPeriod.Text = "";
        var report = WindowsTargetCalendar.MonthReport(database, Selection.Date, Today);
        MonthlyHeading.Text = report.Window.Period;
        PriorPeriod.Text = report.Window.Against;
        foreach (var table in report.Tables())
        {
            var heading = new TextBlock { Text = table.Title, FontSize = 17, FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 12, 0, 4) };
            System.Windows.Automation.AutomationProperties.SetHeadingLevel(heading, System.Windows.Automation.AutomationHeadingLevel.Level2);
            MonthlyTables.Children.Add(heading);
            if (table.Rows.Length != 0)
            {
                var grid = new Grid();
                foreach (int width in table.Widths)
                    grid.ColumnDefinitions.Add(new() { Width = new GridLength(width, GridUnitType.Star) });
                foreach (var row in table.Rows.Prepend(table.Headers))
                {
                    int i = grid.RowDefinitions.Count;
                    grid.RowDefinitions.Add(new() { Height = GridLength.Auto });
                    var background = new Border();
                    background.SetResourceReference(Border.BackgroundProperty, i == 0 ? "HeadingBackground" :
                        i % 2 == 1 ? "AlternateSurface" : "Surface");
                    Grid.SetRow(background, i);
                    Grid.SetColumnSpan(background, row.Length);
                    grid.Children.Add(background);
                    for (int j = 0; j < row.Length; j++)
                    {
                        var label = new TextBlock { Text = row[j], TextWrapping = TextWrapping.Wrap, FontSize = 13,
                            FontWeight = i == 0 || j == 0 ? FontWeights.SemiBold : FontWeights.Normal,
                            Margin = new Thickness(4, 6, 4, 6), TextAlignment = j == 0 ? TextAlignment.Left : TextAlignment.Right };
                        label.SetResourceReference(TextBlock.ForegroundProperty, "Ink");
                        if (i != 0) System.Windows.Automation.AutomationProperties.SetName(label, $"{row[0]}, {table.Headers[j]}, {row[j]}");
                        Grid.SetColumn(label, j);
                        Grid.SetRow(label, i);
                        grid.Children.Add(label);
                    }
                }
                MonthlyTables.Children.Add(grid);
            }
            var note = new TextBlock { Text = table.Note, TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(0, 6, 0, 6) };
            note.SetResourceReference(TextBlock.ForegroundProperty, "MutedText");
            MonthlyTables.Children.Add(note);
        }
        MonthlyScroll.ScrollToTop();
        monthly = report;
    }

    private void Run(Action action)
    {
        try { action(); }
        catch (Exception error) when (error is InvalidDataException or InvalidOperationException or ArgumentException or IOException
            or SqliteException or UnauthorizedAccessException or FormatException or OverflowException)
        { ShowStatus(error.Message, true); }
    }

    private void ShowStatus(string text, bool error = false)
    {
        Status.Text = text;
        Status.SetResourceReference(ForegroundProperty, error ? "DangerText" : "MutedText");
    }

    private void SavePdf_Click(object sender, RoutedEventArgs e) => Run(() =>
    {
        if (MonthTab.IsSelected && monthly == null) RefreshReport();
        var dialog = new SaveFileDialog { Filter = "PDF document (*.pdf)|*.pdf", DefaultExt = ".pdf",
            FileName = MonthTab.IsSelected ? $"Nutrition-{Selection.Date:yyyy-MM}.pdf" :
                $"CalorieContext-targets-{snapshot.Current.Start:yyyy-MM-dd}.pdf" };
        if (dialog.ShowDialog(this) != true) return;
        if (MonthTab.IsSelected) TargetReport.SaveMonth(monthly!, dialog.FileName);
        else TargetReport.Save(snapshot, TrendMetric.SelectedIndex, WeekCount, dialog.FileName);
        ShowStatus(MonthTab.IsSelected ? "Monthly nutrition report saved." : "Target report saved.");
    });

    private void OpenDate_Click(object sender, RoutedEventArgs e) { DiaryDate = Selection.Date; DialogResult = true; }
    private void Previous_Click(object sender, RoutedEventArgs e) => Run(() => ShowDate(Selection.Date.AddMonths(-1)));
    private void Next_Click(object sender, RoutedEventArgs e) => Run(() => ShowDate(Selection.Date.AddMonths(1)));
    private void Today_Click(object sender, RoutedEventArgs e) => Run(() => ShowDate(Today));
    private void SaveTargets_Click(object sender, RoutedEventArgs e) => Run(() => Change(false));
    private void Remove_Click(object sender, RoutedEventArgs e) => Run(() => Change(true));
    private void ModeChanged(object sender, RoutedEventArgs e) { if (snapshot != null && !updating) RenderEditor(); }
    private void TrendsChanged(object sender, SelectionChangedEventArgs e) { if (snapshot != null && !updating) DrawTrends(); }
}
