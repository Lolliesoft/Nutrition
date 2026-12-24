using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

public partial class DiaryPage
{
    private GuideOverlay? guideOverlay;
    private (int Step, bool Single)? requestedGuide;
    internal bool IsWalkthroughActive => guideOverlay != null || requestedGuide != null;

    private async Task StartWalkthroughAsync(int index, bool single)
    {
        if (requestedGuide != null || !Navigation.NavigationStack.Contains(this)) return;
        if (Navigation.NavigationStack.LastOrDefault() is not Page current ||
            !await PremiumAccess.RequireAsync(current, PremiumFeature.Diary)) return;
        requestedGuide = (index, single);
        // Help and About contain no unsaved editors. Leave this dashboard, including
        // its date, underneath the real feature pages used for each practice step.
        await Navigation.PopToRootAsync(false);
        CheckWalkthrough();
    }

    private void CheckWalkthrough()
    {
        if (!onScreen || Navigation.NavigationStack.LastOrDefault() != this || Navigation.ModalStack.Count != 0 ||
            Content is not Grid || summarySheet != null) return;
        if (guideOverlay != null)
        {
            var visible = guideOverlay;
            Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(150), visible.Place);
            return;
        }
        var progress = GuidePreferences.Visit();
        if (requestedGuide is { } request)
        {
            requestedGuide = null;
            ShowStep(request.Step, single: request.Single);
        }
        else if (progress.CanOffer && !opening && !ShowingStreakCelebration && !WaterUndoPanel.IsVisible &&
            !FoodUndoPanel.IsVisible && !UndoPanel.IsVisible && !TargetNoticePanel.IsVisible)
        {
            ShowStep(progress.Step, invitation: true);
        }
    }

    private void ShowStep(int index, bool invitation = false, bool single = false)
    {
        if (Content is not Grid host) return;
        RemoveGuide();
        var tour = DiaryGuide.ExtraFor(index);
        var progress = GuidePreferences.Visit().Offered();
        GuidePreferences.Save(single || tour != null ? progress : progress.MoveTo(index));
        if (!single && tour != null) GuidePreferences.SaveStep(tour, index);
        var lesson = DiaryGuide.Lessons[index];
        foreach (var child in host.Children.OfType<View>()) AutomationProperties.SetExcludedWithChildren(child, true);
        if (NavigationPage.GetTitleView(this) is View toolbar) toolbar.IsEnabled = false;
        guideOverlay = new GuideOverlay(index, invitation, single, () => invitation ? null : GuideTarget(lesson.Destination),
            () =>
            {
                if (single) PauseWalkthrough();
                else if (invitation) ShowStep(index);
                else if (index == (tour?.End ?? DiaryGuide.CoreCount - 1))
                {
                    if (tour == null)
                        GuidePreferences.Save(GuidePreferences.Read().MoveTo(DiaryGuide.CoreCount));
                    else
                        GuidePreferences.SaveStep(tour, tour.Start);
                    PauseWalkthrough();
                    SemanticScreenReader.Default.Announce("Tour complete. Replay any lesson in Settings, Help Centre.");
                }
                else ShowStep(index + 1);
            },
            () => ShowStep(index - 1), PauseWalkthrough,
            () =>
            {
                GuidePreferences.Save(GuidePreferences.Read().TurnOff());
                PauseWalkthrough();
            },
            () => ExploreAsync(lesson), () => TryHighlightAsync(lesson));
        Grid.SetRowSpan(guideOverlay, 2);
        host.Add(guideOverlay);
    }

    private void PauseWalkthrough()
    {
        GuidePreferences.Save(GuidePreferences.Visit().Offered());
        RemoveGuide();
        TryShowStreakCelebration();
    }

    private void RemoveGuide()
    {
        if (guideOverlay == null || Content is not Grid host) return;
        host.Remove(guideOverlay);
        guideOverlay = null;
        foreach (var child in host.Children.OfType<View>()) AutomationProperties.SetExcludedWithChildren(child, false);
        if (NavigationPage.GetTitleView(this) is View toolbar) toolbar.IsEnabled = true;
    }

    private View? GuideTarget(GuideTopic topic)
    {
        View? Tab(string id) => this.GetVisualTreeDescendants().OfType<Button>().FirstOrDefault(b => b.AutomationId == id);
        View Link(DashboardLink link)
        {
            int i = Array.IndexOf(renderedLinks, link);
            return LinkBar.IsVisible && i >= 0 && i < LinkBar.Children.Count &&
                LinkBar.Children[i] is View shortcut ? shortcut : MoreTools;
        }
        return topic switch
        {
            GuideTopic.Dates => DateHost,
            GuideTopic.Calories => Progress.GuideCalories,
            GuideTopic.Meal => Meals.GetVisualTreeDescendants().OfType<Button>()
                .FirstOrDefault(b => b.AutomationId == "AddMealFood" && b.CommandParameter is "Breakfast"),
            GuideTopic.Barcode => BarcodeTool.IsVisible ? BarcodeTool : MoreTools,
            GuideTopic.MedicationScan => Tab("OpenMedicationTracker"),
            GuideTopic.Portion or GuideTopic.Favorites or GuideTopic.History or GuideTopic.Photos => Tab("DailyTabFood"),
            GuideTopic.Water => Progress.GuideWater.IsVisible ? Progress.GuideWater : WaterTool.IsVisible ? WaterTool : MoreTools,
            GuideTopic.Nutrients or GuideTopic.TargetBars => Progress.GuideNutrients,
            GuideTopic.Plans => Progress.GuideModes ?? Link(DashboardLink.MealPlan),
            GuideTopic.QuickAdd => Tab("DailyQuickAdd"),
            GuideTopic.Streak => StreakChip.IsVisible ? StreakChip : null,
            GuideTopic.Recipes or GuideTopic.Kitchen => Link(DashboardLink.Recipes),
            GuideTopic.Advisor or GuideTopic.Connect or GuideTopic.Sources or GuideTopic.Insights => Tab("DailyTabHealth"),
            GuideTopic.Measurements or GuideTopic.Activities => CheckTool.IsVisible ? CheckTool : Tab("DailyQuickAdd"),
            GuideTopic.Progress or GuideTopic.FoodExercise or GuideTopic.Milestones => Tab("DailyTabTrends"),
            GuideTopic.Fasting => FastTool.IsVisible ? FastTool : MoreTools,
            GuideTopic.Themes => ThemeTool,
            GuideTopic.Notes => NotesTool.IsVisible ? NotesTool : MoreTools,
            GuideTopic.Copy => CopyTool.IsVisible ? CopyTool : MoreTools,
            GuideTopic.Budget => EnergyDetails,
            _ => null
        };
    }

    private Task TryHighlightAsync(GuideLesson lesson)
    {
        if (opening || !onScreen) return Task.CompletedTask;
        var tab = lesson.Destination == GuideTopic.TargetBars ? GuideTopic.Nutrients : lesson.Destination;
        if (tab is GuideTopic.Nutrients or GuideTopic.Plans && PremiumAccess.Allows(PremiumFeature.Diary) &&
            (lesson.RequiredFeature is not { } feature || PremiumAccess.Allows(feature)) && Progress.TryGuideTab(tab))
        {
            guideOverlay?.Place();
            return Task.CompletedTask;
        }
        return ExploreAsync(lesson);
    }

    private async Task ChooseLoggedFoodAsync(GuideOverlay active)
    {
        var date = day;
        bool Current() => onScreen && guideOverlay == active && day == date &&
            Navigation.NavigationStack.LastOrDefault() == this && Navigation.ModalStack.Count == 0;
        var foods = await Task.Run(() => diary.ReadDay(date));
        if (!Current()) return;
        if (foods.Count == 0)
        {
            if (await DisplayAlertAsync($"No foods logged on {date:D}", "Pick another date in the calendar, then tap Choose a logged food again.",
                "Open calendar", "Cancel") && Current())
                await Navigation.PushAsync(new DiaryCalendarPage(diary, date, mainNavigation.SelectDay));
            return;
        }
        var choices = foods.Select((food, i) => $"{i + 1}. {food.Meal} · {food.Name}" +
            (food.HasPortion ? $" · {food.PortionDescription}" : "")).ToArray();
        string? choice = await DisplayActionSheetAsync($"Logged foods · {date:D}", "Cancel", null, choices);
        int index = Array.IndexOf(choices, choice);
        if (index >= 0 && Current()) await EditLoggedFoodAsync(foods[index]);
    }

    private async Task ExploreAsync(GuideLesson lesson)
    {
        if (guideOverlay is not { } active || opening || !onScreen ||
            Navigation.NavigationStack.LastOrDefault() != this || Navigation.ModalStack.Count != 0) return;
        var topic = lesson.Destination;
        opening = true;
        try
        {
            if (!await PremiumAccess.RequireAsync(this, PremiumFeature.Diary)) return;
            if (lesson.RequiredFeature is { } required && !await PremiumAccess.RequireAsync(this, required)) return;
            if (topic == GuideTopic.QuickAdd)
            {
                await mainNavigation.QuickAddAsync(this);
                return;
            }
            if (topic == GuideTopic.EditPortion)
            {
                await ChooseLoggedFoodAsync(active);
                return;
            }
            if (topic == GuideTopic.Streak)
            {
                await ShowStreakAsync();
                return;
            }
            if (topic == GuideTopic.Fasting)
            {
                await FastingPage.OpenAsync(this, diary);
                return;
            }
            if (topic == GuideTopic.Notes)
            {
                if (displayedDay == day) await Navigation.PushModalAsync(new DiaryNotePage(diary, day, displayedNote));
                return;
            }
            if (topic == GuideTopic.Restore)
            {
                await displayWrite;
                displayReset = true;
            }
            ContentPage? page = topic switch
            {
                GuideTopic.Dates => new DiaryCalendarPage(diary, day, mainNavigation.SelectDay),
                GuideTopic.Calories or GuideTopic.Profile => new ProfilePage(diary),
                GuideTopic.Meal => new FoodSearchPage(diary, catalog, day, "Breakfast"),
                GuideTopic.Barcode => new BarcodePage(diary, catalog, day, null, EntryDestination.Diary),
                GuideTopic.MedicationScan => new MedicationTrackerPage(diary, day),
                GuideTopic.Portion or GuideTopic.Favorites or GuideTopic.History or GuideTopic.Photos =>
                    new FoodSearchPage(diary, catalog, day),
                GuideTopic.Water => new WaterPage(diary, day),
                GuideTopic.Nutrients or GuideTopic.TargetBars => new DiaryNutrientsPage(diary, await Task.Run(diary.ReadDiaryNutrients)),
                GuideTopic.MissingValues => new NutrientDayPage(diary, catalog, day,
                    DiaryNutrient.Optional.First(n => n.Id == 1), Progress.Projected),
                GuideTopic.Plans => new MealPlanWeekPage(diary, catalog, day, mainNavigation.SelectDay),
                GuideTopic.Recipes or GuideTopic.Kitchen => new RecipeLibraryPage(diary, catalog, day, null, EntryDestination.Diary),
                GuideTopic.Advisor => new HealthAdvisorPage(diary, await Task.Run(diary.ReadHealthAdvisorSettings)),
                GuideTopic.Measurements or GuideTopic.Activities => new CheckInPage(diary, day),
                GuideTopic.Connect or GuideTopic.Sources => new HealthConnectPage(diary, day, mainNavigation.Connection),
                GuideTopic.Progress or GuideTopic.FoodExercise or GuideTopic.Milestones => new TrendsPage(diary, mainNavigation),
                GuideTopic.Themes when Application.Current is App app => new ThemesPage(app),
                GuideTopic.Backup => new BackupExportPage(diary),
                GuideTopic.Copy => new CopyDayPage(diary, day),
                GuideTopic.Widgets => new WidgetSettingsPage(),
                GuideTopic.Budget => new ActivityGoalsPage(diary, await Task.Run(() => diary.ReadActivityHistory())),
                GuideTopic.Insights => new AdvisorInsightsPage(diary, mainNavigation, day),
                GuideTopic.Premium => new PremiumPage(),
                GuideTopic.Windows => new BackupImportPage(diary, mainNavigation.SelectDay),
                GuideTopic.Restore => new BackupRestorePage(diary, mainNavigation.SelectDay),
                GuideTopic.Reminders => new NotificationSettingsPage(),
                GuideTopic.Transfer => new DiaryTransferPage(diary, day, mainNavigation.SelectDay),
                GuideTopic.Storage => new DiaryMaintenancePage(diary),
                GuideTopic.Privacy => new PrivacyPage(),
                GuideTopic.ReviewTargets => new DailyTargetsPage(diary, await Task.Run(diary.ReadProfileSettings)),
                GuideTopic.Celebrations => new CelebrationSettingsPage(),
                _ => null
            };
            if (page != null && onScreen && guideOverlay == active && Navigation.NavigationStack.LastOrDefault() == this)
                await Navigation.PushAsync(page);
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException or IOException)
        {
            if (onScreen) await DisplayAlertAsync("Guided tour", "Couldn’t open that feature. Try again or continue to the next step.", "OK");
        }
        finally { opening = false; }
    }
}
