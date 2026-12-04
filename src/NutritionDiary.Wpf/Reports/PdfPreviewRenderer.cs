using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.ComponentModel;
using Windows.Data.Pdf;
using Windows.Storage.Streams;

namespace NutritionDiary.Wpf;

internal enum PdfReply : byte { Failed, Ready, PasswordRequired }
internal sealed record PdfRaster(byte[] Data, double Width);

internal sealed class PdfPreviewRenderer : IDisposable
{
    private readonly Process process;
    private readonly BinaryReader read;
    private readonly BinaryWriter write;

    internal PdfPreviewRenderer()
    {
        var start = new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "CalorieContext.exe"))
        {
            UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden,
            RedirectStandardInput = true, RedirectStandardOutput = true
        };
        start.ArgumentList.Add(PdfRenderWorker.Argument);
        process = Process.Start(start) ?? throw new IOException("The PDF preview could not start.");
        read = new(process.StandardOutput.BaseStream);
        write = new(process.StandardInput.BaseStream);
    }

    internal Task<(PdfReply Reply, uint Pages)> OpenAsync(byte[] bytes, string? password) => Task.Run(() =>
    {
        write.Write(bytes.Length);
        write.Write(password ?? "");
        write.Write(bytes);
        write.Flush();
        var reply = (PdfReply)read.ReadByte();
        return (reply, reply == PdfReply.Ready ? read.ReadUInt32() : 0);
    });

    internal Task<PdfRaster> RenderAsync(uint pageNumber) => Task.Run(() =>
    {
        write.Write((int)pageNumber);
        write.Flush();
        if (read.ReadByte() != (byte)PdfReply.Ready)
            throw new IOException("The Windows PDF viewer couldn't open this page.");
        double width = read.ReadDouble();
        int size = read.ReadInt32();
        if (size is < 1 or > PdfRenderWorker.MaximumRasterSize) throw new IOException("The PDF preview returned an invalid image.");
        byte[] image = read.ReadBytes(size);
        if (image.Length != size) throw new IOException("The PDF preview stopped before the page was ready.");
        return new PdfRaster(image, width);
    });

    public void Dispose()
    {
        // The renderer owns only memory and pipes. Its lifetime ends with the preview, even if Windows PDF is still releasing resources.
        try
        {
            if (!process.HasExited) process.Kill();
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception) { }
        finally
        {
            read.Dispose();
            try { write.Dispose(); }
            catch (IOException) { }
            finally { process.Dispose(); }
        }
    }
}

internal static class PdfRenderWorker
{
    internal const string Argument = "--caloriecontext-pdf-preview";
    internal const int MaximumRasterSize = 32 * 1024 * 1024;
    private const int WrongPassword = unchecked((int)0x8007052B);

    internal static async Task RunAsync()
    {
        using var input = new BinaryReader(Console.OpenStandardInput());
        using var output = new BinaryWriter(Console.OpenStandardOutput());
        using var stream = new InMemoryRandomAccessStream();
        PdfDocument document;
        try
        {
            int length = input.ReadInt32();
            if (length is < 1 or > 50 * 1024 * 1024) throw new IOException("Invalid attachment size.");
            string password = input.ReadString();
            byte[] bytes = input.ReadBytes(length);
            if (bytes.Length != length) throw new EndOfStreamException();
            using (var writer = new DataWriter(stream))
            {
                writer.WriteBytes(bytes);
                await writer.StoreAsync();
                writer.DetachStream();
            }
            stream.Seek(0);
            document = password.Length == 0 ? await PdfDocument.LoadFromStreamAsync(stream)
                : await PdfDocument.LoadFromStreamAsync(stream, password);
            if (document.PageCount == 0) throw new IOException("This PDF has no pages.");
        }
        catch (Exception error) when (IsPdfError(error))
        {
            try
            {
                output.Write((byte)(error.HResult == WrongPassword ? PdfReply.PasswordRequired : PdfReply.Failed));
                output.Flush();
            }
            catch (IOException) { }
            return;
        }

        try
        {
            output.Write((byte)PdfReply.Ready);
            output.Write(document.PageCount);
            output.Flush();
            while (true)
            {
                int index = input.ReadInt32();
                if (index < 0 || index >= document.PageCount) return;
                PdfRaster result;
                try { result = await RasterizeAsync(document, (uint)index); }
                catch (Exception error) when (IsPdfError(error))
                {
                    output.Write((byte)PdfReply.Failed);
                    output.Flush();
                    continue;
                }
                output.Write((byte)PdfReply.Ready);
                output.Write(result.Width);
                output.Write(result.Data.Length);
                output.Write(result.Data);
                output.Flush();
            }
        }
        catch (IOException) { }
    }

    private static async Task<PdfRaster> RasterizeAsync(PdfDocument document, uint index)
    {
        using var page = document.GetPage(index);
        var size = page.Size;
        if (!double.IsFinite(size.Width) || !double.IsFinite(size.Height) || size.Width <= 0 || size.Height <= 0)
            throw new IOException("This PDF page has an invalid size.");
        double scale = 2400 / Math.Max(size.Width, size.Height);
        using var imageStream = new InMemoryRandomAccessStream();
        await page.RenderToStreamAsync(imageStream, new PdfPageRenderOptions
        {
            DestinationWidth = (uint)Math.Max(1, Math.Round(size.Width * scale)),
            DestinationHeight = (uint)Math.Max(1, Math.Round(size.Height * scale)),
            BackgroundColor = new Windows.UI.Color { A = 255, R = 255, G = 255, B = 255 }
        });
        if (imageStream.Size > MaximumRasterSize) throw new IOException("The PDF preview image is too large.");
        imageStream.Seek(0);
        using var source = imageStream.AsStreamForRead();
        var image = new byte[checked((int)imageStream.Size)];
        source.ReadExactly(image);
        return new(image, size.Width);
    }

    private static bool IsPdfError(Exception error) => error is COMException or IOException or ArgumentException or
        NotSupportedException or InvalidOperationException or UnauthorizedAccessException;
}
