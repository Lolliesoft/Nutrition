using System.IO;
using System.Windows;
using System.Windows.Controls;
using CalorieContext.Core;
using Microsoft.Data.Sqlite;
using Microsoft.Win32;

namespace NutritionDiary.Wpf;

internal partial class ReportSettingsWindow : Window
{
    private readonly ReportStorage storage;
    private ReportPreferences data;
    private ReportPreferences? incoming;
    private CorrectionNote[] notes = [];
    private bool transferring;

    internal ReportSettingsWindow(Window? owner, SqliteConnection database)
    {
        storage = new ReportStorage(database);
        data = storage.Read();
        InitializeComponent();
        Owner = owner;
        SavedHelp.Text = ReportStorage.SavedHelp;
        HistoryHelp.Text = ReportStorage.HistoryHelp;
        TransferHelp.Text = ReportStorage.TransferHelp;
        Field.ItemsSource = NutritionField.Food.Skip(4).Select(f => $"{f.Name} ({f.Unit})").ToArray();
        Field.SelectedIndex = 0;
        Reload();
        Closing += (_, e) => e.Cancel = transferring;
    }

    private void Reload()
    {
        notes = storage.History();
        Goals.ItemsSource = data.Goals.Select(g => $"{g.Nutrient.Name}    ·    {g.Label}").ToArray();
        Saved.ItemsSource = data.Saved.Select(f => f.Description).ToArray();
        History.ItemsSource = notes.Select(n => n.Caption).ToArray();
        incoming = null;
        Preview.Text = "On this PC\n" + data.Summary();
        Replace.Visibility = Visibility.Collapsed;
        LoadAmount();
    }

    private void LoadAmount()
    {
        if (Field.SelectedIndex < 0) return;
        var nutrient = NutritionField.Food[4 + Field.SelectedIndex];
        var goal = data.Goals.FirstOrDefault(g => g.Field == nutrient.Index);
        Amount.Text = goal?.Amount.ToString("G") ?? "";
        Kind.SelectedIndex = goal?.Maximum == true ? 1 : 0;
        Unit.Text = $"Daily ({nutrient.Unit})";
        Remove.IsEnabled = goal != null;
    }

    private void SelectField(object sender, SelectionChangedEventArgs e) => LoadAmount();
    private void SelectGoal(object sender, SelectionChangedEventArgs e)
    {
        if (Goals.SelectedIndex < 0) return;
        Field.SelectedIndex = data.Goals[Goals.SelectedIndex].Field - 4;
        LoadAmount();
    }

    private void Run(Action work)
    {
        try { work(); }
        catch (Exception error) when (error is ArgumentException or SqliteException or IOException or InvalidDataException or InvalidOperationException)
        {
            Status.Text = error is ArgumentException or InvalidOperationException ? error.Message :
                "Couldn’t save this change. Reopen the report settings and try again.";
        }
    }

    private void SaveSettings(ReportPreferences next, string message)
    {
        data = storage.Save(next, data);
        Reload();
        Status.Text = message;
    }

    private void Save_Click(object sender, RoutedEventArgs e) => Run(() =>
        SaveSettings(data.WithGoal(4 + Field.SelectedIndex, Amount.Text, Kind.SelectedIndex == 1), "Daily target saved."));

    private void Remove_Click(object sender, RoutedEventArgs e) => Run(() =>
        SaveSettings(data.WithoutGoal(4 + Field.SelectedIndex), "Target removed."));

    private bool Confirm(string text, string title) => MessageBox.Show(this, text, title,
        MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;

    private void Forget_Click(object sender, RoutedEventArgs e) => Run(() =>
    {
        if (Saved.SelectedIndex < 0) { Status.Text = "Select a saved correction."; return; }
        var fix = data.Saved[Saved.SelectedIndex];
        if (Confirm(fix.Description, "Stop offering this correction?"))
            SaveSettings(data with { Saved = data.Saved.Where(f => f != fix).ToArray() }, "Saved correction removed.");
    });

    private void History_Click(object sender, RoutedEventArgs e) => Run(() =>
    {
        if (History.SelectedIndex < 0) { Status.Text = "Select a history item."; return; }
        var item = notes[History.SelectedIndex];
        if (!Confirm(item.Caption, "Remove from history only?")) return;
        storage.Forget(item);
        Reload();
        Status.Text = "History item removed. Diary values are unchanged.";
    });

    private async void Transfer_Click(object sender, RoutedEventArgs e)
    {
        if (transferring) return;
        incoming = null;
        Replace.Visibility = Visibility.Collapsed;
        Preview.Text = "On this PC\n" + data.Summary();
        string pass = Password.Password;
        if (!EncryptedDiaryFile.CanProtect(pass)) { Status.Text = EncryptedDiaryFile.PassphraseHint; return; }
        const string filter = "CalorieContext report settings (*.ccreports)|*.ccreports|All files (*.*)|*.*";
        try
        {
            transferring = true;
            Options.IsEnabled = false;
            if (sender == Export)
            {
                var save = new SaveFileDialog { Filter = filter, DefaultExt = ReportPreferences.Extension,
                    FileName = "CalorieContext-Windows" + ReportPreferences.Extension };
                if (save.ShowDialog(this) != true) return;
                Password.Clear();
                Status.Text = "Preparing encrypted settings…";
                await Task.Run(() =>
                {
                    using var output = new MemoryStream();
                    data.Export(output, DiaryTransferSource.Windows, pass);
                    File.WriteAllBytes(save.FileName, output.ToArray());
                });
                Status.Text = "Saved. On Android choose Reports → Goals & corrections → Windows transfer.";
            }
            else
            {
                var open = new OpenFileDialog { Filter = filter };
                if (open.ShowDialog(this) != true) return;
                Password.Clear();
                Status.Text = "Reading Android settings…";
                incoming = await Task.Run(() =>
                {
                    using var input = File.OpenRead(open.FileName);
                    return ReportPreferences.Import(input, DiaryTransferSource.Android, pass);
                });
                Preview.Text = "From Android\n" + incoming.Describe();
                Replace.Visibility = Visibility.Visible;
                Status.Text = "Review the incoming settings before replacing local settings.";
            }
        }
        catch (Exception error) when (error is ArgumentException or IOException or UnauthorizedAccessException or
            InvalidDataException or InvalidOperationException or System.Security.Cryptography.CryptographicException)
        {
            Status.Text = error is InvalidDataException ? error.Message : "Couldn’t transfer settings. Check the file, location and passphrase.";
        }
        finally { transferring = false; Options.IsEnabled = true; }
    }

    private void Replace_Click(object sender, RoutedEventArgs e) => Run(() =>
    {
        if (incoming != null && Confirm(ReportStorage.ReplaceHelp, "Replace report settings?"))
            SaveSettings(incoming, "Report settings imported.");
    });
}
