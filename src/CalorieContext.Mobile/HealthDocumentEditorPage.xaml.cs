using Microsoft.Data.Sqlite;
using AndroidUri = Android.Net.Uri;

namespace CalorieContext.Mobile;

internal sealed record HealthDocumentSource(string Uri, string FileName, string MimeType);

public partial class HealthDocumentEditorPage : ContentPage
{
    private readonly DiaryStore diary;
    private readonly HealthDocument? original;
    private readonly HealthDocumentSource? source;
    private bool saving;

    internal HealthDocumentEditorPage(DiaryStore diary, DateOnly selected, HealthDocument? original = null,
        HealthDocumentSource? source = null)
    {
        this.diary = diary;
        this.original = original;
        this.source = source;
        InitializeComponent();
        Title = original is null ? "Attach document" : "Edit document details";
        string fileName = original?.FileName ?? source?.FileName ?? throw new ArgumentException("Choose a document.");
        FileName.Text = fileName;
        DocumentTitle.MaxLength = HealthDocument.TitleLimit;
        DocumentTitle.Text = original?.Title ?? Path.GetFileNameWithoutExtension(fileName);
        var date = (original?.Day ?? selected).ToDateTime(TimeOnly.MinValue);
        if (date < DocumentDate.MinimumDate)
            DocumentDate.MinimumDate = date;
        if (date > DocumentDate.MaximumDate)
            DocumentDate.MaximumDate = date;
        DocumentDate.Date = date;
    }

    protected override bool OnBackButtonPressed() => saving || base.OnBackButtonPressed();

    private async void SaveClicked(object? sender, EventArgs e)
    {
        if (saving)
            return;
        if (DocumentDate.Date is not DateTime date || string.IsNullOrWhiteSpace(DocumentTitle.Text))
        {
            ShowStatus("Enter the document title and date.");
            return;
        }

        var day = DateOnly.FromDateTime(date);
        string title = DocumentTitle.Text;
        string cache = FileSystem.CacheDirectory;
        saving = true;
        SaveButton.IsEnabled = Form.IsEnabled = false;
        NavigationPage.SetHasBackButton(this, false);
        Status.IsVisible = false;
        try
        {
            await Task.Run(() =>
            {
                if (original is not null)
                    diary.UpdateHealthDocument(original, day, title);
                else if (source is not null)
                {
                    using var uri = AndroidUri.Parse(source.Uri) ?? throw new IOException("The selected document is unavailable.");
                    using var input = AndroidFileDocument.OpenRead(uri);
                    diary.AddHealthDocument(day, title, source.FileName, source.MimeType, input, cache);
                }
            });
            if (ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this))
                await Navigation.PopAsync();
            else if (Navigation.NavigationStack.Contains(this))
                Navigation.RemovePage(this);
        }
        catch (Exception error) when (error is ArgumentException or InvalidDataException or InvalidOperationException)
        {
            ShowStatus(error.Message);
        }
        catch (Exception error) when (error is SqliteException or IOException or UnauthorizedAccessException
            or Java.IO.IOException or Java.Lang.SecurityException)
        {
            ShowStatus("The document could not be saved. Try opening the file again or check available storage.");
        }
        finally
        {
            saving = false;
            SaveButton.IsEnabled = Form.IsEnabled = true;
            NavigationPage.SetHasBackButton(this, true);
        }
    }

    private void ShowStatus(string text)
    {
        Status.Text = text;
        Status.IsVisible = true;
        SemanticScreenReader.Default.Announce(text);
    }
}
