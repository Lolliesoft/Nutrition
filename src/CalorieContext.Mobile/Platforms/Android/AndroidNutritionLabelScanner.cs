using Android.Gms.Extensions;
using Android.Graphics;
using AndroidX.ExifInterface.Media;
using Microsoft.Maui.ApplicationModel;
using Xamarin.Google.MLKit.Vision.Common;
using Xamarin.Google.MLKit.Vision.Text;
using Xamarin.Google.MLKit.Vision.Text.Latin;
using Path = System.IO.Path;
using RecognizedText = Xamarin.Google.MLKit.Vision.Text.Text;

namespace CalorieContext.Mobile;

internal static class AndroidNutritionLabelScanner
{
    private const int MaximumImageSide = 2800;

    internal static async Task<NutritionLabelDraft?> ScanAsync(bool takePhoto)
    {
        if (Platform.CurrentActivity is not MainActivity activity)
            return null;

        if (!takePhoto)
        {
            using var uri = await activity.PickDocumentAsync(["image/*"]);
            if (uri is null)
                return null;
            return await Task.Run(() => ReadAsync(() => Task.FromResult(activity.ContentResolver?.OpenInputStream(uri)
                ?? throw new IOException("The selected photo could not be opened."))));
        }

        if (await Permissions.RequestAsync<Permissions.Camera>() != PermissionStatus.Granted)
            throw new PermissionException("Camera access is required to take a label photo.");

        var directory = Directory.CreateDirectory(Path.Combine(FileSystem.CacheDirectory, "nutrition-label-photos"));
        string path = Path.Combine(directory.FullName, $"{Guid.NewGuid():N}.jpg");
        try
        {
            using (File.Create(path)) { }
            if (!await activity.CaptureNutritionLabelPhotoAsync(path))
                return null;
            return await Task.Run(() => ReadAsync(() => Task.FromResult<Stream>(File.OpenRead(path))));
        }
        finally
        {
            try { File.Delete(path); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    private static async Task<NutritionLabelDraft> ReadAsync(Func<Task<Stream>> openPhoto)
    {
        using var bounds = new BitmapFactory.Options { InJustDecodeBounds = true };
        using (var stream = await openPhoto())
            BitmapFactory.DecodeStream(stream, null, bounds)?.Dispose();
        if (bounds.OutWidth <= 0 || bounds.OutHeight <= 0)
            throw new InvalidDataException("The selected file could not be opened as an image.");

        int sample = 1;
        while (Math.Max(bounds.OutWidth, bounds.OutHeight) / sample > MaximumImageSide)
            sample *= 2;

        int rotation = 0;
        bool flip = false;
        using (var stream = await openPhoto())
        {
            try
            {
                using var metadata = new ExifInterface(stream);
                rotation = metadata.RotationDegrees;
                flip = metadata.IsFlipped;
            }
            catch (Java.IO.IOException) { }
        }

        using var imageStream = await openPhoto();
        using var options = new BitmapFactory.Options { InSampleSize = sample };
        using var bitmap = BitmapFactory.DecodeStream(imageStream, null, options)
            ?? throw new InvalidDataException("The selected photo could not be decoded.");
        using var reflection = new Matrix();
        if (flip)
            reflection.SetScale(-1, 1);
        using var mirrored = flip ? Bitmap.CreateBitmap(bitmap, 0, 0, bitmap.Width, bitmap.Height, reflection, false) : null;
        using var input = InputImage.FromBitmap(mirrored ?? bitmap, rotation);

        using var recognizer = TextRecognition.GetClient(TextRecognizerOptions.DefaultOptions);
        try
        {
            using var request = recognizer.Process(input);
            using var result = await request.AsAsync<RecognizedText>();
            var words = new List<NutritionLabelWord>();
            foreach (var block in result.TextBlocks)
            foreach (var line in block.Lines)
            foreach (var element in line.Elements)
            {
                using var box = element.BoundingBox;
                if (box is not null)
                    words.Add(new(element.Text, box.Left, box.Top, box.Right, box.Bottom, element.Confidence));
            }
            return NutritionLabelReader.Read(words);
        }
        finally { recognizer.Close(); }
    }
}
