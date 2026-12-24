namespace CalorieContext.Mobile;

internal sealed class DailyNavigation(DiaryStore diary, FoodCatalog catalog)
{
    private const string TabKey = "diary_open_tab";
    private const string DateKey = "diary_open_date";
    internal const string WelcomeKey = "profile_welcome_pending";
    private DiaryLocation location = DiaryLocation.Restore(Preferences.Default.Get(TabKey, ""), Preferences.Default.Get(DateKey, ""));
    private DateOnly lastLocalDay = Today;
    private NavigationPage? navigation;
    private bool opening;

    internal static DateOnly Today => DateOnly.FromDateTime(DateTime.Today);
    internal DateOnly Day => location.Day(Today);
    private readonly Lazy<ConnectedHealth> connection = new(HealthPlatform.CreateConnection);
    internal ConnectedHealth Connection => connection.Value;
    internal FoodCatalog Catalog => catalog;

    private static PremiumFeature TabAccess(DailyTab tab) => tab switch
    {
        DailyTab.Health => PremiumFeature.Health,
        DailyTab.Trends => PremiumFeature.Progress,
        _ => PremiumFeature.Diary
    };

    // Inspect the whole route. For example a camera, editor or calendar can cover
    // a scanner or report when the phone is put to sleep just before a cutoff.
    private static PremiumFeature? PageAccess(Page page) => page switch
    {
        HealthPage or HealthConnectPage or HealthAdvisorPage or HealthRecordsPage or MeasurementsPage or
            BiometricEditorPage or WorkoutPage or AdvisorInsightsPage => PremiumFeature.Health,
        TrendsPage or WeeklyReportPage or MonthlyNutritionPage or TargetTrendsPage or TargetBudgetPage or
            GoalCalendarPage or TrainingPage or WorkoutInsightsPage => PremiumFeature.Progress,
        NutritionHistoryPage nutrition => nutrition.RequiredAccess,
        MealPlanPage or MealPlanWeekPage or SavedMealsPage => PremiumFeature.Meals,
        RecipeLibraryPage or RecipeEditorPage or RecipeImportPage => PremiumFeature.Recipes,
        PantryPage or KitchenPage => PremiumFeature.Pantry,
        ShoppingListPage => PremiumFeature.Shopping,
        FastingPage => PremiumFeature.Fasting,
        BarcodePage scan => scan.DestinationFeature,
        ScanMealPage list => list.RequiredAccess,
        MedicationScanPage => PremiumFeature.MedicationScanner,
        CheckInEditorPage editor => editor.RequiredAccess,
        ActivityPage or ActivityLibraryPage or WorkoutHistoryPage => PremiumFeature.Activity,
        BackupExportPage => PremiumFeature.ExportAndroid,
        BackupRestorePage => PremiumFeature.ImportAndroid,
        BackupImportPage import => import.RequiredAccess,
        DiaryTransferPage or SharedDiaryFolderPage => PremiumFeature.Transfer,
        _ => null
    };

    internal Window CreateWindow()
    {
        // Start on first foreground use, never from a widget, reminder or broadcast receiver.
        PremiumAccess.StartSession();
        var window = new Window();
        // Check before the first read creates an empty SQLite file. An upgrade already has a diary.
        bool firstVisit = !Preferences.Default.ContainsKey(WelcomeKey);
        bool welcome = firstVisit ? !diary.DatabaseExists : Preferences.Default.Get(WelcomeKey, false);
        if (firstVisit) Preferences.Default.Set(WelcomeKey, welcome);
        if (!welcome) GuidePreferences.Visit();
        var access = PremiumAccess.Current;
        if (!access.Allows(TabAccess(location.Tab)))
            location = location with { Tab = DailyTab.Diary };
        SetRoot(welcome && access.Allows(PremiumFeature.Diary)
            ? new WelcomePage(diary, SelectDay, RestoreCompleted, FinishWelcome)
            : CreatePage(location.Tab, launching: true));
        if (PremiumAccess.Staged)
        {
            var timer = window.Dispatcher.CreateTimer();
            timer.Interval = TimeSpan.FromSeconds(30);
            timer.Tick += RefreshAccess;
            timer.Start();
            window.Resumed += (sender, args) =>
            {
                RefreshAccess(sender, args);
                timer.Start();
            };
            window.Stopped += (_, _) => timer.Stop();
            window.Destroying += (_, _) => timer.Stop();
            window.ModalPopped += (_, _) => window.Dispatcher.Dispatch(() => RefreshAccess(window, EventArgs.Empty));
        }
        window.Resumed += ResumeVisibleDay;
        window.Stopped += (_, _) =>
        {
            _ = HomeWidgets.RefreshAsync();
            if (connection.IsValueCreated) connection.Value.Forget();
            (navigation?.CurrentPage as DiaryPage)?.CancelSharedDiaryCheck();
        };
        return window;

        void RefreshAccess(object? sender, EventArgs args)
        {
            var current = PremiumAccess.Current;
            if (navigation == null) return;
            if (current.TrialDay != access.TrialDay || current.AccessStage != access.AccessStage)
                (navigation.CurrentPage as DiaryPage)?.UpdateAccessCountdown();
            if (current.AccessStage == access.AccessStage)
            {
                access = current;
                return;
            }
            // Never replace the root mid-transition or dismiss an open subscription
            // page or modal. Check again once it closes, before normal use resumes.
            if (opening || navigation.CurrentPage is PremiumPage || navigation.Navigation.ModalStack.Count > 0)
                return;
            bool history = navigation.Navigation.NavigationStack.FirstOrDefault() is DiaryHistoryPage;
            bool restricted = current.AccessStage > access.AccessStage &&
                navigation.Navigation.NavigationStack.Any(page => PageAccess(page) is { } feature && !current.Allows(feature));
            access = current;
            bool readOnly = !current.Allows(PremiumFeature.Diary);
            if (history == readOnly && !restricted) return;
            location = location with { Tab = DailyTab.Diary };
            Preferences.Default.Set(TabKey, DailyTab.Diary.ToString());
            SetRoot(CreatePage(DailyTab.Diary));
        }

        void MarkComplete() => Preferences.Default.Set(WelcomeKey, false);
        void FinishWelcome()
        {
            if (Preferences.Default.Get(WelcomeKey, false))
                GuidePreferences.Save(TourProgress.Enrol(Today));
            MarkComplete();
            location = location with { Tab = DailyTab.Diary };
            SetRoot(CreatePage(DailyTab.Diary));
        }
        void RestoreCompleted()
        {
            if (Preferences.Default.Get(WelcomeKey, false))
                GuidePreferences.Save(TourProgress.Enrol(Today));
            MarkComplete();
            if (navigation?.Navigation.NavigationStack.FirstOrDefault() is not WelcomePage start) return;
            if (navigation.CurrentPage == start)
            {
                FinishWelcome();
                return;
            }
            // Keep the result screen on top. Replacing the entire NavigationPage
            // during Android's back transition can detach its current fragment.
            location = location with { Tab = DailyTab.Diary };
            Preferences.Default.Set(TabKey, DailyTab.Diary.ToString());
            navigation.Navigation.InsertPageBefore(CreatePage(DailyTab.Diary), start);
            navigation.Navigation.RemovePage(start);
        }
        void SetRoot(ContentPage root)
        {
            navigation = new NavigationPage(root);
            if (PremiumAccess.Staged)
                navigation.Popped += (_, _) => window.Dispatcher.Dispatch(() => RefreshAccess(window, EventArgs.Empty));
            navigation.SetDynamicResource(NavigationPage.BarBackgroundColorProperty, "ToolbarBackground");
            navigation.SetDynamicResource(NavigationPage.BarTextColorProperty, "ToolbarText");
            window.Page = navigation;
        }
    }

    internal void SelectDay(DateOnly day)
    {
        location = location.SelectDay(day, Today);
        if (location.SavedDay is string date)
            Preferences.Default.Set(DateKey, date);
        else
            Preferences.Default.Remove(DateKey);
    }

    internal Task OpenDiaryAsync(ContentPage from, DateOnly day) =>
        SelectTabAsync(from, DailyTab.Diary, day);

    internal async Task OpenRecapDayAsync(ContentPage from, DateOnly day)
    {
        if (opening || navigation?.CurrentPage != from || navigation.Navigation.NavigationStack.FirstOrDefault() is not ContentPage root
            || root is WelcomePage || navigation.Navigation.ModalStack.Count != 0) return;
        if (root is DiaryPage) SelectDay(day);
        await navigation.PopToRootAsync(false);
        if (root is not DiaryPage) await OpenDiaryAsync(root, day);
    }

    internal Task OpenNutrientTrendsAsync(ContentPage from, AdvisorNutrient nutrient) =>
        SelectTabAsync(from, DailyTab.Trends, nutrient: nutrient);

    internal Task OpenTargetCalendarAsync(ContentPage from) => SelectTabAsync(from, DailyTab.Trends, targets: true);

    internal Task OpenHealthAsync(ContentPage from) => SelectTabAsync(from, DailyTab.Health);

    // Home-screen actions always refer to the local day, even when the app was
    // browsing history. Never pop an editor or overwrite an unfinished form.
    internal async Task OpenWidgetAsync(string destination)
    {
        if (opening || navigation?.CurrentPage is not ContentPage page || page is WelcomePage ||
            destination is not ("today" or "food" or "scan" or "check" or "water")) return;
        if (navigation.Navigation.ModalStack.Count != 0) return;
        if (!IsCurrentRoot(page) || page is DiaryPage { HasOpenDashboardAction: true })
        {
            Android.Widget.Toast.MakeText(Android.App.Application.Context,
                "Finish the open screen, then tap the widget again.", Android.Widget.ToastLength.Short)?.Show();
            return;
        }
        var today = Today;
        // Reading today stays available after the editable diary expires. A
        // previously rendered add/scan shortcut must still pass its access checks.
        if (destination == "today" && page is DiaryHistoryPage history)
        {
            await history.OpenTodayAsync();
            return;
        }
        if (!await PremiumAccess.RequireAsync(page, PremiumFeature.Diary) || !IsCurrentRoot(page)) return;
        if (destination == "today")
        {
            if (page is DiaryPage dashboard)
            {
                SelectDay(today);
                await dashboard.RefreshSelectedDayAsync();
            }
            else await OpenDiaryAsync(page, today);
            return;
        }
        opening = true;
        try
        {
            if (destination == "food") await page.Navigation.PushAsync(new FoodSearchPage(diary, catalog, today));
            else await OpenQuickChoiceAsync(page, today, destination switch
            {
                "scan" => QuickAddAction.Barcode,
                "check" => QuickAddAction.CheckIn,
                _ => QuickAddAction.Water
            });
        }
        finally { opening = false; }
    }

    private async Task SelectTabAsync(ContentPage from, DailyTab tab, DateOnly? day = null, AdvisorNutrient? nutrient = null,
        bool targets = false)
    {
        if (opening || location.Tab == tab || !IsCurrentRoot(from))
            return;

        opening = true;
        try
        {
            if (!await PremiumAccess.RequireAsync(from, TabAccess(tab))) return;
            if (day is DateOnly selected)
                SelectDay(selected);
            await navigation!.PushAsync(CreatePage(tab, nutrient, targets: targets), animated: false);
            navigation.Navigation.RemovePage(from);
            location = location with { Tab = tab };
            Preferences.Default.Set(TabKey, tab.ToString());
        }
        finally
        {
            opening = false;
        }
    }

    private ContentPage CreatePage(DailyTab tab, AdvisorNutrient? nutrient = null, bool launching = false, bool targets = false)
    {
        if (!PremiumAccess.Allows(PremiumFeature.Diary)) return new DiaryHistoryPage(diary, Day);
        ContentPage page = tab switch
        {
            DailyTab.Food => new FoodSearchPage(diary, catalog, Day, mainNavigation: this),
            DailyTab.Health => new HealthPage(diary, this),
            DailyTab.Trends => new TrendsPage(diary, this, nutrient, targets),
            _ => new DiaryPage(diary, catalog, this, launching)
        };
        NavigationPage.SetHasBackButton(page, false);
        var content = page.Content ?? throw new InvalidOperationException("A main tab requires page content.");
        page.Content = null;
        var grid = new Grid { RowDefinitions = [new(GridLength.Star), new(GridLength.Auto)] };
        grid.Add(content);
        grid.Add(CreateBar(page, tab), 0, 1);
        page.Content = grid;
        return page;
    }

    private View CreateBar(ContentPage page, DailyTab selected)
    {
        var bar = new Grid
        {
            Padding = new Thickness(4, 2),
            ColumnSpacing = 0,
            // Keep + centered and give Dashboard and Progress more room at larger text sizes.
            ColumnDefinitions = [new(new GridLength(1.19, GridUnitType.Star)), new(new GridLength(.81, GridUnitType.Star)),
                new(new GridLength(56)), new(new GridLength(.86, GridUnitType.Star)), new(new GridLength(1.14, GridUnitType.Star))]
        };
        AddTab(DailyTab.Diary, 0);
        AddTab(DailyTab.Food, 1);
        var diamond = new Border
        {
            WidthRequest = 46, HeightRequest = 46, Rotation = 45, StrokeThickness = 0,
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 14 },
            HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center, InputTransparent = true
        };
        diamond.SetDynamicResource(VisualElement.BackgroundProperty, "DockDiamond");
        var quick = new Button
        {
            AutomationId = "DailyQuickAdd",
            CornerRadius = 28, Padding = 0, MinimumWidthRequest = 48, MinimumHeightRequest = 56,
            BackgroundColor = Colors.Transparent
        };
        SemanticProperties.SetDescription(quick, "Quick add");
        quick.Clicked += async (_, _) => await QuickAddAsync(page);
        var plus = new GlyphView { Symbol = AppGlyph.DockAdd, WidthRequest = 28, HeightRequest = 28,
            HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center };
        plus.SetDynamicResource(GlyphView.TintProperty, "DockDepth");
        bar.Add(new Grid { Children = { diamond, plus, quick } }, 2, 0);
        AddTab(DailyTab.Health, 3);
        AddTab(DailyTab.Trends, 4);

        var dock = new Border
        {
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 21 },
            StrokeThickness = 0, Margin = new Thickness(8, 4, 8, 7), Content = bar,
            Shadow = new Shadow { Brush = Brush.Black, Offset = new Point(0, 2), Radius = 5, Opacity = .16f }
        };
        dock.SetDynamicResource(VisualElement.BackgroundProperty, "DockBackground");
        return dock;

        void AddTab(DailyTab tab, int column)
        {
            bool active = tab == selected;
            string label = tab switch
            {
                DailyTab.Diary => "Dashboard",
                DailyTab.Food => "Foods",
                DailyTab.Trends => "Progress",
                _ => tab.ToString()
            };
            var button = new Button
            {
                Text = label,
                AutomationId = $"DailyTab{tab}",
                FontSize = 12, FontAutoScalingEnabled = false, FontAttributes = active ? FontAttributes.Bold : FontAttributes.None,
                Padding = new Thickness(0, 34, 0, 4),
                MinimumHeightRequest = 60, BackgroundColor = Colors.Transparent,
                MinimumWidthRequest = 0,
                CornerRadius = 18
            };
            string ink = active ? "DockSelected" : "DockInk";
            button.SetDynamicResource(Button.TextColorProperty, ink);
            button.SizeChanged += (_, _) =>
            {
                if (button.Width <= 0) return;
                var scale = Android.App.Application.Context.Resources?.Configuration?.FontScale ?? 1;
                var size = DashboardSettings.ActionTextSize(button.Width, scale, 12, label.Length * .58);
                if (button.FontSize != size) button.FontSize = size;
            };
            SemanticProperties.SetDescription(button, active ? $"{label}, selected" : label);
            button.Clicked += async (_, _) =>
            {
                if (tab == DailyTab.Health && page is DiaryPage { ShowHealthSummaryFirst: true } dashboard)
                    await dashboard.ShowSummaryAsync(workouts: false);
                else
                    await SelectTabAsync(page, tab);
            };
            var icon = new GlyphView
            {
                Symbol = tab switch
                {
                    DailyTab.Food => AppGlyph.DockFoods,
                    DailyTab.Health => AppGlyph.DockHealth,
                    DailyTab.Trends => AppGlyph.DockProgress,
                    _ => AppGlyph.DockDashboard
                },
                WidthRequest = 24,
                HeightRequest = 24,
                HorizontalOptions = LayoutOptions.Center,
                VerticalOptions = LayoutOptions.Center
            };
            icon.SetDynamicResource(GlyphView.TintProperty, ink);
            var marker = new Border
            {
                InputTransparent = true, StrokeThickness = 0, WidthRequest = 50, HeightRequest = 31,
                Margin = new Thickness(0, 4, 0, 0), HorizontalOptions = LayoutOptions.Center,
                VerticalOptions = LayoutOptions.Start, Content = icon,
                StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 16 }
            };
            if (active)
            {
                marker.SetDynamicResource(VisualElement.BackgroundColorProperty, "DockPill");
                icon.SetDynamicResource(GlyphView.DetailProperty, "DockDepth");
            }
            var item = new Grid { Children = { marker, button } };
            bar.Add(item, column, 0);
        }
    }

    private bool IsCurrentRoot(ContentPage page) => navigation is { } stack && ReferenceEquals(stack.CurrentPage, page)
        && stack.Navigation.NavigationStack.Count == 1 && stack.Navigation.ModalStack.Count == 0;

    internal async Task OpenQuickActionAsync(ContentPage from, QuickAddAction choice)
    {
        if (opening || !IsCurrentRoot(from))
            return;
        opening = true;
        try { await OpenQuickChoiceAsync(from, Day, choice); }
        finally { opening = false; }
    }

    internal async Task QuickAddAsync(ContentPage from)
    {
        if (opening || !IsCurrentRoot(from))
            return;

        opening = true;
        try
        {
            if (!await PremiumAccess.RequireAsync(from, PremiumFeature.Diary)) return;
            var day = Day;
            var choice = await new QuickAddPage(day).ChooseAsync(from.Navigation);
            if (choice is QuickAddAction selected && IsCurrentRoot(from))
                await OpenQuickChoiceAsync(from, day, selected);
        }
        finally
        {
            opening = false;
        }
    }

    private async Task OpenQuickChoiceAsync(ContentPage from, DateOnly day, QuickAddAction choice)
    {
        var feature = choice switch
        {
            QuickAddAction.Biometric => PremiumFeature.Health,
            QuickAddAction.Barcode => PremiumFeature.Barcode,
            _ => PremiumFeature.Diary
        };
        if (!await PremiumAccess.RequireAsync(from, feature)) return;
        if (choice == QuickAddAction.BuildMeal)
        {
            await ScanMealPage.OpenAsync(from, diary, catalog, day);
            return;
        }
        ContentPage? page = choice switch
        {
            QuickAddAction.Breakfast or QuickAddAction.Lunch or QuickAddAction.Dinner or QuickAddAction.Snacks =>
                new FoodSearchPage(diary, catalog, day, choice.ToString()),
            QuickAddAction.Barcode => new BarcodePage(diary, catalog, day, null, EntryDestination.Diary),
            QuickAddAction.Water => new WaterPage(diary, day),
            QuickAddAction.CheckIn => new CheckInPage(diary, day),
            QuickAddAction.Biometric => new BiometricEditorPage(diary, day),
            _ => null
        };
        if (page is null)
            return;
        await from.Navigation.PushAsync(page);
        if (page is BarcodePage barcode)
            await barcode.BeginScanAsync();
    }

    private async void ResumeVisibleDay(object? sender, EventArgs e)
    {
        GuidePreferences.Visit();
        if (navigation?.CurrentPage is DiaryHistoryPage || !PremiumAccess.Allows(TabAccess(location.Tab))) return;
        if (navigation?.CurrentPage is DiaryPage visible && navigation.Navigation.ModalStack.Count == 0)
            visible.RefreshSharedDiaryNotice();
        var today = Today;
        if (today == lastLocalDay)
            return;
        lastLocalDay = today;

        switch (navigation?.CurrentPage)
        {
            // DiaryPage already refreshes on every resume, including a change of day.
            case HealthPage health:
                await health.RefreshSelectedDayAsync();
                break;
            case TrendsPage trends:
                await trends.RefreshSelectedDayAsync();
                break;
            case FoodSearchPage food:
                food.ShowLoggingContext();
                break;
        }
    }
}
