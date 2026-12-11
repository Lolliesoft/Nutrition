using System.ComponentModel;
using System.IO;
using System.Windows;
using CalorieContext.Core;
using Microsoft.Data.Sqlite;

namespace NutritionDiary.Wpf;

internal partial class AndroidDiaryImportWindow : Window
{
    private readonly AndroidDiaryImport importer;
    private readonly string path;
    private AndroidDiaryFile? file;
    private ReviewItem[] items = [];
    private IReadOnlyDictionary<Guid, AndroidDiaryChoice>? choices;
    private bool busy;

    internal AndroidDiaryImportResult Result { get; private set; }

    internal AndroidDiaryImportWindow(Window owner, AndroidDiaryImport importer, string path)
    {
        this.importer = importer;
        this.path = path;
        InitializeComponent();
        Owner = owner;
        Loaded += LoadPreview;
    }

    private async void LoadPreview(object sender, RoutedEventArgs e)
    {
        Loaded -= LoadPreview;
        SetBusy(true, "Reading the Android diary file…");
        try
        {
            var snapshot = await Task.Run(() =>
            {
                var transfer = AndroidDiaryFile.Read(path);
                return (File: transfer, Rows: importer.Preview(transfer));
            });
            ShowPreview(snapshot.File, snapshot.Rows);
        }
        catch (Exception error) when (IsImportError(error))
        {
            SetBusy(false, error is InvalidDataException ? error.Message : "The Android diary file could not be opened. Try again.");
        }
    }

    private void ShowPreview(AndroidDiaryFile snapshot, AndroidDiaryPreviewRow[] rows)
    {
        var previous = items.ToDictionary(item => item.Food.Id);
        file = snapshot;
        choices = null;
        DateRange.Text = new ReportRange(file.Start, file.End).Label;
        items = rows.Select(row => new ReviewItem(row)
        {
            Include = previous.TryGetValue(row.Food.Id, out var item) && item.Disposition == row.Disposition
                ? item.Include : row.Disposition == AndroidDiaryDisposition.Ready
        }).ToArray();
        Review.ItemsSource = items;
        MatchNote.Visibility = VisibleIf(AndroidDiaryDisposition.PossibleMatch);
        LinkNote.Visibility = VisibleIf(AndroidDiaryDisposition.LinkExisting);
        ChangeNote.Visibility = ReviewButton.Visibility = VisibleIf(AndroidDiaryDisposition.NeedsReview);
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

    private async void Import_Click(object sender, RoutedEventArgs e)
    {
        if (busy || file is not { } snapshot)
            return;
        var selection = items.Where(item => item.CanInclude && item.Include).Select(item => item.Food.Id).ToHashSet();
        var decisions = choices;
        if (!CanApply(selection.Count))
            return;

        SetBusy(true, "Importing food entries…");
        try
        {
            Result = await Task.Run(() => importer.Apply(snapshot, selection, decisions));
            SetBusy(false);
            DialogResult = true;
        }
        catch (AndroidDiaryReviewRequiredException)
        {
            try
            {
                ShowPreview(snapshot, await Task.Run(() => importer.Preview(snapshot)));
                Status.Text = "The Windows diary changed. Review the refreshed entries before applying your choices.";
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
        ReviewButton.IsEnabled = !value && file is not null;
        ImportButton.IsEnabled = CanApply(items.Count(item => item.CanInclude && item.Include));
        Progress.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
        if (message is not null)
            Status.Text = message;
    }

    private bool CanApply(int selected) => !busy && file is not null &&
        (selected > 0 || choices is { Count: > 0 }) &&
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
        ImportButton.Content = changes > 0 ? selected == 0 ? "_Apply diary choices" : "_Apply selected"
            : selected > 0 && selected == selectedLinks ? "_Link selected"
            : selectedLinks > 0 ? "_Apply selected" : "_Import selected";
        ImportButton.IsEnabled = CanApply(selected);
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (busy) e.Cancel = true;
    }

    private static bool IsImportError(Exception error) => error is IOException or UnauthorizedAccessException
        or InvalidDataException or SqliteException or FormatException;

    internal static string FormatPortion(string serving, double quantity) => serving == "g" ? $"{quantity:0.####} g"
        : quantity == 1 ? serving : $"{quantity:0.####} × {serving}";

    private sealed class ReviewItem(AndroidDiaryPreviewRow row)
    {
        internal AndroidDiaryFood Food => row.Food;
        internal AndroidDiaryDisposition Disposition => row.Disposition;
        internal AndroidDiaryChange? Change => row.Change;
        public bool CanInclude => Disposition is AndroidDiaryDisposition.Ready or AndroidDiaryDisposition.PossibleMatch or AndroidDiaryDisposition.LinkExisting;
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
