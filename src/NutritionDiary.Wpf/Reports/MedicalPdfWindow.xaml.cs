using System.Globalization;
using System.IO;
using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;

namespace NutritionDiary.Wpf;

internal sealed partial class MedicalPdfWindow : Window
{
    private readonly Store store;
    private readonly MedicalDocument attachment;
    private byte[]? data;
    private PdfPreviewRenderer? pdf;
    private uint pageCount;
    private uint pageIndex;
    private double pageWidth;
    private bool busy;
    private bool closed;

    internal MedicalPdfWindow(Window owner, Store store, MedicalDocument attachment)
    {
        this.store = store;
        this.attachment = attachment;
        InitializeComponent();
        Owner = owner;
        MaxHeight = SystemParameters.WorkArea.Height;
        MaxWidth = SystemParameters.WorkArea.Width;
        DocumentTitle.Text = attachment.Title;
    }

    private async void Preview_Loaded(object sender, RoutedEventArgs e)
    {
        Loaded -= Preview_Loaded;
        await OpenAsync(null);
    }

    private async void Unlock_Click(object sender, RoutedEventArgs e)
    {
        string password = PdfPassword.Password;
        PdfPassword.Clear();
        await OpenAsync(password);
    }

    private Task OpenAsync(string? password) => InPreviewAsync("Opening PDF…", async () =>
    {
        data ??= ReadAttachment();
        pdf = new PdfPreviewRenderer();
        var (reply, pages) = await pdf.OpenAsync(data, password);
        if (closed) return;
        if (reply != PdfReply.Ready)
        {
            ReleaseRenderer();
            if (reply != PdfReply.PasswordRequired) throw new IOException("The Windows PDF viewer couldn't open this document.");
            PasswordPanel.Visibility = Visibility.Visible;
            PdfStatus.Text = "Enter the document password to open this PDF.";
            PdfPassword.Focus();
            return;
        }
        data = null;
        pageCount = pages;
        PasswordPanel.Visibility = Visibility.Collapsed;
        await RenderPageAsync(0);
    });

    private byte[] ReadAttachment()
    {
        var bytes = new byte[checked((int)attachment.Bytes)];
        using var output = new MemoryStream(bytes, writable: true);
        store.CopyMedicalDocument(attachment, output);
        return bytes;
    }

    private async void Previous_Click(object sender, RoutedEventArgs e)
    {
        if (pageIndex > 0) await GoToPageAsync(pageIndex - 1);
    }

    private async void Next_Click(object sender, RoutedEventArgs e) => await GoToPageAsync(pageIndex + 1);

    private async void PageBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        if (uint.TryParse(PageBox.Text, out uint page) && page > 0 && page <= pageCount)
            await GoToPageAsync(page - 1);
        else
        {
            UpdateButtons();
            PdfStatus.Text = "Enter a page number from the document.";
        }
    }

    private Task GoToPageAsync(uint index) => pdf is not null && index < pageCount
        ? InPreviewAsync("Loading page…", () => RenderPageAsync(index)) : Task.CompletedTask;

    private async Task RenderPageAsync(uint index)
    {
        var raster = await pdf!.RenderAsync(index);
        if (closed) return;
        using var stream = new MemoryStream(raster.Data, writable: false);
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.StreamSource = stream;
        image.EndInit();
        image.Freeze();
        pageIndex = index;
        pageWidth = raster.Width;
        PageImage.Source = image;
        ApplyZoom();
        PdfScroll.ScrollToTop();
        var status = $"Page {index + 1:N0} of {pageCount:N0}";
        AutomationProperties.SetName(PageImage, status);
        PdfStatus.Text = status;
    }

    private async Task InPreviewAsync(string status, Func<Task> work)
    {
        if (busy || closed) return;
        busy = true;
        PdfStatus.Text = status;
        UpdateButtons();
        try { await work(); }
        catch (Exception ex) when (ex is Win32Exception or ArgumentException or NotSupportedException ||
            HealthRecordEdit.IsRecordError(ex))
        {
            if (!closed) PdfStatus.Text = ex.Message;
        }
        finally
        {
            busy = false;
            if (!closed) UpdateButtons();
        }
    }

    private void UpdateButtons()
    {
        uint pages = pageCount;
        PageBox.Text = pages == 0 ? "" : (pageIndex + 1).ToString(CultureInfo.CurrentCulture);
        PageTotal.Text = pages == 0 ? "" : $"of {pages:N0}";
        PageBox.IsEnabled = ZoomBox.IsEnabled = !busy && pages > 0;
        PreviousPage.IsEnabled = !busy && pageIndex > 0;
        NextPage.IsEnabled = !busy && pageIndex + 1 < pages;
        UnlockPdf.IsEnabled = !busy;
    }

    private void Preview_SizeChanged(object sender, SizeChangedEventArgs e) => ApplyZoom();
    private void Zoom_Changed(object sender, SelectionChangedEventArgs e) => ApplyZoom();

    private void ApplyZoom()
    {
        if (PageImage?.Source is null || ZoomBox.SelectedItem is not ComboBoxItem { Tag: string tag } ||
            !int.TryParse(tag, out int zoom)) return;
        double fit = PdfScroll.ViewportWidth - PageImage.Margin.Left - PageImage.Margin.Right - 2;
        PageImage.Width = zoom == 0 ? Math.Max(1, fit) : Math.Clamp(pageWidth * zoom / 100, 1, 6000);
    }

    protected override void OnClosed(EventArgs e)
    {
        closed = true;
        PdfPassword.Clear();
        PageImage.Source = null;
        ReleaseRenderer();
        data = null;
        base.OnClosed(e);
    }

    private void ReleaseRenderer()
    {
        var previous = pdf;
        pdf = null;
        pageCount = 0;
        previous?.Dispose();
    }
}
