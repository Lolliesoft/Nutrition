using Android.Content;
using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

public partial class HealthDocumentsPage : ContentPage
{
    private readonly DiaryStore diary;
    private readonly DateOnly activeDay;
    private bool busy;
    private int loadVersion;

    internal HealthDocumentsPage(DiaryStore diary, DateOnly activeDay)
    {
        this.diary = diary;
        this.activeDay = activeDay;
        InitializeComponent();
    }

    private bool IsTopPage => ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this);

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await RefreshAsync();
    }

    protected override void OnDisappearing()
    {
        loadVersion++;
        base.OnDisappearing();
    }

    protected override bool OnBackButtonPressed() => busy || base.OnBackButtonPressed();

    private async Task RefreshAsync()
    {
        int request = ++loadVersion;
        try
        {
            var records = await Task.Run(diary.ReadHealthDocuments);
            if (request != loadVersion)
                return;
            Empty.Text = "No health documents attached.";
            Documents.ItemsSource = records;
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            if (request != loadVersion)
                return;
            Empty.Text = "Documents could not load. Reopen this page to try again.";
            Documents.ItemsSource = Array.Empty<HealthDocument>();
        }
    }

    private async void AttachClicked(object? sender, EventArgs e) => await RunAsync(async () =>
    {
        using var picked = await CurrentActivity().PickDocumentAsync();
        if (picked is null || !IsTopPage)
            return;
        var source = await Task.Run(() =>
        {
            string uri = picked.ToString() ?? throw new IOException("The selected document is unavailable.");
            string name = HealthDocument.SafeFileName(AndroidFileDocument.ReadName(picked, "Attachment"));
            return new HealthDocumentSource(uri, name, AndroidFileDocument.ReadHealthDocumentMimeType(picked, name));
        });
        if (IsTopPage)
            await Navigation.PushAsync(new HealthDocumentEditorPage(diary, activeDay, source: source));
    }, "The selected document could not be read. Choose it again to retry.");

    private async void OpenClicked(object? sender, EventArgs e)
    {
        if (sender is not Button { CommandParameter: HealthDocument document })
            return;
        await RunAsync(async () =>
        {
            var folder = Directory.CreateDirectory(Path.Combine(FileSystem.CacheDirectory, "health-previews", Guid.NewGuid().ToString("N")));
            string file = Path.Combine(folder.FullName, document.FileName);
            try
            {
                await Task.Run(() =>
                {
                    using var output = File.Open(file, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                    diary.CopyHealthDocument(document, output);
                });
                if (IsTopPage)
                    await CurrentActivity().ViewHealthDocumentAsync(file,
                        AndroidFileDocument.ResolveHealthDocumentMimeType(document.FileName, document.MimeType));
            }
            finally
            {
                try { folder.Delete(recursive: true); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }, "Android could not open this document. Use Save a copy to choose a location for it.");
    }

    private async void OptionsClicked(object? sender, EventArgs e)
    {
        if (sender is not Button { CommandParameter: HealthDocument document })
            return;
        await RunAsync(async () =>
        {
            string? choice = await DisplayActionSheetAsync(document.Title, "Close", "Remove document", "Save a copy", "Edit details");
            if (choice == "Save a copy")
                await SaveCopyAsync(document);
            else if (choice == "Edit details")
                await Navigation.PushAsync(new HealthDocumentEditorPage(diary, document.Day, original: document));
            else if (choice == "Remove document" &&
                     await DisplayAlertAsync("Remove document?", $"Remove {document.Title} from Health Records?", "Remove", "Cancel"))
            {
                await Task.Run(() => diary.DeleteHealthDocument(document));
                await RefreshAsync();
                ShowStatus("Document removed.");
            }
        }, "The document could not be updated. Try again.");
    }

    private async Task SaveCopyAsync(HealthDocument document)
    {
        string cache = Path.Combine(FileSystem.CacheDirectory, $"health-copy-{Guid.NewGuid():N}.tmp");
        using var snapshot = new FileStream(cache, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None,
            bufferSize: 65536, options: FileOptions.DeleteOnClose);
        await Task.Run(() => diary.CopyHealthDocument(document, snapshot));
        if (!IsTopPage)
            return;
        using var destination = await CurrentActivity().CreateDocumentAsync(document.FileName,
            AndroidFileDocument.ResolveHealthDocumentMimeType(document.FileName, document.MimeType));
        if (destination is null)
            return;
        await Task.Run(() => AndroidFileDocument.Save(destination, snapshot));
        ShowStatus("Document copy saved.");
    }

    private async Task RunAsync(Func<Task> action, string failure)
    {
        if (busy)
            return;
        busy = true;
        AttachButton.IsEnabled = Documents.IsEnabled = false;
        Status.IsVisible = false;
        NavigationPage.SetHasBackButton(this, false);
        try { await action(); }
        catch (Exception error) when (error is InvalidDataException or InvalidOperationException) { ShowStatus(error.Message); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or SqliteException or ActivityNotFoundException
            or Java.IO.IOException or Java.Lang.SecurityException or Java.Lang.IllegalArgumentException) { ShowStatus(failure); }
        finally
        {
            busy = false;
            AttachButton.IsEnabled = Documents.IsEnabled = true;
            NavigationPage.SetHasBackButton(this, true);
        }
    }

    private static MainActivity CurrentActivity() => Platform.CurrentActivity as MainActivity
        ?? throw new IOException("Android's file picker is unavailable.");

    private void ShowStatus(string text)
    {
        if (!IsTopPage)
            return;
        Status.Text = text;
        Status.IsVisible = true;
        SemanticScreenReader.Default.Announce(text);
    }
}
