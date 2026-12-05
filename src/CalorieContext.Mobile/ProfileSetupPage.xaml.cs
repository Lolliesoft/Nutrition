using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

public partial class ProfileSetupPage : ContentPage
{
    private enum Step { Targets, Advisor, Review }

    private readonly DiaryStore diary;
    private readonly ProfileSettings original;
    private ProfileSettings draft;
    private Step step;
    private bool editingFromReview;
    private bool closing;

    internal ProfileSetupPage(DiaryStore diary, ProfileSettings current)
    {
        this.diary = diary;
        original = draft = current;
        InitializeComponent();
        TargetsEditor.Load(current.Targets);
        AdvisorEditor.Load(current.Advisor, showOnlyEnabledTargets: true);
        TargetsEditor.Edited += ClearError;
        AdvisorEditor.Edited += ClearError;
        ShowStep();
    }

    private async void ContinueClicked(object? sender, EventArgs e)
    {
        if (closing)
            return;

        switch (step)
        {
            case Step.Targets:
                if (!TargetsEditor.TryRead(out var targets, out var targetsError))
                {
                    ShowError(targetsError);
                    return;
                }
                draft = draft with { Targets = targets };
                await MoveToAsync(editingFromReview ? Step.Review : Step.Advisor);
                break;
            case Step.Advisor:
                if (!AdvisorEditor.TryRead(out var advisor, out var advisorError))
                {
                    ShowError(advisorError);
                    return;
                }
                draft = draft with { Advisor = advisor };
                AdvisorEditor.Load(advisor, showOnlyEnabledTargets: true);
                await MoveToAsync(Step.Review);
                break;
            case Step.Review:
                await CloseAsync(save: true);
                break;
        }
    }

    private async void BackClicked(object? sender, EventArgs e)
    {
        if (closing)
            return;

        if (editingFromReview)
        {
            if (step == Step.Targets)
                TargetsEditor.Load(draft.Targets);
            else
                AdvisorEditor.Load(draft.Advisor, showOnlyEnabledTargets: true);
            await MoveToAsync(Step.Review);
        }
        else
        {
            await MoveToAsync(step == Step.Review ? Step.Advisor : Step.Targets);
        }
    }

    protected override bool OnBackButtonPressed()
    {
        if (closing)
            return true;
        if (step == Step.Targets && !editingFromReview)
            return base.OnBackButtonPressed();

        BackClicked(this, EventArgs.Empty);
        return true;
    }

    private async void EditTargetsClicked(object? sender, EventArgs e)
    {
        if (step != Step.Review || closing)
            return;
        editingFromReview = true;
        await MoveToAsync(Step.Targets);
    }

    private async void EditAdvisorClicked(object? sender, EventArgs e)
    {
        if (step != Step.Review || closing)
            return;
        editingFromReview = true;
        await MoveToAsync(Step.Advisor);
    }

    private async void LaterClicked(object? sender, EventArgs e) => await CloseAsync(save: false);

    private async Task CloseAsync(bool save)
    {
        if (closing)
            return;

        closing = true;
        ContinueButton.IsEnabled = BackButton.IsEnabled = LaterButton.IsEnabled = false;
        try
        {
            if (save)
                await Task.Run(() => diary.SaveProfileSettings(original, draft));
            await Navigation.PopAsync();
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            ShowError("Profile settings could not be saved. Try again.");
        }
        finally
        {
            closing = false;
            ContinueButton.IsEnabled = BackButton.IsEnabled = LaterButton.IsEnabled = true;
        }
    }

    private async Task MoveToAsync(Step next)
    {
        step = next;
        if (step == Step.Review)
            editingFromReview = false;
        ShowStep();
        await SetupScroll.ScrollToAsync(0, 0, animated: false);
        SemanticScreenReader.Default.Announce($"{StepCounter.Text}. {StepHeading.Text}");
    }

    private void ShowStep()
    {
        int number = (int)step + 1;
        StepCounter.Text = $"Step {number} of 3";
        SetupProgress.Progress = number / 3.0;
        StepHeading.Text = step switch
        {
            Step.Targets => "Daily targets",
            Step.Advisor => "Health Advisor",
            _ => "Review and save"
        };
        TargetsEditor.IsVisible = step == Step.Targets;
        AdvisorEditor.IsVisible = step == Step.Advisor;
        Review.IsVisible = step == Step.Review;
        if (Review.IsVisible)
            Review.Show(draft);
        ContinueButton.Text = step == Step.Review ? "Save profile" : "Continue";
        BackButton.IsVisible = step != Step.Targets || editingFromReview;
        Grid.SetColumn(LaterButton, BackButton.IsVisible ? 1 : 0);
        Grid.SetColumnSpan(LaterButton, BackButton.IsVisible ? 1 : 2);
        SetupError.IsVisible = false;
    }

    private void ClearError(object? sender, EventArgs e) => SetupError.IsVisible = false;

    private void ShowError(string text)
    {
        SetupError.Text = text;
        SetupError.IsVisible = true;
        SemanticScreenReader.Default.Announce(text);
    }
}
