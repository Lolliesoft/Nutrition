# CalorieContext for Android v0.7.336 · Build 337

Use **Settings → Export Android backup** before updating. Keep the verified ZIP in a private location. Install the ARM64 Phone APK over the existing Galaxy development build, or choose the x86_64 APK for an Intel emulator. Release-Test supports both. Install just one. If Android reports an incompatible signature, keep the installed app and its diary intact.

## v0.7.332 · Repeat an activity

1. Open **Dashboard → Check-in → Add activity**. Search for ice hockey and star it. Choose an intensity, set a duration and review the weight. Tap **Save activity**.
2. Open Add activity again. Swipe along **Recent & favorites** to see up to six shortcuts. Search still has the full list. On a new diary the strip appears once you have a recent activity or a favorite.
3. Tap the hockey shortcut. Check the recalled duration and intensity. The estimate uses the latest weight available on or before the chosen day, or your override for this entry. Check a date before the first session to confirm that future activities are excluded from Recent.
4. A manual or watch repeat can reuse the name and time. Enter fresh calories if you have them, or leave them unavailable. To review an existing saved session, choose **Watch**. Back out to discard a draft. Only saving adds a check-in.

## v0.7.333 · Review a week

Open **Progress → Overview** and pick a week with saved activity. **Saved workouts** shows sessions, days, minutes and active calories by source. A linked Health Connect reading takes priority over an estimate for that same session. All-day Health Connect totals remain separate. These views do not change food targets.

Open **Workout insights** from that card. Try 7, 28 and 90 days and compare individual activities. An explicit zero is a reading. A day without known active calories has no chart value, and a partial sum identifies missing readings. Check the same week under **Weekly report**.

## v0.7.334 · Check for duplicate sessions

On a phone connected to Health Connect, save a completed watch workout. Try entering the same sport and similar duration manually. Review the time and source, choose the saved session to count it once, or save separately if you did two workouts. Try the reverse order and link the watch session to the manual entry.

For multiple sources, matching session IDs and overlaps of at least 80% of the longer session are treated as duplicates. Overlaps from 60% to below 80% require individual review. Check a short warm-up and a longer workout separately. If the saved workouts change during review, refresh and check the new matches.

## v0.7.335 · Back up or transfer activities

| Settings option | What travels |
| --- | --- |
| Export Android backup / Import Android backup | The Android diary, saved watch details and favorite activities. Inspect counts before restoring. Recent activities come from the restored check-ins. |
| Encrypted diary transfer → Diary only | Dated activities and their recorded energy, food entries, weight, water and notes. Watch measurements and activity stars stay on Android. Review changes on each device. |
| Export diary to Windows | Food entries, portions and nutrition only. |

To check a round trip, use a test diary. Send a week to Windows, review activity changes, then return the same week. Unchanged workouts should not be offered again. The Android backup is an unencrypted ZIP. Restoring replaces the local diary, so keep a recovery copy.

## v0.7.336 · Settings and display checks

Open the Dashboard gear. The 22 settings start with **CalorieContext Premium**, **Help Centre**, **Copy day** and **Intermittent fasting**. Meal and pantry tools come next, followed by streak, widgets, USDA search and the backup and transfer options. Notifications, Activities, Themes, Dashboard and Privacy and permissions precede **Version** and **About**.

Try a narrow display with larger text (the regression test uses 320 dp and 120% font size). In **Dashboard → Check-in**, check that **Edit weight** and **Add activity** each have a full row below the corresponding value. Open **Add activity → Manual**. Tap the name field, use Next to enter minutes and then calories, and make sure the save control stays above the keyboard.

Reopen the app from a cold start on the phone. Check how long the Dashboard takes to appear, then switch dates and confirm the displayed meals and activity period.

The development APK remains unlocked by default. A previously selected Premium simulation persists locally. No live billing is enabled.
