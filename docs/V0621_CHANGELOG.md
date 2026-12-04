# CalorieContext v0.6.21 — Google Calendar and Outlook sync

Open **Tools → Health schedule → Calendar sync…**. Choose Google Calendar or Microsoft Outlook and sign in with a desktop app registration for that provider. New connections create **CalorieContext Health** in that account. Existing connections use the calendar originally linked. Choose **Sync now** whenever you want to exchange changes.

- To send an existing CalorieContext appointment, select it in the schedule, open **Calendar sync…**, and choose **Share selected event**. By default, the online copy shows its dates and times under **Health appointment**. Check **Include the event title and location** to share those details. Notes, reminders, and linked lab results stay in CalorieContext.
- To create an appointment online, add it to the connected calendar in Google Calendar or Outlook. **Sync now** brings it into the health schedule. You can edit dates and times or remove the linked appointment on either side. If both copies change, choose which version to use or leave it for later.
- Sync supports timed and all-day one-time appointments. Repeating series, events with guests, and online meetings are listed as unsupported. The schedule’s `.ics` import and export are available independently of sync.
- **Stop syncing selected event…** keeps both copies and removes their link. Sharing the appointment again creates a new online copy. **Disconnect** clears the saved authorization from this Windows profile. Sign in again with the same account and registration to resume syncing the saved calendar. Use **Forget connection…** after disconnecting to clear its links and start a new connection.

## Provider setup

### Google Calendar

1. In Google Cloud, set up the app’s OAuth consent screen and enable the Google Calendar API. If the app is in testing, add the account you will sign in with as a test user.
2. Create an OAuth client of type **Desktop app**. Enter its client ID and, if supplied, its desktop client secret in **Calendar sync**.
3. Choose **Sign in in browser…** and grant access to calendars created by the app. Google may require a test app to sign in again when the authorization expires. [Google desktop OAuth](https://developers.google.com/identity/protocols/oauth2/native-app) · [Google Calendar scopes](https://developers.google.com/workspace/calendar/api/auth)

### Microsoft Outlook

1. In Microsoft Entra, register an application for accounts in any organizational directory. To use Outlook.com, choose the option that also includes personal Microsoft accounts.
2. Add a **Mobile and desktop applications** redirect URI of `http://localhost/caloriesoft-calendar/`. Add the Microsoft Graph delegated permission `Calendars.ReadWrite`. A work or school account may need administrator consent.
3. Enter the **Application (client) ID** in **Calendar sync** and choose **Sign in in browser…**. Microsoft grants calendar read/write access at the account level. CalorieContext syncs events in the dedicated calendar it creates. [Microsoft redirect URI registration](https://learn.microsoft.com/en-us/entra/identity-platform/reply-url) · [Microsoft Graph calendar permissions](https://learn.microsoft.com/en-us/graph/api/user-post-calendars?view=graph-rest-1.0)

Each provider uses browser sign-in with a loopback callback and PKCE. Windows encrypts the saved sign-in credentials for the current Windows user.
