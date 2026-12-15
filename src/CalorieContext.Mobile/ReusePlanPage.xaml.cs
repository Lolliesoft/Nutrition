using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

internal sealed class PlanMealChoice(PlanSlot slot, string foods, Action changed) : BindableObject
{
    private bool selected = true;
    internal PlanSlot Slot => slot;
    public string Name => slot.Meal;
    public string Foods => foods;
    public string Description => $"Include {slot.Day:dddd} {Name}";
    public bool Selected
    {
        get => selected;
        set
        {
            if (selected == value)
                return;
            selected = value;
            OnPropertyChanged();
            changed();
        }
    }
}

internal sealed class PlanChoiceDay(string date, PlanMealChoice[] meals) : BindableObject
{
    public string Date => date;
    public PlanMealChoice[] Meals => meals;
    public string ToggleText => Meals.All(choice => choice.Selected) ? "Clear day" : "Select day";
    internal void Refresh() => OnPropertyChanged(nameof(ToggleText));
}

public partial class ReusePlanPage : ContentPage
{
    private readonly DiaryStore diary;
    private readonly Action<DateOnly> applied;
    private readonly DateOnly initialDay;
    private DateOnly day;
    private bool isWeek, templatesMode, busy, batch, reload = true;
    private PlanOrigin origin = PlanOrigin.Drafts;
    private ReusablePlan[] templates = [];
    private PlanChoiceDay[] groups = [];
    private ReusablePlan? source;
    private ReusablePlan? selection;

    internal ReusePlanPage(DiaryStore diary, DateOnly day, bool isWeek, Action<DateOnly> applied)
    {
        this.diary = diary;
        this.applied = applied;
        this.day = initialDay = day;
        this.isWeek = isWeek;
        InitializeComponent();
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (reload)
            await RunAsync(() => LoadAsync());
    }

    private async Task RunAsync(Func<Task> work)
    {
        if (busy)
            return;
        busy = true;
        Content.IsEnabled = false;
        try
        {
            await work();
        }
        catch (InvalidOperationException error)
        {
            await DisplayAlertAsync("Reuse plan", error.Message, "OK");
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            Status.Text = "Could not read or save this plan. Select the source again to retry.";
        }
        finally
        {
            Content.IsEnabled = true;
            busy = false;
        }
    }

    private static void Highlight(Button button, bool selected)
    {
        button.SetDynamicResource(BackgroundColorProperty, selected ? "Accent" : "AccentSurface");
        button.SetDynamicResource(Button.TextColorProperty, selected ? "AccentText" : "Accent");
        SemanticProperties.SetDescription(button, selected ? $"{button.Text}, selected" : button.Text);
    }

    private async Task LoadAsync(string? savedName = null)
    {
        reload = false;
        Highlight(Week, !templatesMode && isWeek);
        Highlight(Day, !templatesMode && !isWeek);
        Highlight(Templates, templatesMode);
        Highlight(Drafts, origin == PlanOrigin.Drafts);
        Highlight(Logged, origin == PlanOrigin.Logged);
        Highlight(Both, origin == PlanOrigin.Both);
        SourceCard.IsVisible = SaveTemplate.IsVisible = !templatesMode;
        TemplateCard.IsVisible = templatesMode;
        Grid.SetColumn(Review, templatesMode ? 0 : 1);
        Grid.SetColumnSpan(Review, templatesMode ? 2 : 1);
        ShowSource(null);
        Status.Text = "Loading meals…";
        if (templatesMode)
        {
            TemplatePicker.ItemsSource = null;
            templates = await Task.Run(diary.ReadPlanTemplates);
            TemplatePicker.ItemsSource = templates.Select(plan => plan.Name!).ToArray();
            int index = savedName is null ? 0 : Array.FindIndex(templates, plan => plan.Name == savedName);
            TemplatePicker.SelectedIndex = templates.Length == 0 ? -1 : Math.Max(0, index);
            ShowSource(templates.ElementAtOrDefault(TemplatePicker.SelectedIndex));
            if (savedName is not null)
                Status.Text = "Template saved. Choose meals to reuse it.";
        }
        else
        {
            SourceCaption.Text = isWeek ? "Copy from week" : "Copy from day";
            SourceDate.Text = (isWeek ? MealPlanWeek.Containing(day).DateRange : day.ToString("ddd, MMM d, yyyy")) + "  ▾";
            ShowSource(await Task.Run(() => diary.ReadPlanSource(day, isWeek, origin)));
        }
        await ChoicesScroll.ScrollToAsync(0, 0, false);
    }

    private void ShowSource(ReusablePlan? plan)
    {
        source = plan;
        TemplatePicker.IsVisible = DeleteTemplate.IsVisible = plan?.Origin == PlanOrigin.Template;
        TemplateInfo.Text = plan is null ? "No saved templates" : plan.IsWeek ? "Weekly template" : "One-day template";
        groups = plan is null ? [] : plan.Foods.GroupBy(food => food.Day).Select(date =>
            new PlanChoiceDay(date.Key.ToString(templatesMode ? "dddd" : "ddd, MMM d"),
                date.GroupBy(food => food.Meal).Select(meal => new PlanMealChoice(new(date.Key, meal.Key),
                    string.Join("\n", meal.Select(food => food.PortionDescription is string amount
                        ? $"{food.Name} · {amount}" : food.Name)), UpdateSelection)).ToArray())).ToArray();
        Status.Text = groups.Length > 0
            ? (plan!.IsWeek ? "Meals keep their weekdays. Choose a destination week on the next screen."
                : "Choose a destination date on the next screen.")
            : templatesMode ? "Select a week or day, then tap Save template to keep a copy here."
            : origin switch
            {
                PlanOrigin.Drafts => "No drafts here. Try Logged for meals already in your diary.",
                PlanOrigin.Logged => "No logged foods here. Try Drafts or choose another date.",
                _ => "No meals here. Choose another date."
            };
        SelectionBar.IsVisible = groups.Length > 0;
        BindableLayout.SetItemsSource(Groups, groups);
        UpdateSelection();
    }

    private void UpdateSelection()
    {
        if (batch)
            return;
        foreach (var group in groups)
            group.Refresh();
        var meals = groups.SelectMany(g => g.Meals).Where(m => m.Selected).Select(m => m.Slot).ToArray();
        selection = source?.SelectMeals(meals);
        ToggleAll.Text = meals.Length == groups.Sum(g => g.Meals.Length) ? "Clear all" : "Select all";
        SelectedSummary.IsVisible = groups.Length > 0;
        SelectedSummary.Text = meals.Length == 0 ? "Choose at least one meal."
            : $"{meals.Length} {(meals.Length == 1 ? "meal" : "meals")} selected · {selection!.Foods.Length} {(selection.Foods.Length == 1 ? "food" : "foods")}";
        if (selection?.Foods.Any(food => food.HasLeftover) == true)
            SelectedSummary.Text += "\nCopies keep the food and nutrition. Reserve leftovers separately for the new date.";
        Review.IsEnabled = SaveTemplate.IsEnabled = meals.Length > 0;
    }

    private void Toggle(IEnumerable<PlanMealChoice> choices)
    {
        bool include = choices.Any(choice => !choice.Selected);
        batch = true;
        foreach (var choice in choices)
            choice.Selected = include;
        batch = false;
        UpdateSelection();
    }

    private void ToggleAllClicked(object? sender, EventArgs e) => Toggle(groups.SelectMany(group => group.Meals));
    private void ToggleDayClicked(object? sender, EventArgs e)
    {
        if (sender is Button { CommandParameter: PlanChoiceDay group })
            Toggle(group.Meals);
    }

    private void MealTapped(object? sender, TappedEventArgs e)
    {
        if (e.Parameter is PlanMealChoice choice)
            choice.Selected = !choice.Selected;
    }

    private async void ModeClicked(object? sender, EventArgs e) => await RunAsync(() =>
    {
        templatesMode = sender == Templates;
        if (!templatesMode)
            isWeek = sender == Week;
        return LoadAsync();
    });

    private async void OriginClicked(object? sender, EventArgs e) => await RunAsync(() =>
    {
        origin = sender == Drafts ? PlanOrigin.Drafts : sender == Logged ? PlanOrigin.Logged : PlanOrigin.Both;
        return LoadAsync();
    });

    private void TemplateChanged(object? sender, EventArgs e)
    {
        if (!busy && templatesMode)
            ShowSource(templates.ElementAtOrDefault(TemplatePicker.SelectedIndex));
    }

    private async void DateClicked(object? sender, EventArgs e) => await RunAsync(() =>
        Navigation.PushAsync(new DiaryCalendarPage(diary, day, date =>
        {
            day = date;
            reload = true;
        }, origin == PlanOrigin.Logged ? CalendarMode.CopySource : CalendarMode.Plan)));

    private async void SaveClicked(object? sender, EventArgs e) => await RunAsync(async () =>
    {
        if (selection is not { Foods.Length: > 0 } plan)
            return;
        string? name = await DisplayPromptAsync("Save template", "Name this selection of meals.", "Save", "Cancel",
            plan.IsWeek ? "My regular week" : "My regular day", ReusablePlan.MaxName);
        if (name is null)
            return;
        await Task.Run(() => diary.SavePlanTemplate(name, plan));
        templatesMode = true;
        await LoadAsync(name.Trim());
    });

    private async void DeleteClicked(object? sender, EventArgs e) => await RunAsync(async () =>
    {
        if (source is not { Origin: PlanOrigin.Template } plan ||
            !await DisplayAlertAsync("Delete template?", $"Remove “{plan.Name}”? Your drafts and diary will stay as they are.",
                "Delete", "Cancel"))
            return;
        bool removed = await Task.Run(() => diary.TryDeletePlanTemplate(plan));
        await LoadAsync();
        if (!removed)
            Status.Text = "This template changed. Review the saved templates again.";
    });

    private async void ReviewClicked(object? sender, EventArgs e) => await RunAsync(async () =>
    {
        if (selection is not { Foods.Length: > 0 } plan)
            return;
        int offset = plan.IsWeek ? 7 : 1;
        DateOnly destination = templatesMode ? initialDay :
            day.DayNumber <= DateOnly.MaxValue.DayNumber - offset ? day.AddDays(offset) : day;
        await Navigation.PushAsync(new PlanCopyPage(diary, plan, destination, applied));
    });
}
