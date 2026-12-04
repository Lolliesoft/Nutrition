namespace NutritionDiary.Wpf;

internal sealed record HelpTopic(string Section, string Title, string Body);

internal static class HelpTopics
{
    internal static readonly HelpTopic[] All =
    [
        new("Getting started", "Getting around CalorieContext", """
            CalorieContext brings your food diary, nutrition targets, and health records together. The diary is on the left. Choose a library on the Home tab to browse foods, exercises, or saved meals on the right.

            The Diary tab has logging, planning, and reporting commands. The Health tab opens guidance and scheduling. Find backup and restore, updates, Help, About, and Appearance on the App tab.

            Use the date arrows or Calendar to open a different day. Choose Today to return to the current diary. The diary tabs switch between meals, exercise and water, and check-ins.

            Press F1 to return to this guide. Browse Contents by task, look up a topic in Index, or use Search to find words and phrases inside the articles.
            """),
        new("Food and diary", "Find foods and add diary entries", """
            1. Choose Home → Foods. Browse a category or type a food or brand in the search box. Select a catalog source if you want to narrow the results.
            2. Select a food. Choose its serving, enter the quantity, and select a meal or snack. Choose Add to diary. You can also drag a food onto its meal in the diary.
            3. Select an entry in the diary to edit its serving or quantity, move it to another meal, or remove it.

            Right-click a food or press Shift+F10 on it for actions such as favorites, food details, and comparison. Open Diary layout to choose nutrient columns and snack groups.
            """),
        new("Food and diary", "Compare foods and check labels", """
            Right-click a food in the library and choose Compare foods. Change the serving or search for another item to compare the portions you would actually eat.

            In a food's Nutrition Facts, expand Nutrient sources to see where reported amounts came from. A missing amount can differ from a recorded zero. Use Food label to record the current packaging values and ingredients when they are available.

            Use New food to create an entry for a food you can't find. Use the Problem Foods library to review the foods you have marked for your own tolerance.
            """),
        new("Food and diary", "Reuse meals and plan ahead", """
            Open Saved Meals and choose Save from diary to name a meal from the selected day. To reuse it, open the desired date, right-click the saved meal, and select a meal or snack. Use Add to diary to change the portions first.

            Open Meal planner to draft a date. Add foods or saved meals, adjust quantities, and review projected totals against your targets. Drafts are saved by date. Choose Add plan to diary when you're ready to log the draft.
            """),
        new("Food and diary", "Set targets, log activity, and track water", """
            Choose Diary → Targets to set your calorie budget and daily nutrient, exercise, and water goals. The rings show progress as a percentage. The lines below a ring give the recorded amount and how much is left, over budget, or above a minimum.

            Open the Exercise library or use the Exercise & water tab to record activity. Choose the matching entry method, including active Calories or total/unknown Calories. A fixed food budget is the default. Targets lets you choose how much active exercise to credit.

            Use the minus and plus buttons on the Fluid tile to change your water total by one cup. Hover over a target card to read a description of its status.
            """),
        new("Food and diary", "Print, export, and review trends", """
            Use Print diary or press Ctrl+P to preview your diary. Select a date range and the information you want to include. Print it or save it as a PDF.

            Open Charts & reports for summaries across days. Choose a range and a chart or report, then use its export controls. Use Export on the main ribbon to export the selected diary day.
            """),
        new("Health tools", "Use Health Advisor and check-ins", """
            Open Health Advisor to choose which conditions you want to track. Use the Food safety tab to enable dietary and ingredient alerts separately. Open a food's details to check whether a serving fits a daily goal or whether a nutrient amount is missing.

            Record symptoms, fatigue, steps, or weight in Check-ins. Open Health Dashboard to review trends and Food and check-in history to compare dates. For eligible branded foods, expand Recall check in food details and choose Refresh notices.

            The advisor uses the information you've chosen to record. For a food decision, check the actual serving and current package label.
            """),
        new("Health tools", "Record lab results and attach documents", """
            Open Health records to record lab results, medication changes, or documents. Enter the unit reported by your lab, and use the lab's reference range where it is available.

            Drop files onto the Documents tab to attach them. Double-click a PDF to preview it. In a lab report preview, choose View graph to see recorded results over time. Health records also includes a printable lab report.
            """),
        new("Health tools", "Schedule appointments and reminders", """
            Open Tools → Health schedule or use the Health Dashboard shortcut. Select a date and choose New event to add an appointment or reminder. Use the date controls to switch days and the view selector to see a broader range.

            Select an appointment to edit it, export the schedule view, or review its removal. Appointment notes, reminders, and links to lab results are stored in your local diary.
            """),
        new("Health tools", "Connect Google Calendar or Outlook", """
            In Health schedule, select a one-time appointment and choose Calendar sync. Pick a provider and follow the desktop app registration instructions shown in the dialog. For Google, enable the Calendar API in the project that owns the client.

            After signing in through the browser, return to the dialog and wait for Connected. If the dialog offers Finish connecting, use it to retry calendar creation. Once connected, choose Share selected event. The online copy uses a generic title unless you choose to share the title and location.

            Use Sync now to exchange changes with the connected calendar. The link covers selected appointments. Your diary, notes, reminders, and lab links stay on this computer.
            """),
        new("Updates and settings", "Update the application", """
            Choose App → Update app on the ribbon or Tools → Update application. CalorieContext checks its public Windows release feed and shows the version available to install.

            Choose Install and restart to download and verify the Windows package. Updates install under your Windows account in a separate application version folder. Your diary and food catalog continue to open from the usual local data folder. An older shortcut opens the updated version after it has started successfully.

            If the dialog reports that a release or a Windows package is unavailable, check again after the next release is published.
            """),
        new("Updates and settings", "Update the food catalog", """
            Choose App → Update database on the ribbon or Tools → Update database. Select the catalog sources to refresh, such as USDA, Health Canada, UK CoFID, or Australian AFCD. Use the progress in the Food Database Manager to follow the import.

            Close the dialog after an update and choose the matching source in the Foods library to browse its results. Use Update app to check for a new version of CalorieContext itself.
            """),
        new("Updates and settings", "Back up and restore your diary and health records", """
            Open File → Backup and restore or App → Backup and restore. Choose Create backup and save the ZIP somewhere you can reach after a reinstall or from another PC. It contains your food, exercise, and water diary, check-ins, targets, custom foods and exercises, meals, health profile, lab results, medication notes, appointments, and attached documents. Store this file somewhere private.

            Open CalorieContext on the destination PC and choose Restore backup. Select the ZIP and confirm the backup date. Restore replaces the current diary and health records. CalorieContext saves a recovery ZIP under %LOCALAPPDATA%\NutritionDiaryRebuilt\Diary backups before it restarts. Restore that ZIP if you want to return to your previous records.

            Use Update database to refresh the food and exercise catalog after reinstalling. Sign in to Google Calendar or Outlook again to resume syncing linked appointments. Use Export diary as CSV to get a spreadsheet of the selected day's food entries.
            """),
        new("Updates and settings", "Ribbon, appearance, and keyboard shortcuts", """
            Open the down arrow at the right edge of the ribbon or choose View → Ribbon options. Classic places labels under the icons. Simplified uses one row with smaller icons. Open the ellipsis for additional commands if the window is narrow. In tabs-only mode, click a tab to show its commands. In Auto-hide mode, click the upper-right arrow to reveal the ribbon, then use its options arrow and choose Always show ribbon to pin it open. Ctrl+F1 also restores the full ribbon. Click outside the temporary ribbon or press Esc to dismiss it.

            Resize the main window to suit your screen. CalorieContext remembers the size when you close it. The first launch uses up to 1920 × 1080, depending on the space available on your display.

            Choose App → Appearance to switch between Light, Dark, and Windows mode and to preview a color theme. Use the arrow keys to move between choices and Save to keep your selection.

            F1 opens Help. Ctrl+F moves to the library search, and Ctrl+P opens Print diary. In the search box, use Enter to search and Down Arrow to focus the first result. Shift+F10 opens the menu for the selected item.

            Use Alt+F, Alt+E, Alt+V, Alt+T, and Alt+H for the main menus. Use Help → About CalorieContext or App → About to find the installed version.
            """)
    ];
}
