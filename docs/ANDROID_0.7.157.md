# CalorieContext for Android v0.7.157

## Set up your Health overview

1. Before updating, choose **Settings → Export Android backup** and save the backup outside the app. On a Samsung Galaxy, open the **ARM64-Phone** APK and choose **Update**. If Android refuses the update, keep your current installation to protect your local diary.
2. Sync your watch with its companion app, such as Garmin Connect. Check that the app has shared the measurements you want with Health Connect on this phone.
3. Open **Health → + Watch data** or **Health → Arrange → Health Connect**. Try adding **Steps**, **Distance**, **Sleep** and **Latest weight** first. You can also choose **Active calories**, **Avg. heart rate** and **Resting heart rate**.
4. Use the arrows to change the order or **×** to remove a tile. **Reset order** sorts the selected tiles. **Save layout** applies both tabs. Back discards the draft.
5. In **At a glance**, tap the source button to open Health Connect. Choose the source you want, such as Garmin Connect or All sources. Use **Manage** to review access. Resting heart rate is under **Choose vital signs**. Only grant access to the measurements you want to share.
6. Return to Health and tap **Refresh**. With **Refresh when I open the app** off, tap **Read now** when you want to see the selected tiles. The time shown is when CalorieContext checked Health Connect. Sync your watch first if you expect newer data.

## Read and check the tiles

- Choose a Health date within the last 28 days, including today. Daily readings use that date in the phone’s local time zone. Tap a tile with a reading to open the corresponding history. Change the date or source and confirm that the tiles refresh.
- **Sleep** uses the main completed sleep session that ended on the selected date, including time before midnight. Tap it to open Sleep insights. A missing completed session is different from a short night.
- **Latest weight** shows the most recent available weigh-in on or before the selected day within the 28-day window. It shows the recorded date and time. Tap it to open history for that weigh-in.
- **Access off** means CalorieContext lacks permission for that measurement. Tap to review access. **Read failed** means the read could not finish. A dash indicates missing data. A recorded zero remains zero.
- If your companion app shows steps but CalorieContext has no total, open Health Connect on the phone and complete its setup. Check **Manage data → Data sources and priority → Activity** for the same date. Check the source in CalorieContext and tap **Refresh** again.
- To check the layout after updating from v0.7.156, verify your summary order before adding tiles. Remove every tile and save to return to the previous layout. Removing tiles leaves permissions and the original records alone.
- Android backups preserve tile choices and order. Readings displayed in these tiles stay in Health Connect. The tiles do not create diary entries, record check-ins, change calorie targets or add calories to your food budget.

## Developer checks

Run `dotnet run --project tests/DiaryReports.Tests -c Release` to exercise date boundaries, source filtering, cancellation, permission changes, zeros, missing data, layout validation and Android backup restoration. For a device check, compare against the same date and source in Health Connect. A companion app may share only some of its watch readings.
