# CalorieContext

**Nutrition Tracker & Health Diary**

Open [CalorieContext.sln](CalorieContext.sln) in Visual Studio with the .NET 10 desktop development workload, or run `dotnet build CalorieContext.sln`. The Windows app uses the existing diary, food catalog, and preferences in `%LOCALAPPDATA%\NutritionDiaryRebuilt`.

Flat Plum supplies the Windows app icon. Both approved logo treatments and the reusable heartbeat animation are in [Assets](src/NutritionDiary.Wpf/Assets).

## Android v0.7.379–380 · Dashboard, diary edits and widgets

The Dashboard adapts to larger Android text sizes. Opening the water editor keeps screen-reader focus in the panel, and Undo respects the system setting for extra time. Recipes with a cooked weight now keep the original grams per serving in new diary entries. Home screen widgets check the date and current settings before logging water. [See the update and phone checks](docs/ANDROID_0.7.380.md).

## Android v0.7.378 · Compact water drop

Tap the water drop or the amount on the Dashboard to add or subtract an exact amount. Pick a preset, drag the slider or type a value, then check the new total before saving. Today’s **Set goal** button starts the filling drop without changing your water entries. [See the water guide](docs/ANDROID_0.7.378.md).

## Android v0.7.377 · Premium access and diary history

Open **Settings → CalorieContext Premium → My access** to see the dates for this installation. Progress and Health move to Premium on day 11, both barcode scanners on day 31 and activity check-ins on day 51. Day 101 keeps the diary readable. Windows restore is included through day 100. Android backups, exports and encrypted transfers require Premium from the start. Purchases are unavailable in this test build. [See the v0.7.372–377 guide](docs/ANDROID_0.7.377.md).

## Android v0.7.371 · Weight reviews, package scans and watch setup

With **Recommended** and **Ask before updating**, compare the new estimates after a weight check-in and choose whether to apply calorie and macro targets from tomorrow. Profile setup also offers an optional Health Connect step. **Medications & supplements → Scan package** recognizes saved barcodes and offers separate US and Canadian product searches. [Review the changes and test cases](docs/ANDROID_0.7.371.md).

## Android v0.7.370 · Diary and recovery improvements

In Foods, choose a one-time portion and edit it directly after logging. On the Dashboard, review remaining amounts and correct missing values for individual foods. Health Connect refreshes now respect permission changes, and Android restore checks the copied diary before committing. The new **Quick logging & troubleshooting** tour in Help Centre brings the offline guide to 50 lessons. See the [Phase 5 testing guide](docs/ANDROID_0.7.370.md).

## Android v0.7.361 · Shared daily nutrient limits

An enabled Health Advisor limit now appears on the Dashboard, in Nutrition review, in nutrient details and in Projected totals. Daily targets identifies where the limit comes from, so you can edit it without entering it twice. See the [v0.7.361 testing guide](docs/ANDROID_0.7.361.md).

## Android v0.7.360 · Diary portions and dashboard targets

Tap a logged food to resize its portion and review the recalculated nutrition before saving. Each macro and nutrient bar turns red above its own target. **Settings → Help Centre → Diary edits & goals** is the fourth optional tour, bringing the Help Centre to 43 lessons. The temporary Premium preview has been removed. See the [v0.7.360 testing guide](docs/ANDROID_0.7.360.md).

## Android v0.7.359 · Goal celebrations and target review

Celebrate progress toward weight, activity and sleep goals. Review changes to estimated targets alongside a saved weight. Barcode scanning stays free after the trial. For this build, **Settings → CalorieContext Premium → My access → Test mode · Preview** opens sample celebrations and membership screens. See the [v0.7.359 testing guide](docs/ANDROID_0.7.359.md).

## Android v0.7.358 · Activity illustrations

Add activity and Edit activity show a theme-aware shoe, hockey stick and puck, dumbbell or bicycle. Other activities use a sports kit. The banner is drawn locally. See the [v0.7.358 guide](docs/ANDROID_0.7.358.md).

## Android v0.7.357 · Getting started, privacy and Premium access

Welcome offers profile setup, a Dashboard shortcut and direct Windows restore. Profile explains BMI, estimated BMR and maintenance. The Help Centre includes 39 lessons with three optional short tours. Privacy and permissions shows device access and choices. See the [v0.7.355–357 guide](docs/ANDROID_0.7.357.md).

Normal builds start a local ten-day trial on first open. There is no Premium simulator, local purchase or Google Play billing in this version. For a private development APK with all features included, explicitly use `-p:PrivateDevelopmentApk=true -p:AndroidPackageFormats=apk` when publishing. Keep that artifact separate from distribution builds.

## Android v0.7.354 · Backup and diary reliability

Foods opens in **All**. **Restore Windows backup** is included throughout the ten-day trial. The development APK stays unlocked by default. See the [v0.7.349–354 guide](docs/ANDROID_0.7.354.md) for protected Android backups, reminders, recovery, Windows transfer checks, diary storage and offline lookups.

## Android v0.7.348 · Ocean dock and activity insights

Use the diamond **+** to log an activity. The Dashboard shows active and net calories when data is available. **Profile → Activity & sleep goals** can optionally adjust today’s calorie budget from saved workouts or Health Connect. The [v0.7.343–348 guide](docs/ANDROID_0.7.348.md) covers the new dock, food filters, source comparison, weekly insights, weight milestones and Health Advisor observations.

## Android v0.7.342 · Diary responsiveness, barcode lookup and themed Recent apps

Barcode lookup checks local labels first. Change the online fallback in **Settings → Privacy and permissions**. The Dashboard reuses meal summaries and guards against stale data when switching dates. The Android task icon now uses the chosen theme. See the [v0.7.337–342 guide](docs/ANDROID_0.7.342.md) for upgrade, theme, keyboard and undo checks.

## Android v0.7.336 · Repeat activities and review workout calories

Choose **Dashboard → Check-in → Add activity** for recent and favorite shortcuts. **Progress → Overview → Saved workouts** breaks down active calories and opens workout insights for the selected week. Review overlapping Health Connect sessions before saving. Settings now puts Premium and Help Centre first, with Version and About at the end. See the [v0.7.332–336 guide](docs/ANDROID_0.7.336.md) for backup, Windows transfer and upgrade checks.

## Android v0.7.331 · Searchable activities and a themed Premium page

Open **Check-in → Add activity → Search** to browse 165 activities by name, category or intensity. Tap a star to save a favorite, or use **Recent** to repeat an activity. Review the duration, weight and calorie source before saving. **Settings → CalorieContext Premium** now pairs the selected theme with the CalorieContext bowl. Development builds remain unlocked by default. See the [v0.7.331 Android guide](docs/ANDROID_0.7.331.md).

## Android v0.7.330 · Activity calories and Premium preview

From **Check-in → Add activity**, estimate active calories from intensity, weight and duration, reuse a saved watch session, or enter calories manually. **Settings → CalorieContext Premium** previews the ten-day trial, monthly and annual plans, cancellation and restore. Development builds open fully unlocked. The simulator runs locally and never takes payment. See the [v0.7.330 Android guide](docs/ANDROID_0.7.330.md) for test scenarios and release limitations.

## Android v0.7.324 · Guided tour and Help Centre

Open **Dashboard → Settings → Help Centre** to try the 20 interactive lessons, search offline or pick up where you paused. New installations offer the tour after setup on the first two active days. **Settings → About** has the health disclaimer, privacy policy, terms, source acknowledgments, software notices and version details. See the [v0.7.324 Android guide](docs/ANDROID_0.7.324.md) for badges, barcode lookup choices, Fitbit and Canadian labels.

## Android v0.7.318 · Everyday logging and upgrade checks

Try **Foods → Recent** and tap a portion to preview half or double. In **Progress**, tap the date range to choose a week without changing your logging date. Health Connect can show the day's readings while it checks which apps have recently supplied data. The [Android v0.7.318 test guide](docs/ANDROID_0.7.318.md) covers updates, scanning, widgets, reports and Android and Windows backup checks.

## Android v0.7.310 · Daily use and release checks

The Dashboard adapts to the space available for the date. Compact widgets include a refresh control when space permits. Try **Recipes → Reset**, **Shopping list → Undo**, and **Settings → Privacy and permissions**. Backup confirmations now show file size, dates and counts. See the [Android v0.7.310 test guide](docs/ANDROID_0.7.310.md) for the installation, device checks and package verification steps.

## Android and Windows v0.7.300 · Widgets and kitchen tools

Find the Android build number under **Settings → Version**. Customize each widget under **Settings → Home screen widgets**. Try Compact, the redesigned calorie arc, recently logged recipes, the optional Kitchen cards and **Purchased → Stock pantry**. For Windows edits, open the Android list in **Meal planner → Weekly groceries** and save a separate changes file for review on the phone. See the [v0.7.300 test guide](docs/ANDROID_0.7.300.md).

## Android v0.7.290 · Recipes, Kitchen and home screen widgets

Open **Dashboard → Recipes** to start a recipe, import one, check pantry stock or open the selected week’s shopping list. **Dashboard → Edit → Kitchen** can pin Recipes, Pantry and Shopping above the navigation bar. Daily overview and Quick add are optional Android widgets. Totals start hidden. See the [Android v0.7.290 guide](docs/ANDROID_0.7.290.md) for setup and testing.

## Android v0.7.281 · Nutrition dashboard

Ocean Blue is the default. Use the brush beside the date and streak to change appearance. The calorie arc and water drop share the top card. Tap the drop for the water log, or use + and − and undo the latest adjustment at the top of the dashboard. Recipes, Meal plan and Workouts remain within reach above the navigation bar. See the [Android v0.7.281 guide](docs/ANDROID_0.7.281.md) for testing and navigation.

## Android and Windows v0.7.271–280 · Advisor insights

Open **Health → Health Advisor → Advisor insights** on Android or **Tools → Advisor insights** on Windows. Compare 7 or 30 days with the preceding period, select a date to review portions, find missing nutrient amounts, or preview the effect of upcoming meals. The review uses current saved targets and recorded foods. It runs locally and never adjusts a goal or logs a planned meal on its own.

See the [Advisor insights testing guide](docs/ANDROID_0.7.280.md) for worked examples, coverage rules and backup checks.

## Android and Windows v0.7.261–270 · Plan, prep and shop

In Android **Meal plan → Plan my week**, choose workout and rest days, favor familiar recipes, consider personal nutrient goals and offer available leftovers. Review ingredient swaps before saving, group draft recipes for batch cooking and compare package prices in **Shopping list → Prices & packs**. In Windows **Meal planner → Weekly groceries**, estimate a draft or open a shared Android shopping list. See the [v0.7.270 testing guide](docs/ANDROID_0.7.270.md).

## Android and Windows v0.7.251–260 · Workout vs. rest

Open **Progress → Overview → Workout vs. rest** on Android or **Tools → Workout vs. rest** on Windows. Compare logged food and water over 7 or 30 days, select a workout type, review weekly totals and open the original diary dates. Android also shows optional Health Connect comparisons, workout pulse and calorie allowance history. Windows previews the activity changes you select during a transfer. See the [v0.7.260 testing guide](docs/ANDROID_0.7.260.md).

## Android and Windows v0.7.241–250 · Health Advisor nutrition review

On Android, open **Health → Health Advisor → Nutrition review**. On Windows, use **Tools → Nutrition review**. Compare personal targets with enabled numeric Advisor checks for the selected day, or review 7 or 30 days of logged meals. Open a check to see individual portions, investigate missing values or return to that date. See the [v0.7.250 testing guide](docs/ANDROID_0.7.250.md).

## Android and Windows v0.7.231–240 · Nutrient goals in the diary

Open **Dashboard → Nutrients** on Android or **Nutrient goals** in the Windows diary. Select a nutrient to see which meals contributed, switch to **Projected** to include your remaining plan, or preview either of two foods against the same day's targets. Android also offers earlier food ideas, target-based swaps and adjustable recipe portions. Read the [v0.7.240 testing guide](docs/ANDROID_0.7.240.md).

## Android and Windows v0.7.221–230 · Personal nutrient reports

Open **Progress → Reports** on Android or **Tools → Target calendar → Reports** on Windows. Set optional goals and limits, see daily progress, review weekly consistency and find earlier foods that contributed a nutrient. Save exact-portion corrections for review when logging again. Use **Goals & corrections** to manage history or exchange report settings with an encrypted file. Read the [v0.7.230 testing guide](docs/ANDROID_0.7.230.md).

## Android and Windows v0.7.212–220 · Diary corrections and nutrient reports

Correct missing or inaccurate amounts on logged portions, review earlier matches and undo the last batch from the confirmation screen. Open **Progress → Targets → Monthly nutrition** on Android or **Tools → Target calendar → Monthly** on Windows for **Quality**, **Top foods** and **Trends**. Update both apps before exchanging corrected entries. See the [v0.7.220 testing guide](docs/ANDROID_0.7.220.md).

## Android and Windows v0.7.208–211 · Interactive nutrition comparisons

Open **Progress → Targets → Monthly nutrition** on Android or **Tools → Target calendar → Monthly** on Windows. Choose **Compare dates** for full months, recent days or two custom periods. Inspect individual diary dates, see additional nutrients and find foods missing a value. The PDF includes day counts and omits food names. See the [v0.7.211 testing guide](docs/ANDROID_0.7.211.md).

## Android and Windows v0.7.201–207 · Planning and monthly nutrition

Send a target schedule and templates in one encrypted file, review complete weeks, and repeat goals on weekdays, weekends or selected days for up to 12 weeks. Windows adds a weekly diary shortcut, schedule copy and move, and one-step undo. Compare monthly averages, planned food, actual intake and daily goals in **Progress → Targets → Monthly nutrition** on Android or **Tools → Target calendar → Monthly** on Windows. See the [v0.7.207 guide](docs/ANDROID_0.7.207.md) for testing steps and how the comparisons work.

## Android and Windows v0.7.192–200 · Target calendar

Open **Tools → Target calendar** in Windows to set daily targets, assign a custom week, save a template or compare weekly results. Use **Encrypted diary transfer** to review target schedules and templates between Android and Windows. See the [setup and testing guide](docs/ANDROID_0.7.200.md) for date ranges, conflict handling and how to read the budget.

## Android v0.7.185–191 · Reviewing and moving targets

Turn on **Settings → Dashboard → Weekly calorie budget** for a compact shortcut. Tap a custom target on the Dashboard to open the calendar. **Progress → Targets** now includes a before-and-after review, one-step undo, schedule copying and moving, and 4-, 8- and 12-week charts. Weekly projections keep planned food separate from logged food. Weekly and monthly PDF exports offer an optional target schedule and calorie budget.

See the [v0.7.191 phone guide](docs/ANDROID_0.7.191.md) for examples, date limits and backup behavior.

## Android v0.7.178–184 · Target calendar and weekly budget

Open **Progress → Targets** to review dated nutrition and water targets, plan up to 12 weeks at a time or select repeating weekdays. Save reusable templates in the day or week editor. A custom day takes precedence over a week, then the dated Profile supplies any remaining groups.

**Weekly budget & results** shows the seven-day calorie budget and daily comparisons for calories, macros and water. Android backup and restore include weeks, custom days and target templates. See the [v0.7.184 phone guide](docs/ANDROID_0.7.184.md).

## Android v0.7.177

**Foods → ⋮ → Find food by photo** suggests names for one dish on the device. Choose a name to search the offline catalog and verify the food and portion before logging. See the [phone guide](docs/ANDROID_0.7.177.md).

## Android v0.7.171–176 · Weekly and monthly reviews

In **Progress**, tap the date range to choose rolling, Monday or Sunday weeks. Open **Weekly report** to explore daily values, jump to a diary date, compare two completed weeks or review a month. Choose the sections to include when saving a weekly or monthly PDF. Saved workouts, weight, health logs and Health Connect readings are optional where available.

**Plan next week** sets temporary nutrition and water targets for seven days. Profile targets resume afterward. Android backups include the week preference and temporary targets. See the [v0.7.176 phone guide](docs/ANDROID_0.7.176.md).

## Android v0.7.166–170 · Workout goals and weekly progress

Set a start date for weekly exercise minutes, workout count and running distance in **Profile → Activity & sleep goals**. Compare four weeks of saved workouts and see your best weeks in **Workouts → Details**. **Progress → Goal calendar → 4 weeks** shows 28 dates for a goal you choose.

Use **Settings → Dashboard** to reorder the cards above meals and choose three shortcuts. Open **Progress → Weekly report** for your recap. An optional reminder in **Settings → Notifications** opens the last seven completed days. Android backups include the dated workout goals and Dashboard layout. Reminder preferences stay on the device. See the [v0.7.170 phone guide](docs/ANDROID_0.7.170.md).

## Android v0.7.165 · Activity and sleep goal history

In **Profile → Activity & sleep goals**, choose the start date for steps, distance, active calories and sleep. **Goal history** shows previous, current and scheduled changes. Earlier installations keep their last undated values as a baseline. Changing a daily goal leaves earlier dates intact. Workout goals and the optional calorie adjustment still apply immediately.

The Dashboard, Health, calendar, connected charts, insights, weekly report and its optional PDF section use each day’s goals. Sleep follows the wake date. Android backups include scheduled changes. See the [v0.7.165 phone guide](docs/ANDROID_0.7.165.md).

## Android v0.7.159–164 · Dashboard and weekly health review

Choose up to four readings in **Settings → Dashboard**. The Standard layout keeps two columns, Compact uses one row and Detailed adds seven-day graphs and daily changes. In **Health → Arrange → Health Connect**, you can also pin blood pressure, blood glucose and body fat. Use **Sources by measurement** in Health Connect to keep steps from your watch and weight from a separate scale.

Try **Progress → Goal calendar**, **Health → Personal insights → Find patterns** and **Progress → Weekly report**. Health logs and connected readings each have their own opt-in PDF switch. See the [v0.7.164 phone guide](docs/ANDROID_0.7.164.md) for upgrade steps and examples.

## Android v0.7.158 · Watch trends and consistent sleep

In **Health → Arrange → Health Connect**, turn on **7-day graphs**, **Change from previous day** or both, then tap **Save layout**. Both options start off. Tiles show progress toward any daily steps, distance, active calorie and sleep goals you set in Profile. A missing day leaves a gap in the graph. The time marked **Checked** is when CalorieContext read Health Connect.

Dashboard, Health and Progress now show the same main sleep session for the date you woke up. See the [v0.7.158 phone guide](docs/ANDROID_0.7.158.md) for examples, permissions and upgrade checks.

## Android v0.7.157 · Watch readings at a glance

In **Health → Arrange → Health Connect**, add and reorder steps, distance, active calories, sleep, average heart rate, resting heart rate and latest weight. Tap **Save layout**, then tap a tile to open its chart or review access. The tiles use your selected Health Connect source. They leave your diary and calorie targets unchanged.

See the [phone testing guide](docs/ANDROID_0.7.157.md) for the upgrade, sleep and weight dates, and permission checks.

## Android v0.7.151–v0.7.156 · Repeat meals and customize your overview

- **Dashboard → meal +** gives you the last matching meal and frequent combinations from your history. Select the foods and tap a portion to change the amount before adding them. The preview recalculates calories, macros and your chosen nutrients.
- **Dashboard → ••• → Manage foods** lets you move, copy or delete logged foods together. Review the selection and use Undo on the original Dashboard date to reverse the last unchanged batch in this session.
- **Foods → portion ▾** saves up to 12 named portions per food. Choosing another default preserves your existing servings.
- **Progress → Compare → Pin** saves a nutrient and time period as a chart. Periods now include 180 and 365 days. **Arrange** changes the order of pins and weekly charts.
- **Health → Health Connect → Check connection** shows the most recent available date for each measurement over 28 days. **Health → Arrange** changes the summaries at the top of Health.

See the [v0.7.156 phone guide](docs/ANDROID_0.7.156.md) for upgrade steps and examples.

## Android v0.7.140–v0.7.150 · Personal diary and progress

The v0.7.150 Android test build includes all eleven iterations. Use the ARM64 APK for a recent Galaxy phone. Back up the current diary before upgrading and select **Update** to retain local data.

- **Foods** remembers your chosen meal. Use **+** beside a portion to log it, keep adding foods and see the meal total. **Undo** removes the last unchanged addition. Tap a food name for details. Products with unresolved label choices still require review.
- **Personal portions** are stored by food and source. Tap the serving amount and give the portion a name. **Favorites → Organize** lets you pin a favorite or put it in collections. **Meal history** copies just the selected foods to a chosen meal on the dashboard date.
- **Dashboard → ••• → Arrange shortcuts** includes a compact summary, daily nutrition shortcut, activity and greeting controls. **Daily nutrition** lists the values reported for the selected date. Tap a nutrient to compare periods.
- **Health → Advisor history** checks logged foods against current settings. **Health Connect → Compare connected readings** uses the selected source and existing read permissions. **Progress → Compare** shows 7, 14, 30 or 90 days beside the preceding period. Incomplete totals are marked and excluded from averages.
- Android backups include saved portions, pins, collections and dashboard settings. The app validates staged backups, checks saved copies and guards against a changed restore preview. Windows diary exchange checks file delivery. The Windows transfer format is unchanged.

See the [Android testing guide](docs/ANDROID_0.7.150.md) for the release checklist and data boundaries.

## Android v0.7.139 · Faster food discovery

Open **Foods → All** to search. Tap a suggested name to fill the search box. Open a result to review the serving before adding it. The source picker remembers your choice on this device. Choose **All sources** to reset it. USDA online still requires a separate search action.

- Exact names lead the list. For similar matches, favorites and foods logged on more days in the last 30 days move up. Meal-specific searches consider that meal first. Marked Problem Foods receive no boost and stay available for a direct search.
- Open a result or submit a name to keep it in the five recent searches on this device. Empty the search box and tap **Clear** to remove that history. The list excludes barcode and FDC ID searches. Recipe ingredient searches keep their own scope.
- Paste a UPC into **All sources** or scan it. Check the edition date, FDC ID and serving before choosing a label. A saved edition appears once, and other versions remain available. Repeat scans reuse the packaged editions in memory while checking the latest saved labels.

## Android v0.7.138 · Smaller downloads and offline search

Choose **one** test APK. **ARM64 Phone** is the smaller download for a 64-bit ARM phone such as a recent Samsung Galaxy. **x86_64 Emulator** is for an x86_64 Android virtual device. **Universal** includes both architectures. Each includes all 2,010,212 offline USDA Branded label records, the standard USDA and Canadian catalogs and the same app features. Visual Studio still uses the same mobile solution and Debug configuration.

- The Dashboard starts its first diary read while building the screen. Welcome and backup restore keep their existing flow.
- Foods loads suggestions and filtered catalogs on demand. A word index narrows subsequent searches, and typing a new query cancels the previous wait. Scanning a barcode decodes the matching label names individually.
- See [APK packaging and verification](docs/ANDROID_BRANDED_CATALOG.md#packaging-android-test-apks) for the three builds and the repeatable food search benchmark.

## Android v0.7.137 · Health report

In **Health → Health report**, choose a date range of 1 to 366 days. The default is the last 28 days ending on the selected diary date, up to today. Choose nutrition and water, weight, activity, biometrics, labs, medications and supplements, or health history. **Preview report** shows every included row. Use **Edit** to change the selection and refresh the records. **Save PDF** writes the preview to a location you choose.

- A name, current Advisor selections and personal notes are optional. Notes include diary notes as well as notes in the selected sections. Review identifying details such as lab names and event or document titles before sharing. The report omits attachments, empty sections and live Health Connect readings. Saved check-ins and imported workouts are eligible.
- Nutrient averages count only food days with complete values for that nutrient. Water uses days with water logs. The report shows the counts used. Medication logs describe recorded entries and schedule events show planned appointments.

## Android v0.7.136 · Nutrition data quality

Open **Health → Data quality** or **Progress → Nutrients → Nutrition data quality**. Review a single day or the last 7, 14 or 28 days. Each of the 24 measures shows the share of food entries with a recorded amount and the number of days with complete totals. Recorded zeroes count. A missing value stays unknown.

Tap a nutrient to see the foods missing that value. **Find alternatives** searches for entries that report it. Verify the product, portion and other nutrients before confirming a replacement. A replacement changes the whole logged food. You can undo the latest swap from this screen while the entry is unchanged.

## Android v0.7.135 · Personal insights

Open **Health → Personal insights**. Choose 7, 14 or 28 days and two measures, such as weight and calories or sleep and protein. Tap either average to chart that measure. Drag on the chart or use the arrows to inspect a matching day and open its diary.

- Saved readings take priority. The optional Health Connect switch uses the selected source and existing read permissions. You can compare local check-ins and food logs offline. Live provider values stay out of the diary and visit PDF unless you separately save a check-in.
- A pair needs both readings. A nutrient total requires an amount for every logged food that day. Sleep is dated by wake-up and paired with the preceding day’s food. Other comparisons use the same local date.
- The two groups split at your activity or sleep goal when available, otherwise at the median of the first measure. Each group needs at least two matching days. The comparison describes logged patterns and cannot establish a cause.

## Android v0.7.134 · Planned vs. actual

Open **Dashboard → Meal plan → Planned vs. actual** for the planner week, or **Progress → Overview → Planned vs. actual** for the seven days shown in Progress. Move between weeks with the arrows. Tap a day to see the foods, portions and totals for each meal.

- **Live draft** follows your edits. Use **Save draft days** at the end of the week view or **Save this day** inside a day to keep a copy of the planned foods before making changes. Only dates without a saved copy are captured.
- **Saved plan** stays fixed. The first time you log a planned meal or a full draft, the app automatically saves that day’s entire remaining draft if there is no previous copy. Undoing a log, editing foods or balancing the day leaves the copy in place. **Remove comparison copy** only removes that day’s reference. Any remaining draft becomes the live comparison again.
- **Actual** includes all foods logged on the date, including extra foods entered separately. The difference is actual minus planned. An unlogged meal can make the day look low. Check the meal breakdown before interpreting a difference. Each nutrient average uses only dates with food and complete values on both sides. Zero counts. A dash indicates an unavailable total.
- Saved comparisons are local to Android and included in Android backup and restore. They do not reserve leftovers, change the shopping list or travel with editable drafts in a Windows transfer. Older backups keep their existing diary and drafts. The app cannot recover a plan that was logged and removed before this feature was installed.

## Android v0.7.133 · Balance my day

Open **Dashboard → Meal plan → Balance my day** and choose a day, or open the day plan directly. Today and future dates with eligible planned meals are available. This review works offline.

1. Select a focus and allow portion changes, meal swaps or both. Check a whole meal or individual food under **Keep as planned** to protect it for this review. Protecting one food also prevents a whole-meal swap. Meals with reserved leftovers and logged entries stay unchanged.
2. Tap **Find changes**. Each suggestion accounts for earlier suggested changes to the same day. Automatic portions stay between 50% and 150% of the planned amount. Swaps come from your saved meals and recipes.
3. Select the changes you want. Check the combined projection, Health Advisor and weekly shopping changes. Missing nutrition for a target or active limit and Advisor alerts can block a change. The preview recalculates when you deselect a meal.
4. Optionally choose **Update shopping list**. Confirm **Apply changes** to save the selected meals together. The planner’s **Undo** restores the previous portions and associated list update in the same session if they still match. Pantry stock is unchanged.

## Android v0.7.132 · Smart Portion Adjustments

Open **Dashboard → Meal plan → Improve my week** with a meal planned for today or later. The review works offline. It leaves logged foods, past dates and meals with reserved leftovers alone.

1. Choose **Adjust portions** to keep your foods, **Swap meals** to review replacements, or **Balanced** to consider both. Use the focus picker to choose overall nutrition, calories, protein, fibre, sodium or saturated fat. Changing the method or focus resets your selections.
2. Open **Edit portions** on a suggestion, or **Adjust a meal** to choose a planned meal yourself. Automatic changes stay within 50–150% of each original portion. You can drag the sliders or enter your own grams or servings. **Reset** restores the planned amounts. A manual edit is available even without a target.
3. Check the meal totals, projected day and Health Advisor. A dash means the value is unavailable. The bars compare before and after against your own daily targets. The review skips Problem Foods, detected allergen matches and recipes whose current nutrition differs from the plan. Alerts or missing data needed to check a limit can block a change.
4. **Use portions** selects a proposal for review. You can choose one meal per day. Tap **Preview changes** for daily averages, shopping list changes and pantry coverage. Each average uses only days with complete values for that nutrient on both sides. **Update shopping list** is optional and keeps manual items and custom amounts.
5. Confirm to apply the selected changes together. **Undo** restores the most recent change and any associated list update during this session if the affected meals and list still match. Backups include the updated plan and saved groceries. Undo history ends on restart or restore.

## Android v0.7.131 · Smart Weekly Nutrition Review

Open **Dashboard → Meal plan → Improve my week**. The button appears in the week view when today or a later date has an eligible planned meal. The review runs offline using your recipes, variations and saved meals. It leaves past dates, diary entries and meals with reserved leftovers alone.

1. Start with **Balanced** or focus on calories, protein, fibre, sodium or saturated fat. Balanced considers the distance to your daily targets, nutrient changes, pantry coverage and variety. Calorie comparisons require a target. **Higher protein** also checks that you move closer to your protein target if you set one.
2. Tap **Review** to see portions, meal and projected day totals, targets and Health Advisor checks. There is at most one suggestion for each date. Suggestions exclude marked Problem Foods, detected allergen matches and Health Advisor alerts. Check labels for missing information. A partial total is marked with an asterisk.
3. Select individual meals, then tap **Preview changes**. Averages include logged and planned food. Each nutrient uses only days with food and complete values on both sides. Each row shows its day count. A dash means no comparable data.
4. Review the shopping changes and pantry coverage for the selected combination. **Update shopping list** is optional and keeps manual items and custom amounts. Previewing or applying changes does not consume pantry stock.
5. Confirm the swaps together. **Undo** in the planner reverses the latest swap and any associated list update during this session, provided those meals and updated lists are unchanged. A new swap, restart or backup restore ends this option. Android backups include the saved meals, plans and lists.

## Android v0.7.130 · Smart Meal Plan Swaps

Open **Dashboard → Meal plan** and tap **Swap meal** in the day or week view. This replaces all planned portions for one meal, such as Thursday lunch. Logged food stays in the diary, even if you have already logged part of lunch. Meals with reserved leftovers are excluded.

1. Select a meal, then search recipes, recipe variations and saved meals on this device. Choose **Compare portions** or filter by fewer calories, lower sodium, lower saturated fat, higher protein, higher fibre or lower carbs. Adjust the servings for recipes. Saved meals keep their saved quantities.
2. Review **Meal**, **Day** and **Week**. Meal compares planned portions. Day and Week include logged and planned food. An asterisk marks a partial total. A dash means a value or difference is unavailable. Review Health Advisor and check package labels for missing information. Marked Problem Foods and detected allergen matches are excluded from suggestions.
3. **Also swap** lets you select matching later dates individually. They must have the same meal name, foods and portions, in any order. Switch dates to see the corresponding day and week totals.
4. Review the grocery changes and pantry coverage. The preview shares available stock across the reviewed weeks without deducting anything. Select **Update shopping list** to refresh the affected lists during the swap. Otherwise existing lists stay as saved.
5. Confirm the dates. **Undo** can reverse the latest swap and its shopping updates during this session, provided the affected meals and updated lists are unchanged. A new swap, restart or restore ends this option. Android backups keep the saved plans and lists.

## Android v0.7.129 · Smart Recipe Swaps

Open **Dashboard → Recipes**, choose a recipe and tap **Edit recipe**. You can also swap ingredients while creating a recipe, reviewing an import or turning a Meal Builder list into a recipe.

1. Enter **Servings in batch**. Choose **Swap** beside the ingredient you want to replace. Only that row changes, even when the same food appears twice.
2. Choose **Fewer calories**, **Lower sodium**, **Lower saturated fat**, **Higher protein**, **Higher fibre**, **Lower carbs** or **Compare portions**. Try a new keyword or search **My foods** and **Branded**. These searches run offline.
3. Search results compare amounts for the whole batch. The pantry badge appears when matching stock covers the ingredient across the recipe. Compatible weights or volumes can be combined. Past-date stock is excluded. A swap leaves stock and the shopping list alone.
4. Set the **Batch amount** for the replacement. Switch between **Per serving** and **Whole batch**. A dash means at least one ingredient lacks that nutrient. Review Health Advisor checks for one serving of the entire recipe. Check current package labels when ingredients or allergen information are missing.
5. Tap **Use ingredient** to return to the editor. **Undo** restores the previous ingredient until you change the ingredient list again. Check the cooked weight, directions and Nutrition Facts before saving.

**Update recipe** changes the saved recipe for future use. **Save as new** asks for a different name and keeps both versions, including the photo, category, notes, source and directions. The two recipes can be edited independently. Android backups include saved versions. Earlier diary entries and existing planned portions keep their recorded nutrition. The scale-only screen creates a separate batch. Open that recipe in the editor to swap individual ingredients.

## Android v0.7.128 · Smart Food Swaps

Tap a diary food and choose **Find alternatives**, or hold a food on the Dashboard and choose the same command. In **Meal Builder** and **Day plan**, tap **Swap** beside a food. Reserved leftovers stay in the batch editor. Comparisons start from the saved portion. Save any changes to that portion first.

- Choose **Fewer calories**, **Lower sodium**, **Lower saturated fat**, **Higher protein**, **Higher fibre** or **Lower carbs**. **Compare portions** removes the goal filter. Missing values do not qualify as an improvement.
- **Similar** starts with a keyword from the food name. Type a different food to broaden the search. **My foods** includes favorites, custom foods and saved labels. **Branded** searches the packaged USDA records on the device. No API key or network connection is needed.
- Compare the same weight or volume where both foods have that measurement. Otherwise the app lists the replacement's reference portion. Review the units and adjust the amount before applying. A serving can represent a different weight on each package.
- Switch between **Meal** and **Whole day** to compare totals. Projected totals include logged and planned foods. Unfinished portions count once in a builder preview. An asterisk identifies a partial total and a dash means the amount is unavailable.
- The app excludes marked Problem Foods and detected matches for enabled allergen and gluten checks. Health Advisor flags other active checks. Missing ingredients and incomplete labels can hide matches. Always confirm against the current package.

**Swap food** updates only the selected row. A swap in Meal Builder stays in its unfinished list until you log, plan or save it. The latest swap can be undone in the current app session while the replacement is unchanged. Saving a new swap, dismissing Undo, restarting or restoring a backup ends that option. Android backups include the resulting foods and unfinished list. A swap does not change the pantry or shopping list.

## Android v0.7.123–v0.7.127

The cumulative Android test build is **v0.7.127** (version code 128). It keeps the five main tabs and the offline October 2026 USDA catalog.

### v0.7.123 · Meal Builder

Open **Foods → Meal Builder** or **+ → Meal Builder**. Choose a date and meal, then use **Find foods**. Tap **+** to include the listed portion, tap its checkmark to remove it, or tap the food name to adjust the amount first. Mix recent foods, favorites, custom foods, catalog results, barcodes, manual portions and saved meals. The selection shows calories, macros, tracked nutrients and a count of any Advisor alerts. Review the group before logging, planning, saving a reusable meal or creating a recipe.

Open **Saved meals → a meal → Edit or reuse** to edit portions, rename, duplicate or create a recipe. Updating a saved meal preserves earlier diary entries. **Resume meal** on the Dashboard reopens unfinished work, including the selected date and saved meal being edited. The diary and planner each have one unfinished list shared with barcode scanning. **Clear** discards only the open list.

### v0.7.124 · Personal food search

**Foods → Recent → For you** ranks foods logged on distinct days in the last 30 days through the selected date or today, whichever is earlier. The selected meal takes priority, followed by favorites, frequency and recency. Ranking runs locally on up to 2,000 entries. Problem Foods are excluded from suggestions and remain available in regular searches. **Latest** restores chronological results. Personal searches also recognize variants such as café/cafe and yogurt/yogourt.

### v0.7.125 · Pantry barcodes

In **Settings → Pantry → Scan to stock**, use the camera or type a code. Pick a package or use the barcode alone. Confirm the amount and unit, then update the total on an existing batch or add a separate batch with its own location and date. Pantry search accepts names or barcodes. Stock changes leave the food diary untouched. Android backups include barcodes and the most recent cooking record. Older pantry backups restore with blank barcode fields.

### v0.7.126 · Shopping list review

Open the week's **Shopping list → Review stock**. Check the rows to apply and edit purchase amounts before updating. A single matching planned item can move to **Have** or use the difference as its purchase quantity. Low stock can suggest a separate purchase, initially twice the low level less stock on hand, or one unit when the level is zero. The review combines compatible quantities by name and unit, converts g/kg and mL/L, and skips past-date batches. Quantities already edited, purchased or ambiguous stay untouched. Applying suggestions leaves planned portions and pantry quantities intact.

### v0.7.127 · Meal impact

Open **Meal impact & Health Advisor** in Meal Builder to compare the day before and after the proposed meal. In **Health → Review meal impact**, select a logged meal to compare the rest of the day with the full day. Check saved targets, active Advisor checks, the largest known meal contributor and any missing data. An asterisk marks a partial total. In **Progress → Nutrients → Nutrition insights**, choose any day contributing to a pattern to open its diary.

## Android v0.7.122

Build a reusable meal from a scan list. Open **Foods → Barcode lookup → Scan several**, add the first package, then tap **Review**. Use **Find food** for USDA foods, Favorites and Custom Foods, or **Manual** to enter one portion. The manual option keeps the food with this list. For a repeated scan of the same label, increase the existing amount by one serving or add a separate portion. Different editions of a label stay separate.

| In Review | What happens |
| --- | --- |
| **Save as meal** | Name the group and keep the individual portions in Saved meals. |
| **Create recipe** | Adjust the ingredients, yield and optional cooked weight, then save the recipe with nutrition per serving. |
| **Add to diary** | Confirm the date, meal and Health Advisor checks before logging the group. |
| **Add to meal plan** | Check the projected day, then save the group as planned foods. |

Saving to either library leaves consumed and planned totals unchanged. Completing an action clears only the list you used. If you leave before saving, **Resume scans** on the Dashboard opens your unfinished list with its original date and meal. A diary list and a planner list can be in progress at the same time.

Android backups now include unfinished scan lists and remembered barcode choices. Restoring replaces those lists and choices. Older backups have none. Scan undo stays on the device and expires on restore.

## Android v0.7.121

Open **Foods → Barcode lookup → Scan several**. Use the camera or type a barcode. The camera pauses on each match. Check the label and tap **Add 1 serving** or **Edit portion**. After adding a portion, point the camera at the next package. Use **Scan again** to repeat the same code. Nothing enters your diary or meal plan until you review the list and confirm.

- **Pause** saves your place. Each change is also saved automatically on this device. Reopen Barcode lookup and tap **Resume** after an interruption, or **Discard** to start over. The diary and meal plan draft each have their own list and keep their original date and meal.
- After you log a product, the next lookup highlights the last matching label and offers its previous portion. You can change the amount or forget that barcode’s choices. Check the serving and ingredients against the package.
- **Undo last batch** removes the last confirmed group for that destination after asking for confirmation. Editing, replacing or deleting a member ends that option for the whole group. Other entries stay in place.
- Backups created with v0.7.121 include confirmed diary entries, drafts and saved labels. Upgrade to v0.7.122 before exporting if you want to transfer unfinished scans and barcode choices too.

Offline USDA Branded search reuses recent searches while you type. When a result set is too broad to keep in memory, a longer search reads the catalog again so it can find products beyond the first page.

## Android v0.7.115–v0.7.120

The v0.7.120 Android build (version code 121) includes all six updates and uses the same offline USDA snapshot as v0.7.114.

### v0.7.115 · Search all foods

In **Foods → All**, select **All sources**. Type at least three letters or digits to include up to four groups from USDA Branded with your regular results. Tap **Branded** for up to 40 groups. You can also paste a complete barcode or an identifier such as **FDC 1105904**. A product search stays on the device until you request an online source.

### v0.7.116 · Choose a package label

For multiple matches, **Latest per code** shows one label for each barcode, giving priority to active products. **All labels** includes earlier editions. Filter by barcode, serving, publication date or FDC ID. Check the date, nutrients and serving against the package. A dash means a value was unavailable.

### v0.7.117 · Compare portions

Select **Compare** in All foods. Pick two catalog foods, custom foods, saved products or offline USDA labels, then tap **View comparison**. Use the × beside either choice to replace it. Choose servings independently, compare ingredients and inspect tracked nutrients. The **Per 100 g** or **Per 100 mL** view requires the same known unit on both sides. The portions you chose carry through to the logging or planning screen. Older saved labels may have only serving information.

### v0.7.118 · Review saved labels

Open **Foods → ⋮ → Saved labels** or select **Saved labels** in the source picker. Open a saved product with a barcode and tap **Compare offline labels**. Only other editions matching the exact barcode appear. To keep another USDA label, open its portion screen from the comparison and tap **Save to Foods**. Your original saved product, favorites and diary history stay intact.

### v0.7.119 · Barcode privacy

Barcode lookup checks saved labels and the offline catalog first. **Automatic online lookup** is off by default. Turn it on to send unmatched codes to Open Food Facts and to USDA if you added a key. **Search online** sends just the current code without changing this preference. The switch stays on the device. Online results keep local matches available.

### v0.7.120 · Scan several foods

In **Barcode lookup**, choose **Scan several**. Scan or type each barcode, open **Choose portion** and tap **Add to scan list**. You can add another serving of a repeated barcode after confirming. **Review** lets you edit portions, remove items, select a meal and see totals and Health Advisor checks. **Scan more** returns to the list of barcode actions.

Confirm once to add the entire list to the diary or to a meal plan draft, depending on where you started. A changed diary or changed checks require a fresh review. In v0.7.120, unconfirmed portions stay in memory and are lost if the app process ends. Explicitly saved labels remain in Foods. Android backups include confirmed diary entries, drafts and saved labels.

## Android v0.7.112–v0.7.114

The v0.7.114 APK (version code 115) includes all three updates. First-run restore now keeps the result screen on the same navigation stack while preparing the diary.

### v0.7.112 · Plan my week

Open **Dashboard → Meal plan → Plan my week**. Start with saved recipes. The planner leaves occupied meals alone, considers calorie and macro targets, checks marked foods and active Advisor rules, and favors variety. Suggestions for the current week begin today. You can also choose a recipe manually for another day.

Select a day, change portions or choose **Leave open**. Edits lock that slot. **Regenerate** changes unlocked slots. **Week preview** shows what will be added. Groceries include existing draft meals and count the week's available pantry stock once. Review health checks before confirming. Saving appends to the draft and leaves pantry quantities and the consumed diary unchanged. Refresh the shopping list to see updated quantities.

### v0.7.113 · Nutrition insights

Open **Progress → Nutrients → Nutrition insights** and choose 7 or 30 days. A pattern needs at least two days on the same side of a target and at least half of the comparable days. Each nutrient uses its own complete logged days, each day's calorie and macro targets, and current Advisor limits. Drafts, unlogged days and unknown values are excluded. A day can still be missing meals.

Tap a date to review the diary. For a repeated excess, see the largest food contributor. For a shortfall, an example from your logged portions or saved recipes may appear. Examples leave your targets and meal plan unchanged. Ingredient and care settings may suppress examples.

### v0.7.114 · USDA Branded offline

- **Foods → All → Branded** searches 2,010,212 label records from the [October 2026 USDA download](https://fdc.nal.usda.gov/download-datasets/). Search by name, brand, barcode or FDC ID. Up to 40 name and brand groups appear, with exact names first. Tap a group to review individual dates and servings. The ordinary food catalog also recognizes more Canadian spellings, including *yogourt* and *fibre*.
- The scanner checks saved products first, then the packaged catalog for a valid exact barcode. Use **Show all** to compare older offline labels. A miss can still use the existing online services. The offline catalog needs no API key. Use online USDA search for [monthly updates between bulk releases](https://fdc.nal.usda.gov/GBFPD_Documentation/).
- Product records include historical versions. Review the package, date, serving and ingredients before logging. **Save to Foods** saves a personal copy. Missing values remain unknown. The built-in catalog stays out of backups. See [catalog format and rebuild instructions](docs/ANDROID_BRANDED_CATALOG.md).

## Android v0.7.108–v0.7.111

The v0.7.111 APK (version code 112) includes all four updates. Existing diaries, imported workout links, and daily goals carry forward.

### v0.7.108 · Find and save workouts

- **Dashboard → Workouts** shows a badge for newly shared, completed workouts in the last seven days. It uses your source selection and requires exercise read access and automatic refresh. Turn off **Find new workouts on Dashboard** in **Review workouts** to keep checking manually. This switch and Health Connect access stay on the phone.
- **Review workouts** opens on the selected day. Choose **7 days**, **14 days** or **28 days** to start with a range ending today. The arrows move through the last 28 days. Sessions belong to the local date they began. A partial list is marked.
- Check individual rows or use **Select new**. Review the names, times, dates and sources on the list, then tap **Save selected** and confirm. The app rechecks the sessions before saving the batch. If one is no longer available, overlaps an import or now matches a manual entry, the batch is rolled back. Select new and the badge count only one of substantially overlapping recordings. Choose a specific source or select one recording yourself if you prefer another version.
- Existing imports, entries needing a manual match and older sessions offering **Add details** stay out of bulk selection. Review these individually. Imported activity never adds a second calorie allowance.
- **Profile → Activity & sleep goals** or **Workouts → Weekly goals** lets you set minutes, workouts and running kilometres independently. **Week** uses the seven days ending on the displayed date. All logged activities count for minutes and sessions. Only running sessions with known distances contribute kilometres. Weekly goals and saved workouts are included in Android backup and restore.

### v0.7.109 · Workout insights

Open **Workouts → Insights** and select 7, 28 or 90 days, an activity and a measure. Tap or drag the chart, or use its arrows to inspect a date. The seven-day comparison always uses the seven days ending on the displayed end date and the seven days before that. It omits percentage changes for missing distances or a zero baseline. Personal bests use all saved history for the chosen activity through that date. These views work offline.

### v0.7.110 · Optional vital signs

In **Health → Health Connect**, tap **Choose vital signs** to request read access to resting heart rate, blood pressure and blood glucose separately from the original measurements. Each type can be allowed independently. The latest reading for each type includes its source and time. Blood pressure uses a paired reading in mmHg and glucose uses mmol/L. Resting heart rate is distinct from average heart rate and can also be charted in Progress.

Only readings shared by a compatible app appear. Neither the manual biometric log nor Android backups receive copies of these readings. You can change access through **Manage**.

### v0.7.111 · Sleep insights

Open **Sleep insights** from **Health Connect** or the connected chart under **Progress**. Select a 7-, 14- or 28-day window. The window ends on the selected date and is limited to the last 28 wake dates. Each date uses the longest completed sleep session ending on that local date, less recorded awake stages. Session length is used when awake stages are unavailable. Extra naps, duplicate sessions and absent nights are never added to the average. Dashboard and the connected charts use the same wake dates.

Switch between duration, bedtime and wake time. Consistency uses the average clock-time change across consecutive recorded nights, taking the shorter interval across midnight. **Food before sleep** pairs a complete logged nutrition value with the session ending the following day. Each bar column has its own scale. Comparisons describe logged patterns and cannot establish cause and effect.

## Android v0.7.107

### Dashboard totals

Tap **ⓘ** beside **Consumed** and **Projected** to see the difference. Consumed uses foods logged for the selected date. Projected adds that date’s remaining planned foods. The button is gray and disabled when there is no remaining plan, including after logging, moving or skipping the final planned item. The Dashboard then returns to Consumed. Adding a planned food enables Projected even if its calories are unknown.

### Workout history

Open **Dashboard → Workouts** beside Recipes and Meal plan. Choose **Week** for the seven days ending on the selected date, or **Month** for the calendar month. Browse with the arrows. The bars show each activity type’s share of logged minutes. Saved check-ins remain available offline. Tap a session for its source, time, details and a link to the day’s check-ins.

- **Review workouts** checks completed sessions in Health Connect. Review and confirm individual sessions before saving. CalorieContext uses existing read permissions for the same source and exact workout interval. Distance, active calories and average heart rate depend on the app sharing those readings. Pace uses elapsed time per kilometre, including pauses. A dash means no usable value was available.
- **Review possible match** appears for a diary entry of the same type on the same date within 10% of the duration or two minutes, whichever is greater. Linking preserves your original name and minutes. Choose a separate activity only if both sessions happened. The existing duplicate and overlap checks still apply.
- **Add details** can fill in an older imported session when Health Connect still has that exact record and interval. Older entries without source details are labeled Health Connect. Unlinked diary entries are labeled Manual / diary.
- Confirmed readings stay with the workout in the Android diary and backup. The existing Windows activity transfer format stays unchanged. Deleting a check-in removes the linked details. Workout readings never add a second calorie allowance.

## Android v0.7.103–v0.7.106

These changes ship together in v0.7.106 (version code 107). An existing v0.7.102 installation can be updated in place using an APK signed with the same key.

- **v0.7.103 · Activity and sleep goals.** In **Profile**, set any combination of daily steps, distance in kilometres, active calories and hours and minutes of sleep. Blank fields leave the measurement without a goal. The Dashboard shows progress for available readings. The weekly report shows average steps, total distance, total active calories, average sleep and goal days. Each figure includes its data coverage. Sharing the activity summary in a weekly PDF requires switching it on for that report.
- **v0.7.104 · Workout review.** Open **Health → Health Connect → Review workouts**. Allow optional exercise access to review completed sessions from connected fitness apps. Check for manual entries before saving. A confirmed session becomes a regular activity check-in on its local start date with its activity type and elapsed minutes. No route, title, exercise calories or heart-rate samples are copied. The same source record or a session overlapping at least 80% of the longer interval is skipped, including after Android restore. Deleting the saved activity removes that duplicate check.
- **v0.7.105 · Optional calorie allowance.** Off by default. In the activity goals editor, enter the kcal already covered by your daily target and the maximum extra kcal. With a calorie target, automatic refresh and a connected active calorie reading, today's Dashboard adds whole active kcal above the included amount, up to that cap. It counts neither steps nor workout check-ins separately. Removing access or disabling automatic refresh returns the display to the base target. Saved targets, historical days, macro goals and plans stay unchanged.
- **v0.7.106 · Health and nutrition.** Open **Progress → Overview → Activity, sleep & heart rate**. Select a reading and tap **Compare with nutrition**. Calories, protein, carbs and fat are paired by local date with the selected measurement. Each column scales to its own maximum. A day needs a reading and at least one logged food with complete data for that nutrient across all entries. These averages describe the matching days. They cannot establish cause and effect.

### Health Connect

On Android 14 or later, open **Health → Health Connect → Open** and tap **Connect & sync**. Choose the types CalorieContext may read. One permission, such as Steps, is enough to start. Use **Manage** to change or withdraw access in Android.

Allow your fitness app, such as Garmin Connect or Samsung Health, to share the measurements you want with Health Connect. Sync the watch or scale in that app first. CalorieContext reads the records shared on this phone. You never need to enter a watch model.

**Data source** starts at **All sources** on new setups. Upgrades keep a previous All sources or Garmin choice. If an older installation already has access and was using the implicit Garmin default, it stays on Garmin. Tap the source name to see which apps supplied each type, then select one to filter Dashboard, Health and Progress. The filter stays selected even on days with no readings.

**All sources** uses [Android’s aggregate results](https://developer.android.com/health-and-fitness/health-connect/aggregate-data), including its priority rules for overlapping activity and sleep. Weight and body fat each show the latest shared reading on that date. The picker looks for permitted records from the last 28 days, including earlier readings hidden by the latest one. It checks up to 400 recent records per type plus the displayed measurements. A partial list is marked. If an app is missing, check **Health Connect → Data and access** for an entry from that app, switch to **All sources**, open the date of the entry and tap **Sync now**. A package name can appear if Android cannot return an app label.

If Android shows activity or sleep records but the total is missing, check [Data sources and priority](https://support.google.com/android/answer/12990553?hl=en) in Health Connect. Make sure your app contributes to that category.

**Refresh when I open the app** is on by default after you grant access. Readings refresh in the foreground when you return to CalorieContext. While you switch tabs, readings can be reused for up to one minute. **Sync now** reads the day again immediately. Turn off automatic refresh to hide the connected cards and read on demand in Health Connect.

Use the arrows in Health Connect to browse the last 28 days. Dates follow the phone’s local calendar. Overnight sleep appears on the wake date. Missing readings, measured zeroes, disabled access and failed requests are distinguished in the detailed view.

- **Dashboard** shows steps, distance, active calories and sleep for the selected day. Tap the card for details. The time shown is when CalorieContext last refreshed readings from Health Connect.
- **Health → Biometrics** shows connected average heart rate, sleep, latest weight and body fat for that date alongside your regular readings. Each connected row identifies the reporting app.
- **Progress → Overview → Activity, sleep & heart rate** follows the selected week. Choose a permitted measurement and tap a day for its source and value. The average gives equal weight to each day with a reading, including measured zeroes. Missing days are excluded.
- **Health Connect → Save weight as check-in** lets you review and confirm the latest weight on that date. CalorieContext verifies the reading again and skips dates with an existing check-in. A saved weight updates weight history and can establish a goal baseline. It leaves calorie and macro targets unchanged.

CalorieContext never writes to Health Connect or requests background access. Live readings are temporary. Confirmed weights and activities are regular check-ins included in Android backups and supported Windows diary transfers. Android backups also include activity goals, the allowance setting, and the interval and hashed reference for each imported workout. Health Connect permissions stay on the device. Manage saved copies in **Check-ins**. Revoking permission stops further reads and leaves saved check-ins intact. Manual biometrics remain available on older Android versions.

## Android v0.7.97–v0.7.99

### Plan my day

In **Dashboard → Meal plan**, choose **Plan my day** for the displayed date, or open a specific day and use the same button. Suggestions use your local recipe library. Meals already logged or drafted stay in place. A morning, afternoon or evening snack also counts as an occupied snack slot.

- The planner considers the date’s calorie and macro targets, favorites, recipe categories, pantry stock, Problem Foods and enabled Health Advisor checks. It tries distinct recipes and portions between half and two servings. It may leave slots open. Missing nutrition information limits the comparisons.
- Pick a different recipe, skip a meal or adjust a serving in quarter steps. Review projected totals, ingredient shortages and checks before saving. Check ingredients against their original labels.
- **Save to draft** adds just the selected recipes. The pantry and food log stay unchanged. Open **Shopping list** and refresh from the plan to include the new portions. The planning preview compares the selected day with stock, while the shopping list covers the week.

### Biometrics at a glance

Open **Health → + Reading** or **+ → Log biometric**. Record blood pressure with optional pulse and position, heart rate, blood glucose with meal timing, waist, body fat, sleep, energy or mood. Set the date and time and optionally add a note. Each reading has its own history entry. Weight uses **Check-ins** and its existing one-weight-per-day behavior.

Below Health Advisor, the three favorites show their latest values within seven days of the selected Health date. Tap **All measurements** and use a star to replace a favorite. Tap a measurement to see history, add another reading, edit or delete. Android backup and restore include the readings and favorite positions. Backups contain personal information. Keep them private. Windows diary exchange does not include these new readings.

### Compare with the diary

Choose **7, 30 or 90 days** in a measurement and tap or drag either chart to select a date. The top chart uses the last reading for each recorded date in the selected unit. Blood pressure has separate systolic and diastolic lines. Select the unit when the period includes more than one. The list below shows all readings on the selected date, including other units.

The lower chart shows logged totals for the selected nutrient, calories or water. Drafts are excluded. Partial totals are labeled and omitted from the bars. A day without a log has no bar. Entries later in the same day can contribute to the day’s total. Comparisons provide context and do not establish causation, diagnose conditions or change targets.

## Android v0.7.93–v0.7.96

### Your recipe collection

1. **Recipes** searches names and ingredients together. Tap a star to add or remove a favorite, filter by category or use **Imported** for recipes with a web source. In **Edit recipe**, choose one of the five categories or add a custom category. **Photo, directions & notes** lets you add one instruction per line and save personal notes. Original web directions remain in **Source & directions**.
2. Open a recipe to see the full batch under **Ingredients** and the selected portion in Nutrition Facts. **Cook mode** steps through the directions with a temporary ingredient checklist and optional **Keep screen on**. Leaving cook mode clears the checks and restores the previous screen setting. **Use pantry** and logging a portion are separate actions.
3. **Add photo** opens a choice of camera or a single image from the device. A resized copy and a small library thumbnail stay in the local diary. You can change or remove the picture. Android backup and restore include photos, categories, favorites, directions and notes, including saved final-review drafts. Earlier recipes still work without a photo.

### For you

In **Recipes → For you**, choose a meal for the date shown. Each suggestion considers one serving, compares it against the day's logged and planned meals, and checks pantry quantities for that serving. A future meal uses the future date for stock checks. Recipes marked as problem foods and recipes triggering a Health Advisor alert appear after the other recipes. Within each group, ordering considers pantry coverage, calorie fit and available macro targets. Missing values earn no points. Tap the explanation below a recipe to see projected totals, supply gaps and enabled checks. Verify ingredient labels separately. This preview leaves the diary, plan and pantry unchanged.

### Grocery apps

Open **Meal plan → Shopping list** to search by item or aisle. **To buy → Grocery apps** lets you select individual outstanding items or an aisle, include quantities, preview the text and copy or share it. See [grocery app options](docs/ANDROID_GROCERY_INTEGRATIONS.md) for AnyList paste instructions and the Instacart research.

## Android v0.7.92

### Share and finish a recipe

1. In your browser, open a public recipe and choose **Share → CalorieContext**. Check the address, then tap **Import from link** to request it. If you already saved a recipe from this page, you can cancel or import another copy. Tracking parameters and page fragments are ignored when comparing links. You can also share plain ingredient text, or open **Recipes → Import recipe** and paste one ingredient per line. **Match ingredients** works offline.
2. Check each original line against the suggested food and amount. The app recognizes mixed fractions and common preparation words. It can convert US cups, tablespoons and teaspoons using the selected food’s recorded portions. When the weight is unknown or ambiguous, enter it yourself. **Remember food matches** is optional. It learns confirmed catalog foods when you save the finished recipe, and calculates amounts again for each new line. Switch it off and confirm to forget the matches.
3. Tap **Save draft** before fetching, during matching, or on the final review. Pick up where you left off under **Recipes → Drafts**. Android backups include the drafts, matching preference and remembered food choices. Drafts stay separate from your diary and saved recipes.
4. **Review recipe** calls out skipped ingredients and missing nutrition data. Skipped lines contribute nothing. A dash means at least one included ingredient lacks that value. Check the yield and portions, then tap **Save recipe**. This removes the finished draft. Choose the saved recipe when logging a portion or building a meal plan.

## Android v0.7.91

### Bring a recipe into your diary

1. Open **Recipes → Import recipe**. Paste a public HTTPS recipe link and tap **Import from link**. The app requests the page directly from the website and looks for a structured Recipe (JSON-LD). It does not sign in or run the site's scripts. If the site blocks the request or doesn't publish usable ingredients, paste one ingredient per line and select **Match ingredients**. This second option works offline.
2. Check the recipe name, servings per batch and each suggested food. **Review** lets you confirm a portion. Use **Search** to choose a different food. Enter the weight when a household measure has no unique conversion for that food. Skipped ingredients are excluded from nutrition totals. At least one ingredient must be confirmed.
3. Tap **Review recipe**, check the batch in the recipe editor, then save. Nutrition comes from the foods and portions you confirmed. Open the saved recipe and choose **Source & directions** to see the original link and any imported steps. Android backups include this information. Use public links without personal access codes.

### Dashboard, goals and reminders

- An optional profile first name adds a greeting under **CalorieContext** based on local time. The palette next to the streak opens **Themes**.
- **Profile → Daily targets → Edit → Grams** supports typing and sliders for protein, carbs and fat. Sliders set whole grams. Type for decimals, clear a field or slide fully left to unset it. Percentage mode remains available.
- **Progress → Weight** shows the next quarter of your goal and the distance remaining. The estimated goal date uses the recent trend toward your target over the last 28 days. It needs at least three recorded days spanning a week and a latest check-in no more than a week old. It is a projection only and has no effect on targets.
- **Settings → Notifications → 15 minutes before fast ends** works independently of the start and completion alerts. It initially follows the completion preference. The fast must last longer than 15 minutes. For more precise timing on Android 12 or later, tap **Alarms & reminders** here and allow access for CalorieContext. Without this optional access Android may delay delivery. A stopped or finished fast won't produce a late advance alert.
- In **Shopping list → Share → Copy to buy**, copy only the items still needed, one per line, including edits to quantities. Paste into a grocery app that accepts a text list. Purchased items and items you have are left out.

## Android v0.7.90

### Daily target updates

In **Profile → Daily targets → Edit**, choose how CalorieContext handles changes to your latest weight, height, sex, age, usual activity or weight management goal. The setting applies to future changes. Selecting it alone leaves your plan in place.

- **Ask before updating** is the default for estimated plans. Save the check-in or profile first, then review the new estimate or keep the current targets. Backing out of the review leaves the saved measurements intact.
- **Automatically update** applies an eligible change starting today. The Dashboard shows the reason, date and old and new calories. **View changes** compares the macros. **Undo** restores the previous calorie and macro targets starting today while keeping the new weight, profile, water goal and update preference. The latest automatic change stays available across restarts until dismissed, undone or superseded.
- **Keep targets fixed** is the default for manual plans. Choose this for targets you want to control yourself. Applying new absolute targets from a Windows import also switches to fixed targets.

For changes in **Set up profile**, select **Continue with this setting** to use the existing plan and update preference. Selecting a new Recommended, Customize or Manual plan instead is an explicit choice. Changes use the existing estimate checks. Incomplete or ineligible profiles, older weigh-ins, repeated values and changes to display units do not trigger an update. Linked macro percentages follow calories. Recommended grams recalculate with the estimate. Independently entered grams stay fixed.

**Profile → Target history** includes the reason for each dated plan. The last plan on a day applies until the next change. Android backups include the preference, change reasons and any available Undo. Older backups use the same defaults as an upgrade. Windows transfers still carry absolute nutrition targets.

## Android v0.7.89

This cumulative test build includes v0.7.85 through v0.7.89. Install over v0.7.84 to keep your existing diary. For an extra recovery copy, use **Settings → Export Android backup** before installing.

### What's new

- **v0.7.85 · Macro percentages and water units.** Under **Profile → Daily targets → Edit**, select **Percentages** and adjust the sliders. The ring shows the split and the gram values update with calories. Changing one slider balances the other shares to keep the sum at 100%. Select **Grams** for independent fields. The same editor is available in Manual and Customize during setup. A new latest weight check-in can offer an estimate review if estimates are enabled and the estimated calories change. In v0.7.90 this follows your daily target update preference.
- **v0.7.86 · Target history.** Open **Profile → Target history** for a dated list of calories, grams, percentage splits, water and weight goals. Edits apply from the local date of the save. The last edit on a date wins. Diary totals, plans, projections and weekly calorie comparisons use the applicable nutrition targets. The weight goal ring continues to track your current goal. An older installation has one undated starting plan. Dates before the first known plan use that plan because earlier changes cannot be reconstructed.
- **v0.7.87 · Daily focus and weekly comparisons.** From the Dashboard shortcut menu choose **Arrange shortcuts → Daily focus**. Pick calories, protein, carbs, fat or water. The default is Off. Food balances follow **Consumed** or **Projected**. Water follows logged drinks. **Progress → Overview → Your targets** compares each nutrient’s average with the average target for the same dates. Empty days, incomplete values and dates without a target are excluded per row. A recorded zero counts. A week with different calorie targets has no single dashed target line.
- **v0.7.88 · Health Advisor food contributions.** Select a logged date in **Health → Food contributions**. Choose a nutrient and optionally a meal. Contributions are ordered by amount in the logged portion. The bars use the known subtotal. Use **Only foods missing data** to find incomplete entries. Meal carb checks use the configured meal target. Daily limits appear only for all meals. Draft portions are excluded.
- **v0.7.89 · Loading and recovery.** Profile reads use one background snapshot. Health reuses the selected week’s entries. Target history loads in groups of 30. Restore preview checks saved targets and preferences and shows the water unit, percentage mode and plan count.

### Water and backup compatibility

Tap **Water** on the Dashboard or edit the water unit during setup. Choose millilitres, litres, US fluid ounces or US cups. The tracker stores whole mL and rounds new amounts to the nearest mL. Unit changes only affect display and input. Use today's Water screen to edit the daily goal. Selecting a past day still lets you log or correct drinks on that date.

Android backup ZIPs include target history, macro settings, water preferences and Daily focus. Windows transfers continue to exchange absolute nutrition targets and water totals in mL. Importing changed absolute targets switches the current macro editor to Grams. Previous percentage plans remain in Android history.

### Profile setup introduced in v0.7.84

On a new installation, choose **Get started**, **Restore a backup** (Android or Windows), or **Skip for now**. No account is required. Upgrades with an existing diary open normally. Choose **Profile → Choose calorie targets** to compare the options directly, or **Profile → Set up profile** to go through all nine steps.

### Set up a daily plan

1. Enter an optional first name, age in years and sex. Add height and a starting weight or use the latest check-in. New profiles start in lb and ft/in. The calculator converts to kg and cm.
2. Choose a weight goal, an optional target weight and your usual activity. Choosing a target weight sets the destination on the Progress chart. It does not replace your current weight in the calculation.
3. In **Health Advisor**, review care plans, allergies, label and food safety checks if applicable. **Use in profile** keeps edits in the draft.
4. On **Calorie targets** (step 7), choose how you want to set your plan. If estimates are unavailable, the screen explains why. You can update your profile answers or continue with Manual.
   - **Recommended** shows the estimated daily calories and macros. Tap **How is this calculated?** for the breakdown or **Customize these targets** to edit them.
   - **Customize** starts with the estimate and lets you change calories, protein, carbs and fat independently. **Reset to estimate** reloads the current estimate.
   - **Manual** starts with your saved targets or blank fields. You can use it without supplying personal measurements.
5. Choose the unit and optional daily water goal. Use **Back** to try a different method. Manual and Customize keep separate edits while setup is open. **Keep my saved targets** switches to Manual with the original numbers.
6. Tap **Review plan**, check the totals, then tap **Save profile**. The app saves the profile, chosen method, targets, first weigh-in and Advisor changes together. Leaving before this step discards the draft. Android backups retain the last setup choice. Restoring a v0.7.83 backup keeps the exact targets and estimate preference without guessing a method.

The app calculates estimates offline. Age is stored in years, so update it in Profile when needed. Later weight check-ins follow your daily target update preference. Android backup ZIPs contain the personal details you enter, including your first name if supplied. Keep exported copies private. Older Android backups without personal goals remain supported.

### How estimates work

**Estimated BMR** is the resting energy estimate from the [Mifflin–St Jeor equation](https://pubmed.ncbi.nlm.nih.gov/2305711/). **Maintenance** is the unrounded resting estimate multiplied by a usual activity factor (1.2, 1.375, 1.55, 1.725 or 1.9). Exercise is already included. The [BMR calculator](https://www.calculator.net/bmr-calculator.html) illustrates the difference between resting energy and daily needs.

For a starting estimate, the app uses maintenance for a stable weight, subtracts 300 kcal/day for a loss goal or adds 300 for a gain goal. The default split allocates 20% of energy to protein, 50% to carbohydrate and 30% to fat. Grams are rounded separately. These are editable app defaults within [adult macronutrient reference ranges](https://www.canada.ca/en/health-canada/services/food-nutrition/healthy-eating/dietary-reference-intakes/tables/reference-values-macronutrients.html). They are estimates and cannot predict a specific rate of weight change.

**Manual entry** is available throughout. Use it for pregnancy, breastfeeding, growth, prescribed targets or specialized diets. The [NIH Body Weight Planner](https://www.niddk.nih.gov/bwp) describes limitations of adult weight estimates. CalorieContext limits its general suggestions to ages 20–78, with complete inputs and no active kidney or PKU plan. It uses [adult BMI categories](https://www.cdc.gov/bmi/adult-calculator/bmi-categories.html) to withhold suggestions below a current or goal BMI of 18.5, and withholds deficit suggestions below a current BMI of 25. Conflicting goals, heights outside 100–250 cm, targets below resting energy or outside 1,500–6,000 kcal/day also keep entry manual. These limits are app safeguards, not individual nutrition recommendations.

## Android v0.7.82

The signed Android test APK updates v0.7.81 in place. You can export a backup from Settings first.

### Water by calories

Tap the water drop and total below the calorie count to log water for the selected diary date. The meter follows the water goal in both **Consumed** and **Projected**. The shortcut row has room for Notes, Check-in, Scan barcode, Intermittent fasting, Copy day and **•••** on a 320 dp screen.

Open **Settings → Dashboard** or **••• → Arrange shortcuts** to change the order or show hidden tools. Turn off **Water by calories** to put water back in the shortcut row. The layout, shortcut order and visibility are part of Android backups.

### Profile setup

Open **Profile → Set up profile** for Daily targets, optional Body measurements, Health Advisor and Review. **Skip this step** keeps existing measurements. Review your entries and tap **Save profile** to save all steps together. A starting weight creates a single check-in for today. If there is already a check-in, the form shows the latest weight. You can also use **Profile → Body measurements → Edit** at any time.

New profiles use pounds and feet/inches. Saved unit choices and existing weigh-ins take priority. Tap **kg** or **cm** to convert entered values. Use whole feet and fewer than 12 inches. Decimal inches are supported. The keyboard's **Next** key moves to the next visible number field, and **Done** finishes the last field. Saving is a separate action.

## Android v0.7.81

Install the signed Android test APK over v0.7.80 to keep your diary. You can export an Android backup from Settings first.

### Dashboard

Choose **Consumed** for logged foods or **Projected** to include the remaining plan. Tap **Macros** or **Nutrients** under the calorie ring to change both the totals for the day and the summaries of logged meals. The sliders open the three nutrient choices directly.

Open **••• → Arrange shortcuts** or **Settings → Dashboard**. Use the arrows to reorder the tools and the switches to hide individual shortcuts. Hidden tools and any that do not fit remain in **•••**. Choose whether to remember expanded meals and the nutrition view. Turn on **Health Advisor alerts** to see a summary when your existing checks flag a food or total. Tap it for details. The review follows Consumed or Projected. Android backups include these Dashboard preferences.

Use **••• → Copy yesterday’s meal** to select a meal from the day before the displayed date. You can also expand an empty meal and tap the copy button when that meal was logged the previous day. Review the portions and confirm. Copies append to logged foods and leave meal plans, inventory, medication, activity and notes alone.

Tap a logged food to edit it. Hold it to edit, duplicate, move to another meal, change its Favorites status or delete it. If a food has no reusable library entry, you can save the logged portion as a custom favorite. Moving or deleting a food linked to a logged plan ends undo for that plan.

### Weight

Open **Progress → Overview → Weight**. **+ Check-in** opens the last date of the displayed week. You can change the date there. Tap a check-in to inspect it, then tap another or drag between two points. You can also choose **From** and **To**. Change uses the earlier measurement as the starting value and keeps the two dates in chronological order. The goal ring always compares your latest weight with the starting weight and target saved in Profile.

### Notifications

Open **Settings → Notifications** to pause or resume all reminders. Choose Health schedule, fasting starts, fasting ends and pantry dates individually. Turning the master switch off cancels pending reminders and keeps your choices. Android notification access is required for delivery. These switches and pantry reminder times stay on the device.

## Android v0.7.80

Install the signed Android test APK over v0.7.79 to keep your diary. You can export an Android backup from Settings first.

### Review and undo a logged plan

The Dashboard shows **logged** and **planned** calories separately in each meal header. Tap a planned food to edit that portion directly, or use **Edit** to choose from the list. **Move** changes the entire planned meal. The arrows beside the date step one day at a time. When reusing a weekly plan, the arrows step one week and refresh the copy preview.

After **Log** or **Add plan to diary**, open that date on the Dashboard and tap **Undo** above the calorie summary. Confirm to return those foods to their original plan. This restores the reserved portions, even when logging used the last of a batch. It leaves any other diary entries and pantry ingredients alone. Cooking stays completed.

Undo covers the most recent planned meal or day logged on Android. It survives a restart and an Android backup and restore. Logging another plan replaces it. Editing or removing a linked diary entry or changing a linked leftover batch ends it. If you already sent a copy to Windows, review that copy separately.

### Pantry reminder settings

Open **Pantry → Use soon & reminders → Date reminders**. Choose a local time and include dates due today only, through tomorrow, or through the next three or seven days. Turn on **Daily reminder** and tap **Save reminders**. The default is 9 AM with a three-day lookahead. Reminders start off unless you already enabled them.

**Send test notification** checks delivery without switching daily reminders on or using today's reminder. Tap the notification to review best-before dates. Android can delay delivery. Time, reminder range and notification permissions stay on the device.

## Android v0.7.74–v0.7.79

The v0.7.79 Android test APK includes all six updates. Install it over the previous signed test build to keep your diary. You can export an Android backup from Settings first.

### v0.7.74 · Dashboard meal planning

**Recipes** and **Meal plan** stay just above the five navigation buttons while you scroll the Dashboard. Choose a date and switch between **Consumed** for logged food and **Projected** for logged food plus remaining plans. The sliders select macros, nutrients or nutrient settings.

Expand a planned meal to review its portions. **Edit** opens one item. **Move** changes the destination for the whole planned meal. **Skip** releases its reservations. **Log** adds that meal once and deducts the reserved portions. Other meals and foods already logged stay in place. The day planner still offers **Add plan to diary** for the remaining draft.

Android backups preserve remaining drafts, prepared batches and reservations. A shared draft carries the remaining foods and nutrition to Windows. Inventory stays on Android. Only logged food counts toward streaks and weekly averages.

### v0.7.75 · Pantry dates

Open **Pantry → Use soon & reminders** to see pantry stock and leftovers with a best-before date in the next seven days or earlier. Tap a batch to review it. Past dates are labelled separately. Nothing is automatically discarded.

Date reminders are off by default. Turn them on here and allow notifications to get one local reminder around 9 AM when a date falls today or in the next three days. Android may delay delivery. The preference applies to this device and stays out of diary backup and sync.

### v0.7.76 · Meal ideas

Open **Recipes → Meal ideas from your pantry** or choose **Meal ideas** in a day plan. Ready options come first, ordered by best-before date. Ideas include unreserved leftover portions and saved recipes with ingredients on hand or one shortage. **Ready now** hides shortages. **Fits calories** uses projected intake and requires a target and complete calorie values.

Suggestions use the later of today and the selected day to check dates. Each suggestion considers the available stock independently. Review the portion before adding it to a plan. Browsing ideas does not deduct ingredients.

### v0.7.77 · Health Advisor for plans

Open a day with planned food and tap **Health Advisor**. Daily totals combine logged and planned food. Carbs are checked within each meal. The review uses your saved settings and flags foods you marked as problems. Incomplete totals show how many foods supplied a value. Check the package when details are missing.

### v0.7.78 · Weekly comparisons

**Progress → Weekly report** compares the selected seven days with the preceding seven. Each nutrient uses only logged days with a value for every entry. A measured zero counts. The **Days** column shows previous and current coverage, and a dash replaces a change when either period has no usable average. **Save PDF** includes the comparison. Water and weight remain optional.

### v0.7.79 · Small screens and responsiveness

The shortcut row adapts to the available width. On narrower phones **•••** holds the actions that do not fit. Newly planned meals expand on return to the Dashboard. Collapsed meals wait to build their planned food rows until you open them.

## Android v0.7.73 planning with leftovers

Open **Settings → Meal planner**, choose a day and tap **Leftovers**. Select a batch, enter servings or grams if a cooked weight is available, and check the date and meal. Tap **Add to plan → Reserve**. You can also start from **Pantry → Leftovers** or **Foods → Recipes → Leftovers** and choose **Plan ahead** on a batch.

Reserved portions count toward projected nutrition. They stay in the batch and off the shopping list. The batch shows the total left, the amount available and the meals that have a reservation. Direct logging and removal can use only the unreserved amount.

For example, reserving half of 1.5 servings for lunch leaves 1 serving available. Before logging, the batch still contains all 1.5 servings. Tap **Add plan to diary** to log that day's foods and use the reserved half serving. The batch now contains 1 serving. No raw ingredients are deducted again.

In the day plan, **Edit** changes a reserved portion or releases it with **Release portion**. **Move** keeps its reservation on the new date or meal. To undo a cook, first release any reservations for that batch. Using a portion ends undo for that cook.

Android backups preserve reservations. Older backups keep their existing drafts and batches with no reservations. Copies and templates carry the food and nutrition as ordinary draft foods. A copied food can appear on a new shopping list. Windows transfers carry nutrition, while batch reservations stay on Android.

## Android v0.7.72 leftovers and prepared meals

In **Cook**, turn on **Save leftovers**. Leave **Servings to save** blank to keep everything you cooked, or enter a smaller amount such as 1.5. Choose where you stored the batch and optionally enter a best-before date. Review the ingredients and confirm. The app saves the portions and deducts only the checked stock. It does not log any food yet.

For food you have already prepared, go to **Settings → Pantry → Leftovers → + Add batch** and choose a saved recipe. All ingredients start unchecked so you can save the batch without using stock twice. The app records today as the cooking date. Each batch keeps the name, serving weight and nutrition from that recipe even if you later edit or delete it.

Open **Leftovers** from **Pantry** or **Foods → Recipes**. Batches with a best-before date appear first, earliest first. Search by name or storage location. Tap a batch to change its storage or date, or enter a portion in servings or, when cooked weight is known, grams. Confirm the diary date and meal, then tap **Log portion**. **Remove portion** accounts for food shared or discarded without adding an entry. **All left** selects the rest of the batch.

For example, save 2.5 servings of a recipe that weighs 200 g per serving. Logging 100 g for lunch leaves 2 servings. Finishing the batch removes it from the list. Logging uses the saved nutrition and leaves pantry ingredients, plans and shopping lists alone. Editing or deleting a diary entry later does not change the remaining amount.

**Undo cook** restores the ingredients and removes that cook's untouched leftovers. Using or removing a portion ends undo for that cook. Saving a separate batch without a stock deduction preserves the previous cook's undo. Android backups include the remaining batches and any available undo. Older backups start with an empty Leftovers list. Prepared batches stay on Android and logged portions follow the regular diary transfer.

## Android v0.7.71 cooking with pantry stock

Open **Settings → Pantry → Find recipes**, select a recipe and tap **Cook**. You can also tap **Cook** on a saved recipe's details or a recipe in **Meal planner → Day plan**. The preview uses the current saved recipe. For a portion in grams it uses the recipe's cooked weight to calculate servings. You can enter a different amount, including fractional servings, or choose **Full batch**.

Review the selected ingredients and the before and after amounts for each pantry batch. The app combines repeated ingredients, uses saved serving weights and converts compatible units such as g and kg or mL and L. Batches with the earliest eligible best-before dates come first, followed by undated stock. Past dates and incompatible units are excluded.

Fully stocked ingredients start selected. If an ingredient is short, you can opt in to use just the available amount. Items with uncertain amounts, units or dates stay out of the deduction. For example, when a recipe needs 70 g of oats and you have 52.5 g, you can choose to use the 52.5 g, leave it untouched or reduce the serving count.

Tap **Update pantry → Use stock** to confirm. Only the selected batches change. Empty batches remain visible as out of stock. Cooking keeps your diary, plans and shopping list intact. Planning, copying and logging meals never deduct pantry stock automatically.

Use **Undo cook** on the result screen or **Pantry → Last cook → Undo cook** to restore the previous amounts. This works for the most recent cook until you cook again or change an affected batch. Android backups include the stock and available undo. All of this works offline.

## Android v0.7.70 reusable meal plans

Open **Settings → Meal planner → Reuse plan** to copy a week, or open a date in the planner and tap **Copy day**. Choose **Drafts**, **Logged** or **Both**, then select the days and meals to include. A weekly copy keeps each meal on its original weekday. A one-day copy can go to any date.

**Save template** keeps a named, offline copy of the selected meals and portions. Open **Templates** to use it again, even after the original drafts have been logged. Deleting a template leaves your drafts and diary intact. Android backup and restore include templates. Older Android backups start with an empty template library.

**Review copy** lets you choose the destination and see each affected day's projected calories, protein, carbs and fat, including existing drafts and logged foods. Partial totals are marked. Exact matches in the same meal on that date count once each. For example, if you copy two identical servings and one is already there, only one will be added.

**Update shopping list** is optional and starts off. With it on, **Show shopping changes** previews added items, changed quantities and removals for the whole destination week. Manual items stay on the list. **Add to drafts** asks for confirmation before saving. It leaves logged foods and pantry stock unchanged. Use **Add plan to diary** on a day when you are ready to log those foods.

## Android v0.7.69 meal planner targets

Open **Settings → Meal planner** and select **Calories**, **Protein**, **Carbs** or **Fat**. The weekly view compares each day's logged foods and drafts with the daily targets from Profile. **Edit targets** or **Set targets** changes those same targets across the app.

The projected daily average uses only dates with food and complete values for the selected nutrient. A known zero counts. For example, when one food lacks a protein value but all foods have calories, that day counts toward the calorie average and is excluded from the protein average. Tap a date to review the projected totals and edit the draft.

In **Day plan → Find pantry recipes**, choose **1 serving** or **Full batch**. Turn on **Fits calories** to show portions within the calories left for that date. You can combine this with **Ready**, **1 short** or search. The filter requires a calorie target and complete calorie data for that date. Recipes with unknown calories stay available with the filter off.

Open a recipe and adjust **Servings to make** to preview how it would change calories, protein, carbs and fat. **Review draft** lets you select the meal and confirm the portion. Saving adds a draft. Only **Add plan to diary** logs it. Checking a recipe never consumes pantry stock.

Calculations work offline and use the existing Android backup data. No new targets or separate planning settings are required.

## Android v0.7.68 pantry recipes

Open **Settings → Pantry → Find recipes**, or choose **From pantry** in Recipes. Search your saved recipes by name or ingredient. Choose **1 serving** or **Full batch** to update the results. **Ready** means the pantry has enough of every ingredient for that quantity. **1 short** shows recipes missing a single ingredient or part of it.

Tap a recipe to compare the amount needed with stock on hand. You can enter a different serving count, including fractions. **Open recipe** carries that amount into recipe details and **Plan meals** opens the meal planner with that portion. Reviewing a recipe leaves your diary, plans and stock unchanged.

The comparison uses matching names, compatible units and saved serving weights. It combines repeated ingredients and adds stock from multiple locations. **Use soon** highlights ready recipes with an ingredient dated today or in the next seven days. Batches past their best-before date are excluded. **Check** flags uncertain amounts, dates or units for review.

**Add missing** previews the shortfall for the selected week after deducting matching quantities already in **To buy**. For example, if a recipe needs 100 g of oats, you have 40 g and 25 g is already on the list, you can add the remaining 35 g. Choose **Add to list** to confirm. Items marked Purchased or Have count as pantry stock once you stock them. The app skips uncertain items and keeps existing groceries intact.

This feature works offline. Matches are recalculated from recipes and pantry entries. Android backups already include both, along with any shopping items you add.

## Android v0.7.67 pantry

Open **Settings → Pantry** or tap **Pantry** on a shopping list. Your inventory stays on the device and carries across weeks. **+ Add item** records the quantity, unit and storage location (Cupboard, Fridge, Freezer or Other). Leave the unit blank to count individual items. You can keep separate batches of the same food with different dates or locations.

On **Purchased** or **Have**, tap **Stock** to review the shopping quantity and add a batch. Each row can be stocked once while its batch exists. **Use** subtracts what you used and **+ Stock** tops up a batch. **Edit** lets you correct or remove it. Logging food, checking off groceries and refreshing a meal plan leave stock unchanged.

**Low** shows empty batches and those at or below your optional low-stock level. **Dates** shows in-stock items with a best-before date in the next seven days, today or earlier. Search by name in any view.

Use **+ List** to enter a refill quantity for the week shown. The shopping list shows the total on hand for matching names and units, including conversions between grams and kilograms or millilitres and litres. For example, 500 mL of milk in the fridge shows as 0.5 L against milk on a list measured in litres. You decide how much to buy.

Android backup and restore include pantry items and their shopping links. Upgrading from v0.7.66 or restoring an older Android backup starts with an empty pantry and keeps the saved shopping lists.

## Android v0.7.66 shopping lists

Open **Settings → Meal planner**, choose a week, then tap **Shopping list**. The first visit saves a list from that week's draft foods and current recipes. For example, planning three servings of a four-serving recipe that uses 400 g of rice adds 300 g of rice. The app combines matching foods with compatible units or a saved serving weight. Rows marked **Review** have missing portions or recipes.

Choose **+ Add item** to add groceries, even in a week with no drafts. Leave the unit blank for individual items. Each list groups items into Produce, Meat, Dairy, Bakery, Pantry and Other. **Edit** lets you change the suggested category, set a shopping quantity or mark an item **Already have**. For example, you can buy a 1 kg bag of rice and keep 300 g in the plan. **Use planned amount** resets that choice.

Tap a row in **To buy** to move it to **Purchased**. Tap a row in **Purchased** or **Have** to return it to **To buy**. The progress bar counts purchases and excludes items already at home. **Share** opens Android’s share menu with a plain-text list. If you have completed items, you can choose to include their statuses or share only the remaining groceries.

Logging a day leaves the saved list intact. **Update from plan** uses the remaining drafts and current recipes. It keeps extra items and shopping edits. If a planned amount increases, a purchased item returns to **To buy** unless you set your own quantity. An edited quantity stays as a manual item if the food leaves the plan. Lists work offline and Android backup and restore include all these changes.

## CalorieContext v0.7.22 for Android

The development builds include a local food diary, manual entries, and an offline catalog of 7,793 USDA SR Legacy foods. Catalog amounts are recorded per 100 g and scaled to the logged portion. [USDA FoodData Central datasets](https://fdc.nal.usda.gov/download-datasets/)

Use **Diary**, **Food**, **Health**, or **Trends** in the bottom bar. The app remembers your last tab and selected diary date. Choose **Today** in Diary to follow the current date. Open **+** to add to **Breakfast**, **Lunch**, **Dinner**, or **Snacks** on that date. The menu also offers **Log water**, **Scan barcode**, and **Add check-in**.

The diary compares the selected day's calories and macros with your saved targets. Tap **Set target** in the calorie ring to open Profile when no calorie target is set. The Profile icon beside **⋮** opens it anytime. When some entries are missing a nutrient, the diary shows the known subtotal and how many entries contribute to it. Tap the date to open the calendar. Dots mark days with food logged. Use **+ Add** beside a meal to preselect that meal and date, including meals named in a Windows backup.

To reuse a day's foods, first open the destination date in **Diary**, then choose **⋮ → Copy day**. Pick the source date and tap **Copy foods**. It adds the source day's food entries to the destination and keeps their meals, portions, and recorded nutrition.

Tap the **Water** card in Diary or **Log water** in the **+** menu. Add 250 mL, 500 mL, or a custom amount. You can edit or remove each entry. Use **Set goal** or **Edit goal** to enter your own daily water goal. Save a blank goal to clear it. **Trends** shows water amounts for the dates with entries and their seven-day total.

Open **Diary → ⋮ → Intermittent fasting** to set your own start and end times. With **Start automatically** on, the timer repeats at those local times every day, including overnight windows. It appears in Today after you save. **Start** begins a fast now using the length of your schedule. **Stop** ends the current fast and keeps future scheduled starts.

The streak badge appears beside **Today** by default. Tap it to see your current and longest streaks. Use **Diary → ⋮ → Diary streak** to hide it or show it again. Each date with food logged earns one day, including imported dates. Yesterday's streak can still be extended today.

Open **⋮ → Themes** to choose among the ten CalorieContext brand colours. Dark Plum is the default. The selected palette updates the app, the centered splash logo, and the adaptive Android launcher icon. The app follows Android's Light and Dark settings. Some launchers may require adding the new app icon to the home screen again after a palette change.

Open **Trends** for the seven days ending on the selected date. Tap a day in the calorie chart to open it in the diary. A dashed line marks your current calorie target when set. Empty days leave a gap, a dot shows a recorded zero, and an outline marks a known subtotal when some calorie values are missing. The calorie and macro averages show how many logged days had complete totals for each nutrient.

Open **+ → Add check-in** or **Health → Check-ins**. Choose a date to record a weight in kg or lb and add activities with a name and duration in minutes. You can edit or remove individual records. In **Trends**, **Weight & activity** lists recorded weights in the most recent measurement's unit for that week and shows recorded activity minutes by date and for the week.

Open **⋮ → Meal planner** from the food diary. Pick a date and add individual foods or saved meals. Draft changes save automatically, and dots in the plan calendar mark dates with drafts. Projected totals combine draft foods with foods already in the diary and show coverage when a nutrient is missing. Tap **Add plan to diary** to move that draft into individually editable entries for the selected date.

Tap **Save** beside a logged meal to capture its foods, portions, and recorded nutrition under one name. Open **Saved meals** from Food or the diary's **⋮** menu, pick a saved meal, and choose where to add it on the selected date. Each food becomes a separate, editable diary entry.

Choose **Food → Recipes → New recipe** to build a batch from USDA foods, saved barcode labels, and Custom Foods. Enter the number of servings the batch makes and, if known, its cooked weight. Preview **Nutrition Facts** for the whole batch or one serving. A dash marks a nutrient amount that's missing from at least one ingredient. Open a saved recipe to log any serving amount or choose **Grams** if the recipe has a cooked weight. Each log records the amount and nutrition for that portion.

In **Add food**, **Recent** lists foods from your diary with the last recorded portion. Pick one to reuse its amount. The general **Add food** button also prefills the food's last meal. Choose **All** to search the on-device catalog, saved labels, and Custom Foods. The result shows its source. A portion recorded in grams can be resized. Manual foods and imported servings without grams open with their saved amounts. The calorie preview shows the portion and the projected total for the selected diary date. If some entries lack calories, it shows a known subtotal and the number of entries included.

In **Enter food manually**, record a serving size such as **1 slice** or **85 g** above calories. Enter the nutrition for that serving. Turn on **Save to Custom Foods** to keep a reusable copy when you log it. To create a food without a diary entry, choose **Food → Custom → Create custom food**. You can log a fraction or multiple of a custom serving. Editing or deleting a custom food preserves earlier diary entries. Use **Add to Favorites** in the details of a USDA food, custom food, or saved barcode label, then find it under **Food → Favorites**.

Tap the barcode icon beside the search field in **Food** to scan a package or enter its barcode number. **+ → Scan barcode** goes directly to the scanner when the camera is available. The app checks **My labels** and saved **Open Food Facts** matches first. For a new barcode, it can look up the exact code in Open Food Facts. Check the serving and Nutrition Facts against your package, then tap **Save for offline use**. **Enter package label** is available when you want to record your own label. Earlier diary entries keep the nutrition recorded when you logged them. [Open Food Facts data and license](https://world.openfoodfacts.org/data)

Choose a catalog food to see its Nutrition Facts. The mobile label uses the desktop section colors, puts amounts beside their nutrient names, and shades the % Daily Value column. Expand **Show vitamins and minerals** to see reported magnesium, zinc, and selenium. The amounts update with the portion and are recorded when you log the food. Earlier diary entries display their saved amounts. A dash means an amount is unavailable. [FDA Daily Values](https://www.fda.gov/food/nutrition-facts-label/daily-value-nutrition-and-supplement-facts-labels)

Open **Health → Profile → Set up profile** for guided setup. Daily targets start with any saved values, including targets imported from Windows. Choose your Health Advisor checks on the next screen, then review and save both sections together. **Set up later** leaves your saved settings intact. You can still use **Edit** on either Profile card to change one section.

**Health** shows the selected date's diary summary with nutrient coverage and seven days of food and check-in history. Open a history date in the diary or use the Health calendar to find a different week. Choose **Edit checks** to turn on sodium or saturated fat checks and optionally enter a daily target for each. In food details, **Why?** shows the logged amount, the selected portion, and the projected total for that diary date. When some entries have missing amounts, the check shows a known subtotal and how many entries include that nutrient.

Turn on **Meal carb checks** in Health Advisor to see how much total carbohydrate a food or saved meal adds to the selected meal or snack. You can enter a separate carb target per meal or snack. Use **Why?** to see the calculation and which logged entries contribute to the total.

Open **Health → Edit checks → Care plans** to select high cholesterol or triglycerides, gout, IBS, IBD, CKD, PKU, or dysphagia. For kidney care, enter any daily potassium, phosphorus, and protein limits from your care team. For swallowing care, record clinician-prescribed IDDSI levels and preparation instructions. In food and saved-meal details, **Why?** shows the available information behind each check. Daily kidney limit comparisons use complete totals. [NIDDK kidney nutrition](https://www.niddk.nih.gov/health-information/kidney-disease/chronic-kidney-disease-ckd/healthy-eating-adults-chronic-kidney-disease) · [IDDSI framework](https://www.iddsi.org/standards/framework)

Under **Allergies**, select the allergens to check. **Food safety** includes gluten label checks, caffeine and sleep, alcoholic beverages, processed meat, FDA notices for Red 3 and BVO, and partially hydrogenated oils. The ingredient watch list covers Red 40, high-fructose corn syrup when added sugars are reported, and aspartame. Checks use available English ingredient text and USDA category evidence. Review the current package and how the food was prepared. In **My labels**, you can copy the ingredients and allergen statements from your package. [FDA food allergy labeling](https://www.fda.gov/food/nutrition-food-labeling-and-critical-foods/food-allergies) · [FDA Red 3 notice](https://www.fda.gov/industry/color-additives/fdc-red-no-3) · [FDA BVO notice](https://www.fda.gov/food/food-additives-petitions/brominated-vegetable-oil-bvo)

On Windows, use **File → Backup and restore → Create backup**. Copy the ZIP to the Android device and open **⋮ → Import Windows backup** from the food diary. Review the date range and counts, then choose whether to include calorie, protein, carb, and fat targets. The import adds food diary entries and skips entries already imported from Windows.

To make an Android backup, open **⋮ → Export Android backup** from the food diary. Tap **Save backup ZIP** and choose a folder in Android's file picker. The ZIP includes the diary, targets, Health Advisor settings, saved meals, recipes, drafts, barcode labels, Custom Foods, Favorites, weight, activity, water, streak settings, and the fasting schedule and timer.

To use that ZIP on a new phone or after a reinstall, open **⋮ → Restore Android backup**. Earlier Android ZIPs are supported. Choose the ZIP and review its saved date, diary date range, and record counts. Confirm to replace the diary and saved settings with the backup. If this device already has data, choose a folder for the recovery ZIP before the restore starts. You can open that recovery ZIP through the same restore screen.

Use a .NET 10 SDK with the `maui-android` workload, Android SDK platform 36, and JDK 21. Open [CalorieContext.Mobile.csproj](src/CalorieContext.Mobile/CalorieContext.Mobile.csproj) in Visual Studio, or build it from the repository root.

```powershell
$project = 'src/CalorieContext.Mobile/CalorieContext.Mobile.csproj'
dotnet build $project -c Debug
dotnet publish $project -c Release
dotnet publish $project -c Release -p:AndroidPackageFormats=apk
```

The Debug APK is under `src/CalorieContext.Mobile/bin/Debug/net10.0-android`. The Release commands produce an Android App Bundle and a Release APK under `src/CalorieContext.Mobile/bin/Release/net10.0-android/publish`. Use the `-Signed.apk` for local testing on a 64-bit device or emulator running Android 7.0 or later. The default signature is a development key. Google Play distribution requires the app's upload key. [Android publishing and signing](https://learn.microsoft.com/en-us/dotnet/maui/android/deployment/publish-cli?view=net-maui-10.0)

# CalorieContext v0.6.30 — SQLite security update

The Windows app and database tests use Microsoft.Data.Sqlite 10.0.15, which brings in the updated SQLite runtime for [CVE-2025-6965](https://github.com/advisories/GHSA-2m69-gcr7-jv3q).

# CalorieContext v0.6.29 — Auto-hide ribbon recovery

In Auto-hide mode, the upper-right arrow reveals the ribbon. Switch tabs or use the options arrow to select **Always show ribbon** and pin it open. **Ctrl+F1** also restores the full ribbon.

# CalorieContext v0.6.28 — Clearer title-bar icon

The Flat Plum mark has dedicated small sizes with stronger heart and leaf shapes for the Windows title bar. To rebuild the Windows icon, run `./tools/build_windows_icon.ps1` in PowerShell 7 on Windows.

# CalorieContext v0.6.27 — Ribbon arrow placement

The ribbon options arrow sits in the lower-right corner of the expanded ribbon.

# CalorieContext v0.6.26 — Desktop finishing touches

The main window opens at up to 1920 × 1080 on first launch and remembers its size when you close it. Use the down arrow at the right edge of the ribbon to change its layout or display mode. **Help → About CalorieContext** shows the version and © 2026 Lolliesoft Studios.

# CalorieContext v0.6.25 — Portable diary and health backups

Open **File → Backup and restore** or **App → Backup and restore**. **Create backup** saves one ZIP with diary history, custom items, targets, saved meals, meal plans, health profile, health records, attached documents, and appointments. Use it after reinstalling or to move your records to another Windows PC.

**Restore backup** verifies the ZIP and replaces the destination’s personal records after confirmation. CalorieContext saves the previous records under `%LOCALAPPDATA%\NutritionDiaryRebuilt\Diary backups` before restarting. On a new PC, refresh the food database and sign in to any linked calendar account again.

# CalorieContext v0.6.24 — Ribbon layouts

Use **Ribbon ▾** to switch between the Classic and Simplified layouts and choose **Always show ribbon**, **Show tabs only**, or **Auto-hide ribbon**. The app remembers these settings. In Auto-hide mode, **Show ribbon** opens it temporarily. Press **Ctrl+F1** to expand the ribbon or return to tabs only.

**Home** holds the libraries, **Diary** holds logging and reports, **Health** holds guidance and scheduling, and **App** holds updates, Help, About, and Appearance. When the window is narrow, open the ellipsis on the command row for additional groups.

# CalorieContext v0.6.23 — Desktop polish

Larger target rings fit longer percentages. Use **Help** or **F1** for the offline guide with Contents, Index, and Search. **Help → About** and the ribbon's **About** button show the installed version and the Flat Plum heartbeat. The Soft Blush splash appears while the app opens.

Use **Update app** on the ribbon for Windows application releases. The updater checks the public release feed, verifies the package against its published SHA-256 digest, and stages each installation in a separate per-user version folder. The existing diary and food catalog open from the usual location after restart. [CalorieContext releases](https://github.com/Lolliesoft/Nutrition/releases) · [GitHub release asset fields](https://docs.github.com/en/rest/releases/assets#get-a-release-asset)

### Package a Windows update

Set the version in `CalorieContext.Wpf.csproj`. Publish the Windows x64 build, then package that folder with PowerShell 7. The framework-dependent build uses the .NET 10 Desktop Runtime on Windows x64.

```powershell
dotnet publish src/NutritionDiary.Wpf/CalorieContext.Wpf.csproj -c Release -r win-x64 --self-contained false -o publish/CalorieContext-v0.6.30-Windows-x64
./tools/package_windows_release.ps1 -PublishedDirectory publish/CalorieContext-v0.6.30-Windows-x64
```

Attach `CalorieContext_v0.6.30_Windows-x64.zip` to a stable GitHub release with tag `v0.6.30`. For each later release, use its version in both places. The ZIP contains the complete publish folder with the executable at its root.

# CalorieContext v0.6.22 — Calendar connection recovery

**Calendar sync** shows whether browser sign-in is complete and can resume calendar creation when a provider blocks the first attempt. [Calendar connection help](docs/V0622_CHANGELOG.md)

# CalorieContext v0.6.21 — Google Calendar and Outlook sync

Open **Tools → Health schedule → Calendar sync…** to connect a dedicated calendar, share selected one-time appointments, and sync edits in both directions. [Setup and release notes](docs/V0621_CHANGELOG.md)

# CalorieContext v0.6.20 — Health event controls, PDF previews, and lab graphs

Choose event dates and times from the health schedule, double-click a PDF under **Health records → Documents**, or select **View graph…** in a lab report preview. [v0.6.20 release notes](docs/V0620_CHANGELOG.md)

# CalorieContext v0.6.19 — Document drop and health schedule

Drop files from File Explorer into **Health records → Documents** to add copies to your local diary. Open **Tools → Health schedule…** for appointments, recurring events, reminders, and calendar files. [v0.6.19 release notes](docs/V0619_CHANGELOG.md)

# CalorieContext v0.6.18 — Lab trends and health records

Open **Health Dashboard → Health records…** to chart lab results, record medication changes, attach medical documents, and preview or print a lab report. [v0.6.18 release notes](docs/V0618_CHANGELOG.md)

# CalorieContext v0.6.17 — Food comparison

Select a food in **Foods** and choose **Compare foods…** from the preview or right-click menu. Browse its category or search for another food to compare portions and nutrient amounts side by side. [v0.6.17 release notes](docs/V0617_CHANGELOG.md)

## Previous documentation

# CalorieContext v0.6.16 — Australian food data

Open **Tools > Update database**, select **Australia AFCD**, and choose **Install selected sources** to download the official Release 3 workbook. Select **Australia AFCD** in Foods to find the imported foods. Nutrition Facts includes added sugars, potassium, phosphorus, and a link to the source record. [v0.6.16 release notes](docs/V0616_CHANGELOG.md)

## Previous documentation

# CalorieContext v0.6.15 — Meal planner shortcuts

Drag foods or saved meals onto **Draft foods** to open their portion dialog. Dropping on a draft row preselects that row's meal. Right-click a draft food and choose **Remove selected**. [v0.6.15 release notes](docs/V0615_CHANGELOG.md)

## Previous documentation

# CalorieContext v0.6.14 — Meal planner

Open **Meal planner** from the ribbon or **Tools**. Choose a date, add foods or Saved Meals, and review the projected totals against your targets. CalorieContext saves drafts by date. Choose **Add plan to diary** to move the draft into that date’s diary. [v0.6.14 release notes](docs/V0614_CHANGELOG.md)

## Previous documentation

# CalorieContext v0.6.13 — Cyberpunk themes

The **Appearance** gallery now includes **Cyber Yellow** and **Neon Synth**, bringing the total to fourteen themes. Choose **Dark** for a black and crimson Cyber Yellow palette or a deep violet Neon Synth palette. [v0.6.13 release notes](docs/V0613_CHANGELOG.md)

## Previous documentation

# CalorieContext v0.6.12 — Appearance gallery

Open **Appearance** on the ribbon or under **View** to preview twelve color themes. Choose **Light**, **Dark**, or **Windows** mode, then select a swatch and choose **Save**. [v0.6.12 release notes](docs/V0612_CHANGELOG.md)

## Previous documentation

# CalorieContext v0.6.11 — Compact daily targets and accessibility

The diary shows six daily target donuts below **Food Calories**. Each target shows its percentage and the amount left or over. Press **Ctrl+F** to focus library search, **Enter** to search, and **Down Arrow** to move into the results. [v0.6.11 release notes](docs/V0611_CHANGELOG.md)

## Previous documentation

# CalorieContext v0.6.10 — Branded-food recall checks

Open a branded food in **Add Food** or **View food details…**, expand **Recall check**, and choose **Refresh notices**. CalorieContext checks barcodes against recent Canadian Food Inspection Agency and U.S. FDA public notices. Select the package’s market and enter its lot number to compare it with explicitly listed lots. Each match links to the notice so you can verify the size, dates and distribution. [v0.6.10 release notes](docs/V0610_CHANGELOG.md)

## Previous documentation

# CalorieContext v0.6.9 — Health Dashboard on the ribbon and fibre subtotals

Open **Health Dashboard** from the ribbon for trends, check-ins, and lab results. The diary and print view now show the fibre reported by the foods in a meal or day, with an asterisk when the subtotal is partial. [v0.6.9 release notes](docs/V069_CHANGELOG.md)

## Previous documentation

# CalorieContext v0.6.8 — Canadian minerals, UK foods, and health history

Use **Tools → Update database** to refresh Canadian Nutrient File values or install **UK CoFID 2021**. The **Health Dashboard** shows new condition trends and opens **Food and check-in history** with a dated lab results log. [v0.6.8 release notes](docs/V068_CHANGELOG.md)

## Previous documentation

# CalorieContext v0.6.7 — Reported nutrients and sources

USDA imports and **Food label** now provide potassium, phosphorus, and added sugars when reported. Open **Nutrition Facts → Nutrient sources** to see where each amount came from. **Health Advisor → Care plans** accepts optional prescribed potassium and phosphorus limits. [v0.6.7 release notes](docs/V067_CHANGELOG.md)

## Previous documentation

# CalorieContext v0.6.6 — Condition and allergy guidance

Open **Health Advisor** to set carbohydrate targets per meal or snack, choose more conditions under **Care plans**, or select allergens under **Allergies**. **Health checks** shows portion comparisons and label evidence. Open a menu with **Alt+F**, **Alt+E**, **Alt+V**, **Alt+T**, or **Alt+H**, and press **F1** for help. [v0.6.6 release notes](docs/V066_CHANGELOG.md)

## Previous documentation

# CalorieContext v0.6.5 — Dietary checks and symptom check-ins

Open **Health Advisor → Food safety** for celiac label checks, caffeine and sleep guidance, and partially hydrogenated oil alerts. **Check-ins** also saves optional daytime fatigue and joint symptom ratings for each diary date. [v0.6.5 release notes](docs/V065_CHANGELOG.md)

## Previous documentation

# CalorieContext v0.6.4 — Added-sugar ingredient alerts

**Add Food** and drag-to-diary automatically flag high-fructose corn syrup when the ingredient list confirms it and added-sugar grams are unavailable. **Why?** shows the ingredient match and the FDA serving benchmark. When grams are available, the high added-sugar warning uses the selected portion. [v0.6.4 release notes](docs/V064_CHANGELOG.md)

## Previous documentation

# CalorieContext v0.6.3 — Food safety alerts

Open **Health Advisor → Food safety** to choose alcoholic beverage and processed-meat alerts, U.S. FDA additive notices, and an ingredient watch list. **Add Food** shows a short alert in the collapsed **Health checks** section. Expand it and choose **Why?** to see the exact ingredient match or catalog category, evidence source, and product market and publication date where available. [v0.6.3 release notes](docs/V063_CHANGELOG.md)

## Previous documentation

# CalorieContext v0.6.2 — Personalized Health Dashboard

Open **Tools → Health Dashboard** to review the conditions you selected in Health Advisor. Choose a metric and a 7-, 14-, 30-, or 90-day period ending on the selected diary date. The chart and daily table show logged values, coverage, and comparisons with any applicable personal target.

**Tools → Update database** imports available ingredient lists from USDA Branded Foods with new USDA installs and refreshes. If USDA is already installed and you have the matching release ZIP, choose **Import USDA ingredients and product details from ZIP…**. Expand **Ingredients** in **View food details…** to see the list for the selected product. Package text entered through **Food label…** takes precedence. [v0.6.2 release notes](docs/V062_CHANGELOG.md)

## Previous documentation

# CalorieContext v0.6.1 — Serving warnings, oxalates, and Problem Foods

**Add Food** flags sodium, saturated fat, and added sugar when a portion reaches 20% of the FDA Daily Value. Expand **Health checks** to see the individual conditions and how the portion fits your personal targets for the selected diary date. Right-click a food and choose **Food label…** to record added sugars or ingredients from the package.

**Health Advisor** adds high blood pressure, acid reflux (GERD), and lactose intolerance. It shows sourced oxalate estimates for matched foods and how many entries contribute to the diary subtotal. **Diary layout** offers optional **Added sugars** and **Est. oxalate** columns.

Open **Problem Foods** in the ribbon or **View** menu to search or remove foods you’ve marked. Use a food’s menu or the tolerance row in **Add Food** to mark it. [v0.6.1 release notes](docs/V061_CHANGELOG.md)

## Previous documentation

# CalorieContext v0.6.0 — Advanced Health Advisor

Open **Health Advisor** from the ribbon or **Tools**. Choose the conditions you want guidance for and enter any personal daily targets. The optional profile covers fatty liver, kidney stones, cardiovascular health and cholesterol, diabetes, and digestive tolerance.

Review the selected date under **Diary summary**. In **Add Food**, **Health checks** shows a live status for each enabled condition as you change the serving or quantity. Choose **Why?** for the calculation and sources, or **Mark as a trigger** to save a personal digestive trigger for that food.

The advisor highlights potential trade-offs between enabled conditions and links to the sources behind its guidance. [v0.6.0 release notes](docs/V060_CHANGELOG.md)

## Previous documentation

# CalorieContext v0.5.20 — Compact diary and application menu

The food diary uses tighter rows and indents foods and servings below tinted meal headings. Foods added from Saved Meals use the same indentation.

Use the **File**, **Edit**, **View**, **Tools**, and **Help** menus above the ribbon to open common commands. Press **Alt+F** for File or **Ctrl+P** for Print diary.

See [the v0.5.20 change log](docs/V0520_CHANGELOG.md) for the Windows smoke test.

## Previous documentation

# CalorieContext v0.5.19 — Matching Nutrition Facts widths

The Nutrition Facts label in **View food details…** matches the 409-pixel label in **Edit diary entry** at 100% Windows display scaling.

## Previous documentation

# CalorieContext v0.5.18 — Nutrition Facts typography

The Nutrition Facts label uses italics for the word *Trans*.

## Previous documentation

# CalorieContext v0.5.17 — Nutrition Facts type and footnotes

The Nutrition Facts label is up to 409 pixels wide at 100% Windows display scaling, with larger type. **% Daily Value\*** points to the FDA sample's explanation in the gray footer alongside the note about unavailable amounts.

See [the v0.5.17 change log](docs/V0517_CHANGELOG.md) for the Windows smoke test.

## Previous documentation

# CalorieContext v0.5.16 — Nutrition Facts sizing

**View food details…** opens a narrower dialog. The **% Daily Value** heading and nutrient column share a right edge, with a slimmer column alongside the nutrient rows.

See [the v0.5.16 change log](docs/V0516_CHANGELOG.md) for the Windows smoke test.

## Previous documentation

# CalorieContext v0.5.15 — Nutrition Facts

Right-click a food in the diary and choose **Edit diary entry** to see its Nutrition Facts. The label updates with the serving and quantity you enter. The previously logged Calories appear above the label.

Right-click a food in the library and choose **View food details…** to see the label for one selected serving. The dialog for adding food to the diary also previews Nutrition Facts for the entered quantity.

The **% Daily Value** column is blank for current foods. A dash marks a nutrient amount that is unavailable. A recorded zero appears with its unit.

See [the v0.5.15 change log](docs/V0515_CHANGELOG.md) for the Windows smoke test.

## Previous documentation

# CalorieContext v0.5.14 — Saved meal quick actions

Right-click a meal in **Saved Meals** to select it and open the menu. Choose any meal or snack to add one saved portion to the selected diary date. Each food is added as its own editable entry.

Use **Add to diary…** to choose a different number of portions. With a saved meal selected, the Menu key or **Shift+F10** opens the same quick actions.

See [the v0.5.14 change log](docs/V0514_CHANGELOG.md) for the Windows smoke test.

## Previous documentation

# CalorieContext v0.5.13 — Saved meals

Open **Saved Meals** on the ribbon and choose **Save from diary** to name a meal or snack on the selected day. You can also right-click its diary heading. Each saved meal keeps the foods, serving sizes, quantities, and recorded nutrition together.

To reuse it, select the date you want, choose a saved meal, and click **Add to diary** or drag it onto a diary meal. Choose the destination meal and the number of portions. Each food is added as its own editable diary entry.

The **Print diary** ribbon label has room for its full text. Press **Ctrl+P** or click the button to open print preview.

## Build and run

Open `CalorieContext.sln` in Visual Studio with the .NET 10 desktop workload, or run `dotnet build CalorieContext.sln`. The packaged Windows build uses the .NET 10 Desktop Runtime (x64).

CalorieContext can use an existing catalog in `%LOCALAPPDATA%\NutritionDiaryRebuilt\catalog.sqlite`. For a fresh profile or catalog-based tests, place your own compatible `catalog.sqlite` in `src/NutritionDiary.Wpf/Data/` before building. The private recovery ZIP contains the catalog supplied with that copy.

See [the v0.5.13 change log](docs/V0513_CHANGELOG.md) for saved meal details and the Windows smoke test.

## Previous documentation

# CalorieContext v0.5.12 — Diary layout and printing

Choose **Diary layout** or right-click a column header to change the nutrients in the food diary. Fibre is shown by default. Drag nutrient headers to reorder them and drag their edges to resize them. The food and serving column stays visible as you scroll. Meal subtotals and the daily total follow your column order.

Show snacks in one group, between meals, or in time-of-day groups after the main meals. The app remembers your column and snack layout.

Choose **Print diary** or press **Ctrl+P** to preview a day or date range. Select the nutrients, paper size, orientation, and optional exercise and water details, then print or save a PDF.

## Build and run

Open `CalorieContext.sln` in Visual Studio with the .NET 10 desktop workload, or run `dotnet build CalorieContext.sln`. The packaged Windows build uses the .NET 10 Desktop Runtime (x64).

CalorieContext can use an existing catalog in `%LOCALAPPDATA%\NutritionDiaryRebuilt\catalog.sqlite`. For a fresh profile or catalog-based tests, place your own compatible `catalog.sqlite` in `src/NutritionDiary.Wpf/Data/` before building. The private recovery ZIP contains the catalog supplied with that copy.

See [the v0.5.12 change log](docs/V0512_CHANGELOG.md) for the diary controls, print options, and Windows smoke test.

## Previous documentation

# CalorieContext v0.5.11 — Charts and reports

Open **Charts & reports** on the ribbon to review nutrition, meals, exercise, steps, weight, and water. The report opens to the seven days ending on the selected diary date. Choose another period, enter custom dates, or compare with the preceding period. Point at a chart or use the arrow keys for daily values.

Choose **PDF** or **PNG** for a shareable report, **CSV** for its data, or **Print** for a paper copy. The reports use the data recorded in your diary. A missing value appears as a gap or dash, and a recorded zero appears as zero.

## Build and run

Open `CalorieContext.sln` in Visual Studio with the .NET 10 desktop workload, or run `dotnet build CalorieContext.sln`. The packaged Windows build uses the .NET 10 Desktop Runtime (x64).

CalorieContext can use an existing catalog in `%LOCALAPPDATA%\NutritionDiaryRebuilt\catalog.sqlite`. For a fresh profile or catalog-based tests, place your own compatible `catalog.sqlite` in `src/NutritionDiary.Wpf/Data/` before building. The private recovery ZIP contains the catalog supplied with that copy.

See [the v0.5.11 change log](docs/V0511_CHANGELOG.md) for report details and the Windows smoke test.

## Previous documentation

# CalorieContext v0.5.10 — Food categories and quick actions

Double-click or right-click a food in the library to add it to any meal, manage its favorite status, or view its nutrition. Use the Menu key or **Shift+F10** to open the same menu from the keyboard. Meal actions use the serving and quantity in the food panel. When Health Advisor is enabled, review the portion before saving.

Choose **Copy to My Foods** to save an editable custom food with the nutrition for one selected serving. Find it on the **Custom Foods** ribbon tab. Its menu also offers **Edit custom food**.

The **Foods** library lists the main categories alphabetically. Imported folders show the category name first, followed by the source. Updated rules route categories such as non-alcoholic beer, fruit snacks, and fish sauce into more specific groups. **Other & unclassified foods** contains folders without a recognized category.

## Build and run

Open `CalorieContext.sln` in Visual Studio with the .NET 10 desktop workload, or run `dotnet build CalorieContext.sln`. The packaged Windows build uses the .NET 10 Desktop Runtime.

CalorieContext can use an existing catalog in `%LOCALAPPDATA%\NutritionDiaryRebuilt\catalog.sqlite`. For a fresh profile or catalog-based tests, place your own compatible `catalog.sqlite` in `src/NutritionDiary.Wpf/Data/` before building. The private recovery ZIP contains the catalog supplied with that copy.

See [the v0.5.10 change log](docs/V0510_CHANGELOG.md) for the Windows smoke test.

## Previous documentation

# CalorieContext v0.5.9 — Dark mode and color themes

Select **Appearance** at the right end of the ribbon. Choose **Light**, **Dark**, or **Windows**, then select the **CalorieContext**, **Ocean**, or **Plum** color theme. Changes preview as you choose. **Save** remembers your selection and **Cancel** restores the previous appearance.

Light mode with the CalorieContext color theme is the default. Windows mode follows the system’s app color setting. Windows contrast themes take priority when enabled. Windows also draws standard file pickers and confirmation prompts using its own appearance.

CalorieContext stores these preferences in `%LOCALAPPDATA%\NutritionDiaryRebuilt\appearance.json`. The application continues to use the existing diary and food catalog in that folder.

See [the v0.5.9 change log](docs/V059_CHANGELOG.md) for smoke tests.

## Previous documentation

# CalorieContext v0.5.8 — Exercise and energy management

Open `CalorieContext.sln` using Visual Studio with .NET 10 desktop development. Close the old app and back up `%LOCALAPPDATA%\NutritionDiaryRebuilt\diary.sqlite` (and the catalog if practical) before upgrading. The four new exercise columns are additive and existing exercise values are preserved. No food download, catalog modification, reindex or Python runtime is needed.

## Energy accounting
- Food Calories always mean actual logged food intake; exercise never reduces food or other nutrient totals.
- Net logged Calories = food Calories minus all logged exercise Calories. This is NOT total energy balance or a measured calorie deficit. If food Calories are unknown, net is unknown.
- Targets > Exercise budget adjustment % defaults to 0 (fixed). Set 50 for partial credit, 100 for full active-energy credit, or any percentage between 0 and 100. Base target + eligible active Calories × percentage = effective food budget. No target is assigned automatically. Avoid double-counting activity already included in the target.
- Existing exercise entries are preserved with an unspecified energy basis. They are included in logged exercise and net logged Calories, but receive no budget credit until edited and explicitly classified as active. The same applies to new total/unknown-basis values.

## Exercise editor
Drag an activity into the diary, click Add in the library, or use the Exercise & water tab. Choose the source/basis: manual active, device-reported active, total/unknown, adult MET estimate (where mapped), or confirmed custom active rate (where available). Enter positive duration and a nonnegative energy value. Double-click either exercise list to edit. Manual modes let you override estimates; device values are reported by the user, not independently verified. Avoid logging the same activity twice.

For mapped activities, the latest check-in weight on or before the selected diary date is offered in pounds, and can be confirmed or changed. No weight is assumed. MET estimates use `(MET - 1) × 3.5 × weight_kg / 200 × minutes`, subtracting approximate resting energy. The app stores the estimate basis, weight, MET or custom rate alongside each log. The 2024 Adult Compendium values are population estimates, not individually measured or exercise prescriptions. The mappings cover 15 exact recovered activity names for walking, cycling, Pilates and Hatha yoga; unmatched activities remain manual, and unverified legacy rates are not used. Treadmill mappings assume zero incline; outdoor walking assumes level firm surfaces. The source code and editor show the reference codes and assumptions. See https://pacompendium.com/adult-compendium/, https://pacompendium.com/walking/, https://pacompendium.com/bicycling/, https://pacompendium.com/conditioning-exercise/ and https://pacompendium.com/ for MET units.

Exercise & water > 7-day report shows daily and aggregate duration, logged Calories and active Calories for the seven days ending on the selected diary date.

## Windows smoke test
1. Log 1,600 food Calories; set 2,000 as a base target. Add an exercise with 300 manual active Calories. Food = 1,600, exercise = 300, net logged = 1,300; remaining fixed budget = 400.
2. Set adjustment to 50%, then 100%; effective budget = 2,150 and 2,300 respectively; food Calories remain 1,600. Set it back to 0; restart and check persistence.
3. Edit an old exercise: its duration and Calories must be intact and its basis must be total/unknown. It does not receive budget credit. Choose active only if the reported figure really excludes resting energy.
4. Select outdoor walking at 3 mph, enter weight (e.g. 154.3235835 lb ≈ 70 kg), 30 minutes and MET estimate; expected ~102.9 active Calories. Double duration; estimate doubles. Save, reopen, edit, cancel and check totals. Try an unmapped activity and custom rate. Check device override, invalid inputs and zero exercise Calories.
5. Open the 7-day report and verify logged and active values. Test previous food editor, favorites, search and Database Manager.

## Validation and limitations
Executed SQLite migration, repeated migration, insert/edit and old-row/favorite preservation tests; earlier diary portion and favorites SQL regression tests; XML and event-handler checks; unchanged bundled catalog checksum and integrity (62,263 foods). The C# calculation regression suite is included (`dotnet run --project tests/EnergyBalance.Tests`) but not executed because the .NET SDK is not installed here. WPF build/runtime, actual installed catalog and visual sizing remain untested. Watch connectivity and further activity mappings are not included.

## Previous documentation

# CalorieContext v0.5.7 — Edit logged food portions

Open `CalorieContext.sln` in Visual Studio with .NET 10 desktop development. Close earlier versions and back up `%LOCALAPPDATA%\NutritionDiaryRebuilt\diary.sqlite` and `catalog.sqlite` before upgrading. No database re-download or search-index rebuild is required for this release.

## What's new
- Double-click a food in the left diary, right-click > Edit diary entry, or select it and click Edit on the ribbon / Edit selected. The new dialog opens with its current serving and exact quantity, a meal dropdown, and a live preview of all ten stored nutrient fields. Apply saves the existing row in place and refreshes meal and daily targets; Cancel makes no change.
- Fractional servings work (0.5 = half). As in the demonstration video, 260 Calories per container becomes 130 Calories for half; 36 g carbohydrate becomes 18 g, 7 g fat becomes 3.5 g, and 13.5 g protein becomes 6.75 g. Unknown nutrients remain unknown.
- Serving dropdown offers catalog serving options when the original food, serving amount and saved nutrient snapshot can be verified. Quantity and alternate serving calculations scale the logged snapshot, not a newer formulation. If the original match or serving is ambiguous, absent or changed, the dialog retains the original serving and allows quantity changes only. Custom foods with one serving definition also support fractional quantity editing. No arbitrary gram-to-millilitre conversions.
- If health guidance is enabled, the existing Health Advisor is available in a collapsible updated-portion panel. No changes to clinical rules. No schema changes, no catalog writes, no Python runtime.

## Windows smoke tests
1. Log a food, double-click its diary row, change quantity from 1 to 0.5, and confirm the preview halves. Apply and verify the meal subtotal, diary nutrients and daily targets update. Reopen to confirm saved values.
2. Choose another available serving, such as grams rather than a container, and verify the calculation. Reopen the entry and change back. Move a food to a different meal with the dropdown.
3. Try right-click > Edit diary entry and the ribbon Edit button. Test Cancel, Escape, zero, negative and invalid quantities. Confirm a cancelled edit leaves the entry unchanged.
4. Edit a custom food and an older diary entry. If the catalog match cannot be verified, the original serving remains selected and only quantity changes are allowed. Verify favorites, copying days, and search continue to work.

## Validation
Independent SQLite tests executed the exact new UPDATE statement and checked the half-portion example, unknown nutrient values, totals, serving/meal changes, unchanged food identity and favorites, and other diary records. Previous favorites SQL tests, project/XAML XML parsing, and the seed catalog integrity/checksum checks passed. The search engine, catalog updater, product grouping, and browser source files are byte-identical to v0.5.6. The new native calculation regression fixture can be run with `dotnet run --project tests/DiaryServingEdit.Tests`. The .NET SDK is not installed here, so the native fixture, WPF compilation and visual runtime testing remain outstanding. The user's live diary and imported catalog were not accessed.

## Previous documentation

# CalorieContext v0.5.6 — Favorites and calendar navigation

Open `CalorieContext.sln` in Visual Studio with the .NET 10 desktop workload. Back up `%LOCALAPPDATA%\NutritionDiaryRebuilt\diary.sqlite` and `catalog.sqlite` before upgrading. No re-download of USDA or Health Canada is needed; the existing catalog and FTS index format are unchanged.

## New in v0.5.6
- Food and exercise details show **☆ Add to favorites** or **★ Remove from favorites** according to the selected item's state. Gold stars appear beside saved items in loaded categories, search results and duplicate-group children.
- The **Favorites** ribbon shortcut opens the food library with Favorites only enabled and clears the search/source filters. Clear the Favorites only checkbox to return to browsing. Favorites remain keyed by the exact food ID and kind; adding/removing one does not affect diary entries. The empty-query favorites list uses the saved IDs to retrieve catalog records.
- Right-click an individual food in the diary or the library to add/remove its favorite status. The diary menu also supports Edit diary entry and Remove from diary. Right-click targets the clicked row, not a previously selected row. Removing a favorite does not remove a logged food.
- Diary entries now retain food_id and food_kind. Two nullable columns are added to existing diary databases; prior diary snapshots, values and favorites are not replaced. Copying a day preserves these IDs. For pre-v0.5.6 entries, the program attempts to match the original name, serving and all stored nutrient values; it only links a unique match. If no unique match can be established, the menu offers Find food in library instead. It never silently selects a different product or formulation.
- Copy from date / Copy day opens a native calendar DatePicker with the previous diary day selected by default. Choose another date or type a valid date. Copy appends food entries to the selected destination day, rejects copying from the same day, and does not copy exercise or water logs.
- Barcode search, product grouping, FTS5, Database Manager and Health Advisor remain in place. Open Food Facts is still deferred. Broader categorization changes are not part of this release.

## Windows smoke test
1. Select a food in the library and add it to favorites. Verify the label changes and a gold star appears. Remove it and verify both revert.
2. Use Favorites on the ribbon, select a saved food, and drag it into a meal. Right-click the logged row and remove from favorites. Confirm the diary entry remains and the Favorites list refreshes. Right-click it again and add it back.
3. Right-click a different row than the previously selected one. Verify the clicked food is the target. Try an older diary entry; if ambiguous, use Find food in library and manually choose the correct version.
4. Click Copy from date or Copy day, select a previous day using the calendar, and copy. Verify source entries remain intact, destination entries append, and copied linked entries can be favorited. Test cancel and same-day rejection.
5. Restart and confirm favorites persist. Check live search and Database Manager. No Python runtime required.

## Validation
Independent SQLite checks covered migration twice, old snapshots, new IDs, copy behavior, idempotent favorite writes, ID-kind collisions and indexed favorite lookup. Seed catalog integrity, search and product SQL checks and markup/event-reference checks passed. C# compilation and WPF runtime testing remain outstanding; the actual installed two-million-food catalog was not available here.

## Previous release documentation

# CalorieContext v0.5.5 — Product matching and barcode search

Open `CalorieContext.sln` using Visual Studio with .NET 10 desktop development. Close older instances and back up `%LOCALAPPDATA%\NutritionDiaryRebuilt\catalog.sqlite` and `diary.sqlite` first. No Python runtime or compulsory food database re-download is required.

## What's new
- Group matching products (on by default, saved locally) groups branded records in the bounded search results. A valid shared GTIN groups product versions; without GTIN, only identical normalized names, units, reference amounts and all stored nutrient values are considered possible duplicates, with calories, carbs, fat and protein required. Unknown values are not converted to zero. Generic and custom foods are not grouped. Expand the group to inspect and select/drag each exact record; uncheck the option to see ungrouped results. Favorites and recent records remain intact. No global deduplication or merging; results are still limited to 500 before grouping.
- Product versions within a group are ordered by known publication date, newest first. This date is the USDA record publication date, not a guarantee of the current product formulation. Compare the label and values before logging.
- Type a full valid UPC/EAN/GTIN-8/12/13/14 in food search; leading zeros are preserved via canonical GTIN-14 padding, and check digits validated. Equivalent UPC/EAN forms match the same code; UPC-E expansion and camera scanning are not implemented. An invalid checksum falls back to ordinary name search. Barcode lookups use an indexed product_metadata table independently of FTS5.
- Food details display GTIN and publication date when available. Previously installed USDA records do not have these metadata because older importers discarded them. Existing generic/legacy foods typically have no barcodes.
- Future USDA refreshes automatically retain gtin_upc and publication_date. To backfill without reimporting nutrient CSVs, open Food Database Manager > Import USDA product metadata from ZIP and choose the saved original USDA full CSV ZIP with the same filename as the installed release (for the reported installation: FoodData_Central_csv_2026-10-29.zip). The metadata-only import matches existing branded food IDs, reads branded_food.csv and food.csv, and makes an atomic staged catalog replacement after integrity checks. It requires temporary disk space and can be cancelled. It does not change the installed release marker or food nutrient values. A different release filename is rejected. If you do not have the ZIP, either keep using normal search and grouping, obtain the matching archive manually, or wait until your next approved USDA refresh. No archive is downloaded automatically.
- Open Food Facts remains deferred; barcode metadata integration here is for USDA, not a new OFF import. The existing database update checks and Health Advisor remain unchanged.
- The FTS cache can rebuild once after metadata import because the source catalog changes. Merely upgrading with no import does not require a new index version.

## Windows test checklist
1. Build/run the new solution; search for a branded food e.g. cereal or peanut butter. Toggle Group matching products and expand groups where available. Select an actual child record and drag it into a meal. Verify different formulations are retained.
2. Check normal live search, favorites, Recently used, source preference, clear/search and Database Manager.
3. Optional: import the matching saved USDA archive via the new button, then search for a barcode from a product label. Check alternate versions and source filters. A known valid sample code for testing format is 036000291452, but the live catalog may not contain it.
4. Restart and verify grouping preference persists. No need to reimport Health Canada or USDA to use name/nutrient grouping.

## Validation and limitations
SQLite-level tests passed for the bundled catalog, idempotent metadata merge, orphan exclusion, unchanged nutrient values, barcode index query plan, FTS and basic search, recent and favorite joins. The bundled 62,263-record index test returned 64 matching results for tuna fish in both indexed and fallback queries. Project XML and XAML event references passed. The original seed catalog matches v0.5.4.1 byte for byte. Added native C# regression fixtures for GTIN validation, publication ordering, grouping and metadata-only repair. The .NET SDK is unavailable here: C# tests, WPF compile and Windows runtime testing are pending. The actual installed two-million-record catalog and full USDA metadata archive were not available for tests. No claim of whole-catalog duplicate counts or verified current labels.

---

Previous release notes follow for reference.

# CalorieContext v0.5.4.1 — Search index hotfix

Open `CalorieContext.sln` in Visual Studio with .NET 10. No food archive re-download, reimport or Python runtime needed.

- Fixed SQLite Error 14 caused by URI-style ATTACH filenames on installations where SQLite URI filename handling is disabled. The index, catalog and diary attachments now use native absolute filesystem paths with parameter binding and an existence check.
- The disposable FTS cache version is incremented from v1 to v2. It rebuilds automatically on first indexed search. The original catalog and diary are unchanged by the migration. The index builder only selects from the attached source catalog; search queries use a read-only main connection and query-only mode.
- If index creation or indexed SQL fails with a SQLite or filesystem error, try slower literal substring search in the background, maintaining the selected source/favorites filter and result cap. The UI displays Basic search and the diagnostic. Next search can retry the index. Basic search may differ from token-prefix results. If the original database itself is inaccessible the fallback may also fail.
- Regression fixture includes a path with spaces and Unicode characters and a forced index destination failure. Native .NET tests are not executed here because the SDK is unavailable.

## Test on Windows
Close all CalorieContext instances, extract the new ZIP to a separate folder, open `CalorieContext.sln`, build and run. Type `tuna fish` and let indexing finish. Do not clear or delete the catalog. If a Basic search message appears, send the exact status message. Verify Health Canada, USDA, favorites and Recently used. If necessary, close CalorieContext and delete only `catalog.sqlite.fts5.sqlite` in `%LOCALAPPDATA%\NutritionDiaryRebuilt` (not catalog.sqlite or diary.sqlite), then reopen and search again.

## Validation
Native Linux SQLite C API with URI handling disabled reproduced error 14 for the former file URI attachment. Native paths with spaces, Unicode, # and & attached correctly; indexed and fallback SQL executed, catalog bytes unchanged. The bundled 62,263-food SQLite test built the index and returned 64 matching rows for tuna fish using both queries; integrity and source checksum checks passed. This does not replace Windows/.NET testing. The bundled SQL benchmark script uses native attachment paths. No change to updater or food/diary schema.

---

# CalorieContext v0.5.4 — Search and performance

Open `CalorieContext.sln` with Visual Studio and .NET 10 desktop development. No reimport or Python runtime required. Back up your existing `%LOCALAPPDATA%\NutritionDiaryRebuilt\catalog.sqlite` and `diary.sqlite` before upgrading.

- Type food names to search automatically after 350 ms of inactivity; Enter/Search still works. Clear restores category browsing when All is selected.
- On the first nonempty catalog search, CalorieContext creates a local FTS5 index (`catalog.sqlite.fts5.sqlite`) beside the existing catalog. The UI remains responsive while it indexes names. No food archive downloads. Additional disk space is required, and a temporary second index is required during rebuilding. The cache is rebuilt automatically if the catalog file size or modification timestamp changes. Delete the sidecar while CalorieContext is closed to force a rebuild.
- Search uses up to eight Unicode word prefixes joined with AND, so `tun fis` matches `tuna fish`; arbitrary mid-word substring matching is no longer used for catalog foods. Punctuation is treated as a separator. Custom/recent food name filtering still uses literal substrings.
- Exact names and names starting with the query are prioritized within the bounded FTS candidate set (up to 2,000 catalog candidates; max 500 results displayed). Ranking preference is saved locally. `Prefer Health Canada` prioritizes CNF records, not verified Canadian retail products. `Prefer newer sources` favors imported sources over the legacy catalog, not publication dates for individual products. Source labels remain visible on results and selected food details. No deduplication or barcode metadata changes.
- Choose Recently used from the food source filter to see the last 100 matching foods logged since this version (history stores up to 500 distinct identities). Earlier diary entries lack stable food IDs and are not backfilled; copying a day does not add recency. Existing diary entries remain untouched. This creates a small local `recent_foods` table and a search-ranking setting in the existing diary database.
- Search is performed on a background worker; superseded results are discarded. Catalog updates wait for the active worker to finish its current SQLite operation and cancel indexing before replacing the database. Individual synchronous SQLite statements are not forcibly interrupted.
- USDA/CNF release detection and updater behavior remain as in v0.5.3.2. OFF remains optional and unchecked.

## Testing on Windows
1. Launch with your existing catalog. Search `tuna fish` and wait for initial index creation. Then search `chicken breast`, `oatmeal` and `tun fis`; clear to return to the tree.
2. Type rapidly; confirm only the latest query results appear. Switch to exercise or custom foods while searching. Try USDA, Health Canada and favorites filters.
3. Change ranking preferences and restart to verify persistence. Log a food with drag and drop, then select Recently used and verify it appears. Existing diary entries should remain intact.
4. Open Database Manager during index creation; confirm it cancels/drains the worker and retains installed databases. After reopening or a successful catalog update, search again.
5. If indexing fails, check free disk space and the status message. FTS5 is supplied by the existing SQLite provider; if unavailable, catalog browsing still works but indexed search reports an error.

## Validation
`python tools/verify_search_sql.py` and `python tools/verify_search_sql.py 1954195` exercise the SQL on the bundled catalog and synthetic catalog, respectively. These were executed successfully. In the synthetic benchmark, 1,954,195 names indexed in 7.37 seconds; 174.6 MiB cache; substring query 376.5 ms (500 results) vs FTS5 11.9 ms (1,936 candidates). These database-only timings are environment-specific, not a Windows end-to-end benchmark. Actual USDA/CNF data was not available here. Source SHA-256 unchanged and index integrity passed. Native regression fixtures: `dotnet run --project tests/FoodSearch.Tests/FoodSearch.Tests.csproj`. .NET SDK and Windows WPF runtime are unavailable here; neither the native tests nor application were compiled or run.

---

# CalorieContext v0.5.3.2 — Canadian release discovery

Open `CalorieContext.sln` in Visual Studio with .NET 10. No reimport needed. Click Check for updates. See `docs/V0532_CHANGELOG.md` for behavior and limitations.

# CalorieContext v0.5.3.1 — Health Canada release check hotfix

- Health Canada release checks first use the official Open Government CKAN metadata search; if unavailable or incomplete, fall back to the official HTML discovery path. No archive is fetched by a release check.
- API timeout 40 seconds; each fallback page 45 seconds. User cancellation stops further requests. USDA timeout remains 25 seconds. A failure is not interpreted as an up-to-date release.
- Installed sources remain locked on a failed check. The status explains that existing foods remain available. Failed checks continue to retry on the existing next-day schedule while the app is open; manual Check for updates is always available when idle.
- No changes to food import schemas, persistent catalog, diary or Open Food Facts handling. Open `CalorieContext.sln` and build with .NET 10. Click Check for updates; no need to reimport USDA/CNF.
- Regression fixtures added for metadata parsing, timeout fallback, cancellation and total failure. They have not been executed: no .NET SDK/Windows runtime in packaging environment. Official API documentation and dataset listing verified; live API endpoint could not be retrieved here. Named release detection only, no same-filename corrections.

## Previous release notes

# CalorieContext v0.5.3 — Food Database Manager

Open `CalorieContext.sln` in Visual Studio with .NET 10 desktop development. No Python required.

- The manager reads existing success markers and counts current source records. Nothing is downloaded until you select a source, choose Install selected sources and confirm.
- Check for updates retrieves only USDA and Health Canada official release webpages. It compares the published archive name (USDA date / CNF year) with the installed archive marker. No personal health or diary information is sent.
- Auto checks run at startup if due, and on an hourly timer while the program is open: USDA weekly, CNF monthly, failed checks retried after one day. The preference and latest check results are stored in `catalog-release-settings.json` beside the local catalog. Turn the checkbox off to disable automatic checks. No Windows background service is installed.
- Current/unknown installed sources remain locked unless manual refresh is enabled. A confirmed newer release is unlocked but not selected automatically. The ribbon label indicates the number of installed sources with newer releases. Offline or provider errors show Check failed, not Up to date. The latest result is cached between sessions.
- Open Food Facts stays optional, unchecked and excluded from release checks for now. Its integration/licensing approach is deferred. No changes to import logic or existing OFF data.
- Health Canada discovery follows the current CNF download link on Canada.ca and the official portal archive. If website structure changes or the server blocks the request, it fails explicitly; no automatic fallback or downgrade. Same-name archive corrections cannot be detected; use manual refresh if needed. No incremental downloads yet.
- Existing catalog and diary paths and schemas are unchanged. Back up `%LOCALAPPDATA%\NutritionDiaryRebuilt\catalog.sqlite` and `diary.sqlite` before upgrading.

## Local verification
1. Launch the new version with your existing USDA and CNF catalog. Open Update database: both should show installed releases and counts; OFF unchecked.
2. Click Check for updates. Confirm the installed release and published release match (if unchanged). No archive download should appear. If a provider check fails, send the log.
3. Confirm installed sources cannot be selected unless a newer release is detected or manual refresh is enabled. Turn the override off again; no download should occur.
4. Toggle automatic checks off, close/reopen; the preference should persist. Re-enable if desired.
5. Test a release check with network disconnected: Check failed, never Up to date. Cancel a slow check. Do not reinstall databases unless wanted.
6. Run `dotnet run --project tests/CatalogUpdater.Tests` for offline fixture checks. No .NET SDK or WPF runtime available in the packaging environment; tests not executed there.

## Previous release notes

# CalorieContext v0.5.2 — Installed database protection

- USDA, Health Canada and Open Food Facts are locked and unchecked if the persistent catalog contains their successful-import marker. The checkbox labels show Installed. Existing v0.4.x/v0.5.1 markers are reused; no catalog migration or download is needed.
- To intentionally refresh an installed source, enable **Allow refreshing already installed databases**, then select that source. The override resets when an update ends, and successful markers are reread. Failed new sources remain eligible for retry. If status cannot be read, the update button is disabled with an explanation.
- The Health Canada energy validation log now uses a plain-language success message. Actual nutrient mapping is unchanged from v0.5.1.
- Open CalorieContext.sln and build using .NET 10 WPF. Back up persistent catalog.sqlite and diary.sqlite with the application closed. The source package does not contain the live imported databases; your local copies are reused.
- Static checks only in this environment; Windows build and UI checks are outstanding. Run the included CatalogUpdater.Tests console project for regression tests. Confirm that installed sources are unchecked/disabled, refresh enables them without selecting them, and a successful import locks its checkbox immediately. Do not re-download USDA simply to test the UI.

---

# CalorieContext v0.5.1 — Integrated catalog and CNF compatibility

Open `CalorieContext.sln` and build with .NET 10 WPF. This release is based on v0.5.0 and retains the Health Advisor.

- In Foods / All, the original 18 categories now also show mapped imported subcategories, without separate USDA/CNF/OFF source roots. Source labels remain on the subcategories and individual food details. Ambiguous source categories are under Other & unclassified foods. Mapping is heuristic and not a nutritional classification or cross-source deduplication.
- Expand a category to load 200 children. Expand “Show next 200 items…” to append another page. This is an indexed keyset query; large groups are not loaded all at once. Source filters and search remain available (500 search results). Search itself has not been optimized in this release.
- The CNF importer recognizes documented kcal and kJ energy definitions, explicit unit aliases and symbols when units are blank. Prefers kcal, converts kJ by dividing by 4.184. Unrecognized energy definitions are logged rather than guessed. The actual 2026 archive was inaccessible from the development environment; this fix is provisional pending a successful live import.
- The existing persistent catalog is reused; no need to download USDA again. USDA is unchecked by default if successful-update metadata exists. In Update database select only Health Canada to retry. The prior 0.4.2 import already remains in `%LOCALAPPDATA%\NutritionDiaryRebuilt\catalog.sqlite`. Back up this and `diary.sqlite` with CalorieContext closed before upgrading. Do not overwrite the persistent database with the seed in the ZIP.
- Native C# only; no Python required. This is source code, not a tested executable. See `docs/V051_CATALOG.md` for validation and limitations.

---

# CalorieContext v0.5.0 — Health Advisor foundation

Open `CalorieContext.sln`. The new **Health Advisor** ribbon button opens a local optional health profile and daily nutrition guidance. See `docs/V050_HEALTH_AND_MOBILE.md` for implementation, limitations, sources and tests. This release adds a portable C# class library, not an Android/iOS build. No Python needed to run the application.

---

# CalorieContext v0.4.2 — Native C# food database updater

## Quick start
1. Extract the ZIP and open `CalorieContext.sln` with Visual Studio and the .NET 10 desktop development workload. Restore NuGet packages, build and press F5.
2. Click **Update database**. Select USDA, Health Canada, and optionally Open Food Facts or a restaurant CSV. Click **Update selected sources**.
3. Watch the per-download progress bar and import row counters. Imports and database checks show an indeterminate bar, not a fabricated percentage. Click Cancel update to request cancellation. The current source is staged and only installed after integrity checks; completed sources are retained. Cancellation may wait for a long SQLite operation or final atomic replacement.
4. Close the updater to reload the catalog. Close other CalorieContext instances before starting updates. Allow at least 10 GB free for USDA and considerably more for Open Food Facts.

**Python is not required for the application or updater.** The old scripts in `tools/` are historical developer utilities only, not packaged into the executable output. The new updater is C# with .NET HTTP, ZIP/GZip, CSV parsing and the existing Microsoft.Data.Sqlite package.

## Source coverage and limits
- USDA FoodData Central: discovers the newest full CSV archive on https://fdc.nal.usda.gov/download-datasets/; imports supported branded, Foundation, SR Legacy and survey records with usable energy. USDA source IDs are preserved. Download size is approximately 463 MB for October 2026, with large temporary staging files. Only known mass servings are used. 
- Health Canada Canadian Nutrient File: downloads the official 2026 archive, https://open.canada.ca/data/en/dataset/1b6139bd-ed7e-4043-bc28-ff00e10f3109. Uses nutrient units and amounts per 100 g. The 2026 URL is fixed until a later CNF release is supported; only gram serving options are supplied for now. Attribution: contains information licensed under the Open Government Licence – Canada, https://open.canada.ca/en/open-government-licence-canada.
- Open Food Facts: optional global compressed TSV download from https://static.openfoodfacts.org/data/en.openfoodfacts.org.products.csv.gz, importing qualifying products tagged Canada or United States. Data from Open Food Facts, https://world.openfoodfacts.org, ODbL 1.0 https://opendatacommons.org/licenses/odbl/1-0/. This combined catalog is for private use; review attribution and share-alike obligations before distributing or publicly using a derived database. Excludes recognizable volume-based foods and rows lacking usable energy; other volume-based label ambiguities may remain. Community records may contain errors or be outdated. No images are imported. Gram servings only.
- Restaurant nutrition: optional import of a prepared CSV of official restaurant label information. No universal restaurant download API, no automatic website scraping. Use `tools/restaurant_template.csv` with one row per serving, source URL and measured serving grams. All nutrient values are for that serving; Calories, carbs/fat/protein/fiber/satfat/sugar in g, cholesterol/sodium/calcium in mg. Blank means unknown. Only import data that you are permitted to use. `source_id` should be a stable unique menu item identifier within each restaurant. Calories required.
- CalorieKing: legacy records remain available; current licensed API/export not integrated. See https://www.calorieking.com/us/en/developers/food-api/ and licensing terms.
- Updates are additive/upserts by source ID, not a cross-source deduplication or removal of discontinued items. Source filters distinguish USDA, Health Canada, Open Food Facts, Restaurants, and Legacy. Search results are limited to 500. Full archives and Windows performance have not been tested. Verify values against labels.

## Storage and recovery
Both files are under `%LOCALAPPDATA%\NutritionDiaryRebuilt\`: `diary.sqlite` (existing personal data, unchanged) and `catalog.sqlite` (persistent updated food catalog). On first launch, the app copies the shipped catalog into this location; if you previously imported USDA into the shipped catalog, use that file as the seed before the first launch. Subsequent app builds do not replace the persistent catalog. A first-update backup `catalog.before-update.sqlite` is kept. With all CalorieContext instances closed, back up both files periodically; restore the backup by copying it over `catalog.sqlite` if needed. Close other instances before updating. Updates do not send personal diary information to any source. Download archives are temporary.

## Optional self-contained Windows x64 distribution
From the solution directory, publish with:

```powershell
dotnet publish src/NutritionDiary.Wpf/CalorieContext.Wpf.csproj -p:PublishProfile=Windows-x64
```

Distribute the entire publish folder, not just the EXE. It includes the .NET runtime, SQLite libraries, and seed catalog; no installed Python or .NET desktop runtime is needed on the target Windows x64 machine. This is a publish configuration, not a prebuilt installer; publishing has not been tested here.

## Verification and developer tests
Static checks of the packaged seed catalog, database compatibility and WPF markup are available via `tools/verify.py` (optional developer utility). Run the new actual C# fixture suite from the solution folder with:

```powershell
dotnet run --project tests/CatalogUpdater.Tests/CatalogUpdater.Tests.csproj
```

This exercises synthetic USDA, CNF, OFF and restaurant data, stable repeat imports, unit conversion, nulls, backup, cancellation and rollback. **The native test suite has not been executed here because no .NET SDK is installed.** Full provider downloads and Windows/WPF runtime are also untested. The shipped seed is unchanged; modern foods are downloaded on your computer. Historical documentation below describes earlier versions only.

---
# CalorieContext v0.4.0 — USDA catalog import

The supplied catalog still contains the original foods. To add modern records, close CalorieContext, install Python 3 if needed, and download the official **CSV** archives from https://fdc.nal.usda.gov/download-datasets/ (not JSON). Start with Foundation Foods and Branded Foods. The branded archive is large; allow several GB of free disk space. From the extracted solution directory run in PowerShell:

```powershell
py -3 tools/import_usda.py "$env:USERPROFILE\Downloads\FoodData_Central_foundation_food_csv_2026-10-29.zip" "$env:USERPROFILE\Downloads\FoodData_Central_branded_food_csv_2026-10-29.zip"
```

Adjust filenames to the actual downloads. The importer changes only the source project's `Data/catalog.sqlite`, keeps `catalog.before-usda.sqlite` as a backup and reports imported counts. Rebuild `CalorieContext.sln` in Visual Studio (Clean/Rebuild if necessary) to copy the new catalog into the app output. In Foods, select USDA for imported foods or All for mixed results; expand the USDA FoodData Central category to browse. Source labels distinguish USDA, legacy and custom foods. Existing diary data stays at `%LOCALAPPDATA%\NutritionDiaryRebuilt\diary.sqlite`. Back up this file before upgrading. The importer uses public-domain USDA FoodData Central data (https://fdc.nal.usda.gov/api-guide/); the supplied legacy database remains unchanged until you import. For future releases, repeat using the newer official CSV files. Old FDC IDs are retained, so different versions of branded products may coexist. The importer supports mass-based servings only. It does not scrape CalorieKing or import Health Canada data yet. Full dataset import and Windows execution have not been tested; a synthetic CSV test is included (`py -3 tools/test_import_usda.py`, before importing official files).

---

# CalorieContext v0.3.7 — Compact ribbon branding

Open `CalorieContext.sln`, build and press F5. The ribbon logo is enlarged from 28 to 48 device-independent pixels and vertically centered after Help. The catalog subtitle is removed; the historical-data warning remains in the status area. No database or data-path changes. Windows visual/runtime testing is still required.

## Previous release notes

# CalorieContext Rebuild

This package contains **CalorieContext v0.3.6**.

## What changed in v0.3.6
- Removed the separate top branding strip to reclaim vertical space.
- Integrated the **CalorieContext** logo and catalog-status text directly into the ribbon area.
- Kept the diary date header and drag-scrolling behavior from v0.3.5.

## Open in Visual Studio
Open `CalorieContext.sln`.

# CalorieContext v0.3.5 — Diary navigation

Open `CalorieContext.sln` in Visual Studio with the .NET desktop development workload and .NET 10 SDK. Build and press F5. Back up `%LOCALAPPDATA%\NutritionDiaryRebuilt\diary.sqlite` first; this release does not change the data path or schema.

- Drag a food or exercise to the bottom or top edge of the diary's scrollable list and hold it there. The list scrolls continuously; move toward the middle to stop, then drop on a meal or the Exercises section.
- The blue diary header displays the selected weekday and date, with Calendar, Previous, Today and Next buttons. Export remains on the ribbon.
- Windows build and runtime tests are still required. See `docs/V035_CHANGELOG.md` for the smoke test.

## Historical release notes

# CalorieContext Rebuild

This package contains **CalorieContext v0.3.4**, the current rebuilt desktop nutrition diary application.

## Open in Visual Studio
Open `CalorieContext.sln`. The main WPF project file is `src/NutritionDiary.Wpf/CalorieContext.Wpf.csproj`.

## What changed in v0.3.4
- Embedded **CalorieContext** application icon (`.ico`) for the executable and window.
- Added project-level branding metadata: product, company, title, and assembly name.
- Added a **CalorieContext** solution and project entry point so the Visual Studio handoff matches the new brand.
- Retained keyboard **Delete** support for removing selected diary foods and logged exercises.

# Nutrition Diary / CalorieContext Rebuild

This package contains Version 0.3.3 of the rebuilt desktop nutrition diary application.

## What changed in v0.3.3
- Added keyboard Delete support for removing the selected diary food or logged exercise.
- Rebranded the header and window title to **CalorieContext**.
- Added a packaged **CalorieContext** logo asset for the desktop app header.

# Nutrition Diary — Rebuilt v0.3.2 (Calorie budget)

Open `NutritionDiary.sln` with .NET 10 and Visual Studio's .NET desktop development workload. Close the previous build, back up `%LOCALAPPDATA%\NutritionDiaryRebuilt\diary.sqlite`, build and press F5.

- Dedicated full-width Calories budget with consumed/target, larger progress bar and remaining/over-budget message above other targets.
- Food diary columns, searches, food serving previews, exercise displays, target dialog and custom food/exercise dialogs use Calories instead of kcal. A dietary Calorie equals one kilocalorie, so no numeric conversion or database migration is needed.
- Calorie budget still measures food intake, not intake minus exercise; net energy remains separately displayed.
- Ribbon, drag/drop, catalog and local storage are unchanged.

Static checks passed. Windows compilation and runtime testing remain to be done. See [v0.3.2 smoke tests](docs/V032_CHANGELOG.md).

## Historical v0.3.1 notes

# Nutrition Diary — Rebuilt v0.3.1 (Ribbon refinement)

Open `NutritionDiary.sln` with .NET 10 and the Visual Studio .NET desktop development workload, build, and press F5. Back up `%LOCALAPPDATA%\NutritionDiaryRebuilt\diary.sqlite` before replacing your current build. This release changes only the interface/navigation; no database changes from v0.3.

- Foods, Exercise, Custom Foods, Custom Exercises are now large icon buttons on the top ribbon, replacing the right-side tabs.
- The active library is highlighted; selecting a library opens the food diary workspace (including the exercise drop zone). Search/filter state resets only on a library change.
- All ribbon actions now use vector icons above their labels, with hover, pressed, keyboard focus and selection states. Scroll horizontally on narrow windows.
- Existing custom creation actions, drag/drop, nutrition totals and saved entries remain unchanged.

See [v0.3.1 changes and Windows smoke test](docs/V031_CHANGELOG.md). Static checks passed; Windows compilation/runtime testing is still required.

## Historical v0.3 notes

# Nutrition Diary — Rebuilt v0.3

Open `NutritionDiary.sln` in Visual Studio with .NET 10 SDK and the .NET desktop development workload. Restore NuGet packages, build and press F5. The recovered catalog is bundled in the project and automatically copied to the output folder. Close v0.2 first and back up `%LOCALAPPDATA%\NutritionDiaryRebuilt\diary.sqlite`; the new version uses that same diary database and adds tables/settings without deleting existing records.

**What's new:** original expandable food and exercise trees, four library tabs, custom exercise creation/edit/delete, food and exercise drag-and-drop, exercise confirmation dialog, ribbon-style toolbar, configurable nutrient/exercise/fluid targets. See [v0.3 changes](docs/V03_CHANGELOG.md) and [Windows smoke test](docs/SMOKE_TEST.md). Built-in exercise calorie rates are not validated, so manual calorie entry is required. Custom exercises can use an optional user-defined kcal/min rate. Saved meals, recipes and reports remain pending.

**Build status:** static XML, event references, SQLite catalog and hierarchy, and schema tests were performed; .NET compilation and WPF runtime testing have not been performed in this environment. Original food values date to 2007, and recovered nutrient/serving mappings are experimental.

## Earlier project notes (v0.2 and v0.1)
The following text describes the earlier releases for historical reference; v0.3 supersedes their UI and feature descriptions.

# Nutrition Diary — Rebuilt v0.2

A new, independent C# / WPF implementation inspired by the supplied 2007–2008 CalorieKing Nutrition and Exercise Manager. This is a source-code project, not a decompiled copy of the original C++ source, not an official CalorieKing release, and not a complete feature-for-feature replacement.

## Quick start (Windows 10/11)

1. Extract this entire ZIP to a normal folder (not inside the ZIP viewer).
2. Install the .NET 10 SDK and a Visual Studio version supporting .NET 10 with the **.NET desktop development** workload. Visual Studio 2026 is the intended IDE. Alternatively use the SDK command line.
3. Open `NutritionDiary.sln`. Restore NuGet packages (Microsoft.Data.Sqlite 10.0.0); select `NutritionDiary.Wpf` as the startup project if required. Build, then press F5.
4. The application reads `Data/catalog.sqlite` from its output directory. The project automatically copies it there. No original EXE, DLL, or online registration is required by this new project.

Command line in PowerShell from the extracted solution folder:

```powershell
dotnet restore NutritionDiary.sln
dotnet build NutritionDiary.sln -c Debug
dotnet run --project src/NutritionDiary.Wpf/NutritionDiary.Wpf.csproj
```

Optional local Windows x64 deployment (creates a directory, not an installer):

```powershell
dotnet publish src/NutritionDiary.Wpf/NutritionDiary.Wpf.csproj -c Release -r win-x64 --self-contained true -o publish
```

Run `publish/NutritionDiary.Wpf.exe` and keep the whole publish directory including `Data/catalog.sqlite`.

## Upgrade from v0.1

Close the old application, and optionally back up `%LOCALAPPDATA%\NutritionDiaryRebuilt\diary.sqlite`. Extract this ZIP to a new folder and build the solution as before. The local database path and schema have not changed; the new build reads existing entries without migration or deletion. Do not delete the AppData folder. The new UI uses the same recovered catalog and nutrient mappings as v0.1.

## Implemented in source

- Drag food rows from the library into six always-visible meal sections: Breakfast, Morning snack, Lunch, Afternoon snack, Dinner and Evening snack. Choose serving and quantity in the drop dialog, inspect nutrient preview, then confirm or cancel. The existing Add to diary button is retained. Existing legacy Snacks entries appear in a separate section only when present.
- Date-based diary with per-meal totals, sodium column, double-click editing; food quantity edit, deletion, copy food entries from another day, CSV export.
- Search all/generic/branded/custom foods by name or brand, favorite toggle/filter, nutrient preview and multiple serving choices. Search displays up to 500 matches; use more specific terms to narrow results.
- Daily energy and macronutrient totals, six additional nutrients, optional manual calorie target. A dash means some source nutrition is unknown, not zero.
- Custom foods with user-supplied per-serving data.
- Exercise name selector from 116 recovered activities, or type your own; manually enter duration and calories burned. Water cups; weight (lb), steps and journal check-ins.
- Separate local SQLite 3 database at `%LOCALAPPDATA%\NutritionDiaryRebuilt\diary.sqlite`. Catalog opened read-only. To back up diary data, close the application and copy the local database. No telemetry or account login implemented.

## Recovered data

`src/NutritionDiary.Wpf/Data/catalog.sqlite` is derived directly from your supplied `static.db`, dated January 6, 2007. It has 62,263 distinct food IDs (2,860 generic and 59,403 branded), 128,303 serving options (including generated 1 g/mL options), 116 exercise records, and original binary record offsets. Original duplicate-looking brand/food names have not been deduplicated. All food record boundaries and exercise block lengths matched the decoded structure. Nutrient positions, units and scaling are inferred from the binary and representative records, not verified by running the original application. For example, a 118 g banana is 105.02 kcal using its recovered 89 kcal/100 g. The historic database is not current; always verify values against current labels. Do not use unverified values to make medical decisions. Missing fields are stored as NULL. The 116 exercise rates are stored raw but not used for automatic expenditure estimates, because their units and original calculation have not been validated. One item has two named serving variants with the same -1 marker; both are treated as equivalent reference servings pending validation.

The supplied `userdata.db` is a SQLite 2.1 installation template. The root pages of the identifiable user, diary, check-in, custom food, and favorite tables are empty. This specific upload has no personal diary entries identified for migration. The application does not yet import other SQLite 2 files with personal data. See `docs/userdata_audit.json`.

The original product and catalog remain subject to their respective rights and license terms. The package is for private recovery of the supplied copy; do not redistribute the legacy data without checking authorization. No original executable, registration code, brand artwork, or password data is included.

## Reproduce the catalog conversion

Python 3.10+; standard library only. Extract `static.db` from the original ZIP. The decoder is intentionally restricted to the observed 2007-01-06 format and refuses to overwrite existing output.

```powershell
python tools/recover_catalog.py 'C:\path\to\static.db' 'catalog-recovered.sqlite'
python tools/verify.py
python tools/audit_userdata.py 'C:\path\to\userdata.db'
```

If rebuilding with a regenerated catalog, replace the bundled `Data/catalog.sqlite` while the app is closed, then rebuild. Do not confuse the read-only catalog with the local diary database.

## Validation status and next steps

The Python database conversion and checks ran successfully in the development container. SQLite integrity, counts, referential integrity, sample arithmetic, XAML XML well-formedness, named event handlers, and local SQL schema were checked. **The C# project has not been compiled or run:** no .NET SDK / Windows WPF runtime was available in this environment. Visual Studio build and interactive tests are required before treating this as a stable release.

See `docs/RECOVERY.md` for binary layout, implementation choices, and limitations. See `docs/SMOKE_TEST.md` for the Windows verification checklist. Future work: confirm all nutrient mappings against the old executable, implement hierarchical categories, saved meals/recipes, multi-user profiles and legacy personal database migration, nutrient charts, weight charts and automatic exercise rate/target calculations. The current design uses a modern split-pane interface rather than a pixel-identical recreation.
