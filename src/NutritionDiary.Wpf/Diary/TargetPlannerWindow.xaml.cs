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
    internal DateOnly? DiaryDate { get; private set; }
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.Today);
    private CalendarDay Selection => snapshot.Selected;
    private bool Weekly => FullWeek.IsChecked == true;
    private ScheduledTarget? Current => Weekly ? Selection.Week : Selection.Day;
    private DateOnly Start => Current?.Start ?? Selection.Date;
    private int WeekCount => (Duration.SelectedIndex + 1) * 4;

    internal TargetPlannerWindow(Window? owner, SqliteConnection connection, DateOnly initial)
    {
        database = connection;
        InitializeComponent();
        Owner = owner;
        TrendMetric.ItemsSource = WindowsTargetCalendar.Metrics;
        Duration.ItemsSource = new[] { "4 weeks", "8 weeks", "12 weeks" };
        TrendMetric.SelectedIndex = Duration.SelectedIndex = 0;
        ShowDate(initial);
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
            ShowStatus(message ?? "Use File → Encrypted diary transfer to exchange schedules or templates with Android.");
        }
        finally { updating = false; }
    }

    private void RenderEditor()
    {
        var last = Start.DayNumber > DateOnly.MaxValue.DayNumber - 6 ? DateOnly.MaxValue : Start.AddDays(6);
        PlanHeading.Text = Weekly ? $"Week · {Start:MMM d} – {last:MMM d, yyyy}" : $"Day · {Start:ddd, MMM d, yyyy}";
        SaveTargets.IsEnabled = Weekly ? Start > Today && last.DayNumber - Start.DayNumber == 6 : Start >= Today;
        ClearTargets.IsEnabled = SaveTargets.IsEnabled && Current != null;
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

    private void Change(bool remove)
    {
        var expected = Current;
        var item = remove ? expected! : new ScheduledTarget(Start, Weekly, null, ReadForm());
        var next = remove ? null : item.Values;
        string review = $"{item.Label}\n\nBefore\n{expected?.Values.Summary ?? "No override"}\n\nAfter\n{next?.Summary ?? "Use the underlying targets"}";
        if (Weekly) review += "\n\nAny custom days in this week keep their priority.";
        if (MessageBox.Show(this, review, remove ? "Remove targets?" : "Save targets?", MessageBoxButton.OKCancel,
            MessageBoxImage.Question, MessageBoxResult.Cancel) != MessageBoxResult.OK) return;
        WindowsTargetCalendar.Save(database, item, expected, remove, Today);
        ShowDate(Selection.Date, remove ? "Override removed." : "Targets saved.");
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
        var dialog = new SaveFileDialog { Filter = "PDF document (*.pdf)|*.pdf", DefaultExt = ".pdf",
            FileName = $"CalorieContext-targets-{snapshot.Current.Start:yyyy-MM-dd}.pdf" };
        if (dialog.ShowDialog(this) != true) return;
        TargetReport.Save(snapshot, TrendMetric.SelectedIndex, WeekCount, dialog.FileName);
        ShowStatus("Target report saved.");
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
