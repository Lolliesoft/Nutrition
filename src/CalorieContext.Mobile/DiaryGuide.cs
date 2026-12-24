namespace CalorieContext.Mobile;

// The same copy powers the guided steps, search and offline reference pages.
internal enum GuideTopic
{
    Dates, Calories, Meal, Barcode, Portion, Water, Nutrients, Plans, QuickAdd, Streak,
    Favorites, Recipes, Kitchen, Advisor, Measurements, Connect, Progress, Fasting, Themes, Backup,
    Profile, History, Photos, Notes, Copy, Widgets,
    Activities, Budget, Sources, FoodExercise, Milestones, Insights,
    Premium, Windows, Restore, Reminders, Transfer, Storage, Privacy,
    EditPortion, TargetBars, ReviewTargets, Celebrations,
    QuickPortion, QuickReceipt, LabelServing, NutrientTargets, MissingValues, SyncReadings, Recovery, MedicationScan,
    AccessTimeline, ScannerAccess, FitnessAccess, AccessReminders, DiaryHistory
}

internal sealed record GuideLesson(GuideTopic Topic, string Category, string Title, string Summary,
    string Action, string Where, string Try, string Tip)
{
    private readonly string searchText = $"{Category} {Title} {Summary} {Action} {Where} {Try} {Tip}".Replace('-', ' ');

    internal bool Matches(string? search) => string.IsNullOrWhiteSpace(search) ||
        search.Replace('-', ' ').Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).All(word =>
            searchText.Contains(word, StringComparison.OrdinalIgnoreCase));

    // Reuse the same spotlight, navigation and access checks when lessons revisit a tool.
    internal GuideTopic Destination => Topic switch
    {
        GuideTopic.QuickPortion or GuideTopic.QuickReceipt => GuideTopic.Portion,
        GuideTopic.LabelServing => GuideTopic.Barcode,
        GuideTopic.NutrientTargets => GuideTopic.Nutrients,
        GuideTopic.SyncReadings => GuideTopic.Connect,
        GuideTopic.Recovery => GuideTopic.Restore,
        GuideTopic.AccessTimeline or GuideTopic.DiaryHistory => GuideTopic.Premium,
        GuideTopic.ScannerAccess => GuideTopic.Barcode,
        GuideTopic.FitnessAccess => GuideTopic.Measurements,
        GuideTopic.AccessReminders => GuideTopic.Reminders,
        _ => Topic
    };

    // Reading a lesson is always available. Opening the tool uses its usual access check.
    internal PremiumFeature? RequiredFeature => Destination switch
    {
        GuideTopic.Plans => PremiumFeature.Meals,
        GuideTopic.Recipes or GuideTopic.Kitchen => PremiumFeature.Recipes,
        GuideTopic.Advisor or GuideTopic.Connect or GuideTopic.Sources or GuideTopic.Insights => PremiumFeature.Health,
        GuideTopic.Backup => PremiumFeature.ExportAndroid,
        GuideTopic.Restore => PremiumFeature.ImportAndroid,
        GuideTopic.Windows => PremiumFeature.RestoreWindows,
        GuideTopic.Transfer => PremiumFeature.Transfer,
        GuideTopic.Progress or GuideTopic.FoodExercise or GuideTopic.Milestones => PremiumFeature.Progress,
        GuideTopic.Barcode => PremiumFeature.Barcode,
        GuideTopic.MedicationScan => PremiumFeature.MedicationScanner,
        GuideTopic.Activities => PremiumFeature.Activity,
        _ => null // FastingPage checks access itself so a running timer can still be stopped.
    };
}

internal sealed record ExtraTour(string Name, GuideTopic First, GuideTopic Last)
{
    internal int Start => (int)First;
    internal int End => (int)Last;
    internal int Count => End - Start + 1;
    internal bool Contains(int step) => step >= Start && step <= End;
    internal int Resume(int saved) => Contains(saved) ? saved : Start;
}

internal static class DiaryGuide
{
    // Keep the original two-part tour and its saved completion position stable on upgrades.
    internal const int PerDay = 10;
    internal const int CoreCount = 2 * PerDay;
    internal static readonly ExtraTour[] ExtraTours =
    [
        new("Everyday shortcuts", GuideTopic.Profile, GuideTopic.Widgets),
        new("Activity & insights", GuideTopic.Activities, GuideTopic.Insights),
        new("Premium, backups & privacy", GuideTopic.Premium, GuideTopic.Privacy),
        new("Diary edits & goals", GuideTopic.EditPortion, GuideTopic.Celebrations),
        new("Quick logging & troubleshooting", GuideTopic.QuickPortion, GuideTopic.MedicationScan),
        new("Trial & Premium", GuideTopic.AccessTimeline, GuideTopic.DiaryHistory)
    ];

    internal static ExtraTour? ExtraFor(int step) => ExtraTours.FirstOrDefault(t => t.Contains(step));

    internal const string Timeline = "From day 11, Progress, Health, saved meals, meal planning, recipes, pantry, shopping and fasting require Premium. Both barcode scanners follow on day 31 and activity check-ins on day 51.";
    internal const string HistoryAccess = "On day 101, your diary becomes read-only. You can still browse your history and read Help Centre lessons. Premium is required to add or change entries.";
    internal const string BackupAccess = "Windows backup restore is included through day 100. Android backup import and export, Export diary to Windows and encrypted transfers in either direction require Premium from day one.";

    private const string Start = "Getting started", Food = "Food and nutrition", Cook = "Recipes and meal planning",
        Health = "Health and fitness", Reports = "Reports and progress", Backup = "Backup and synchronization",
        Tips = "Tips and tricks", Account = "Access and privacy";

    internal static readonly GuideLesson[] Lessons =
    [
        new(GuideTopic.Dates, Start, "Welcome to CalorieContext",
            "Use the bottom bar to switch between Dashboard, Foods, Health and Progress. The diamond + opens Quick add. Check the date before logging.",
            "Open calendar", "Dashboard → date",
            "Tap the date to open the calendar. A dot marks a day with food logged. Choose a date to see its meals. To return, tap Go to today on the Dashboard.",
            "No account is required. Open the gear for Settings → Help Centre. Try a single lesson or a short tour. Trial & Premium explains when features change and how to set reminders."),
        new(GuideTopic.Calories, Start, "Read your calorie gauge",
            "The arc fills as you log food. It turns yellow at 80% and red above your target. Use Profile to set or review your target.",
            "Review profile", "Dashboard → profile icon → Choose calorie targets",
            "Check the date and calories left. For example, logging 500 kcal against a 2,000 kcal target leaves 1,500 kcal.",
            "A partial total means some foods lack calorie data. Net subtracts active calories from logged food. In Profile → Activity & sleep goals you can optionally add a limited allowance to today’s gauge using saved workouts or Health Connect."),
        new(GuideTopic.Meal, Start, "Log a meal",
            "Use + beside Breakfast, Lunch, Dinner or Snacks. Choose Add food if a menu opens, then search by name and check the portion.",
            "Try breakfast", "Dashboard → + beside Breakfast",
            "Foods opens in All. Choose All sources and search for banana. Tap its name, check the portion and meal, then use Back to leave or Add to diary to save.",
            "The + beside a search result can log it immediately. Tap Undo when offered. Recent recalls past portions. Expand a meal on the Dashboard and tap the bookmark to save it."),
        new(GuideTopic.Barcode, Food, "Find a packaged food",
            "Scan a package or type its number. Your saved labels and the offline catalog are checked first. Both barcode scanners are included through day 30, then require Premium.",
            "Open barcode lookup", "Dashboard → barcode, or Foods → Barcode",
            "Use Scan with camera or Scan several. Verify the product and serving before logging. Local matches work offline. By default, unmatched codes go to Open Food Facts and, with your API key, USDA. If no label matches, tap Enter package label.",
            "Change Look up unmatched barcodes online in Settings → Privacy and permissions. You can still search online for one code. If a review loses connection, keep using the local label or retry when connected."),
        new(GuideTopic.Portion, Food, "Check Nutrition Facts",
            "Choose a food by name to see Nutrition Facts. Change the portion to recalculate calories and nutrients. Already logged it? Tap the food in the meal on your Dashboard.",
            "Find a food", "Foods → All → food name",
            "Try changing 100 g to 50 g. Tap Show vitamins and minerals. Use Back to leave without logging it. To practise with a logged food, open Help Centre → Diary edits & goals.",
            "A dash means the amount is unknown. % Daily Value uses standard references, separate from your own targets. Canadian Nutrient File foods use Canadian values."),
        new(GuideTopic.Water, Start, "Track your water",
            "Use + or − for a quick drink or correction. Tap the drop or amount for an exact change. Without a goal, water still counts. Tap Set goal on today’s Dashboard to see the drop fill.",
            "Open water log", "Dashboard → water drop → Water log & settings, or + → Log water",
            "Tap the drop, choose Add or Subtract and check the date. Type an amount, drag the slider or use a preset. Check the new total before saving. Change the Dashboard amount per tap in the water log.",
            "Subtract takes water from the newest entries first. Undo appears at the top for seven seconds. To correct an older drink, use Edit or Remove in the log."),
        new(GuideTopic.Nutrients, Food, "Go beyond macros",
            "Macros shows protein, carbs and fat. Nutrients shows up to three choices. A red bar means the amount is over its target in the selected view.",
            "Choose nutrients", "Dashboard → sliders icon beside Nutrients",
            "Choose up to three nutrients such as sodium, fibre or potassium and tap Save nutrients. Switch tabs to see daily totals and the breakdown under each expanded meal.",
            "Tap a nutrient to explore the day. If you see 2/3 with data, one food is missing that value and the subtotal covers only two foods."),
        new(GuideTopic.Plans, Cook, "Consumed or Projected?",
            "Consumed counts logged foods. Projected adds the foods still planned for this date. With no plans left to log, Projected is off or hidden.",
            "Open meal plan", "Dashboard → Meal plan, or Settings → Meal planner",
            "Choose the same day in Meal planner. Tap Add food, choose a food and use Add to draft. Return to the Dashboard and tap Projected. Tap the information icon for the difference between views.",
            "When you eat it, expand the planned meal and tap Log breakfast or the matching meal button. This moves it to Consumed. Adding it separately could count it twice."),
        new(GuideTopic.QuickAdd, Tips, "Use Quick add",
            "The diamond + opens shortcuts for your selected day from any main tab. Choose a meal, log water, scan a barcode or add a check-in.",
            "Try Quick add", "Centre + on the bottom navigation bar",
            "Check the date at the top. Choose a meal to open Foods with it selected, or tap Cancel to go back. Add check-in lets you record weight or search for an activity.",
            "Home screen widgets use today’s date. To log several foods on an earlier day, choose the date on the dashboard, then tap + → Meal Builder."),
        new(GuideTopic.Streak, Start, "Your first diary streak",
            "Logging food on consecutive days builds your streak. Every milestone celebrates showing up. You keep your badges even after a break.",
            "View badges", "Dashboard → streak on today’s date, or Settings → Diary streak",
            "Log food three days in a row to earn your first badge. Custom foods count too. Water, plans and check-ins alone don’t extend your streak.",
            "Tap an earned badge to replay its celebration. Manage streak badges and confetti here. Settings → Celebrations has separate switches for weight, activity, sleep and animations."),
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
            "With Recommended, you can review updated calorie and macro targets after saving your weight. A future check-in won’t affect today’s estimates. Use Progress to compare weights or Quick add → Log biometric for other measurements."),
        new(GuideTopic.Connect, Health, "Connect a watch or scale",
            "In Profile setup, Connect a watch or fitness app is optional after Activity level. Tap Open Health Connect or Skip for now. You can return through Health later.",
            "Review Health Connect", "Health → Health Connect → Open",
            "Sync Fitbit, Garmin or Samsung with its companion app and allow sharing. The watch banner shows your read access. Tap Connect & sync or Manage to choose permissions. Select the day and source, then tap Sync now. Only confirmed weights and workouts become check-ins. Saving a connected weight never updates targets automatically.",
            "Missing a reading? Check All sources and the date. A dash isn’t zero. Use Check connection for help. Compare activity sources shows which apps supplied a reading."),
        new(GuideTopic.Progress, Reports, "Read your progress",
            "Choose a week to compare calories and weight. Browsing weeks in Overview keeps your dashboard date unchanged. Progress and its reports require Premium after day 10.",
            "Open Progress", "Progress → Overview → date range",
            "Tap the date range → Choose a date. With at least two weights in the week, drag across the graph to compare them. Try Nutrients to explore intake.",
            "Tap a day on the calorie chart to open that diary. Look for Food & exercise and weight milestones in Overview. Check the selected sections before sharing a Weekly report."),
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
            "Android backup and restore require Premium from day one. You can bring in a Windows backup through day 100 or with Premium. Each has its own option in Settings.",
            "Open Android export", "Settings → Export Android backup",
            "Turn on Protect with a password for a .ccbackup file. Enter the same 12–256 characters twice. Keep the password separately. It cannot be reset. Choose a private folder and wait for verification.",
            "A standard Android ZIP is unencrypted. Keep a copy off your phone. Find the guided tour for Premium, backups & privacy in Help Centre to try reminders, Windows transfers and recovery."),

        new(GuideTopic.Profile, Start, "Understand your calorie targets",
            "Tap the information icon beside body mass index (BMI) in Body measurements. When an estimate is available, Personal goals explains basal metabolic rate (BMR) and maintenance calories too.",
            "Open profile", "Dashboard → profile icon → Choose calorie targets",
            "If you skipped setup, use Set up profile. Review your age, height, weight and activity. Choose Recommended for an estimate, Customize to adjust it or Manual for your own targets. Find past changes in Target history.",
            "Under Profile → Daily targets → Edit, Ask before updating defaults to Every change. If you already chose a 25 kcal or 50 kcal threshold, it still applies. Weight check-ins leave Manual targets unchanged."),
        new(GuideTopic.History, Food, "Repeat part of a meal",
            "Meal history lets you choose individual foods from a previous meal. Recent in Foods is a quick way to find just one item.",
            "Open Foods", "Foods → Meal history",
            "Check the destination date. Try Recent or Frequent, filter by meal and tap Choose. Review the selected foods, portions and destination meal before tapping Add selected foods.",
            "Use Older for more history. Meals after the chosen date won’t appear. Repeating foods creates new entries and leaves the original meal in place."),
        new(GuideTopic.Photos, Food, "Scan a label or use a food photo",
            "Scan label reads printed Nutrition Facts. Food photo suggests names to search for a dish. You review the result and portion in both cases.",
            "Open Foods", "Foods → Scan label or Food photo",
            "For a package, photograph the whole label and check the serving size, units and each value. To find a dish, tap Food photo, centre one dish and choose a suggestion to search offline.",
            "A photo can’t measure your portion. Use Type a name if the suggestions miss. For a printed barcode, choose Barcode instead. Enter food manually is available without the camera."),
        new(GuideTopic.Notes, Tips, "Keep a note for the day",
            "Record a reminder or a thought about your meals. The date above the editor tells you which day the note belongs to.",
            "Open diary notes", "Dashboard → notes icon or ••• → Diary notes",
            "Check the date, then write a note. Save note keeps your changes. Choose Cancel to leave without saving. If prompted, confirm only if you want to discard your edits.",
            "To find it again, choose the same date on the Dashboard and open Notes. To remove it, clear the text and confirm the change."),
        new(GuideTopic.Copy, Tips, "Copy a day of food",
            "Choose the day that should receive the foods first. Copy day adds new food entries alongside any foods already logged there.",
            "Review copy options", "Dashboard → date → Settings → Copy day",
            "Check Copy to, then tap Copy from to choose a different day. Back leaves both days unchanged. Tap Copy foods only once when you’re ready to add the entries.",
            "This copies food entries only. To repeat just a few items, open Foods → Meal history. Repeating the same copy can duplicate foods."),
        new(GuideTopic.Widgets, Tips, "Set up a home screen widget",
            "On Android, touch and hold your home screen, choose Widgets → CalorieContext and drag Daily overview, Compact or Quick add into place.",
            "Review widgets", "Settings → Home screen widgets",
            "Select the widget you added. Choose the totals or Quick add buttons you want on it, check the drink size and tap Save widget. You can customize each copy separately.",
            "Widgets use today’s date. Anyone looking at the home screen can see visible totals. Tap the eye on the widget or turn off Show totals in settings."),

        new(GuideTopic.Activities, Health, "Add or repeat an activity",
            "Search activities by name, star a favorite and check the duration and intensity. From day 51 activity check-ins require Premium. Weight check-ins remain available through day 100.",
            "Open check-ins", "Quick add → Add check-in → Add activity",
            "Try Walking, then Ice hockey. The picture changes with the sport and your theme. Other activities may show a sports kit. Check the duration and weight, then tap How we estimate calories. Only Save activity records the check-in.",
            "A repeated manual entry needs fresh calories. If the app finds a similar watch workout, review its time and source. Link or use the saved session to avoid counting one workout twice."),
        new(GuideTopic.Budget, Health, "Active, net and extra calories",
            "Net subtracts active calories from logged food. The calorie gauge shows how much is left in your budget. You choose whether activity changes that budget.",
            "Review activity goals", "Profile → Activity & sleep goals → Adjust today’s calorie budget",
            "Choose Saved workouts or Health Connect. With 300 active kcal, 100 already included and a 150 kcal cap, the allowance is 150. Eating 1,200 kcal still gives 900 net. Use Back to leave without saving.",
            "The adjustment starts off. Your target may already cover regular activity. Save goals changes today’s allowance. To show it, use Edit dashboard → Activity & net calories."),
        new(GuideTopic.Sources, Health, "Compare activity sources",
            "See which connected apps supplied steps, distance and active energy for one day. A missing value is different from a reported zero.",
            "Open Health Connect", "Health → Health Connect → Sync now",
            "Sync your watch in its companion app first. When activity data is available, tap Compare activity sources. Compare the date and readings, then tap Review activity choices to preview a source.",
            "Backing out keeps the current choices. Saving applies the source across dates. Selecting one source helps avoid counting the same activity twice."),
        new(GuideTopic.FoodExercise, Reports, "Compare food and exercise",
            "Food & exercise uses saved workouts. Your Dashboard may use all-day Health Connect readings, so the two totals can differ.",
            "Open Progress", "Progress → Overview → Food & exercise",
            "Choose a week with saved workouts and tap a row to see the dates it covers. Net uses workout days with complete food and active calorie totals. Protein has its own coverage.",
            "In Saved workouts, tap Workout insights to explore activities over time. To include Food & exercise in a Weekly report PDF, select both nutrition and workouts."),
        new(GuideTopic.Milestones, Reports, "Follow weight milestones",
            "With a start and target weight, see the quarter, halfway, three-quarter and goal markers. You can tap + Check-in to add a reading.",
            "Open Progress", "Progress → Overview → Weight",
            "Set a target in Profile → Body measurements. Drag between two readings to see the change. A new check-in for today can earn a celebration when it brings you closer to your weight loss or gain goal. Look for milestones at 25%, 50%, 75% and the finish.",
            "Estimated dates assume your recent trend continues. An estimate needs at least three dated weigh-ins spanning seven days in the last four weeks, including one in the last week. Maintenance goals and flat trends have different summaries."),
        new(GuideTopic.Insights, Health, "Explore Advisor insights",
            "For you highlights patterns in your logged meals and enabled checks. You can see which dates and missing values affected a result.",
            "View Advisor insights", "Health → Advisor insights → For you",
            "If a summary opens first, tap View all health tools. Compare the 7-day and 30-day views. Tap a dated example to check the foods and portions behind an observation.",
            "Missing information can affect what you see. Review any conflicting settings in Health Advisor. Reading an observation leaves your targets unchanged."),

        new(GuideTopic.Premium, Account, "Understand your 10-day trial",
            Timeline,
            "Check my access", "Settings → CalorieContext Premium",
            "In My access, check your trial day and review the timeline. Android backups require Premium from day one. Try the Trial & Premium tour for reminders and the day 101 read-only diary.",
            "The trial ends without an automatic charge. This test build cannot take payments. All Help Centre lessons are free to read. A paid plan with renewal canceled keeps access until the paid period ends."),
        new(GuideTopic.Windows, Backup, "Restore a Windows backup",
            "Restore a Windows backup on Android through day 100, including after the 10-day trial, or with Premium. You can also start from the welcome screen. Restoring does not restart the trial.",
            "Open Windows restore", "Settings → Restore Windows backup",
            "On Windows, open Backup and restore → Create backup. Copy the ZIP to the phone. Tap Choose backup ZIP, check the dates, counts and items to import, then review any changes before confirming.",
            "Back leaves the import unapplied. For an Android ZIP or .ccbackup, use Import Android backup instead. Open .ccdiary files with Encrypted diary transfer."),
        new(GuideTopic.Restore, Backup, "Preview an Android restore",
            "Restoring an Android backup replaces this device’s diary and saved settings. Check the preview carefully. Import and export require Premium.",
            "Open Android import", "Settings → Import Android backup",
            "Choose an Android ZIP or .ccbackup. A protected file needs its original password. Check the saved date and entry counts. Back leaves your diary unchanged.",
            "When you have local data, save the recovery copy first. Canceling that save cancels the restore. A protected file uses the same password for recovery. Import the before-restore copy to undo a replacement."),
        new(GuideTopic.Reminders, Backup, "Set a backup reminder",
            "Choose a reminder every 7 or 30 days. The reminder opens the export screen. You choose when and where to save a file.",
            "Review notifications", "Settings → Notifications → Backup reminders",
            "Allow Android notifications and turn on Notifications in the app. Check the last verified export and choose an interval. Choose Off to stop only the backup reminders.",
            "Expect a reminder around 9 a.m. local time. Android may delay delivery. A verified export restarts the interval. Nothing uploads automatically. Export requires Premium."),
        new(GuideTopic.Transfer, Backup, "Exchange diary changes with Windows",
            "Premium is required from day one to import or export encrypted transfers, use a shared diary folder or export a food diary to Windows. Restore Windows backup is a separate option.",
            "Open diary transfer", "Settings → Encrypted diary transfer",
            "Choose the contents and dates. Diary only includes food, weight, activities, notes and water. Keep the passphrase separate from your .ccdiary file. Review the import on Windows.",
            "To bring changes back, choose Import encrypted diary on Android. Review edits before applying them. Saved watch details and favorite activities stay on Android."),
        new(GuideTopic.Storage, Backup, "Check diary storage",
            "Review food entry counts, database size and attachment space. Run check looks for problems on this device and leaves your entries in place.",
            "Open diary storage", "Settings → Diary storage → Run check",
            "Wait for the check to finish. Unused space is part of the database size. Your diary can reuse it automatically, even if you never compact the database.",
            "Before using Compact diary, keep a recent verified backup. Leave the page open until the operation finishes. The storage total excludes the food catalogue and exported backups."),
        new(GuideTopic.Privacy, Account, "Review privacy and permissions",
            "Check which features use the network and which permissions you’ve granted. You can search the bundled food catalogue without an internet connection.",
            "Review privacy", "Settings → Privacy and permissions",
            "Check Look up unmatched barcodes online. Turn it off to stop automatic online requests for missing codes. Check Health Connect permissions separately if you use connected readings.",
            "For the privacy policy, disclaimer and licenses, open Settings → About. Before sharing reports, exports or backups, review what’s included and who can open the file."),

        new(GuideTopic.EditPortion, Food, "Edit a logged portion",
            "Tap a logged food to change how much you ate. This changes only that diary entry. The saved food, barcode label and other meals stay the same.",
            "Choose a logged food", "Dashboard → expand a meal → tap the food → Edit entry",
            "Try changing Servings from 1 to 1.5 or Portion (g) from 100 to 150 grams. Check the updated calories, macros and nutrients. Tap Save entry to keep the new amount or use Back to leave it unchanged.",
            "For a manual food without a unit, 1 serving represents the original portion. For a barcode, custom food or database item, use the unit shown. If a nutrient value is wrong, save the amount first, then reopen the entry and tap Correct nutrients."),
        new(GuideTopic.TargetBars, Food, "Read the red bars",
            "In Macros and Nutrients, bars turn red only above the target. For an 80 g protein target, the bar fills in its usual colour at 80 g and turns red at 81 g.",
            "Review nutrient targets", "Dashboard → sliders beside Nutrients → Daily goals and limits",
            "Tap Daily goals and limits to see your personal targets and enabled Health Advisor limits. If two limits differ, the lower one sets the bar. Go back and tap Save nutrients to keep your choices.",
            "Consumed uses logged food. Projected adds remaining planned food, so a bar can turn red there first. Tap a nutrient to see the source, both settings and the foods that contributed. Missing values stay unknown."),
        new(GuideTopic.ReviewTargets, Start, "Review targets after a weight change",
            "By default, Recommended asks you to review each weight or profile change that affects your targets. If you approve new calorie and macro targets after a weight check-in, they start tomorrow.",
            "Open daily targets", "Profile → Daily targets → Edit → Daily target updates",
            "Choose Ask before updating to see Every change, 25 kcal or more and 50 kcal or more. Keep targets fixed and Automatically update are still available. Use Back to leave your settings unchanged.",
            "When a weight review appears, compare BMI, BMR and maintenance estimates, then check calories, protein, carbs and fat. Choose Keep current targets to leave your plan unchanged. Your check-in stays saved even if you use Undo target update."),
        new(GuideTopic.Celebrations, Health, "Choose your celebrations",
            "Weight progress, activity goals and sleep each have a switch. Turning off a celebration keeps your goals and check-ins. Changes save immediately on this device.",
            "Open celebrations", "Settings → Celebrations",
            "Turn off Animations for still images. When motion is available, tap Replay celebration on a goal card to see it again. For streak badges and confetti, use Settings → Diary streak.",
            "Set goals in Profile → Activity & sleep goals. Health Connect can supply daily steps, distance, active calories and sleep. Sleep counts on the day you wake up. Weekly minutes, workouts and running distance use saved activities from the last seven days."),

        new(GuideTopic.QuickPortion, Food, "Preview a different amount",
            "Change a quick log portion just once. In Foods, check the date and meal, then find a food with an amount and a small arrow.",
            "Try a preview", "Foods → amount ▾ → Enter amount once",
            "Try Half once or Double once, or choose Enter amount once, type a different amount in the unit shown and tap Preview. Check the calories beside the food. Open the amount menu again and tap Reset preview to go back.",
            "In Recent, compare the last portion and its calories with what you ate today. Previewing leaves your diary unchanged. Tap + only when you want to log the food."),
        new(GuideTopic.QuickReceipt, Food, "Edit or undo a quick log",
            "Use the confirmation in Foods to fix a portion just after logging. You can also find the entry later on your Dashboard.",
            "Open Foods", "Foods → + beside a food → Edit or Undo",
            "When you log a single food with +, look for Edit on the receipt. Check the serving or grams and the recalculated calories before saving. Back leaves the original entry in place.",
            "Added the wrong item? Tap Undo on the receipt instead. If the receipt is gone, expand the meal on your Dashboard and tap the food. Editing an entry keeps the saved food unchanged."),
        new(GuideTopic.LabelServing, Food, "Check the last barcode portion",
            "A barcode may bring back the portion you last logged. Compare its calories with one serving from the package before adding it again.",
            "Look up a barcode", "Foods → Barcode → open a label",
            "If you see Use 1 label serving, tap it to compare one serving with your previous amount. Tap Reset portion to return to the starting amount. Use Back to leave without logging.",
            "Check the package size and serving unit first. One label serving can be less than the whole package. Changing the amount for this meal keeps the original label."),
        new(GuideTopic.NutrientTargets, Food, "Check which target applies",
            "Use the link below a nutrient choice to see its daily goal or limit. When two limits apply, the lower one sets your Dashboard bar.",
            "Review nutrient choices", "Dashboard → sliders beside Nutrients → target below a choice",
            "Choose sodium and tap its target or Set daily target. Tap Add personal target if shown. Change the amount to see the After saving preview. Compare your personal setting and any Health Advisor limit. Use Back to discard the edit.",
            "Save nutrients updates the choices on your Dashboard. Check the amounts left or over in Consumed and Projected. Projected includes remaining planned food. A red bar means the amount is above the active target."),
        new(GuideTopic.MissingValues, Food, "Find missing nutrient values",
            "A dash means unknown. For example, 2/3 with data means the subtotal covers two foods. The missing food could change the amount left.",
            "Inspect sodium", "Dashboard → Nutrients → tap a nutrient",
            "Inspect sodium for the selected day. Find a logged food marked Missing. If you have the label, use Enter sodium for this portion to record the amount you ate. Otherwise, use Back to leave the value unknown.",
            "A reported zero counts as data. Partial totals hide the progress bar and meal percentages. Already over limit means the known subtotal alone exceeds the limit. Planned portions appear separately from logged food in Projected."),
        new(GuideTopic.SyncReadings, Health, "Troubleshoot a missing reading",
            "Health Connect can show some readings even with partial permissions. Check the message under the missing measurement before changing anything.",
            "Check Health Connect", "Health → Health Connect → Open",
            "Use Manage to review access for that measurement. Sync your watch in its companion app. Select the date, choose All sources and tap Sync now. Check the update time for that day.",
            "Access off means the app lacks permission. No reading shared means no reading was available for the date and source. Couldn’t read means the request failed. Retry the sync before comparing values. A missing reading never counts as zero."),
        new(GuideTopic.Recovery, Backup, "If an Android restore fails",
            "Keep the original backup and any recovery copy. Preview the file again before replacing your diary. You can stop at the preview.",
            "Review Android import", "Settings → Import Android backup → Choose Android backup",
            "Choose an Android ZIP or .ccbackup and check its date and counts. Use the original password for a protected file. If the backup contains invalid records, try a different verified copy.",
            "If the recovery copy cannot be verified, check free space and choose a private folder. Check your diary after a failed restore. To undo a completed replacement, preview the before-restore recovery copy first."),
        new(GuideTopic.MedicationScan, Health, "Scan a medication or supplement",
            "Always confirm the product name, strength and form against the package. The scanner never guesses or logs a dose.",
            "Open medications", "Dashboard → + beside Medications & supplements → Scan package",
            "Tap Scan barcode to check local links or link a barcode to a saved item. For a printed NPN, DIN or NDC, tap Scan printed number or type the code with its letters and dashes and tap Check. The code determines where to search.",
            "Look up online asks for consent before sending the code to the FDA, NIH or Health Canada. From day 31 scanning requires Premium. You can enter an item manually. Check your amount and diary date before tapping Log."),

        // Append lessons so existing tour bookmarks continue to refer to the same topics.
        new(GuideTopic.AccessTimeline, Account, "Your access timeline",
            "The 10-day trial starts the first time you open the app. No account or payment is needed. There is no automatic charge.",
            "Review my access", "Settings → CalorieContext Premium → My access",
            "Check which features you can use today. " + Timeline,
            "Tap Plans to compare the total monthly and annual prices. Purchases are unavailable in this test build. " + BackupAccess),
        new(GuideTopic.ScannerAccess, Account, "Two scanners, one timeline",
            "Food and medication barcode scanning are included through day 30. From day 31 both require Premium. You can still search Foods by name and enter a supplement manually through day 100.",
            "Try food lookup", "Foods → Barcode",
            "Check a food label, verify its serving and use Back to leave without logging. For supplements use Dashboard → Medications & supplements → Scan package. Try a printed DIN, NPN or NDC if a barcode has no match.",
            "The two scanners check different sources. Confirm the name, form and strength on your package before saving. A scan never logs a dose."),
        new(GuideTopic.FitnessAccess, Account, "Weight, activity and your watch",
            "Health Connect and Progress require Premium after day 10. Add activity is included through day 50. You can still check in your weight through day 100.",
            "Review check-ins", "Dashboard → Quick add → Add check-in",
            "Open the weight field and check the unit. Use Back to leave without saving. With Recommended and Ask before updating, you can apply revised targets from tomorrow and keep today’s plan.",
            "Open Profile → Set up profile to connect Fitbit, Garmin Connect or Samsung Health after Activity level. Skip for now leaves your readings alone. You can review permissions in Settings → Privacy and permissions."),
        new(GuideTopic.AccessReminders, Account, "Choose your access reminders",
            "The in-app countdown begins 10 days before each change. Optional phone alerts are off until you enable them. They have their own setting, separate from health reminders.",
            "Review notifications", "Settings → Notifications → Access reminders",
            "Allow notifications in Android. Turn on Notifications in CalorieContext, then enable Access reminders. Choose alerts 3 days and 1 day before a change or daily in the last 10 days.",
            "Tap an alert to review My access. Android may delay delivery. Turn off Access reminders to stop only these alerts. This keeps other reminders as you set them."),
        new(GuideTopic.DiaryHistory, Account, "Keep your diary history",
            HistoryAccess,
            "Check my access", "Settings → CalorieContext Premium → My access",
            "Check when editing ends. In Diary history, choose a date to read your entries. You can still open Privacy and permissions. Your records stay on this device.",
            "Read-only access does not include a backup, export or diary transfer. Clearing app storage or uninstalling the app can erase local records. Restoring a Windows backup does not extend access.")
    ];
}

// Dates are local calendar days of use, not elapsed 24-hour windows. Only installations
// coming through Welcome are enrolled. Visiting Help never re-enrols an existing user.
internal readonly record struct TourProgress(int LastDay, int DaysUsed, int OfferedDay, int Step, bool Disabled)
{
    internal static TourProgress Enrol(DateOnly date) => new(date.DayNumber, 1, -1, 0, false);
    internal bool Finished => Step == DiaryGuide.CoreCount;
    internal bool CanOffer => !Disabled && !Finished && DaysUsed is 1 or 2 && OfferedDay != LastDay;
    internal TourProgress Visit(DateOnly date) => DaysUsed is 1 or 2 && date.DayNumber > LastDay
        ? this with { LastDay = date.DayNumber, DaysUsed = DaysUsed + 1 } : this;
    internal TourProgress Offered() => this with { OfferedDay = LastDay };
    internal TourProgress MoveTo(int step) => this with { Step = Math.Clamp(step, 0, DiaryGuide.CoreCount) };
    internal TourProgress TurnOff() => Offered() with { Disabled = true };

    internal string Encode() => FormattableString.Invariant($"{LastDay}|{DaysUsed}|{OfferedDay}|{Step}|{(Disabled ? 1 : 0)}");
    internal static TourProgress Decode(string? raw)
    {
        if (raw?.Split('|') is [var day, var used, var offer, var step, "0" or "1"] &&
            int.TryParse(day, out int d) && d >= 0 && d <= DateOnly.MaxValue.DayNumber &&
            int.TryParse(used, out int u) && u is >= 0 and <= 3 &&
            int.TryParse(offer, out int o) && o >= -1 && o <= d &&
            int.TryParse(step, out int s) && s >= 0 && s <= DiaryGuide.CoreCount)
            return new(d, u, o, s, raw.EndsWith('1'));
        return default;
    }
}
