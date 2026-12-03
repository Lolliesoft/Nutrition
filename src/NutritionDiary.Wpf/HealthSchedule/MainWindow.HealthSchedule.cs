using System.Windows;
using System.Windows.Threading;
using Microsoft.Data.Sqlite;

namespace NutritionDiary.Wpf;

public partial class MainWindow
{
    private readonly DispatcherTimer healthReminderTimer = new() { Interval = TimeSpan.FromSeconds(30) };

    private void StartHealthReminders()
    {
        healthReminderTimer.Tick += HealthReminders_Tick;
        RefreshHealthReminders();
        healthReminderTimer.Start();
    }

    private void StopHealthReminders()
    {
        healthReminderTimer.Stop();
        healthReminderTimer.Tick -= HealthReminders_Tick;
    }

    private void HealthReminders_Tick(object? sender, EventArgs e) => RefreshHealthReminders();

    private void RefreshHealthReminders()
    {
        if (!ready || store is null) return;
        int count;
        try { count = store.DueHealthReminders(DateTimeOffset.Now, TimeZoneInfo.Local).Length; }
        catch (SqliteException) { return; }

        HealthReminderButton.Visibility = count > 0 ? Visibility.Visible : Visibility.Collapsed;
        string label = count == 0 ? "" : count == 1 ? "1 health reminder due" : $"{count:N0} health reminders due";
        if (HealthReminderText.Text != label) HealthReminderText.Text = label;
    }

    private void HealthSchedule_Click(object sender, RoutedEventArgs e) => OpenHealthSchedule(HealthScheduleView.Month);
    private void HealthReminders_Click(object sender, RoutedEventArgs e) => OpenHealthSchedule(HealthScheduleView.Reminders);

    private void OpenHealthSchedule(HealthScheduleView view)
    {
        if (!ready) return;
        Run(() =>
        {
            var date = view == HealthScheduleView.Reminders ? DateTime.Today : Day.SelectedDate ?? DateTime.Today;
            new HealthScheduleWindow(this, S, DateOnly.FromDateTime(date), view).ShowDialog();
            RefreshHealthReminders();
        });
    }
}
