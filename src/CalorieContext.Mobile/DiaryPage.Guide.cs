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
        var progress = GuidePreferences.Visit().Offered();
        GuidePreferences.Save(single ? progress : progress.MoveTo(index));
        if (index == DiaryGuide.Lessons.Length)
        {
            TryShowStreakCelebration();
            SemanticScreenReader.Default.Announce("Tour complete. Replay any lesson in Settings, Help Centre.");
            return;
        }

        var topic = DiaryGuide.Lessons[index].Topic;
        foreach (var child in host.Children.OfType<View>()) AutomationProperties.SetExcludedWithChildren(child, true);
        if (NavigationPage.GetTitleView(this) is View toolbar) toolbar.IsEnabled = false;
        guideOverlay = new GuideOverlay(index, invitation, single, () => invitation ? null : GuideTarget(topic),
            () =>
            {
                if (single) PauseWalkthrough();
                else ShowStep(invitation ? index : index + 1);
            },
            () => ShowStep(index - 1), PauseWalkthrough,
            () =>
            {
                GuidePreferences.Save(GuidePreferences.Read().TurnOff());
                PauseWalkthrough();
            },
            () => ExploreAsync(topic), () => TryHighlightAsync(topic));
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
            GuideTopic.Portion or GuideTopic.Favorites => Tab("DailyTabFood"),
            GuideTopic.Water => Progress.GuideWater.IsVisible ? Progress.GuideWater : WaterTool.IsVisible ? WaterTool : MoreTools,
            GuideTopic.Nutrients => Progress.GuideNutrients,
            GuideTopic.Plans => Progress.GuideModes ?? Link(DashboardLink.MealPlan),
            GuideTopic.QuickAdd => Tab("DailyQuickAdd"),
            GuideTopic.Streak => StreakChip.IsVisible ? StreakChip : null,
            GuideTopic.Recipes or GuideTopic.Kitchen => Link(DashboardLink.Recipes),
            GuideTopic.Advisor or GuideTopic.Connect => Tab("DailyTabHealth"),
            GuideTopic.Measurements => CheckTool.IsVisible ? CheckTool : Tab("DailyQuickAdd"),
            GuideTopic.Progress => Tab("DailyTabTrends"),
            GuideTopic.Fasting => FastTool.IsVisible ? FastTool : MoreTools,
            GuideTopic.Themes => ThemeTool,
            _ => null
        };
    }

    private Task TryHighlightAsync(GuideTopic topic)
    {
        if (opening || !onScreen) return Task.CompletedTask;
        if (topic is GuideTopic.Nutrients or GuideTopic.Plans && Progress.TryGuideTab(topic))
        {
            guideOverlay?.Place();
            return Task.CompletedTask;
        }
        return ExploreAsync(topic);
    }

    private async Task ExploreAsync(GuideTopic topic)
    {
        if (guideOverlay is not { } active || opening || !onScreen ||
            Navigation.NavigationStack.LastOrDefault() != this || Navigation.ModalStack.Count != 0) return;
        opening = true;
        try
        {
            if (topic == GuideTopic.QuickAdd)
            {
                await mainNavigation.QuickAddAsync(this);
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
            // The lessons remain readable. Opening the actual tools follows
            // the same rules as the dashboard, before any page starts work.
            PremiumFeature? feature = topic switch
            {
                GuideTopic.Barcode => PremiumFeature.Barcode,
                GuideTopic.Plans => PremiumFeature.Meals,
                GuideTopic.Recipes or GuideTopic.Kitchen => PremiumFeature.Recipes,
                GuideTopic.Advisor or GuideTopic.Connect => PremiumFeature.Health,
                GuideTopic.Backup => PremiumFeature.ExportAndroid,
                _ => null
            };
            if (feature is { } required && !await PremiumAccess.RequireAsync(this, required)) return;
            ContentPage? page = topic switch
            {
                GuideTopic.Dates => new DiaryCalendarPage(diary, day, mainNavigation.SelectDay),
                GuideTopic.Calories => new ProfilePage(diary),
                GuideTopic.Meal => new FoodSearchPage(diary, catalog, day, "Breakfast"),
                GuideTopic.Barcode => new BarcodePage(diary, catalog, day, null, EntryDestination.Diary),
                GuideTopic.Portion or GuideTopic.Favorites => new FoodSearchPage(diary, catalog, day),
                GuideTopic.Water => new WaterPage(diary, day),
                GuideTopic.Nutrients => new DiaryNutrientsPage(diary, await Task.Run(diary.ReadDiaryNutrients)),
                GuideTopic.Plans => new MealPlanWeekPage(diary, catalog, day, mainNavigation.SelectDay),
                GuideTopic.Recipes or GuideTopic.Kitchen => new RecipeLibraryPage(diary, catalog, day, null, EntryDestination.Diary),
                GuideTopic.Advisor => new HealthAdvisorPage(diary, await Task.Run(diary.ReadHealthAdvisorSettings)),
                GuideTopic.Measurements => new CheckInPage(diary, day),
                GuideTopic.Connect => new HealthConnectPage(diary, day, mainNavigation.Connection),
                GuideTopic.Progress => new TrendsPage(diary, mainNavigation),
                GuideTopic.Themes when Application.Current is App app => new ThemesPage(app),
                GuideTopic.Backup => new BackupExportPage(diary),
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
