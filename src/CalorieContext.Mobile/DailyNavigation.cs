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

    internal Window CreateWindow()
    {
        var window = new Window();
        // Check before the first read creates an empty SQLite file. An upgrade already has a diary.
        bool firstVisit = !Preferences.Default.ContainsKey(WelcomeKey);
        bool welcome = firstVisit ? !diary.DatabaseExists : Preferences.Default.Get(WelcomeKey, false);
        if (firstVisit) Preferences.Default.Set(WelcomeKey, welcome);
        if (!welcome) GuidePreferences.Visit();
        if (location.Tab == DailyTab.Health && !PremiumAccess.Allows(PremiumFeature.Health))
            location = location with { Tab = DailyTab.Diary };
        SetRoot(welcome ? new WelcomePage(diary, SelectDay, RestoreCompleted, FinishWelcome) : CreatePage(location.Tab, launching: true));
        window.Resumed += ResumeVisibleDay;
        window.Stopped += (_, _) =>
        {
            _ = HomeWidgets.RefreshAsync();
            if (connection.IsValueCreated) connection.Value.Forget();
            (navigation?.CurrentPage as DiaryPage)?.CancelSharedDiaryCheck();
        };
        return window;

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
        if (!IsCurrentRoot(page))
        {
            Android.Widget.Toast.MakeText(Android.App.Application.Context,
                "Finish the open screen, then tap the widget again.", Android.Widget.ToastLength.Short)?.Show();
            return;
        }
        var today = Today;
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
            if (tab == DailyTab.Health && !await PremiumAccess.RequireAsync(from, PremiumFeature.Health)) return;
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
            Padding = new Thickness(6, 3, 6, 4),
            ColumnSpacing = 2,
            // Keep + centered and give Dashboard and Progress more room at larger text sizes.
            ColumnDefinitions = [new(new GridLength(1.2, GridUnitType.Star)), new(new GridLength(.8, GridUnitType.Star)),
                new(new GridLength(48)), new(new GridLength(.9, GridUnitType.Star)), new(new GridLength(1.1, GridUnitType.Star))]
        };
        bar.SetDynamicResource(VisualElement.BackgroundColorProperty, "CardSurface");
        AddTab(DailyTab.Diary, 0);
        AddTab(DailyTab.Food, 1);
        var quick = new Button
        {
            AutomationId = "DailyQuickAdd",
            CornerRadius = 24,
            HeightRequest = 48,
            Padding = 0,
            WidthRequest = 48,
            MinimumWidthRequest = 0,
            HorizontalOptions = LayoutOptions.Center
        };
        SemanticProperties.SetDescription(quick, "Quick add");
        quick.Clicked += async (_, _) => await QuickAddAsync(page);
        var plus = new GlyphView { Symbol = AppGlyph.Plus, WidthRequest = 26, HeightRequest = 26,
            HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center };
        plus.SetDynamicResource(GlyphView.TintProperty, "AccentText");
        bar.Add(new Grid { WidthRequest = 48, HeightRequest = 48, HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center, Children = { quick, plus } }, 2, 0);
        AddTab(DailyTab.Health, 3);
        AddTab(DailyTab.Trends, 4);

        var rule = new BoxView { HeightRequest = 1 };
        rule.SetDynamicResource(BoxView.ColorProperty, "Divider");
        return new VerticalStackLayout { Children = { rule, bar } };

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
                FontSize = 12,
                Padding = new Thickness(0, 23, 0, 3),
                MinimumHeightRequest = 54,
                MinimumWidthRequest = 0,
                CornerRadius = 10
            };
            button.SetDynamicResource(Button.TextColorProperty, "Accent");
            if (active)
                button.SetDynamicResource(VisualElement.BackgroundColorProperty, "AccentSurface");
            else
                button.BackgroundColor = Colors.Transparent;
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
                    DailyTab.Food => AppGlyph.Food,
                    DailyTab.Health => AppGlyph.Health,
                    DailyTab.Trends => AppGlyph.Trends,
                    _ => AppGlyph.Diary
                },
                WidthRequest = 19,
                HeightRequest = 19,
                HorizontalOptions = LayoutOptions.Center,
                VerticalOptions = LayoutOptions.Start,
                Margin = new Thickness(0, 7, 0, 0)
            };
            icon.SetDynamicResource(GlyphView.TintProperty, "Accent");
            var item = new Grid { Children = { button, icon } };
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
        if (choice == QuickAddAction.Barcode && !await PremiumAccess.RequireAsync(from, PremiumFeature.Barcode)) return;
        if (choice == QuickAddAction.Biometric && !await PremiumAccess.RequireAsync(from, PremiumFeature.Health)) return;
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
        // The trial or paid term can end in the background, even on the same calendar day.
        if (navigation?.CurrentPage is HealthPage hub && IsCurrentRoot(hub) && !PremiumAccess.Allows(PremiumFeature.Health))
        {
            await OpenDiaryAsync(hub, Day);
            return;
        }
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
