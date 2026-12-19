# CalorieContext for Android v0.7.158

## Try it on your phone

1. Choose **Settings → Export Android backup** and save a copy outside the app. On a Samsung Galaxy, open the **ARM64-Phone** APK and choose **Update**. Keep the current installation if Android refuses the update. Uninstalling can remove your diary.
2. Sync your watch with its companion app. For a Garmin Forerunner, open Garmin Connect and let the sync finish. Check that your companion app shares the measurements you want with Health Connect on this phone.
3. Open **Health**. Your existing tiles should still be in their saved order. Tap **Arrange → Health Connect**, or **+ Watch data** if you have no tiles yet. Choose readings such as **Steps**, **Distance**, **Sleep** and **Latest weight**.
4. Turn on **7-day graphs**, **Change from previous day**, or both. Each switch starts off and applies to all selected tiles. Tap **Save layout**. Going back without saving discards your edits.
5. Tap the source above the tiles to check **Health Connect** access and select the source you want, such as **Garmin Connect**. Return to Health and tap **Refresh**. If automatic refresh is off, use **Read now**.
6. Open **Profile → Activity & sleep goals** to set any daily goals you want to track. Steps, distance, active calories and sleep show a bar when a goal and a reading are available. The bar fills at the goal and the measured amount stays visible.

## Read the tiles

- **Checked** is the time CalorieContext read Health Connect. A companion app may have synced hours earlier. If a reading is missing, check the selected date, source and permissions, sync the companion app and refresh. A tile showing **Access off** opens permission options. **Read failed** means the request could not finish.
- **7-day graphs** end on the date you selected in Health. Gaps indicate days without a reading or outside the 28-day window. A measured zero is a real point. Tap the tile for its full chart.
- **Change from previous day** compares consecutive local dates with the same contributing source or sources. For example, 7,482 steps after 6,100 shows **+1,382 steps**. A missing prior day or a change of sources gets its own label.
- **Latest weight** can show an earlier weigh-in within the last 28 days. Look for its recorded date. Only days with a weigh-in get a graph point, and a comparison requires weigh-ins on both dates.
- **Sleep** follows the date you woke up. A session from 11:10 p.m. to 6:43 a.m. counts as **7 h 33 min** on the second day before subtracting recorded awake time. With 10 minutes awake, the value is **7 h 23 min**. CalorieContext uses the longest completed session for the wake date. Extra naps and duplicates are excluded.
- Compare **Dashboard**, **Health → Sleep** and the **Sleep** chart under **Progress** using the same source and date. In Sleep insights, select that night to compare its duration. The weekly average uses only nights with readings.

The tile settings travel with Android backups. Health Connect permissions and live readings stay on the phone. Viewing tiles leaves your diary, saved check-ins and calorie targets unchanged.

## Developer checks

Run `dotnet run --project tests/DiaryReports.Tests -c Release`. The connected overview checks cover upgrade defaults, backup restoration, permission changes, sparse weights, goal units, recorded zeroes, source identity, the previous-day comparison, overnight sessions, daylight saving time and one sleep query per seven-day overview.
