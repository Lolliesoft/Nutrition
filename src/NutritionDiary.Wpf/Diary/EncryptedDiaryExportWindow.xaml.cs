using System.ComponentModel;
using System.IO;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using CalorieContext.Core;
using Microsoft.Data.Sqlite;
using Microsoft.Win32;

namespace NutritionDiary.Wpf;

internal partial class EncryptedDiaryExportWindow : Window
{
    private readonly AndroidDiaryImport transfer;
    private readonly string? sharedFolder;
    private readonly DateOnly day;
    private (DateTime? From, DateTime? Through)? diaryDates;
    private bool busy;

    internal EncryptedDiaryExportWindow(Window owner, AndroidDiaryImport transfer, DateOnly selectedDay, string? sharedFolder = null)
    {
        this.transfer = transfer;
        this.sharedFolder = sharedFolder;
        day = selectedDay;
        InitializeComponent();
        Owner = owner;
        if (sharedFolder is not null)
        {
            Title = "CalorieContext — Send diary";
            Heading.Text = "Send diary";
            SaveButton.Content = "_Send diary";
        }
        From.SelectedDate = ReportRange.EndingOn(selectedDay, 7).Start.ToDateTime(TimeOnly.MinValue);
        Through.SelectedDate = selectedDay.ToDateTime(TimeOnly.MinValue);
        Passphrase.MaxLength = ConfirmPassphrase.MaxLength = EncryptedDiaryFile.MaximumPassphraseLength;
        PassphraseHint.Text = EncryptedDiaryFile.PassphraseHint;
        ContentsMode.ItemsSource = DiaryExportContent.Options;
        ContentsMode.SelectedIndex = 0;
    }

    internal string? SavedContents { get; private set; }

    private DiaryExportContent ContentToSend => ContentsMode.SelectedItem as DiaryExportContent ?? DiaryExportContent.Options[0];

    private void Contents_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (DateFields is null || SaveButton is null) return;
        var selection = ContentToSend;
        DateFields.Visibility = selection.HasDateRange ? Visibility.Visible : Visibility.Collapsed;
        if ((selection.IncludeMealDrafts || selection.IncludeCalendar) && diaryDates is null)
        {
            diaryDates = (From.SelectedDate, Through.SelectedDate);
            var range = ReportRange.StartingOn(day, selection.IncludeCalendar ? 28 : 7);
            From.SelectedDate = range.Start.ToDateTime(TimeOnly.MinValue);
            Through.SelectedDate = range.End.ToDateTime(TimeOnly.MinValue);
        }
        else if (!selection.IncludeMealDrafts && !selection.IncludeCalendar && diaryDates is { } dates)
        {
            (From.SelectedDate, Through.SelectedDate) = dates;
            diaryDates = null;
        }
        Instructions.Text = selection.IncludeCalendar && selection.IncludeTemplates
                ? "Send custom days, complete weeks and all saved templates in one file. Review the dates and counts before sending." :
                selection.IncludeCalendar ? "Send custom days and complete weeks, including water goals. Profile defaults stay on each device." :
            selection.IncludeTemplates ? "Send reusable target templates. This leaves scheduled dates unchanged." :
            selection.IncludeMealDrafts ? "Choose the dates with the drafts you want to send." :
            selection.IncludeSavedMeals ? "Saved meals carry each food’s recorded portion and nutrition." :
            selection.IncludeCustomFoods ? "This sends the foods saved in Custom Foods." :
            selection.IncludeDiary ? "The date range applies to diary records." : "Daily targets reflect your current settings.";
        string contents = selection.IncludeCalendar && selection.IncludeTemplates ? "target plan" : selection.IncludeCalendar ? "schedule" : selection.IncludeTemplates ? "templates" :
            selection.IncludeMealDrafts ? "meal drafts" : selection.IncludeSavedMeals ? "saved meals" :
            selection.IncludeCustomFoods ? "custom foods" : selection.IncludeDiary ? "diary" : "daily targets";
        SaveButton.Content = selection.IncludeCalendar || selection.IncludeTemplates ? "_Review target export…" :
            sharedFolder is null ? $"_Save encrypted {contents}…" : $"_Send {contents}";
        Status.Text = "";
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (busy) return;
        var selection = ContentToSend;
        DateOnly from = day, through = day;
        if (selection.HasDateRange)
        {
            if (From.SelectedDate is not DateTime first || Through.SelectedDate is not DateTime last || first > last)
            {
                Status.Text = "Choose an end date on or after the start date.";
                return;
            }
            from = DateOnly.FromDateTime(first);
            through = DateOnly.FromDateTime(last);
        }
        string passphrase = Passphrase.Password;
        if (!EncryptedDiaryFile.CanProtect(passphrase))
        {
            Status.Text = EncryptedDiaryFile.PassphraseHint;
            Passphrase.Focus();
            return;
        }
        if (!string.Equals(passphrase, ConfirmPassphrase.Password, StringComparison.Ordinal))
        {
            Status.Text = "The two passphrases must match.";
            ConfirmPassphrase.Focus();
            return;
        }
        AndroidDiaryFile? reviewed = null;
        if (selection.IncludeCalendar || selection.IncludeTemplates)
        {
            SetBusy(true);
            try
            {
                var preview = await Task.Run(() => transfer.PreviewCalendarExport(from, through, selection));
                if (MessageBox.Show(this, preview.Summary, sharedFolder == null ? "Continue to save?" : "Send to shared folder?",
                    MessageBoxButton.OKCancel, MessageBoxImage.Question, MessageBoxResult.Cancel) != MessageBoxResult.OK)
                {
                    Status.Text = "Export canceled. Nothing was sent.";
                    return;
                }
                reviewed = preview.File;
            }
            catch (Exception error) when (error is SqliteException or IOException or InvalidDataException or UnauthorizedAccessException)
            {
                Status.Text = error is InvalidDataException ? error.Message : "Could not read the target calendar. Try again.";
                return;
            }
            finally { SetBusy(false); }
        }
        string? fileName = null;
        if (sharedFolder is null)
        {
            var picker = new SaveFileDialog
            {
                Title = "Save encrypted diary", Filter = "CalorieContext encrypted diary (*.ccdiary)|*.ccdiary",
                FileName = "CalorieContext-Windows" + EncryptedDiaryFile.Extension, DefaultExt = EncryptedDiaryFile.Extension
            };
            if (picker.ShowDialog(this) != true) return;
            fileName = picker.FileName;
        }

        Passphrase.Clear();
        ConfirmPassphrase.Clear();
        SetBusy(true);
        Status.Text = "Preparing encrypted diary…";
        try
        {
            SavedContents = await Task.Run(() =>
            {
                var diary = reviewed ?? transfer.ReadForExport(from, through, selection.IncludeTargets, selection.IncludeDiary,
                    selection.IncludeCustomFoods, selection.IncludeSavedMeals, selection.IncludeMealDrafts, selection.IncludeCalendar, selection.IncludeTemplates);
                if (!diary.HasContents)
                    return null;
                string destination = fileName ?? Path.Combine(sharedFolder!,
                    SharedDiaryExchange.CreateFileName(DiaryTransferSource.Windows, DateTimeOffset.UtcNow));
                ReportExport.SaveFile(destination, stream =>
                    EncryptedDiaryFile.Write(stream, diary, DiaryTransferSource.Windows, passphrase));
                return diary.DescribeContents();
            });
            if (SavedContents is null)
                Status.Text = selection.IncludeCalendar ? "There are no custom targets in this range." :
                    selection.IncludeTemplates ? "Save a target template first." :
                    selection.IncludeMealDrafts ? "There are no Meal Planner drafts to send in this date range." :
                    selection.IncludeSavedMeals ? "There are no saved meals to send." :
                    selection.IncludeCustomFoods ? "There are no custom foods to send." : "There are no diary records to send in this date range.";
        }
        catch (InvalidDataException error)
        {
            Status.Text = error.Message;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or SqliteException
            or CryptographicException or PlatformNotSupportedException or FormatException)
        {
            Status.Text = sharedFolder is null ? "The encrypted diary file could not be saved. Try again or choose another folder."
                : "The diary file could not be sent. Check that the shared folder is available and try again.";
        }
        finally { SetBusy(false); }
        if (SavedContents is not null) DialogResult = true;
    }

    private void SetBusy(bool value)
    {
        busy = value;
        Fields.IsEnabled = SaveButton.IsEnabled = CancelButton.IsEnabled = !value;
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (busy) e.Cancel = true;
        if (!e.Cancel)
        {
            Passphrase.Clear();
            ConfirmPassphrase.Clear();
        }
    }
}
