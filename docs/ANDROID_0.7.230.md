# CalorieContext v0.7.221–230 · Personal nutrient reports

Back up your diary before installing a test build. On Android, install the v0.7.230 ARM64 phone APK over v0.7.220. On Windows, close the previous build, extract the entire x64 ZIP into its own folder and open CalorieContext.exe. Windows uses the .NET 10 Desktop Runtime for x64. Each app keeps its local diary. Use both v0.7.230 builds for report settings transfers.

## Try a report

1. Open **Progress → Reports** on Android or **Tools → Target calendar → Reports** on Windows. Choose **7 days**, **30 days** or **90 days** to compare a range ending today with the preceding period. **Custom** lets you choose two periods of up to 366 days each.
2. Open **Goals & corrections → Daily nutrient targets** on Android or **Daily targets** on Windows. Choose a nutrient, check its unit, set a daily minimum or upper limit, then save. Tap a saved target to edit or remove it. These optional targets apply to report calculations for all dates. Calorie plans, macro targets and Health Advisor settings stay separate.
3. Choose **Daily goals** from the report selector. Start on the latest day with food in the selected range and move between days with the arrows. Compare a measured zero with a missing value. If any portion lacks a value, that nutrient is marked incomplete for the day. Choose **See missing portions** to investigate.
4. Choose **Consistency**. Use the arrows to review blocks of seven days counted back from the end of the selected period. The oldest block may be shorter. Incomplete days and days without food are listed separately and excluded from the success percentage.
5. **Food ideas** shows up to three previous portions for a complete day below a minimum. It checks earlier entries from both report periods, ranks known positive values by closeness to the gap and keeps one example per name. It skips limits, achieved goals and incomplete totals. Ideas are diary examples only. Check ingredients and your personal restrictions. Nothing is logged automatically.
6. Switch to another report, close it, then reopen it to check the last report and nutrient. The custom date range is temporary.
7. Save a summary PDF. It includes nutrient coverage, plus personal target counts and the latest logged day when available. Individual foods, corrections and history are excluded.

## Try a saved correction

1. Open **Missing data**, choose a nutrient and edit a portion. For an existing value use **Correct nutrients** in the diary. Enter the amount for the logged portion, then review it.
2. Select **Offer this correction next time I log this exact portion**. Save, then try the immediate undo. It restores the previous values and rolls back that batch’s history and saved rule. Save the correction again for the remaining checks.
3. Log the same food individually with the same name, unit, quantity and original nutrient values. Choose whether to use the correction. A different portion or changed original nutrition should produce no match. A portion without a recorded serving cannot be remembered. Bulk logging, copying days and importing entries do not automatically apply saved rules.
4. In **Goals & corrections** review **Saved corrections** and **Edit history**. Removing a saved rule stops future offers. Removing a history item leaves logged values alone. Each device retains up to 500 saved corrections and 500 recent manual edits.

## Transfer or recover

- For a manual settings transfer, open **Goals & corrections → Windows transfer** on Android or **Android transfer** on Windows. Enter a passphrase of 12–256 characters and export the encrypted **.ccreports** file. Copy it to the other device, enter the same passphrase and review the file. The preview includes the last report, selected nutrient, targets and saved corrections with food names. Cancel to keep local settings or confirm to replace them together. There is no automatic merge or background upload.
- Use the existing diary transfer separately to move corrected diary entries. A settings file does not contain diary entries or edit history.
- A full local backup includes the preferences and history. Check the Android restore preview for all three counts. Test restore with a spare diary. Android upgrades its database to schema 42 and accepts supported older backups, including v0.7.220. Keep a pre-upgrade backup if you may return to an older app.
