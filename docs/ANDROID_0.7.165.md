# CalorieContext for Android v0.7.165

## Update your Galaxy

In the current app, choose **Settings → Export Android backup** and save the ZIP outside the app. Open the v0.7.165 **ARM64-Phone** APK and select **Update**. Keep your existing installation if Android refuses the update. Uninstalling can erase the local diary.

## Change your daily activity goals

1. Open **Profile → Activity & sleep goals**. The start date defaults to today on your phone.
2. Choose a start date and enter daily steps, distance in kilometres, active calories or hours and minutes of sleep. Leave an amount blank to track that measurement without a goal.
3. Choose **Save goals** or **Schedule goals**. For a previous or future date, check the date range and values before confirming. Future goals take effect on the chosen local date.
4. Open **Goal history** to review the current goals, previous dates and scheduled changes. Choose **Review** to load a dated set. To cancel a future change, tap **Cancel scheduled change** and confirm. The preceding goals continue until the next saved date.

Each change saves the complete set of four daily goals. Saving again for the same date replaces that date’s values. A correction affects only the period up to the next saved change. Weekly workout goals and the optional calorie adjustment are separate and take effect immediately.

An older installation retains its existing daily targets as the starting point. Earlier changes were never stored, so historical reports before the first dated change use those starting values. If you never set goals, earlier days remain without a target.

## Check the results

Sync your watch with its companion app, such as Garmin Connect. Check access under **Health → Health Connect**. Use **Sync now** if you refresh manually.

| Where | What to check |
| --- | --- |
| Dashboard and Health | Change the date to see the targets that applied that day. |
| Progress → Goal calendar | Tap a date to see the recorded values beside the daily targets. A dot indicates no goal. A dash indicates a missing reading for a configured goal. |
| Connected charts | Dashes show daily targets and the dotted line shows the average. Tap a date to inspect its target. |
| Progress → Weekly report | The goal count uses only dates with a target and a reading. The previous week uses its own targets. **Include connected data in PDF** exports these figures when you choose it. |
| Sleep insights and Personal insights | Sleep goals use the date you woke up, including when comparing sleep with the previous day’s food. Dates without a goal stay out of goal groups. Personal insights can use the median if the entire comparison has no goal. |

For example, 7,500 steps on Monday and 8,000 on Tuesday both meet a 7,000-step goal. If you raise it to 10,000 starting Wednesday, 8,500 steps that day fall below goal. The count remains **2 of 3 days**. A measured zero counts, while a day without readings stays out of that count.

## Backup and privacy

Android backup includes the original goals and all dated changes, including future ones. The restore preview counts dated changes separately. Health Connect access and live readings remain on the device. Restoring goals does not restore a watch’s data. Connected views still cover up to 28 days of available readings.

## Developer checks

Run `dotnet run --project tests/DiaryReports.Tests -c Release`. The activity history checks cover legacy settings, first goals, same-day updates, date boundaries, clearing and cancelling, stale edits, restore validation, mixed target weeks, previous-week summaries, wake dates and food comparisons.
