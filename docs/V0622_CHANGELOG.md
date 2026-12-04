# CalorieContext v0.6.22 — Calendar connection recovery

Open **Tools → Health schedule → Calendar sync…**. The browser acknowledges receipt of the sign-in response. CalorieContext displays **Connected** after it verifies a saved calendar or creates **CalorieContext Health**. With a one-time appointment selected, **Share selected event** becomes available when the connection is ready.

- Google can permit browser sign-in before the Calendar API is enabled. If CalorieContext says the **Google Calendar API** is disabled, open **Google Calendar API settings…**, select the Cloud project that owns the desktop client, and enable the API. Return to CalorieContext and choose **Finish connecting**. [Google’s API setup guide](https://developers.google.com/workspace/guides/enable-apis)
- A completed sign-in is saved with Windows encryption while calendar creation is pending. **Finish connecting** resumes setup, and **Sign in again…** is available if the authorization has expired. **Disconnect** clears a pending sign-in from this Windows profile.
- The dialog remembers its last status for each provider until CalorieContext closes. The status can distinguish Google’s disabled-API and missing-permission responses from errors during browser sign-in.

[Calendar sync workflow and provider setup](V0621_CHANGELOG.md)
