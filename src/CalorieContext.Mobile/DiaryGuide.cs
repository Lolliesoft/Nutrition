namespace CalorieContext.Mobile;

// The same copy powers the guided steps, search and offline reference pages.
internal enum GuideTopic
{
    Dates, Calories, Meal, Barcode, Portion, Water, Nutrients, Plans, QuickAdd, Streak,
    Favorites, Recipes, Kitchen, Advisor, Measurements, Connect, Progress, Fasting, Themes, Backup
}

internal sealed record GuideLesson(GuideTopic Topic, string Category, string Title, string Summary,
    string Action, string Where, string Try, string Tip)
{
    internal bool Matches(string? search) => string.IsNullOrWhiteSpace(search) ||
        search.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).All(word =>
            new[] { Category, Title, Summary, Action, Where, Try, Tip }.Any(s =>
                s.Contains(word, StringComparison.OrdinalIgnoreCase)));
}

internal static class DiaryGuide
{
    internal const int PerDay = 10;
    private const string Start = "Getting started", Food = "Food and nutrition", Cook = "Recipes and meal planning",
        Health = "Health and fitness", Reports = "Reports and progress", Backup = "Backup and synchronization",
        Tips = "Tips and tricks";

    internal static readonly GuideLesson[] Lessons =
    [
        new(GuideTopic.Dates, Start, "Welcome to CalorieContext",
            "The date sets where new entries go. Tap it to open the calendar. You can try each feature or just read along.",
            "Open calendar", "Dashboard → date",
            "A dot marks a day with food logged. Choose a day to review its meals. Tap Go to today on the dashboard to return. No account is required.",
            "The tour uses your real diary. Quick adds save immediately. Find the tour again in Settings → Help Centre."),
        new(GuideTopic.Calories, Start, "Read your calorie gauge",
            "The arc fills as you log food. It turns yellow at 80% and red above your target. Use Profile to set or review your target.",
            "Review profile", "Dashboard → profile icon → Choose calorie targets",
            "Check the date and calories left. For example, logging 500 kcal against a 2,000 kcal target leaves 1,500 kcal.",
            "A partial total means some foods lack calorie data. Net subtracts active calories from logged food. In Profile → Activity & sleep goals you can optionally add a limited allowance to today’s gauge using saved workouts or Health Connect."),
        new(GuideTopic.Meal, Start, "Log a meal",
            "Use + beside Breakfast, Lunch, Dinner or Snacks. Choose Add food if a menu opens, then search by name and check the portion.",
            "Try breakfast", "Dashboard → + beside Breakfast",
            "Choose All → All sources and search for banana. Tap the food name to check the portion and meal. Use Back to leave or Add to diary to save.",
            "The + next to a search result can log it immediately. To reuse a whole meal, expand it on the dashboard and tap the bookmark."),
        new(GuideTopic.Barcode, Food, "Find a packaged food",
            "Scan the barcode or enter its printed number. Your saved labels and the offline catalog are checked first. Verify the product and serving.",
            "Open barcode lookup", "Dashboard → barcode, or Foods → Barcode",
            "Unmatched codes go to Open Food Facts and, with your API key, USDA by default. If no label matches, tap Enter package label.",
            "Turn off automatic barcode lookup in Settings → Privacy and permissions. You can still tap Search online for one code. Foods → Scan label reads Nutrition Facts."),
        new(GuideTopic.Portion, Food, "Check Nutrition Facts",
            "Choose a food by name to open its details. Change the portion and watch the calories and nutrient amounts update before you log it.",
            "Find a food", "Foods → All → food name",
            "For a food measured in grams, try changing 100 g to 50 g. Tap Show vitamins and minerals. Use Back to leave without logging it.",
            "A dash means the amount is unknown. % Daily Value uses standard references, separate from your own targets. Canadian Nutrient File foods use Canadian values."),
        new(GuideTopic.Water, Start, "Track your water",
            "The drop fills toward your water goal. On the water card, + adds a drink and − removes water. Tap the drop to review the day or enter a different amount.",
            "Open water log", "Dashboard → water drop, or + → Log water",
            "Check the date and Water unit. For your own bottle size, enter the amount and tap Log water. Set a goal to see your progress in the drop.",
            "After a dashboard adjustment, Undo appears at the top for seven seconds. Later, use Edit or Remove in the water log."),
        new(GuideTopic.Nutrients, Food, "Go beyond macros",
            "Macros shows protein, carbs and fat. Nutrients shows up to three choices such as sodium, fibre or potassium. Use the sliders icon to change them.",
            "Choose nutrients", "Dashboard → sliders icon beside Nutrients",
            "Choose up to three different nutrients and tap Save nutrients. Switch tabs to see daily totals and the breakdown under each expanded meal.",
            "Tap a nutrient to explore the day. If you see 2/3 with data, one food is missing that value and the subtotal covers only two foods."),
        new(GuideTopic.Plans, Cook, "Consumed or Projected?",
            "Consumed counts logged foods. Projected adds the foods still planned for this date. With no plans left to log, Projected is off or hidden.",
            "Open meal plan", "Dashboard → Meal plan, or Settings → Meal planner",
            "Choose the same day in Meal planner. Tap Add food, choose a food and use Add to draft. Return to the dashboard and tap Projected to preview it.",
            "When you eat it, expand the planned meal and tap Log breakfast or the matching meal button. This moves it to Consumed. Adding it separately could count it twice."),
        new(GuideTopic.QuickAdd, Tips, "Use Quick add",
            "The diamond + opens shortcuts for your selected day from any main tab. Choose a meal, log water, scan a barcode or add a check-in.",
            "Try Quick add", "Centre + on the bottom navigation bar",
            "Check the date at the top. Choose a meal to open Foods with it selected, or tap Cancel to go back.",
            "Home screen widgets use today’s date. To log several foods on an earlier day, choose the date on the dashboard, then tap + → Meal Builder."),
        new(GuideTopic.Streak, Start, "Your first diary streak",
            "Logging food on consecutive days builds your streak. Every milestone celebrates showing up. You keep your badges even after a break.",
            "View badges", "Dashboard → streak on today’s date, or Settings → Diary streak",
            "Log food three days in a row to earn your first badge. Custom foods count too. Water, plans and check-ins alone don’t extend your streak.",
            "Tap an earned badge to replay its celebration. You can switch off confetti or hide the streak. Find the second part of the tour in Help Centre."),
        new(GuideTopic.Favorites, Food, "Build your food library",
            "Save foods you use often in Favorites. Use Custom for a food that’s missing from the catalog, or scan its Nutrition Facts label.",
            "Open Foods", "Foods → Favorites or Custom",
            "Tap a star to add a food to Favorites. To save your own without logging it, tap Custom → Create custom food and enter the serving and nutrition.",
            "In Recent, tap a portion marked ▾. Try Half once or Double once to preview a different amount without changing your default."),
        new(GuideTopic.Recipes, Cook, "Create or import a recipe",
            "Create a recipe from scratch, paste an ingredient list or import a recipe URL. Check each ingredient and the batch size before saving.",
            "Open recipes", "Foods → Recipes",
            "Tap + New recipe or Import recipe. Review quantities and units. Only confirmed ingredients count. A four-serving batch splits those totals four ways.",
            "Import from link contacts the website. If a link fails, paste one ingredient per line and tap Match ingredients. This also works offline."),
        new(GuideTopic.Kitchen, Cook, "From meal plan to shopping",
            "Plan meals for the week, check what’s in your pantry and use the shopping list to see what you still need to buy.",
            "Open the kitchen", "Foods → Recipes → Pantry or Shopping list",
            "Check the week in Shopping list. Tap Review stock to compare with your pantry. In To buy, tap an item to mark it as purchased.",
            "Open Purchased → Stock pantry to review what to put away. If an item is missing, check its quantity and whether you already stocked it."),
        new(GuideTopic.Advisor, Health, "Set up Health Advisor",
            "Select the checks relevant to you, including allergies and care plans. Review what triggered a notice before deciding what to log.",
            "Open Health Advisor", "Health → Health Advisor → Edit checks",
            "Review Daily checks, Care plans, Allergies and Food safety. Use limits from your clinician. Tap Save settings to apply your choices.",
            "In Food details, tap the information icon beside a check to see what it used. Missing data can hide a risk. Always check the package for allergens."),
        new(GuideTopic.Measurements, Health, "Record a check-in",
            "Keep track of weight and other measurements over time. Choose the correct date and unit before you save.",
            "Open check-in", "Quick add → Add check-in, or Health → Check-ins",
            "Check the date. Choose Record weight or Edit weight, select lb or kg, then enter the reading. Tap Save to keep it or Back to exit.",
            "Use Progress to compare weights. For other measurements, choose Quick add → Log biometric. Review calorie targets separately in Profile."),
        new(GuideTopic.Connect, Health, "Connect a watch or scale",
            "Sync Fitbit, Garmin or Samsung with its companion app. In Health Connect, choose which readings CalorieContext can read.",
            "Review Health Connect", "Health → Health Connect → Open",
            "Allow the companion app to write the reading. Tap Connect & sync or Manage to grant read access. Choose the day and source, then tap Sync now.",
            "Missing a reading? Check All sources and the date. A dash isn’t zero. Use Check connection for help or Manage to change access."),
        new(GuideTopic.Progress, Reports, "Read your progress",
            "Choose a week to compare calories and weight. Browsing weeks in Overview keeps your dashboard date unchanged.",
            "Open Progress", "Progress → Overview → date range",
            "Tap the date range → Choose a date. With at least two weights in the week, drag across the graph to compare them. Try Nutrients to explore intake.",
            "Tap a day on the calorie chart to open that diary. Before sharing a Weekly report, check the selected sections and who will receive it."),
        new(GuideTopic.Fasting, Health, "Manage fasting reminders",
            "Intermittent fasting is optional. You can review a schedule, set a start date and times, or control a timer manually.",
            "View fasting settings", "Settings → Intermittent fasting",
            "Check the date, times and Repeat daily. For a manual timer, turn off Start automatically and tap Save schedule. Use Start when ready.",
            "In Settings → Notifications, choose alerts at the start, 15 minutes before the end or at the end. Follow your care team’s advice."),
        new(GuideTopic.Themes, Tips, "Make the dashboard yours",
            "Tap the brush to pick a colour or switch between System, Light and Dark. Theme changes apply immediately. The pencil edits your dashboard.",
            "Try themes", "Dashboard → brush, or Settings → Themes",
            "In Settings → Dashboard, use the arrows to arrange cards and shortcuts. Tap Save changes. Hidden shortcuts are still in the ••• menu.",
            "Add a CalorieContext widget to your Android home screen. Check what others can see in Settings → Home screen widgets."),
        new(GuideTopic.Backup, Backup, "Protect your diary",
            "Export an Android backup before updating or changing phones. To exchange data with Windows, choose a diary transfer instead.",
            "Review backup options", "Settings → Export Android backup",
            "Choose password protection for a .ccbackup file, or save an unencrypted ZIP. Keep the password separately. Wait for verification. Settings → Notifications offers backup reminders every 7 or 30 days. Import Android backup shows a preview before replacing your diary.",
            "For Windows, Export diary to Windows saves food entries. Encrypted diary transfer offers more options. Store the passphrase separately. Barcode lookup never backs up the diary.")
    ];
}

// Dates are local calendar days of use, not elapsed 24-hour windows. Only installations
// coming through Welcome are enrolled. Visiting Help never re-enrols an existing user.
internal readonly record struct TourProgress(int LastDay, int DaysUsed, int OfferedDay, int Step, bool Disabled)
{
    internal static TourProgress Enrol(DateOnly date) => new(date.DayNumber, 1, -1, 0, false);
    internal bool Finished => Step == DiaryGuide.Lessons.Length;
    internal bool CanOffer => !Disabled && !Finished && DaysUsed is 1 or 2 && OfferedDay != LastDay;
    internal TourProgress Visit(DateOnly date) => DaysUsed is 1 or 2 && date.DayNumber > LastDay
        ? this with { LastDay = date.DayNumber, DaysUsed = DaysUsed + 1 } : this;
    internal TourProgress Offered() => this with { OfferedDay = LastDay };
    internal TourProgress MoveTo(int step) => this with { Step = Math.Clamp(step, 0, DiaryGuide.Lessons.Length) };
    internal TourProgress TurnOff() => Offered() with { Disabled = true };

    internal string Encode() => FormattableString.Invariant($"{LastDay}|{DaysUsed}|{OfferedDay}|{Step}|{(Disabled ? 1 : 0)}");
    internal static TourProgress Decode(string? raw)
    {
        if (raw?.Split('|') is [var day, var used, var offer, var step, "0" or "1"] &&
            int.TryParse(day, out int d) && d >= 0 && d <= DateOnly.MaxValue.DayNumber &&
            int.TryParse(used, out int u) && u is >= 0 and <= 3 &&
            int.TryParse(offer, out int o) && o >= -1 && o <= d &&
            int.TryParse(step, out int s) && s >= 0 && s <= DiaryGuide.Lessons.Length)
            return new(d, u, o, s, raw.EndsWith('1'));
        return default;
    }
}
