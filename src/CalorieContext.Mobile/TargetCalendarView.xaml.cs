using System.Globalization;
using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

public partial class TargetCalendarView : ContentView
{
    private ContentPage owner = null!;
    private DiaryStore diary = null!;
    private DailyNavigation navigation = null!;
    private DateOnly? selected;
    private TargetMonth? month;
    private DateOnly weekStart;
    private ReviewPeriod review;
    private int version;
    private bool opening;
    private readonly Dictionary<DateOnly, (Button Button, BoxView Marker)> cells = [];

    public TargetCalendarView() => InitializeComponent();

    internal void Attach(ContentPage page, DiaryStore store, DailyNavigation daily)
    {
        owner = page;
        diary = store;
        navigation = daily;
    }

    internal void ResetSelection() => selected = null;
    internal Task RefreshAsync(DateOnly date) => LoadAsync(selected ?? date);

    private async Task LoadAsync(DateOnly date)
    {
        int request = ++version;
        try
        {
            ContentStack.IsEnabled = false;
            var data = await Task.Run(() => diary.ReadTargetMonth(date));
            if (request != version) return;
            month = data;
            Undo.IsVisible = data.CanUndo;
            Heading.Text = date.ToString("MMMM yyyy");
            SemanticProperties.SetDescription(Heading, Heading.Text + ", go to today");
            Prev.IsEnabled = date.Year > 1 || date.Month > 1;
            Next.IsEnabled = date.Year < 9999 || date.Month < 12;
            RenderGrid(data);
            Select(date);
            Status.IsVisible = false;
            ContentStack.IsVisible = ContentStack.IsEnabled = true;
        }
        catch (Exception ex) when (ex is SqliteException or InvalidDataException or IOException)
        {
            if (request != version) return;
            Status.Text = "Couldn’t read targets. Tap the month heading to try today.";
            Status.IsVisible = true;
            ContentStack.IsVisible = false;
            Heading.Text = "Today";
        }
    }

    private void RenderGrid(TargetMonth data)
    {
        cells.Clear();
        Month.Children.Clear();
        Month.RowDefinitions.Clear();
        var culture = CultureInfo.CurrentCulture.DateTimeFormat;
        int start = (int)(data.Mode switch {
            ReviewWeek.Sunday => DayOfWeek.Sunday, ReviewWeek.Monday => DayOfWeek.Monday, _ => culture.FirstDayOfWeek });
        int offset = ((int)data.Dates[0].Date.DayOfWeek - start + 7) % 7;
        Month.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        for (int i = 0; i < 7; i++)
        {
            var label = new Label { Text = culture.GetShortestDayName((DayOfWeek)((start + i) % 7)),
                HorizontalTextAlignment = TextAlignment.Center, FontSize = 13, FontAttributes = FontAttributes.Bold };
            label.SetDynamicResource(Label.TextColorProperty, "Accent");
            Month.Add(label, i, 0);
        }
        for (int i = 0; i < (offset + data.Dates.Length + 6) / 7; i++)
            Month.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        foreach (var item in data.Dates)
        {
            int slot = offset + item.Date.Day - 1;
            var button = new Button { Text = item.Date.Day.ToString(), MinimumWidthRequest = 0, MinimumHeightRequest = 44,
                CornerRadius = 11, Padding = new Thickness(0, 0, 0, 4), FontSize = 15,
                AutomationId = "TargetDate" + item.Date.ToString("yyyyMMdd", CultureInfo.InvariantCulture) };
            button.Clicked += (_, _) => Select(item.Date);
            var marker = new BoxView { WidthRequest = 6, HeightRequest = 6, CornerRadius = 3, InputTransparent = true,
                HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.End, Margin = new Thickness(0, 0, 0, 4),
                IsVisible = item.Override != null };
            var tile = new Grid();
            tile.Add(button);
            tile.Add(marker);
            cells.Add(item.Date, (button, marker));
            Month.Add(tile, slot % 7, 1 + slot / 7);
        }
    }

    private void Select(DateOnly date)
    {
        if (month == null || !cells.ContainsKey(date)) return;
        selected = date;
        var today = diary.PlanDay();
        foreach (var value in month.Dates)
        {
            var (button, dot) = cells[value.Date];
            bool chosen = date == value.Date;
            button.SetDynamicResource(Button.BackgroundColorProperty, chosen ? "Accent" :
                value.Week != null ? "AccentSurface" : "CardSurface");
            button.SetDynamicResource(Button.TextColorProperty, chosen ? "AccentText" : "Accent");
            button.BorderWidth = value.Date == today && !chosen ? 1 : 0;
            button.SetDynamicResource(Button.BorderColorProperty, "Accent");
            dot.SetDynamicResource(BoxView.ColorProperty, chosen ? "AccentText" : "WaterAccent");
            SemanticProperties.SetDescription(button, value.Date.ToString("D") + (chosen ? ", selected" : "") +
                (value.Date == today ? ", today" : "") + (value.Week != null ? ", custom week" : "") +
                (value.Override.HasValue ? ", custom day" : ""));
        }

        var item = month.Dates[date.Day - 1];
        var plan = item.Effective;
        DayTitle.Text = date.ToString("ddd, MMM d");
        Source.Text = item.NutritionSource == item.WaterSource ? item.NutritionSource + " targets" :
            $"Nutrition · {item.NutritionSource}     Water · {item.WaterSource}";
        Energy.Text = Nutrition.FormatCalories(plan.Targets.Calories);
        Water.Text = plan.Water.HasValue ? month.Unit.Format(plan.Water.Value) : "—";
        Protein.Text = Nutrition.FormatGrams(plan.Targets.Protein);
        Carbs.Text = Nutrition.FormatGrams(plan.Targets.Carbs);
        Fat.Text = Nutrition.FormatGrams(plan.Targets.Fat);

        review = item.Week?.Period ?? ReviewPeriod.Week(date, month.Mode);
        BudgetPeriod.Text = $"{review.Label} · {(item.Week != null ? "Custom week" : ReviewPeriod.Choices[(int)month.Mode])}";
        bool editWeek = item.Week != null && review.First > today;
        weekStart = item.Week != null ? review.First :
            date == today ? ReviewPeriod.Upcoming(today, month.Mode).First : date;
        bool canWeek = weekStart > today && weekStart.DayNumber <= DateOnly.MaxValue.DayNumber - 6;
        Actions.IsVisible = date >= today;
        Day.Text = item.Override.HasValue ? "Edit day" : "Plan day";
        Week.IsVisible = canWeek;
        Grid.SetColumnSpan(Day, canWeek ? 1 : 2);
        Week.Text = editWeek ? "Edit week" : "Plan week";
        Dates.Text = item.Week != null ? $"Custom week · {review.Label}" :
            canWeek ? $"Plan a week starting {weekStart:ddd, MMM d}" : "Targets for this diary date";
    }

    private async void MoveMonth(object? sender, EventArgs e)
    {
        if (selected is { } date) await LoadAsync(date.AddMonths(sender == Prev ? -1 : 1));
    }

    private async void GoToday(object? sender, EventArgs e) => await LoadAsync(diary.PlanDay());
    private async void OpenDiary(object? sender, EventArgs e)
    {
        if (selected.HasValue && !opening) await navigation.OpenDiaryAsync(owner, selected.Value);
    }

    private async void PlanClicked(object? sender, EventArgs e)
    {
        if (opening || !selected.HasValue) return;
        opening = true;
        try
        {
            bool day = sender == Day;
            var start = day ? selected.Value : weekStart;
            var request = version;
            var plan = await Task.Run(() => diary.ReadTargetEdit(start, day));
            if (request == version && IsVisible && owner.Navigation.NavigationStack.LastOrDefault() == owner)
                await owner.Navigation.PushAsync(new WeekPlanningPage(diary, plan));
        }
        catch (Exception ex) when (ex is SqliteException or InvalidDataException or IOException or ArgumentException)
        { await owner.DisplayAlertAsync("Targets", "Couldn’t open these dates. Try again.", "OK"); }
        finally { opening = false; }
    }

    private async void TransferClicked(object? sender, EventArgs e)
    {
        if (opening || selected is not { } date || month == null) return;
        opening = true;
        try
        {
            var source = month.Dates[date.Day - 1].Week?.Period.First ?? date;
            await owner.Navigation.PushAsync(new TargetTransferPage(diary, source, day => selected = day));
        }
        finally { opening = false; }
    }

    private async void UndoClicked(object? sender, EventArgs e)
    {
        if (opening) return;
        opening = true;
        try
        {
            var undo = await Task.Run(diary.PreviewTargetUndo);
            if (owner.Navigation.NavigationStack.LastOrDefault() == owner)
                await owner.Navigation.PushAsync(new TargetReviewPage(diary, undo));
        }
        catch (Exception ex) when (ex is SqliteException or InvalidDataException or IOException or InvalidOperationException)
        { await owner.DisplayAlertAsync("Undo targets", ex is InvalidOperationException ? ex.Message : "Couldn’t read the last change.", "OK"); }
        finally { opening = false; }
    }

    private async void MonthlyClicked(object? sender, EventArgs e)
    {
        if (opening || selected is not DateOnly date) return;
        if (!await PremiumAccess.RequireAsync(owner, PremiumFeature.Progress)) return;
        opening = true;
        try { await owner.Navigation.PushAsync(new MonthlyNutritionPage(diary, navigation.Catalog, date)); }
        finally { opening = false; }
    }

    private async void TrendsClicked(object? sender, EventArgs e)
    {
        if (opening || !await PremiumAccess.RequireAsync(owner, PremiumFeature.Progress)) return;
        opening = true;
        try { await owner.Navigation.PushAsync(new TargetTrendsPage(diary, review.Last, navigation)); }
        finally { opening = false; }
    }

    private async void BudgetClicked(object? sender, EventArgs e)
    {
        if (opening) return;
        opening = true;
        try { await owner.Navigation.PushAsync(new TargetBudgetPage(diary, review, navigation)); }
        finally { opening = false; }
    }
}
