# CalorieContext for Android v0.7.348 · Build 349

## On your Galaxy

Use **Settings → Export Android backup** to keep a private copy of the diary. Install the ARM64 Phone APK over your previous development build. If Android reports a signature conflict, keep your existing app and data in place. The x86_64 build is for emulators. Release-Test includes both architectures. Choose just one.

## Ocean dock and Foods

The four tabs use a dashboard, serving dish, heart and chart. The active icon fills in, and the diamond **+** opens Quick add for the selected date. Try it from each tab. The dock follows your chosen colour theme. **Foods** now places **All** first, then **Recent**, **Favorites** and **Custom**. Try changing filters with a search in progress. Ingredient pickers still omit Recent.

## v0.7.343 · Optional calorie adjustment

Open **Dashboard → Profile → Activity & sleep goals**. New installations leave the adjustment off by default. Existing Health Connect rules keep their source. To try the calculation, enable **Adjust today’s calorie budget**, choose a single source, enter how much activity the target already covers and set a daily maximum. Saving starts the rule today. Switching it off and saving removes the extra allowance.

- **Saved workouts** uses saved active calories and works offline. A linked watch value takes precedence over the diary estimate, including when the watch reports zero. If active energy is missing or two recordings may overlap, review the check-ins before relying on the total.
- **Health Connect** uses the selected daily active energy reading. Allow access and automatic refresh. Missing access or a missing reading leaves the budget unchanged. The app never adds saved sessions or step estimates on top of this total.

For example, with a 2,000 kcal target, 300 active kcal, 100 already included and a 150 kcal maximum, today’s Dashboard shows 2,150 kcal. Check that switching dates, refreshing and changing Consumed to Projected never adds the allowance twice. Your saved target, macro goals, meal plan and previous dates stay unchanged.

## v0.7.344 · Dashboard activity

Log a workout with **+ → Add check-in**. The activity card identifies the source. Tap it to see the calculation, review workouts or edit the adjustment. With adjustments off, a daily Health Connect reading takes priority when available. Otherwise the card uses saved workouts. **Edit Dashboard → Activity & net calories** controls visibility separately.

Net equals calories from logged food minus active calories. With 1,200 kcal logged and 300 active kcal, net is 900 kcal even if the allowance was capped at 150. Net excludes resting energy and planned food. A dash indicates insufficient data. The calorie gauge still shows the amount left in the budget.

## v0.7.345 · Compare Health Connect sources

Sync your watch in its companion app. Open **Health → Health Connect → Sync now** and select **Compare activity sources** once activity data is detected. Review steps, distance and active energy for a single date across connected apps. Garmin Connect, Samsung Health and Google Health (Fitbit) can appear if they supply readings. Availability varies by device and permission.

Use **Review activity choices** to preview changes. Back out to keep existing choices, or save to use the selected app for the available measurements. Preferences apply across dates. Try revoking access and returning to the app. Missing data should never appear as a recorded zero.

## v0.7.346 · Food & exercise

Open **Progress → Overview** or **Weekly report**. On a week with saved workouts, tap a row in **Food & exercise** to inspect dates. Net uses workout days with complete food and active energy totals. Protein has its own coverage and compares only with available targets. For consistency across weeks, these rows always use saved workouts, even if the Dashboard uses daily Health Connect totals. PDF exports require both nutrition and workouts to include this combined section.

## v0.7.347 · Weight milestones

Check **Progress → Weight** after setting a start and target weight. The timeline marks 25%, 50%, 75% and the goal. Estimates need at least three dated weigh-ins spanning seven days in the last four weeks, including a check-in within the last week. Dates are conditional on the recent trend continuing toward the goal. Flat, stale and insufficient records show an explanation. Maintenance uses a separate display.

## v0.7.348 · Advisor insights

Open **Health → Advisor insights → For you**. If a summary opens first, choose **View all health tools**. Compare the seven-day and thirty-day views, then tap a dated example to review the diary. Observations describe your logged meals and enabled checks. They flag gaps and conflicting settings. They do not diagnose conditions, change targets or require sending the diary to a server.
