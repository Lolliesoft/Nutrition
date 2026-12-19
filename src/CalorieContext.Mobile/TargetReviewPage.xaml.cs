using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

internal sealed record TargetReviewRow(TargetDifference Difference, WaterUnit Unit)
{
    public string Day => Difference.Before.Date.ToString("ddd, MMM d, yyyy");
    public string Source => $"{Origin(Difference.Before)}  →  {Origin(Difference.After)}";
    public string Before => "Before · " + Values(Difference.Before.Effective);
    public string After => "After · " + Values(Difference.After.Effective);
    public string? Note => Difference.Before.Week != Difference.After.Week && Difference.After.Override.HasValue &&
        Difference.Before.Override == Difference.After.Override ? "Keeps this day’s custom targets." : null;
    public bool HasNote => Note != null;

    private static string Origin(TargetDate item) => item.NutritionSource == item.WaterSource
        ? item.NutritionSource : $"Food {item.NutritionSource.ToLowerInvariant()} · Water {item.WaterSource.ToLowerInvariant()}";

    private string Values(DayPlan plan)
    {
        var t = plan.Targets;
        var water = plan.Water is int ml ? Unit.Format(ml) : "—";
        return $"{Nutrition.FormatCalories(t.Calories)} · {water} water\n" +
            $"Protein {Nutrition.FormatGrams(t.Protein)} · Carbs {Nutrition.FormatGrams(t.Carbs)} · Fat {Nutrition.FormatGrams(t.Fat)}";
    }
}

public partial class TargetReviewPage : ContentPage
{
    private readonly DiaryStore diary;
    private readonly TargetReview review;
    private readonly Page? editor;
    private readonly Action? applied;
    private bool saving;

    internal TargetReviewPage(DiaryStore diary, TargetReview review, Page? editor = null, Action? applied = null)
    {
        this.diary = diary;
        this.review = review;
        this.editor = editor;
        this.applied = applied;
        InitializeComponent();
        var edits = review.Differences;
        Heading.Text = $"{edits.Length} {(edits.Length == 1 ? "date" : "dates")} affected";
        Dates.Text = review.Description ?? (edits.Length == 1 ? edits[0].Before.Date.ToString("D") :
            new ReviewPeriod(edits[0].Before.Date, edits[^1].Before.Date).Label);
        Description.Text = $"Week changes · {review.WeekCount}     Day changes · {review.DayCount}\n" +
            "Dates show the targets that will apply. A dash means no target.";
        UndoHint.Text = review.UndoId.HasValue ? "This restores the previous schedule and clears undo." :
            "Only the latest change can be undone, while all affected dates are editable.";
        Changes.ItemsSource = edits.Select(edit => new TargetReviewRow(edit, review.Unit)).ToArray();
        Commit.Text = review.Action;
    }

    protected override bool OnBackButtonPressed() => saving || base.OnBackButtonPressed();

    private async void CancelClicked(object? sender, EventArgs args)
    {
        if (!saving) await Navigation.PopAsync();
    }

    private async void ConfirmClicked(object? sender, EventArgs args)
    {
        if (saving) return;
        saving = true;
        NavigationPage.SetHasBackButton(this, false);
        Commit.IsEnabled = Cancel.IsEnabled = false;
        try
        {
            await Task.Run(() => diary.CommitTargetReview(review));
        }
        catch (Exception ex) when (ex is SqliteException or IOException or InvalidDataException or InvalidOperationException or ArgumentException)
        {
            Error.Text = ex is InvalidOperationException or ArgumentException ? ex.Message : "Couldn’t save changes. Please try again.";
            Error.IsVisible = true;
            saving = false;
            NavigationPage.SetHasBackButton(this, true);
            Cancel.IsEnabled = Commit.IsEnabled = true;
            return;
        }
        applied?.Invoke();
        if (editor != null && Navigation.NavigationStack.Contains(editor)) Navigation.RemovePage(editor);
        await Navigation.PopAsync();
    }
}
