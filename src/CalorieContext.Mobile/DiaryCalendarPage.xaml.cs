using System.Globalization;
using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

internal enum CalendarMode { Diary, Plan, CheckIns, Health, CopySource, Progress }

public partial class DiaryCalendarPage : ContentPage
{
    private static readonly DateOnly LastMonth = new(9999, 12, 1);
    private readonly DateOnly selectedDay;
    private readonly Action<DateOnly> selectDay;
    private readonly Func<DateOnly, IReadOnlySet<DateOnly>> readMarkedDays;
    private readonly string markerDescription;
    private readonly string markerNoun;
    private readonly Dictionary<DateOnly, (Button Button, BoxView Marker)> cells = [];
    private DateOnly month;
    private int loadVersion;
    private bool closing;

    internal DiaryCalendarPage(DiaryStore diary, DateOnly selectedDay, Action<DateOnly> selectDay,
        CalendarMode mode = CalendarMode.Diary)
    {
        this.selectedDay = selectedDay;
        this.selectDay = selectDay;
        month = new DateOnly(selectedDay.Year, selectedDay.Month, 1);
        InitializeComponent();
        (string Title, string Legend, string Markers, string JumpDescription, Func<DateOnly, IReadOnlySet<DateOnly>> ReadDays) calendar =
            mode switch
        {
            CalendarMode.CopySource => ("Choose source date", "Food logged", "logged days", "Jump to source date", diary.ReadLoggedDays),
            CalendarMode.Progress => ("Choose a Progress date", "Food logged", "logged days", "Jump to Progress date", diary.ReadLoggedDays),
            CalendarMode.Plan => ("Plan calendar", "Saved draft", "saved drafts", "Jump to plan date", diary.ReadDraftDays),
            CalendarMode.CheckIns => ("Check-in calendar", "Check-in recorded", "check-ins", "Jump to check-in date", diary.ReadCheckInDays),
            CalendarMode.Health => ("Health calendar", "Food, check-in or biometric recorded", "recorded days", "Jump to health date", diary.ReadHealthDays),
            _ => ("Diary calendar", "Food logged", "logged days", "Jump to diary date", diary.ReadLoggedDays)
        };
        Title = calendar.Title;
        DayLegend.Text = calendar.Legend;
        markerNoun = calendar.Markers;
        markerDescription = calendar.Legend.ToLowerInvariant();
        readMarkedDays = calendar.ReadDays;
        SemanticProperties.SetDescription(JumpPicker, calendar.JumpDescription);

        var date = selectedDay.ToDateTime(TimeOnly.MinValue);
        if (date < JumpPicker.MinimumDate)
            JumpPicker.MinimumDate = date;
        if (date > JumpPicker.MaximumDate)
            JumpPicker.MaximumDate = date;
        JumpPicker.Date = date;
        JumpPicker.DateSelected += JumpDateSelected;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await ShowMonthAsync(month);
    }

    protected override void OnDisappearing()
    {
        loadVersion++;
        base.OnDisappearing();
    }

    private async Task ShowMonthAsync(DateOnly requestedMonth)
    {
        if (closing)
            return;

        int request = ++loadVersion;
        month = requestedMonth;
        RenderCalendar();
        ShowStatus($"Loading {markerNoun}…");
        try
        {
            var marked = await Task.Run(() => readMarkedDays(requestedMonth));
            if (request != loadVersion || closing)
                return;

            foreach (var (date, cell) in cells)
            {
                cell.Marker.IsVisible = marked.Contains(date);
                DescribeDay(cell.Button, date, cell.Marker.IsVisible);
            }
            ShowStatus(null);
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            if (request == loadVersion && !closing)
                ShowStatus($"Could not load {markerNoun}. You can still choose a date.");
        }
    }

    private void RenderCalendar()
    {
        var format = CultureInfo.CurrentCulture.DateTimeFormat;
        MonthTitle.Text = month.ToString("Y", CultureInfo.CurrentCulture);
        PreviousMonth.IsEnabled = month > DateOnly.MinValue;
        NextMonth.IsEnabled = month < LastMonth;
        cells.Clear();
        MonthGrid.Children.Clear();
        MonthGrid.RowDefinitions.Clear();
        MonthGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        int firstDayOfWeek = (int)format.FirstDayOfWeek;
        int offset = ((int)month.DayOfWeek - firstDayOfWeek + 7) % 7;
        int days = DateTime.DaysInMonth(month.Year, month.Month);
        for (int column = 0; column < 7; column++)
        {
            var weekday = (DayOfWeek)((firstDayOfWeek + column) % 7);
            var heading = new Label
            {
                Text = format.GetShortestDayName(weekday),
                FontSize = 13,
                HorizontalTextAlignment = TextAlignment.Center,
                Margin = new Thickness(0, 3, 0, 6)
            };
            SemanticProperties.SetDescription(heading, format.GetDayName(weekday));
            MonthGrid.Add(heading, column, 0);
        }
        int weeks = (offset + days + 6) / 7;
        for (int week = 0; week < weeks; week++)
            MonthGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(48) });

        for (int index = 0; index < days; index++)
        {
            int slot = offset + index;
            AddDay(month.AddDays(index), slot % 7, 1 + slot / 7);
        }
    }

    private void AddDay(DateOnly date, int column, int row)
    {
        bool selected = date == selectedDay;
        var button = new Button
        {
            Text = date.Day.ToString(CultureInfo.CurrentCulture),
            AutomationId = "CalendarDay" + date.ToString("yyyyMMdd", CultureInfo.InvariantCulture),
            Style = (Style)Resources[selected ? "SelectedCalendarDay" : "CalendarDay"]
        };
        DescribeDay(button, date, marked: false);
        button.Clicked += async (_, _) => await ChooseDayAsync(date);
        var marker = new BoxView
        {
            Style = (Style)Resources[selected ? "SelectedDayMarker" : "DayMarker"],
            IsVisible = false,
            InputTransparent = true,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.End,
            Margin = new Thickness(0, 0, 0, 4)
        };
        AutomationProperties.SetIsInAccessibleTree(marker, false);
        var cell = new Grid();
        cell.Add(button);
        cell.Add(marker);
        MonthGrid.Add(cell, column, row);
        cells.Add(date, (button, marker));
    }

    private void DescribeDay(Button button, DateOnly date, bool marked)
    {
        string description = date.ToString("D", CultureInfo.CurrentCulture);
        if (date == selectedDay)
            description += ", selected";
        if (marked)
            description += $", {markerDescription}";
        SemanticProperties.SetDescription(button, description);
    }

    private async void PreviousMonthClicked(object? sender, EventArgs e)
    {
        if (month > DateOnly.MinValue)
            await ShowMonthAsync(month.AddMonths(-1));
    }

    private async void NextMonthClicked(object? sender, EventArgs e)
    {
        if (month < LastMonth)
            await ShowMonthAsync(month.AddMonths(1));
    }

    private async void TodayClicked(object? sender, EventArgs e) => await ChooseDayAsync(DateOnly.FromDateTime(DateTime.Today));

    private async void JumpDateSelected(object? sender, DateChangedEventArgs e)
    {
        if (JumpPicker.Date is DateTime date)
            await ChooseDayAsync(DateOnly.FromDateTime(date));
    }

    private async Task ChooseDayAsync(DateOnly date)
    {
        if (closing)
            return;
        closing = true;
        selectDay(date);
        await Navigation.PopAsync();
    }

    private void ShowStatus(string? text)
    {
        CalendarStatus.Text = text;
        CalendarStatus.IsVisible = text is not null;
    }
}
