using Android.Graphics;
using AndroidX.ExifInterface.Media;
using Path = System.IO.Path;

namespace CalorieContext.Mobile;

// Open one user-selected image. The label reader and recipe editor share the same
// downsampling, EXIF orientation and temporary FileProvider capture path.
internal static class AndroidFoodPhoto
{
    internal static async Task<T?> ReadAsync<T>(bool takePhoto, int maximumSide, Func<Bitmap, int, Task<T>> read) where T : class
    {
        if (Platform.CurrentActivity is not MainActivity activity) return null;
        if (!takePhoto)
        {
            using var uri = await activity.PickDocumentAsync(["image/*"]);
            if (uri is null) return null;
            return await Task.Run(() => DecodeAsync(() => activity.ContentResolver?.OpenInputStream(uri)
                ?? throw new IOException("The selected photo could not be opened."), maximumSide, read));
        }

        if (await Permissions.RequestAsync<Permissions.Camera>() != PermissionStatus.Granted)
            throw new PermissionException("Camera access is required to take a photo.");
        var directory = Directory.CreateDirectory(Path.Combine(FileSystem.CacheDirectory, "nutrition-label-photos"));
        string path = Path.Combine(directory.FullName, $"{Guid.NewGuid():N}.jpg");
        try
        {
            using (File.Create(path)) { }
            if (!await activity.CaptureFoodPhotoAsync(path)) return null;
            return await Task.Run(() => DecodeAsync(() => File.OpenRead(path), maximumSide, read));
        }
        finally
        {
            try { File.Delete(path); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    private static async Task<T> DecodeAsync<T>(Func<Stream> open, int maximumSide, Func<Bitmap, int, Task<T>> read)
    {
        using var bounds = new BitmapFactory.Options { InJustDecodeBounds = true };
        using (var stream = open()) BitmapFactory.DecodeStream(stream, null, bounds)?.Dispose();
        if (bounds.OutWidth <= 0 || bounds.OutHeight <= 0)
            throw new InvalidDataException("Choose a readable photo.");

        int sample = 1;
        while (Math.Max(bounds.OutWidth, bounds.OutHeight) / sample > maximumSide) sample *= 2;
        int rotation = 0;
        bool flip = false;
        using (var stream = open())
        {
            try
            {
                using var metadata = new ExifInterface(stream);
                rotation = metadata.RotationDegrees;
                flip = metadata.IsFlipped;
            }
            catch (Java.IO.IOException) { }
        }

        using var imageStream = open();
        using var options = new BitmapFactory.Options { InSampleSize = sample };
        using var bitmap = BitmapFactory.DecodeStream(imageStream, null, options)
            ?? throw new InvalidDataException("The selected photo could not be decoded.");
        using var reflection = new Matrix();
        if (flip) reflection.SetScale(-1, 1);
        using var mirrored = flip ? Bitmap.CreateBitmap(bitmap, 0, 0, bitmap.Width, bitmap.Height, reflection, false) : null;
        return await read(mirrored ?? bitmap, rotation);
    }

    internal static Task<RecipePhoto?> RecipeAsync(bool capture) =>
        ReadAsync(capture, RecipePhoto.LargestSide * 2, (image, degrees) =>
        {
            using var matrix = new Matrix();
            matrix.SetRotate(degrees);
            using var rotated = degrees == 0 ? null : Bitmap.CreateBitmap(image, 0, 0, image.Width, image.Height, matrix, true);
            var source = rotated ?? image;
            return Task.FromResult(new RecipePhoto(Encode(source, RecipePhoto.LargestSide, RecipePhoto.MaxBytes),
                Encode(source, RecipePhoto.PreviewSide, RecipePhoto.MaxPreviewBytes)));
        });

    private static byte[] Encode(Bitmap source, int side, int limit)
    {
        double scale = side / (double)Math.Max(source.Width, source.Height);
        using var smaller = scale >= 1 ? null : Bitmap.CreateScaledBitmap(source, Math.Max(1, (int)(source.Width * scale)),
            Math.Max(1, (int)(source.Height * scale)), true);
        foreach (int quality in new[] { 84, 70, 55, 40 })
        {
            using var output = new MemoryStream();
            if ((smaller ?? source).Compress(Bitmap.CompressFormat.Jpeg!, quality, output) && output.Length <= limit)
                return output.ToArray();
        }
        throw new InvalidDataException("Choose a smaller photo.");
    }

    internal static ImageSource Source(byte[] jpeg) => ImageSource.FromStream(() => new MemoryStream(jpeg, writable: false));
}
