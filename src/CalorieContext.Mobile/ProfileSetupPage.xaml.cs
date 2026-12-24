using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

public partial class ProfileSetupPage : ContentPage
{
    private enum Step { About, Measurements, Goal, Weight, Activity, Connect, Advisor, Method, Plan, Review }

    private readonly DiaryStore diary;
    private readonly ProfileSettings original;
    private readonly BodyProfileStatus originalBody;
    private readonly Action? finishWelcome;
    private BodyProfileEdit? bodyDraft;
    private ProfileSettings draft;
    private TargetPlanOptions? options;
    private DailyTargetsEditor.Inputs? manualEdits, customEdits;
    private DiaryTargets? customBasis;
    private Step firstStep, step;
    private bool busy, loading;
    private bool useSavedMode;

    internal ProfileSetupPage(DiaryStore diary, ProfileSettings current, Action? finishWelcome = null, bool targetsOnly = false)
    {
        this.diary = diary;
        this.finishWelcome = finishWelcome;
        firstStep = step = targetsOnly ? Step.Method : Step.About;
        original = draft = current;
        originalBody = diary.ReadBodyProfile();
        InitializeComponent();
        BodyEditor.SplitForSetup(SexHost, TargetHost);
        ProfileKeyboard.Attach(this, SetupScroll);
        ProfileKeyboard.SetOrder(FirstName, Age);
        BodyEditor.Load(originalBody);
        if (originalBody.Current is not null)
            BodyHint.Text = "Your current weight comes from your latest check-in.";
        BodyEditor.Edited += ClearError;
        BodyEditor.ValidationFailed += (_, message) => ShowError(message);
        FirstName.Text = current.Goals.FirstName;
        Age.Text = current.Goals.Age?.ToString();
        Age.TextChanged += ClearError;
        Units.ItemsSource = WaterMeasure.Names;
        Units.SelectedIndex = (int)current.Unit;
        Units.SelectedIndexChanged += ChangeWaterUnit;
        WaterLabel.Text = $"Water goal ({current.Unit.Symbol()}, optional)";
        SemanticProperties.SetDescription(Water, WaterLabel.Text);
        Water.Text = current.WaterGoal is int ml ? current.Unit.Input(ml) : "";
        Water.TextChanged += ClearError;
        RecommendedCard.Configure(TargetMethod.Recommended, AppGlyph.Target,
            "Preview calories and macros based on my profile.", async (_, _) => await ChooseAsync(TargetMethod.Recommended));
        CustomizeCard.Configure(TargetMethod.Customize, AppGlyph.Customize,
            "Start with the estimate and adjust the numbers.", CustomizeClicked);
        ManualCard.Configure(TargetMethod.Manual, AppGlyph.Notes,
            current.Targets.HasValues ? "Keep or edit my saved targets." : "Enter my own targets or leave them blank.",
            async (_, _) => await ChooseAsync(TargetMethod.Manual));
        BuildChoices(GoalChoices, current.Goals.Goal, PersonalGoals.Label,
            "Track without a weight goal", value => draft = draft with { Goals = draft.Goals with { Goal = value } });
        BuildChoices(ActivityChoices, current.Goals.Activity, value =>
        {
            var level = PersonalGoals.Level(value);
            return $"{level.Label}\n{level.Detail}";
        }, "Leave activity unset", value => draft = draft with { Goals = draft.Goals with { Activity = value } });

        TargetsEditor.FollowWith(Water);
        TargetsEditor.Edited += TargetsEdited;
        AdvisorEditor.Load(current.Advisor, showOnlyEnabledTargets: true);
        AdvisorEditor.Edited += ClearError;
        ShowStep();
    }

    private static void BuildChoices<T>(VerticalStackLayout host, T? selected, Func<T, string> label,
        string none, Action<T?> choose) where T : struct, Enum
    {
        var buttons = new List<(Button Button, T? Value)>();
        foreach (T? option in Enum.GetValues<T>().Cast<T?>().Append(null))
        {
            var button = new Button
            {
                Text = option is T value ? label(value) : none,
                AutomationId = $"Setup{typeof(T).Name}{option?.ToString() ?? "None"}",
                Padding = new Thickness(12, 10), FontSize = 15, LineBreakMode = LineBreakMode.WordWrap
            };
            button.Clicked += (_, _) =>
            {
                selected = option;
                choose(option);
                Update();
            };
            host.Add(button);
            buttons.Add((button, option));
        }
        Update();

        void Update()
        {
            foreach (var (button, value) in buttons)
            {
                bool active = Nullable.Equals(value, selected);
                button.SetDynamicResource(BackgroundColorProperty, active ? "Accent" : "AccentSurface");
                button.SetDynamicResource(Button.TextColorProperty, active ? "AccentText" : "Accent");
                SemanticProperties.SetDescription(button, active ? $"{button.Text}, selected" : button.Text);
            }
        }
    }

    private BodyProfileStatus Body => bodyDraft is null ? originalBody :
        new(bodyDraft.Settings, bodyDraft.FirstWeight ?? originalBody.Current);

    private async void ContinueClicked(object? sender, EventArgs e)
    {
        if (busy) return;
        switch (step)
        {
            case Step.About:
                if (Age.Text?.Trim() is { Length: > 0 } text && (!int.TryParse(text, out var years) || years is < 1 or > 120))
                {
                    ShowError("Enter age in whole years from 1 to 120, or leave it blank.");
                    return;
                }
                var goals = draft.Goals with
                {
                    FirstName = FirstName.Text?.Trim() is { Length: > 0 } name ? name : null,
                    Age = int.TryParse(Age.Text, out int age) ? age : null
                };
                if (!goals.IsValid) { ShowError("Check your name and age."); return; }
                draft = draft with { Goals = goals };
                break;
            case Step.Measurements:
            case Step.Weight:
                if (!BodyEditor.TryRead(out var body, out var bodyError))
                {
                    ShowError(bodyError);
                    return;
                }
                bodyDraft = body;
                break;
            case Step.Advisor:
                if (!ReadAdvisor()) return;
                break;
            case Step.Method:
                // Only a deliberate choice can open the plan.
                return;
            case Step.Plan:
                var targets = draft.Targets;
                if (draft.Goals.Method != TargetMethod.Recommended && !TargetsEditor.TryRead(out targets, out var targetsError))
                {
                    ShowError(targetsError);
                    return;
                }
                int? waterGoal = null;
                if (!string.IsNullOrWhiteSpace(Water.Text))
                {
                    if (!draft.Unit.TryRead(Water.Text, WaterEntry.MaxMillilitres, out var ml))
                    {
                        ShowError($"Enter a positive water goal up to {draft.Unit.Input(WaterEntry.MaxMillilitres)} {draft.Unit.Symbol()}, or leave it blank.");
                        return;
                    }
                    waterGoal = (int)ml;
                }
                draft = draft with { Targets = targets, WaterGoal = waterGoal,
                    Split = draft.Goals.Method == TargetMethod.Recommended ? null : TargetsEditor.Split };
                break;
            case Step.Review:
                await CloseAsync(save: true);
                return;
        }
        await MoveToAsync(step + 1);
    }

    private bool ReadAdvisor()
    {
        // The basic setup flow remains usable after expiry without clearing existing checks.
        if (!PremiumAccess.Allows(PremiumFeature.Health)) return true;
        if (!AdvisorEditor.TryRead(out var advisor, out var error))
        {
            ShowError(error);
            return false;
        }
        draft = draft with { Advisor = advisor };
        return true;
    }

    private async void CareClicked(object? sender, EventArgs e)
    {
        if (busy || !await PremiumAccess.RequireAsync(this, PremiumFeature.Health) || !ReadAdvisor()) return;
        busy = true;
        try
        {
            await Navigation.PushAsync(new HealthAdvisorPage(diary, draft.Advisor, advisor =>
            {
                draft = draft with { Advisor = advisor };
                AdvisorEditor.Load(advisor, showOnlyEnabledTargets: true);
                ShowCareSummary();
            }));
        }
        finally { busy = false; }
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        if (step == Step.Connect) UpdateConnectionStep();
        if (step == Step.Advisor) UpdateAdvisorAccess();
    }

    private void UpdateConnectionStep()
    {
        // Reuse the same source choices and permissions as Health. Showing
        // this optional step never requests permission or imports a reading.
        if (!PremiumAccess.Allows(PremiumFeature.Health))
        {
            ConnectionSummary.Text = "Optional · Requires Premium";
            ContinueButton.Text = "Skip for now";
            return;
        }
        var provider = (Application.Current as App)?.HealthConnection?.Provider;
        bool available = provider?.Available == true;
        int allowed = available ? HealthMeasureInfo.All.Count(provider!.Allowed) : 0;
        ConnectionSummary.Text = !available ? provider?.UnavailableMessage ?? "Unavailable on this device" :
            allowed == 0 ? "Optional · Read-only" : $"Read access enabled · {allowed} of {HealthMeasureInfo.All.Length} types";
        SetupConnection.Text = allowed > 0 ? "Review connection" : "Open Health Connect";
        ContinueButton.Text = allowed > 0 ? "Continue" : "Skip for now";
    }

    private async void SetupConnectionClicked(object? sender, EventArgs e)
    {
        if (busy || step != Step.Connect) return;
        busy = true;
        try
        {
            if (!await PremiumAccess.RequireAsync(this, PremiumFeature.Health)) return;
            if ((Application.Current as App)?.HealthConnection is { } connection)
                await Navigation.PushAsync(new HealthConnectPage(diary, DailyNavigation.Today, connection, duringSetup: true));
            else ShowError("Open Health Connect under Health after finishing setup.");
        }
        finally { busy = false; }
    }

    private void UpdateAdvisorAccess()
    {
        AdvisorEditor.IsVisible = PremiumAccess.Allows(PremiumFeature.Health);
        AdvisorLocked.IsVisible = !AdvisorEditor.IsVisible;
        ShowCareSummary();
    }

    private void ShowCareSummary()
    {
        var advisor = draft.Advisor;
        var details = new List<string>();
        if (advisor.Kidney.Enabled || advisor.Care.Conditions != CareCondition.None) details.Add("Care plans");
        if (advisor.Labels.Enabled) details.Add("Label checks");
        if (advisor.Care.Safety != default) details.Add("Food safety");
        CareSummary.IsVisible = details.Count > 0;
        CareSummary.Text = string.Join(" · ", details);
    }

    private void ChangeWaterUnit(object? sender, EventArgs e)
    {
        if (Units.SelectedIndex < 0 || Units.SelectedIndex == (int)draft.Unit) return;
        var next = (WaterUnit)Units.SelectedIndex;
        if (!string.IsNullOrWhiteSpace(Water.Text))
        {
            if (!draft.Unit.TryRead(Water.Text, WaterEntry.MaxMillilitres, out var ml))
            {
                Units.SelectedIndex = (int)draft.Unit;
                ShowError("Finish or clear the water goal before switching units.");
                return;
            }
            Water.Text = next.Input(ml);
        }
        draft = draft with { Unit = next };
        WaterLabel.Text = $"Water goal ({next.Symbol()}, optional)";
        SemanticProperties.SetDescription(Water, WaterLabel.Text);
    }

    private void ShowMethods()
    {
        options = new TargetPlanOptions(draft, Body, original.Targets);
        ExistingPlan.IsVisible = original.Targets.Calories.HasValue && finishWelcome is null &&
            TargetAdjustments.InputsChanged(original.Goals, draft.Goals, bodyDraft);
        if (ExistingPlan.IsVisible)
        {
            ExistingMode.Text = original.Mode.Label();
            var preview = PreviewSavedMode();
            ExistingDetail.Text = preview.Targets.Calories != original.Targets.Calories
                ? $"{original.Targets.Calories:N0} → {preview.Targets.Calories:N0} kcal when you save your profile."
                : original.Mode == TargetAdjustmentMode.Ask && Body.Current?.Day <= diary.PlanDay() &&
                    diary.ReviewThresholdFor(original).ShouldReview(original.Targets.Calories, options.Estimate?.Targets.Calories)
                    ? "After saving, you can review a new estimate before changing your targets."
                    : "Save your profile and keep your current daily targets.";
        }
        bool available = options.Estimate is not null;
        RecommendedCard.SetAvailable(available);
        CustomizeCard.SetAvailable(available);
        MethodReason.Text = options.UnavailableReason;
        MethodReason.IsVisible = !available;
        EstimateNotice.IsVisible = available;
        UpdateAnswers.IsVisible = !available || firstStep == Step.Method;
    }

    private ProfileSettings SavedPlan => original with
    {
        Advisor = draft.Advisor,
        Goals = draft.Goals with { Method = original.Goals.Method, UseEstimates = original.Goals.UseEstimates }
    };

    private ProfileSettings PreviewSavedMode()
    {
        var saved = SavedPlan;
        if (saved.Mode == TargetAdjustmentMode.Automatic && Body.Current?.Day <= diary.PlanDay() &&
            TargetAdjustments.Estimate(saved, Body, out _) is DiaryTargets next && next.Calories != saved.Targets.Calories)
            return saved with { Targets = next };
        return saved;
    }

    private async void ContinueWithSetting(object? sender, EventArgs e)
    {
        if (busy || step != Step.Method || !ExistingPlan.IsVisible) return;
        useSavedMode = true;
        draft = SavedPlan;
        await MoveToAsync(Step.Review);
    }

    private async Task ChooseAsync(TargetMethod method)
    {
        if (busy || options is null || step is not (Step.Method or Step.Plan)) return;
        if (method != TargetMethod.Manual && options.Estimate is null) return;
        useSavedMode = false;
        draft = options.Start(method) with
        {
            Adjustment = method == TargetMethod.Manual || !original.Goals.UseEstimates ? null : original.Adjustment
        };
        await MoveToAsync(Step.Plan);
    }

    private async void CustomizeClicked(object? sender, EventArgs e) => await ChooseAsync(TargetMethod.Customize);

    private void ShowPlan()
    {
        bool recommended = draft.Goals.Method == TargetMethod.Recommended;
        bool customize = draft.Goals.Method == TargetMethod.Customize;
        EstimateCard.IsVisible = recommended;
        CustomEstimate.IsVisible = customize;
        TargetsEditor.IsVisible = !recommended;
        KeepTargets.IsVisible = original.Targets.HasValues && draft.Goals.UseEstimates;
        ResetTargets.IsVisible = !recommended;
        ResetTargets.Text = customize ? "Reset to estimate" :
            original.Targets.HasValues ? "Restore saved targets" : "Clear targets";

        if (draft.Goals.UseEstimates && options?.Estimate is { } plan)
        {
            var t = plan.Targets;
            SuggestedCalories.Text = $"{t.Calories:N0} kcal";
            SuggestedBmr.Show(ProfileMetric.Bmr(plan));
            SuggestedMaintenance.Show(ProfileMetric.Maintenance(plan));
            EstimateDetail.Text = plan.GoalStep;
            SuggestedProtein.Text = $"{t.Protein}\u00a0g";
            SuggestedCarbs.Text = $"{t.Carbs}\u00a0g";
            SuggestedFat.Text = $"{t.Fat}\u00a0g";
            CustomCalories.Text = $"Estimate · {t.Calories:N0} kcal";
            CustomMacros.Text = $"Protein {t.Protein}\u00a0g · Carbs {t.Carbs}\u00a0g · Fat {t.Fat}\u00a0g";
        }

        var notes = new List<string>();
        if (customize && customEdits is not null && customBasis != options?.Estimate?.Targets)
            notes.Add("Your estimate changed. We kept your edits. Tap Reset to estimate to use the new numbers.");
        if (draft.Goals.UseEstimates && original.Targets.HasValues)
        {
            var saved = original.Targets;
            var current = new List<string>();
            if (saved.Calories is double kcal) current.Add(DiaryTargets.Format(kcal, "kcal"));
            if (saved.Protein is double protein) current.Add($"Protein {DiaryTargets.Format(protein, "g")}");
            if (saved.Carbs is double carbs) current.Add($"Carbs {DiaryTargets.Format(carbs, "g")}");
            if (saved.Fat is double fat) current.Add($"Fat {DiaryTargets.Format(fat, "g")}");
            notes.Add($"Currently saved · {string.Join(" · ", current)}\nChanges apply only when you save your profile.");
        }
        PlanStatus.Text = string.Join("\n", notes);
        PlanStatus.IsVisible = notes.Count > 0;
        if (recommended) return;

        loading = true;
        try
        {
            if (customize && customEdits is null) customBasis = options?.Estimate?.Targets;
            TargetsEditor.Load(customize ? options!.Estimate!.Targets : original.Targets,
                customize ? customEdits : manualEdits, customize ? null : original.Split);
        }
        finally { loading = false; }
    }

    private void TargetsEdited(object? sender, EventArgs e)
    {
        if (loading || step != Step.Plan) return;
        ClearError(sender, e);
        if (draft.Goals.Method == TargetMethod.Customize) customEdits = TargetsEditor.Capture();
        else if (draft.Goals.Method == TargetMethod.Manual) manualEdits = TargetsEditor.Capture();
    }

    private async void ResetTargetsClicked(object? sender, EventArgs e)
    {
        if (busy) return;
        if (draft.Goals.Method == TargetMethod.Customize) customEdits = null;
        else manualEdits = null;
        await ChooseAsync(draft.Goals.Method!.Value);
    }

    private async void KeepClicked(object? sender, EventArgs e)
    {
        if (busy) return;
        manualEdits = null;
        await ChooseAsync(TargetMethod.Manual);
    }

    private async void ExplainClicked(object? sender, EventArgs e)
    {
        if (options?.Estimate is not { } plan) return;
        await DisplayAlertAsync("How we estimate your targets",
            $"We use the Mifflin–St Jeor equation to estimate the energy you use at rest ({plan.Resting:N0} kcal/day).\n\n" +
            $"Your usual activity, including exercise, brings the estimate to {plan.Maintenance:N0} kcal/day to maintain your weight. " +
            $"{plan.GoalStep} The suggested target is {plan.Targets.Calories:N0} kcal/day.\n\n" +
            "We split the calories into 20% protein, 50% carbs and 30% fat, then round to whole grams. " +
            "Each gram of protein or carbs supplies 4 kcal and each gram of fat supplies 9.\n\n" +
            "These are estimates. Use your prescribed targets if you have them.\n\nMifflin et al., 1990 · PMID 2305711", "OK");
    }

    private async void BackClicked(object? sender, EventArgs e)
    {
        if (busy || step == firstStep) return;
        if (step == Step.Weight) BodyEditor.DiscardInvalidGoal();
        await MoveToAsync(step == Step.Review && useSavedMode ? Step.Method : step - 1);
    }

    protected override bool OnBackButtonPressed()
    {
        if (busy) return true;
        if (step == firstStep) return base.OnBackButtonPressed();
        BackClicked(this, EventArgs.Empty);
        return true;
    }

    private async void EditTargetsClicked(object? sender, EventArgs e) => await MoveToAsync(Step.Method);
    private async void EditAdvisorClicked(object? sender, EventArgs e) => await MoveToAsync(Step.Advisor);
    private async void EditBodyClicked(object? sender, EventArgs e) => await MoveToAsync(Step.Measurements);
    private async void EditGoalsClicked(object? sender, EventArgs e) => await MoveToAsync(Step.About);

    private async void LaterClicked(object? sender, EventArgs e)
    {
        if (busy) return;
        if (step == Step.Measurements)
        {
            BodyEditor.ResetMeasurements();
            ContinueClicked(sender, e);
        }
        else await CloseAsync(save: false);
    }

    private async Task CloseAsync(bool save)
    {
        if (busy) return;
        busy = true;
        ContinueButton.IsEnabled = BackButton.IsEnabled = LaterButton.IsEnabled = false;
        try
        {
            if (save)
            {
                if (draft.Advisor.Kidney is { Enabled: true, ProteinMaximum: double limit } &&
                    draft.Targets.Protein > limit && (draft.Advisor.Kidney != original.Advisor.Kidney
                        || draft.Targets.Protein != original.Targets.Protein))
                {
                    bool proceed = await DisplayAlertAsync("Review protein target", CareWarning.Text,
                        "Keep manual target", "Go back");
                    if (!proceed) return;
                }
                TargetChange? chosen = useSavedMode ? null :
                    draft.Goals.UseEstimates ? TargetChange.Estimate : TargetChange.Manual;
                var review = await Task.Run(() => diary.SaveProfileSettings(original, draft, bodyDraft,
                    useSavedMode || draft.Goals.UseEstimates ? originalBody : null, chosen));
                await DailyTargetsPage.OfferAsync(this, diary, review);
            }
            if (finishWelcome is null) await Navigation.PopAsync();
            else finishWelcome();
        }
        catch (Exception error) when (error is InvalidOperationException or ArgumentException)
        {
            ShowError(error.Message);
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            ShowError("Profile settings could not be saved. Try again.");
        }
        finally
        {
            busy = false;
            ContinueButton.IsEnabled = BackButton.IsEnabled = LaterButton.IsEnabled = true;
        }
    }

    private async Task MoveToAsync(Step next)
    {
        if (busy) return;
        busy = true;
        try
        {
            if (next < firstStep) firstStep = Step.About;
            step = next;
            ShowStep();
            await SetupScroll.ScrollToAsync(0, 0, animated: false);
            SemanticScreenReader.Default.Announce($"{StepCounter.Text}. {StepHeading.Text}");
        }
        finally { busy = false; }
    }

    private void ShowStep()
    {
        int number = (int)step - (int)firstStep + 1;
        int count = (int)Step.Review - (int)firstStep + 1;
        StepCounter.Text = $"Step {number} of {count}";
        SetupProgress.Progress = (double)number / count;
        StepHeading.Text = step switch
        {
            Step.About => "About you",
            Step.Measurements => "Body measurements",
            Step.Goal => "Your goal",
            Step.Weight => "Target weight",
            Step.Activity => "Activity level",
            Step.Connect => "Connect a watch or fitness app",
            Step.Advisor => "Health Advisor",
            Step.Method => "Calorie targets",
            Step.Plan => draft.Goals.Method switch
            {
                TargetMethod.Recommended => "Recommended plan",
                TargetMethod.Customize => "Customize targets",
                _ => "Manual targets"
            },
            _ => "Review and save"
        };
        AboutStep.IsVisible = step == Step.About;
        MeasurementStep.IsVisible = step == Step.Measurements;
        GoalStep.IsVisible = step == Step.Goal;
        WeightStep.IsVisible = step == Step.Weight;
        ActivityStep.IsVisible = step == Step.Activity;
        ConnectStep.IsVisible = step == Step.Connect;
        AdvisorStep.IsVisible = step == Step.Advisor;
        MethodStep.IsVisible = step == Step.Method;
        PlanStep.IsVisible = step == Step.Plan;
        BodyReview.IsVisible = Review.IsVisible = step == Step.Review;
        PersonalReview.IsVisible = CareWarning.IsVisible = false;
        if (step == Step.Weight)
        {
            var label = draft.Goals.Goal is { } goal ? PersonalGoals.Label(goal) : "Track weight";
            WeightContext.Text = Body.Current is { } weight ? $"{label} · Currently {weight.Format(Body.Unit)}" : label;
        }
        if (step == Step.Advisor) UpdateAdvisorAccess();
        if (step == Step.Method) ShowMethods();
        if (step == Step.Plan) ShowPlan();
        if (step == Step.Review)
        {
            PersonalReview.Show(draft, Body);
            CareWarning.Text = EnergyEstimate.CareNotice(draft.Targets, draft.Advisor);
            CareWarning.IsVisible = !string.IsNullOrEmpty(CareWarning.Text);
            BodyReview.Show(Body);
            Review.Show(useSavedMode ? PreviewSavedMode() : draft, reviewing: true);
        }
        LaterButton.Text = step == Step.Measurements ? "Skip this step" :
            firstStep == Step.Method ? "Cancel" : "Set up later";
        ContinueButton.IsVisible = step != Step.Method;
        ContinueButton.Text = step switch
        {
            Step.Advisor => "Choose calorie targets",
            Step.Plan => "Review plan",
            Step.Review => "Save profile",
            _ => "Continue"
        };
        if (step == Step.Connect) UpdateConnectionStep();
        LaterButton.IsVisible = step != Step.Connect;
        BackButton.IsVisible = step != firstStep;
        Grid.SetColumn(LaterButton, BackButton.IsVisible ? 1 : 0);
        Grid.SetColumnSpan(LaterButton, BackButton.IsVisible ? 1 : 2);
        Grid.SetColumnSpan(BackButton, LaterButton.IsVisible ? 1 : 2);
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
