using Android.Graphics;
using Java.Nio;
using Xamarin.TensorFlow.Lite;

namespace CalorieContext.Mobile;

internal static class AndroidDishSearch
{
    internal static Task<string[]?> FindAsync(bool camera) =>
        AndroidFoodPhoto.ReadAsync(camera, 1280, ClassifyAsync);

    // AndroidFoodPhoto has already handled EXIF mirroring and dispatched off the UI thread.
    private static async Task<string[]> ClassifyAsync(Bitmap photo, int rotation)
    {
        const int side = PhotoFoodSearch.Side;
        using var square = Bitmap.CreateBitmap(side, side, Bitmap.Config.Argb8888!)!;
        using var canvas = new Canvas(square);
        using var paint = new Android.Graphics.Paint(PaintFlags.FilterBitmap);
        canvas.Translate(side / 2f, side / 2f);
        canvas.Rotate(rotation);
        float scale = side / (float)Math.Min(photo.Width, photo.Height);
        canvas.Scale(scale, scale);
        canvas.DrawBitmap(photo, -photo.Width / 2f, -photo.Height / 2f, paint);

        var pixels = new int[side * side];
        square.GetPixels(pixels, 0, side, 0, 0, side, side);
        using var input = Direct(pixels.Length * 3);
        input.Put(PhotoFoodSearch.Rgb(pixels));
        input.Rewind();
        using var output = Direct(PhotoFoodSearch.Classes);
        using var model = Direct(PhotoFoodSearch.ModelBytes);
        await LoadModelAsync(model);
        using var engine = new Interpreter(model);
        try
        {
            engine.Run(input, output);
        }
        finally { engine.Close(); }

        var scores = new byte[PhotoFoodSearch.Classes];
        output.Rewind();
        output.Get(scores);
        using var stream = await FileSystem.OpenAppPackageFileAsync("aiy-food-v1.en.txt");
        using var reader = new StreamReader(stream);
        var labels = (await reader.ReadToEndAsync()).Split('\n');
        return PhotoFoodSearch.Suggestions(labels, scores);
    }

    private static ByteBuffer Direct(int size) => ByteBuffer.AllocateDirect(size)!.Order(ByteOrder.NativeOrder()!)!;

    private static async Task LoadModelAsync(ByteBuffer model)
    {
        // Read straight from the APK on demand. Avoid a second copy in the diary or cache.
        using var stream = await FileSystem.OpenAppPackageFileAsync("aiy-food-v1.tflite");
        byte[] buffer = new byte[64 * 1024];
        int remaining = PhotoFoodSearch.ModelBytes;
        while (remaining > 0)
        {
            int read = stream.Read(buffer, 0, Math.Min(buffer.Length, remaining));
            if (read == 0) throw new InvalidDataException("Incomplete food model.");
            model.Put(buffer, 0, read);
            remaining -= read;
        }
        model.Rewind();
    }
}
