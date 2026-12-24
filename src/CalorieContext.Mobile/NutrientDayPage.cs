using CalorieContext.Core;
using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

internal sealed class NutrientDayPage : ContentPage
{
    private readonly DiaryStore diary;
    private readonly FoodCatalog catalog;
    private readonly DateOnly day;
    private readonly DiaryNutrient nutrient;
    private readonly bool projected;
    private readonly VerticalStackLayout body = new() { Spacing = 12, Padding = new Thickness(16, 12, 16, 28) };
    private bool opening;
    private int version;

    internal NutrientDayPage(DiaryStore diary, FoodCatalog catalog, DateOnly day, DiaryNutrient nutrient, bool projected)
    {
        this.diary = diary;
        this.catalog = catalog;
        this.day = day;
        this.nutrient = nutrient;
        this.projected = projected;
        Title = nutrient.Name;
        Content = new ScrollView { Content = body };
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        int load = ++version;
        body.Children.Clear();
        body.Add(Note("Reading portions…"));
        try
        {
            var data = await Task.Run(() => diary.ReadGoalDay(day, nutrient, projected));
            if (load == version) Render(data);
        }
        catch (Exception e) when (e is SqliteException or InvalidDataException)
        {
            if (load != version) return;
            body.Children.Clear();
            body.Add(Note("Couldn’t load the day. Reopen this nutrient to try again."));
        }
    }

    private void Render(GoalDay data)
    {
        body.Children.Clear();
        var total = data.Balance;
        var summary = Card($"{(projected ? "Projected" : "Consumed")} · {day:ddd, MMM d}");
        var amount = new Label { Text = total.Reading, FontSize = 26, FontAttributes = FontAttributes.Bold };
        bool over = total.OverLimit;
        if (over) amount.SetDynamicResource(Label.TextColorProperty, "HealthAlert");
        summary.Add(amount);
        if (data.DailyTarget is { } active) summary.Add(Note(active.Description));
        if (DashboardBar.NutrientProgress(total) is { } bar) summary.Add(bar);
        if (total.Status.Length > 0)
        {
            var status = new Label { Text = total.Status + (!total.Complete && over ? " · Already over limit" : "") };
            if (over) status.SetDynamicResource(Label.TextColorProperty, "HealthAlert");
            summary.Add(status);
        }
        if (total.Complete && data.DailyTarget is { Other: { } secondary } targets)
            summary.Add(Note($"{targets.OtherOrigin} · {(total with { Target = secondary }).Status}"));
        if (total.Count > 0 && !total.Complete)
        {
            summary.Add(Note("The subtotal counts only foods with data. Missing values can change the total, so no progress bar or meal percentages are shown."));
            if (data.Meals.Any(meal => meal.Foods.Any(f => f.CanCorrect)))
                summary.Add(Note("Use the food label to fill in a missing value for a logged portion below."));
        }
        if (projected) summary.Add(Note("Includes the remaining planned portions. Planned foods are labelled below."));
        summary.Add(Link(total.Target == null ? "Set daily target" : "Manage daily targets",
            () => new ReportSettingsPage(diary, total.Field.Index)));

        if (data.DailyTarget?.BelowMinimum(total) == true)
        {
            var ideas = Card("Food ideas");
            if (data.Ideas.Length == 0)
                ideas.Add(Note("No matching portions in your recent diary with enough information to check your limits."));
            else
            {
                ideas.Add(Note("Earlier portions from the last 90 days. Check the label and your restrictions. Tap to review before adding."));
                foreach (var food in data.Ideas)
                {
                    var value = nutrient.Read(food.Nutrition);
                    ideas.Add(Link($"{food.Name} · {total.Amount(value)}\n{food.PortionDescription} · {food.Day:MMM d}",
                        () => new EntryPage(diary, day, recent: food, recipeCatalog: catalog)));
                }
            }
        }

        foreach (var meal in data.Meals)
        {
            var share = meal.Balance.ShareOf(total);
            var section = Card(meal.Name + " · " + meal.Balance.Reading);
            if (share != null) section.Add(Note(share));
            foreach (var row in meal.Foods)
            {
                var food = row.Entry;
                var value = row.Amount.HasValue ? total.Amount(row.Amount) : "Missing";
                var title = $"{food.Name} · {value}";
                section.Add(new Label { Text = title });
                section.Add(Note($"{(row.Planned ? "Planned" : "Logged")} · {food.PortionDescription ?? "Recorded portion"}"));
                if (row.CanCorrect)
                    section.Add(Link($"Enter {nutrient.Name.ToLowerInvariant()} for this portion",
                        () => new NutrientCorrectionPage(diary, food.Id, nutrient.Name)));
                else if (food.CanSwap && total.Target != null && row.Amount.HasValue)
                    section.Add(Link("Find alternatives", () => new FoodSwapPage(diary, catalog,
                        new(food, row.Planned ? EntryDestination.Draft : EntryDestination.Diary), focus: total.Field.Index),
                        row.Planned ? PremiumFeature.Meals : null));
            }
        }
    }

    private VerticalStackLayout Card(string title)
    {
        var stack = new VerticalStackLayout { Spacing = 6 };
        var heading = new Label { Text = title, FontAttributes = FontAttributes.Bold, FontSize = 17 };
        SemanticProperties.SetHeadingLevel(heading, SemanticHeadingLevel.Level2);
        stack.Add(heading);
        var card = new Border { Content = stack };
        card.SetDynamicResource(StyleProperty, "ReviewCard");
        body.Add(card);
        return stack;
    }

    private static Label Note(string text)
    {
        var label = new Label { Text = text };
        label.SetDynamicResource(StyleProperty, "Caption");
        return label;
    }

    private Button Link(string caption, Func<Page> page, PremiumFeature? feature = null)
    {
        var link = new Button { Text = caption, LineBreakMode = LineBreakMode.WordWrap, Padding = new Thickness(8, 6) };
        link.SetDynamicResource(StyleProperty, "SecondaryButton");
        link.SetDynamicResource(BackgroundColorProperty, "AccentSurface");
        link.Clicked += async (_, _) =>
        {
            if (opening) return;
            opening = true;
            try
            {
                if (feature == null || await PremiumAccess.RequireAsync(this, feature.Value))
                    await Navigation.PushAsync(page());
            }
            finally { opening = false; }
        };
        return link;
    }
}
