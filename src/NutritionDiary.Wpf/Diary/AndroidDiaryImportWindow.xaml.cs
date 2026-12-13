using System.ComponentModel;
using System.IO;
using System.Security.Cryptography;
using System.Windows;
using CalorieContext.Core;
using Microsoft.Data.Sqlite;

namespace NutritionDiary.Wpf;

internal partial class AndroidDiaryImportWindow : Window
{
    private readonly AndroidDiaryImport importer;
    private readonly string path;
    private readonly bool encrypted;
    private readonly EncryptedDiaryFile.LockedDiary? sharedFile;
    private AndroidDiaryFile? file;
    private ReviewItem[] items = [];
    private IReadOnlyDictionary<Guid, AndroidDiaryChoice>? choices;
    private WaterDiaryChange[] water = [];
    private IReadOnlyDictionary<DateOnly, WaterDiaryChoice>? waterChoices;
    private DiaryNoteChange[] notes = [];
    private IReadOnlyDictionary<DateOnly, DiaryNoteChoice>? noteChoices;
    private WeightDiaryChange[] weights = [];
    private IReadOnlyDictionary<DateOnly, WeightDiaryChoice>? weightChoices;
    private bool busy;

    internal AndroidDiaryImportResult Result { get; private set; }

    internal AndroidDiaryImportWindow(Window owner, AndroidDiaryImport importer, string path, bool encrypted = false,
        EncryptedDiaryFile.LockedDiary? sharedFile = null)
    {
        this.importer = importer;
        this.path = path;
        this.encrypted = encrypted;
        this.sharedFile = sharedFile;
        InitializeComponent();
        Owner = owner;
        if (encrypted)
        {
            Title = "CalorieContext — Import encrypted diary";
            Heading.Text = "Import encrypted diary";
            Review.Visibility = Visibility.Collapsed;
            UnlockPanel.Visibility = Visibility.Visible;
            Passphrase.MaxLength = EncryptedDiaryFile.MaximumPassphraseLength;
        }
        Loaded += LoadPreview;
    }

    private string? SharedFingerprint => sharedFile?.Fingerprint;

    private async void LoadPreview(object sender, RoutedEventArgs e)
    {
        Loaded -= LoadPreview;
        if (encrypted)
            Passphrase.Focus();
        else
            await LoadFile();
    }

    private async void Unlock_Click(object sender, RoutedEventArgs e)
    {
        if (busy) return;
        string passphrase = Passphrase.Password;
        if (!EncryptedDiaryFile.CanUnlock(passphrase))
        {
            Status.Text = "Enter the passphrase for the diary file.";
            Passphrase.Focus();
            return;
        }
        Passphrase.Clear();
        await LoadFile(passphrase);
        if (UnlockPanel.IsVisible) Passphrase.Focus();
    }

    private async Task LoadFile(string? passphrase = null)
    {
        SetBusy(true, encrypted ? "Unlocking diary…" : "Reading the Android diary file…");
        try
        {
            var snapshot = await Task.Run(() =>
            {
                var transfer = passphrase is null ? AndroidDiaryFile.Read(path) : ReadEncrypted(passphrase);
                return (File: transfer, Preview: importer.PreviewTransfer(transfer, SharedFingerprint));
            });
            UnlockPanel.Visibility = Visibility.Collapsed;
            ShowPreview(snapshot.File, snapshot.Preview);
        }
        catch (Exception error) when (IsImportError(error))
        {
            SetBusy(false, error is InvalidDataException ? error.Message : "The diary file could not be opened. Try again.");
        }
    }

    private AndroidDiaryFile ReadEncrypted(string passphrase)
    {
        if (sharedFile is not null)
            return sharedFile.Unlock(DiaryTransferSource.Android, passphrase);
        using var input = File.OpenRead(path);
        return EncryptedDiaryFile.Read(input, DiaryTransferSource.Android, passphrase);
    }

    private void ShowPreview(AndroidDiaryFile snapshot, AndroidDiaryTransferPreview preview)
    {
        var previous = items.ToDictionary(item => item.Food.Id);
        bool includeWater = !ReferenceEquals(file, snapshot) || UseWater.IsChecked == true;
        bool includeNotes = !ReferenceEquals(file, snapshot) || UseNotes.IsChecked == true;
        bool includeWeights = !ReferenceEquals(file, snapshot) || UseWeights.IsChecked == true;
        file = snapshot;
        choices = null;
        water = preview.Water;
        waterChoices = null;
        notes = preview.Notes;
        noteChoices = null;
        weights = preview.Weights;
        weightChoices = null;
        DateRange.Text = new ReportRange(file.Start, file.End).Label;
        items = preview.Foods.Select(row => new ReviewItem(row)
        {
            Include = previous.TryGetValue(row.Food.Id, out var item) && item.Disposition == row.Disposition
                ? item.Include : row.Disposition == AndroidDiaryDisposition.Ready
        }).ToArray();
        Review.ItemsSource = items;
        Review.Visibility = items.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        MatchNote.Visibility = VisibleIf(AndroidDiaryDisposition.PossibleMatch);
        LinkNote.Visibility = VisibleIf(AndroidDiaryDisposition.LinkExisting);
        ChangeNote.Visibility = ReviewButton.Visibility = VisibleIf(AndroidDiaryDisposition.NeedsReview);
        WaterSection.Visibility = snapshot.Water.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        WaterActions.Visibility = water.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        UseWater.IsChecked = water.Length > 0 && includeWater;
        NotesSection.Visibility = snapshot.Notes.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        NotesActions.Visibility = notes.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        UseNotes.IsChecked = notes.Length > 0 && includeNotes;
        WeightsSection.Visibility = snapshot.Weights.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        WeightsActions.Visibility = weights.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        UseWeights.IsChecked = weights.Length > 0 && includeWeights;
        SetBusy(false);
        ShowSelection();

        Visibility VisibleIf(AndroidDiaryDisposition disposition) =>
            items.Any(item => item.Disposition == disposition) ? Visibility.Visible : Visibility.Collapsed;
    }

    private void InclusionChanged(object sender, RoutedEventArgs e) => ShowSelection();

    private void Review_Click(object sender, RoutedEventArgs e)
    {
        if (busy) return;
        var changes = items.Select(item => item.Change).OfType<AndroidDiaryChange>().ToArray();
        if (changes.Length == 0) return;

        var dialog = new AndroidDiaryReviewWindow(this, changes, choices, (Review.SelectedItem as ReviewItem)?.Food.Id);
        if (dialog.ShowDialog() != true) return;

        choices = dialog.Choices;
        ShowSelection();
    }

    private void ReviewWater_Click(object sender, RoutedEventArgs e)
    {
        if (busy || water.Length == 0)
            return;
        var dialog = new WaterDiaryReviewWindow(this, water, waterChoices);
        if (dialog.ShowDialog() != true)
            return;
        waterChoices = dialog.Choices;
        ShowSelection();
    }

    private void ReviewNotes_Click(object sender, RoutedEventArgs e)
    {
        if (busy || notes.Length == 0)
            return;
        var dialog = new DiaryNoteReviewWindow(this, notes, noteChoices);
        if (dialog.ShowDialog() != true)
            return;
        noteChoices = dialog.Choices;
        ShowSelection();
    }

    private void ReviewWeights_Click(object sender, RoutedEventArgs e)
    {
        if (busy || weights.Length == 0)
            return;
        var dialog = new WeightDiaryReviewWindow(this, weights, weightChoices);
        if (dialog.ShowDialog() != true)
            return;
        weightChoices = dialog.Choices;
        ShowSelection();
    }

    private async void Import_Click(object sender, RoutedEventArgs e)
    {
        if (busy || file is not { } snapshot)
            return;
        var selection = items.Where(item => item.CanInclude && item.Include).Select(item => item.Food.Id).ToHashSet();
        var decisions = choices;
        var waterDecisions = waterChoices;
        bool includeWater = IncludeWater;
        var noteDecisions = noteChoices;
        bool includeNotes = IncludeNotes;
        var weightDecisions = IncludeWeights ? weightChoices : null;
        if (!CanApply(selection.Count))
            return;

        SetBusy(true, includeWater || includeNotes || weightDecisions is not null ? "Applying diary choices…" : "Importing food entries…");
        try
        {
            Result = await Task.Run(() => importer.Apply(snapshot, selection, decisions, SharedFingerprint,
                includeWater, waterDecisions, includeNotes, noteDecisions, weightDecisions));
            SetBusy(false);
            DialogResult = true;
        }
        catch (AndroidDiaryReviewRequiredException)
        {
            try
            {
                var updated = await Task.Run(() => importer.PreviewTransfer(snapshot, SharedFingerprint));
                ShowPreview(snapshot, updated);
                Status.Text = "The Windows diary changed. Review the refreshed preview before applying your choices.";
            }
            catch (Exception error) when (IsImportError(error))
            {
                file = null;
                SetBusy(false, "The Windows diary could not be compared. Reopen the Android file to try again.");
            }
        }
        catch (Exception error) when (IsImportError(error))
        {
            SetBusy(false, "The import could not be completed. Your diary is unchanged. Try again.");
        }
    }

    private void SetBusy(bool value, string? message = null)
    {
        busy = value;
        CloseButton.IsEnabled = Review.IsEnabled = !value;
        UnlockPanel.IsEnabled = !value;
        ReviewButton.IsEnabled = !value && file is not null;
        WaterActions.IsEnabled = !value;
        NotesActions.IsEnabled = !value;
        WeightsActions.IsEnabled = !value;
        ImportButton.IsEnabled = CanApply(items.Count(item => item.CanInclude && item.Include));
        Progress.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
        if (message is not null)
            Status.Text = message;
    }

    private bool IncludeWater => water.Length > 0 && UseWater.IsChecked == true;
    private bool IncludeNotes => notes.Length > 0 && UseNotes.IsChecked == true;
    private bool IncludeWeights => weights.Length > 0 && UseWeights.IsChecked == true;

    private bool CanApply(int selected) => !busy && file is not null &&
        (selected > 0 || choices is { Count: > 0 } || IncludeWater || IncludeNotes || IncludeWeights) &&
        (!IncludeWater || waterChoices is not null) && (!IncludeNotes || noteChoices is not null) &&
        (!IncludeWeights || weightChoices is not null) &&
        (choices is not null || items.All(item => item.Change is null));

    private void ShowSelection()
    {
        int selected = items.Count(item => item.CanInclude && item.Include);
        int existing = items.Count(item => item.Disposition == AndroidDiaryDisposition.AlreadyInWindows);
        int possible = items.Count(item => item.Disposition == AndroidDiaryDisposition.PossibleMatch);
        int linkable = items.Count(item => item.Disposition == AndroidDiaryDisposition.LinkExisting);
        int reviewed = items.Count(item => item.Disposition == AndroidDiaryDisposition.Reviewed);
        int changes = items.Count(item => item.Change is not null);
        int selectedLinks = items.Count(item => item.Disposition == AndroidDiaryDisposition.LinkExisting && item.Include);
        Status.Text = items.Length == 0 ? "This file contains no food entries."
            : $"{selected:N0} selected • {existing:N0} already in Windows • {possible:N0} possible {(possible == 1 ? "match" : "matches")}" +
                (linkable > 0 ? $" • {linkable:N0} can link" : "") + (reviewed > 0 ? $" • {reviewed:N0} already reviewed" : "") +
                (changes > 0 ? choices is null ? $" • {changes:N0} to review" : $" • {changes:N0} choices ready" : "");
        WaterNote.Text = water.Length == 0 ? "The water totals match your diary."
            : waterChoices is null ? $"{water.Length:N0} water {(water.Length == 1 ? "day" : "days")} to review"
            : $"{waterChoices.Values.Count(choice => choice.UseIncoming):N0} use Android · {waterChoices.Values.Count(choice => !choice.UseIncoming):N0} keep Windows";
        NotesStatus.Text = notes.Length == 0 ? "The notes match your diary."
            : noteChoices is null ? $"{notes.Length:N0} diary {(notes.Length == 1 ? "note" : "notes")} to review"
            : $"{noteChoices.Values.Count(choice => choice.UseIncoming):N0} use Android · {noteChoices.Values.Count(choice => !choice.UseIncoming):N0} keep Windows";
        WeightsStatus.Text = weights.Length == 0 ? "The weight check-ins match your diary."
            : weightChoices is null ? $"{weights.Length:N0} weight {(weights.Length == 1 ? "check-in" : "check-ins")} to review"
            : $"{weightChoices.Values.Count(choice => choice.UseIncoming):N0} use Android · {weightChoices.Values.Count(choice => !choice.UseIncoming):N0} keep Windows";
        ImportButton.Content = IncludeWeights ? selected == 0 && changes == 0 && !IncludeWater && !IncludeNotes
            ? "_Apply weight choices" : "_Apply selected"
            : IncludeNotes ? selected == 0 && changes == 0 && !IncludeWater ? "_Apply note choices" : "_Apply selected"
            : IncludeWater ? selected == 0 && changes == 0 ? "_Apply water choices" : "_Apply selected"
            : changes > 0 ? selected == 0 ? "_Apply diary choices" : "_Apply selected"
            : selected > 0 && selected == selectedLinks ? "_Link selected"
            : selectedLinks > 0 ? "_Apply selected" : "_Import selected";
        ImportButton.IsEnabled = CanApply(selected);
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (busy) e.Cancel = true;
        if (!e.Cancel) Passphrase.Clear();
    }

    private static bool IsImportError(Exception error) => error is IOException or UnauthorizedAccessException
        or InvalidDataException or SqliteException or FormatException or CryptographicException or PlatformNotSupportedException;

    internal static string FormatPortion(string serving, double quantity) => serving == "g" ? $"{quantity:0.####} g"
        : quantity == 1 ? serving : $"{quantity:0.####} × {serving}";

    private sealed class ReviewItem(AndroidDiaryPreviewRow row)
    {
        internal AndroidDiaryFood Food => row.Food;
        internal AndroidDiaryDisposition Disposition => row.Disposition;
        internal AndroidDiaryChange? Change => row.Change;
        public bool CanInclude => row.CanInclude;
        public bool Include { get; set; }
        public string IncludeLabel => $"{(Disposition == AndroidDiaryDisposition.LinkExisting ? "Link" : "Include")} {Food.Name} on {Date} for {Meal}";
        public string Date => Food.Day.ToString("d");
        public string Meal => Food.Meal;
        public string Name => Food.Name;
        public string Portion => FormatPortion(Food.Serving, Food.Quantity);
        public string Calories => Food.Nutrition.Calories?.ToString("0.##") ?? "—";
        public string Status => Disposition switch
        {
            AndroidDiaryDisposition.AlreadyInWindows => "Already in Windows",
            AndroidDiaryDisposition.PossibleMatch => "Possible match",
            AndroidDiaryDisposition.LinkExisting => "Link existing",
            AndroidDiaryDisposition.NeedsReview => "Review change",
            AndroidDiaryDisposition.Reviewed => "Already reviewed",
            _ => "Ready"
        };
    }
}
