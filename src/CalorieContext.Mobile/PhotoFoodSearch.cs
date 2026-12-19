namespace CalorieContext.Mobile;

// The AIY LiteRT file uses uint8 RGB input and uint8 probabilities in steps of 1/256.
// Keep the model output separate from food records and their nutrition.
internal static class PhotoFoodSearch
{
    internal const int Side = 192;
    internal const int Classes = 2024;
    internal const int ModelBytes = 21_151_551;

    internal static byte[] Rgb(int[] pixels)
    {
        var bytes = new byte[pixels.Length * 3];
        int index = 0;
        foreach (int pixel in pixels)
        {
            bytes[index++] = (byte)(pixel >> 16);
            bytes[index++] = (byte)(pixel >> 8);
            bytes[index++] = (byte)pixel;
        }
        return bytes;
    }

    internal static string[] Suggestions(string[] labels, byte[] scores)
    {
        if (labels.Length != Classes || scores.Length != Classes || labels[0] != "__background__")
            throw new InvalidDataException("Unexpected food model labels.");

        // Decline a diffuse result, background or an unmapped top class. Lower ranked
        // alternatives are choices for the same dish, never separate foods to log.
        bool Named(int i) => i > 0 && !string.IsNullOrWhiteSpace(labels[i]) && !labels[i].StartsWith('/');
        int best = Array.IndexOf(scores, scores.Max());
        if (scores[best] < 52 || !Named(best)) return [];
        return Enumerable.Range(1, Classes - 1)
            .Where(i => scores[i] >= 13 && Named(i))
            .OrderByDescending(i => scores[i])
            .Select(i => labels[i].Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(3).ToArray();
    }
}
