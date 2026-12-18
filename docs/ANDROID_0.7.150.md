# CalorieContext for Android · v0.7.150

This is one cumulative test build for v0.7.140 through v0.7.150. The app ID is `com.lolliesoft.caloriecontext`, version code 151. You only need one APK.

## Update a Samsung Galaxy

1. In the current app, open **Settings → Export Android backup** and keep a copy somewhere you can find it.
2. Copy **CalorieContext_v0.7.150_Android-ARM64-Phone.apk** to the phone. In Samsung My Files, open the APK and choose **Update**. Keep the current installation if Android refuses the update. Removing it can erase your local diary.
3. Verify that a food from yesterday, a favorite and your profile are still there. No new Health Connect grant is required to compare readings you've already allowed.

The x86_64 APK is for an Android emulator. The universal Release-Test APK contains both architectures. All three use the local test certificate and include the full offline food catalog. These are test builds for direct installation.

## A five-minute walkthrough

| Version | Where to go | What to try |
| --- | --- | --- |
| 0.7.140 | Foods | Choose a meal, then use **+** on two foods. Check the running meal total and undo the last addition. Tap the name to inspect a food. A duplicate or an Advisor alert opens a review before logging. |
| 0.7.141 | Foods → portion ▾ | Enter the weight of a usual portion, name it and save. Search for the same food again and check the amount and energy. Grams require a known weight. To reset, choose **Use last logged portion**. |
| 0.7.142 | Foods → Favorites → Organize | Tap a favorite's name, pin it, then create a collection. Use the favorites filter to show your collection. A food can belong to several collections. |
| 0.7.143 | Foods → Meal history | Pick the dashboard date to log to first. In history, choose a source date and meal, deselect one item, choose the destination meal and confirm. The original stays intact. |
| 0.7.144 | Dashboard → ••• → Arrange shortcuts | Try a compact summary and enable the Daily nutrition shortcut. The compact view keeps Consumed and Projected available when a plan exists. Activity and greeting can be hidden independently. |
| 0.7.145 | Foods → Recent | Reopen Foods with a long diary. The latest distinct foods appear first in Latest. Frequently used suggestions remain separate. |
| 0.7.146 | Health → Health Connect → Compare connected readings | After a watch sync, select a reading and 7 or 14 days. Check the source, coverage and values against the source app. Missing days stay blank. |
| 0.7.147 | Health → Advisor history | Choose a period. Inspect days above an enabled reference and foods marked as problems. Filter to alerts and open an individual day to see the checks. |
| 0.7.148 | Progress → Compare | Pick calories, a macro or an optional nutrient. Switch between 7, 14, 30 and 90 days. Check dates, averages and daily values against the preceding period. |
| 0.7.149 | Settings → Export Android backup | Save a new ZIP locally. Wait for the verification message. Open **Import Android backup** and review the count of personalized foods. Cancel at preview unless you intend to replace this diary. |
| 0.7.150 | Device check | Reopen the app in airplane mode. Confirm the food search, saved serving, diary and comparison screens work. Reconnect before syncing your watch or a cloud folder. |

## How to read the results

- The selected dashboard date is the destination for Quick Add. A named portion keeps a quantity and unit for the exact food. When its serving definition changes, check the new portion before logging. Names such as “2 eggs” are labels for the entered amount.
- Undo protects changed rows. A new Quick Add replaces the previous undo action. History copies the recorded nutrition and portion without changing the original meal, meal plans or leftover inventory.
- Averages count days with data for the selected measure. An incomplete diary nutrient shows the known subtotal and food coverage, and stays out of the average. A reported zero counts. Percent change needs a nonzero earlier average.
- Health Connect comparisons are read-only and cover up to 28 days from the selected source. Each day contributes at most one value to an average. The blood pressure chart plots systolic readings and the rows show both numbers. Access, available days and individual metrics depend on what the source app shares.
- Advisor history applies your current checks to logged foods. You may see different results after changing your settings. Missing ingredients or nutrient values can hide alerts.
- Android backups carry personal food and dashboard settings. The device keeps its own last meal selection, comparison choices and Health Connect access. Windows diary transfer continues to use its existing format. A verified shared file means the local provider returned matching bytes. The receiving device still needs to receive and import it.

## Developer checks

Run `dotnet run --project tests/DiaryReports.Tests -c Release` from the repository root. The personal diary checks cover stale reviews, changed history sources, atomic undo, serving conversions, partial reporting, canceled health reads, preview changes and truncated transfers. Follow [the packaging steps](ANDROID_BRANDED_CATALOG.md) for signed architecture-specific APKs.
