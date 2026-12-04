using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace NutritionDiary.Wpf;

internal partial class ReportWindow : Window
{
    const int CustomPeriod = 5;
    readonly Store store;
    readonly IReadOnlyList<string> mealOrder;
    ReportRange? loadedRange;
    DiaryReport? diary;
    ReportViewData? visibleReport;
    bool initialized, settingPeriod;

    internal ReportWindow(Window owner, Store store, DateTime selectedDate, IReadOnlyList<string> mealOrder, ReportView view)
    {
        this.store = store;
        this.mealOrder = mealOrder;
        InitializeComponent();
        Owner = owner;
        EndBox.SelectedDate = selectedDate.Date;
        PeriodBox.SelectedIndex = 0;
        NutrientBox.ItemsSource = ReportViews.Nutrients;
        NutrientBox.SelectedIndex = 0;
        ExerciseBox.SelectedIndex = 0;
        ViewBox.SelectedIndex = (int)view;
        initialized = true;
        RefreshReport();
    }

    void Period_Changed(object sender, RoutedEventArgs e)
    {
        if (initialized && !settingPeriod) RefreshReport();
    }

    void Start_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!initialized || settingPeriod) return;
        settingPeriod = true;
        PeriodBox.SelectedIndex = CustomPeriod;
        settingPeriod = false;
        RefreshReport();
    }

    void View_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!initialized) return;
        RefreshReport();
        ReportScroll.ScrollToTop();
    }

    void Metric_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (initialized) RefreshReport();
    }

    void Date_Invalid(object sender, DatePickerDateValidationErrorEventArgs e)
    {
        e.ThrowException = false;
        RangeMessage(sender == StartBox ? "Enter a valid starting date." : "Enter a valid ending date.");
    }

    void RefreshReport()
    {
        RangeMessage("");
        ActionStatus.Text = "";
        var view = (ReportView)ViewBox.SelectedIndex;
        CompareBox.IsEnabled = view != ReportView.DailySummary;
        NutrientBox.Visibility = view == ReportView.Nutrients ? Visibility.Visible : Visibility.Collapsed;
        ExerciseBox.Visibility = view == ReportView.Exercise ? Visibility.Visible : Visibility.Collapsed;
        MetricPanel.Visibility = view is ReportView.Nutrients or ReportView.Exercise ? Visibility.Visible : Visibility.Collapsed;
        MetricLabel.Text = view == ReportView.Nutrients ? "Nutrient" : "Measure";

        if (EndBox.SelectedDate is not DateTime ending)
        {
            InvalidRange("Choose an ending date.");
            return;
        }
        var end = DateOnly.FromDateTime(ending);
        if (PeriodBox.SelectedIndex != CustomPeriod)
        {
            ReportRange preset = PeriodBox.SelectedIndex switch
            {
                1 => ReportRange.EndingOn(end, 14),
                2 => ReportRange.EndingOnMonths(end, 1),
                3 => ReportRange.EndingOnMonths(end, 3),
                4 => ReportRange.EndingOnMonths(end, 12),
                _ => ReportRange.EndingOn(end, 7)
            };
            settingPeriod = true;
            StartBox.SelectedDate = preset.Start.ToDateTime(TimeOnly.MinValue);
            settingPeriod = false;
        }
        if (StartBox.SelectedDate is not DateTime starting || starting.Date > ending.Date)
        {
            InvalidRange("Choose a starting date on or before the ending date.");
            return;
        }

        var range = new ReportRange(DateOnly.FromDateTime(starting), end);
        var previous = CompareBox.IsEnabled && CompareBox.IsChecked == true ? range.Previous() : null;
        if (CompareBox.IsEnabled && CompareBox.IsChecked == true && previous == null)
            RangeMessage("An equally long previous period is unavailable for these dates.");

        var queryStart = previous?.Start ?? range.Start;
        var week = ReportRange.EndingOn(end, 7);
        if (week.Start < queryStart) queryStart = week.Start;
        var queryRange = new ReportRange(queryStart, end);
        try
        {
            if (diary == null || loadedRange != queryRange)
            {
                diary = store.ReadReport(queryRange);
                loadedRange = queryRange;
            }
            var nutrient = NutrientBox.SelectedItem as ReportNutrient ?? ReportViews.Nutrients[0];
            visibleReport = new ReportViews(diary, range, previous).Build(view, mealOrder, nutrient, ExerciseBox.SelectedIndex == 1);
            ReportBody.Content = ReportLayout.Create(visibleReport, interactive: true);
            ExportButton.IsEnabled = PrintButton.IsEnabled = true;
        }
        catch (Exception ex)
        {
            InvalidRange($"Could not load the report. {ex.Message}");
        }
    }

    void InvalidRange(string message)
    {
        visibleReport = null;
        ReportBody.Content = null;
        ExportButton.IsEnabled = PrintButton.IsEnabled = false;
        RangeMessage(message);
    }

    void RangeMessage(string message)
    {
        RangeStatus.Text = message;
        RangeStatus.Visibility = message.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    void Export_Click(object sender, RoutedEventArgs e)
    {
        if (visibleReport is not { } report) return;
        string format = FormatBox.SelectedIndex switch { 1 => "csv", 2 => "png", _ => "pdf" };
        var day = DateOnly.FromDateTime(EndBox.SelectedDate ?? DateTime.Today);
        var dialog = new SaveFileDialog
        {
            Filter = $"{format.ToUpperInvariant()} file (*.{format})|*.{format}",
            DefaultExt = $".{format}",
            FileName = $"CalorieContext-{report.Title.ToLowerInvariant().Replace(' ', '-')}-{ReportRange.Key(day)}.{format}"
        };
        if (dialog.ShowDialog(this) != true) return;
        RunOutput(() => ReportExport.Save(report, format, dialog.FileName), $"{format.ToUpperInvariant()} report saved.");
    }

    void Print_Click(object sender, RoutedEventArgs e)
    {
        if (visibleReport is not { } report) return;
        RunOutput(() =>
        {
            if (ReportExport.Print(report)) ActionStatus.Text = "Report sent to the printer.";
        }, "");
    }

    void RunOutput(Action output, string success)
    {
        ActionStatus.Text = "";
        try
        {
            output();
            if (success.Length > 0) ActionStatus.Text = success;
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "CalorieContext report", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
}
