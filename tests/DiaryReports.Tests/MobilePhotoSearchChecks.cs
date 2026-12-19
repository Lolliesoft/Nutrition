using CalorieContext.Mobile;
using System.IO.Compression;
using System.Security.Cryptography;

internal static class MobilePhotoSearchChecks
{
    private static void Check(bool ok, string detail)
    {
        if (!ok) throw new InvalidOperationException("Photo search · " + detail);
    }

    internal static void Run()
    {
        string path = Path.Combine(AppContext.BaseDirectory, "CatalogData", "aiy-food-v1");
        using var model = File.OpenRead(path + ".tflite");
        Check(model.Length == PhotoFoodSearch.ModelBytes &&
            Convert.ToHexStringLower(SHA256.HashData(model)) == "03dd6d9129501f97be00775d9e17b5d9ad13be730149352adb8f4ca953b7a650",
            "versioned AIY model must match dimensions, quantization and labels");
        using var archive = new ZipArchive(model, ZipArchiveMode.Read);
        using var original = new StreamReader(archive.GetEntry("probability-labels-en.txt")!.Open());
        string text = File.ReadAllText(path + ".en.txt");
        Check(text == original.ReadToEnd(), "model and English label order");
        string[] labels = text.Split('\n');
        var scores = new byte[PhotoFoodSearch.Classes];
        int waffle = Array.IndexOf(labels, "Waffle"), pancake = Array.IndexOf(labels, "Pancake");
        int unknown = Array.FindIndex(labels, name => name.StartsWith('/'));
        scores[waffle] = 30;
        Check(PhotoFoodSearch.Suggestions(labels, scores).Length == 0, "low scores");
        scores[pancake] = 114;
        scores[unknown] = 42;
        scores[0] = 20;
        Check(PhotoFoodSearch.Suggestions(labels, scores).SequenceEqual(["Pancake", "Waffle"]), "ranked dish names only");
        scores[0] = 122;
        Check(PhotoFoodSearch.Suggestions(labels, scores).Length == 0, "background wins");
        scores[unknown] = 124;
        Check(PhotoFoodSearch.Suggestions(labels, scores).Length == 0, "unknown wins");
        Array.Clear(scores);
        string[] examples = ["Lasagna", "lasagna", "Pasta", "Ravioli", "Gnocchi", "Soup"];
        Array.Copy(examples, 0, labels, 1, examples.Length);
        for (int i = 1; i <= examples.Length; i++) scores[i] = (byte)(70 - 10 * i);
        Check(PhotoFoodSearch.Suggestions(labels, scores).SequenceEqual(["Lasagna", "Pasta", "Ravioli"]), "limit and deduplicate");
        Check(PhotoFoodSearch.Rgb([unchecked((int)0xff12a3eb), 0x7f010203]).SequenceEqual(new byte[] { 18, 163, 235, 1, 2, 3 }),
            "ARGB to RGB");
        try
        {
            PhotoFoodSearch.Suggestions(labels[1..], scores);
            throw new InvalidOperationException("Invalid model labels were accepted.");
        }
        catch (InvalidDataException) { }
        Console.WriteLine("Android offline dish search passed for model, labels, pixels, ranked suggestions and weak or unknown results.");
    }
}
