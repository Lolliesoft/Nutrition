using Android.Gms.Extensions;
using Android.Graphics;
using Xamarin.Google.MLKit.Vision.Common;
using Xamarin.Google.MLKit.Vision.Text;
using Xamarin.Google.MLKit.Vision.Text.Latin;
using RecognizedText = Xamarin.Google.MLKit.Vision.Text.Text;

namespace CalorieContext.Mobile;

internal static class AndroidNutritionLabelScanner
{
    internal static Task<NutritionLabelDraft?> ScanAsync(bool takePhoto) =>
        AndroidFoodPhoto.ReadAsync(takePhoto, 2800, ReadAsync);

    private static async Task<NutritionLabelDraft> ReadAsync(Bitmap bitmap, int rotation)
    {
        using var input = InputImage.FromBitmap(bitmap, rotation);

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
