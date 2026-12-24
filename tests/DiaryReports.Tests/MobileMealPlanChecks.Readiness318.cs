using CalorieContext.Core;
using CalorieContext.Mobile;

internal static partial class MobileMealPlanChecks
{
    private static void CheckReadiness318(string folder, DateOnly day)
    {
        Require(DashboardSettings.HeaderPresentation(384, 1) == (true, 21d)
            && DashboardSettings.HeaderPresentation(384, 1.18) == (false, 19d)
            && DashboardSettings.HeaderPresentation(329, 1.18) == (false, 17d),
            "The header makes room for the brand by dropping the edit caption on narrow or enlarged layouts.");
        Require(DashboardSettings.LinkPresentation(DashboardLinkStyle.Standard, 360, 1) == DashboardLinkPresentation.Both
            && DashboardSettings.LinkPresentation(DashboardLinkStyle.Standard, 295, 1) == DashboardLinkPresentation.Text
            && DashboardSettings.LinkPresentation(DashboardLinkStyle.Standard, 280, 1.6) == DashboardLinkPresentation.Icons
            && DashboardSettings.LinkPresentation(DashboardLinkStyle.Icons, 420, 1) == DashboardLinkPresentation.Icons,
            "Shortcut presentation follows available space, type scale and explicit icon preferences.");

        var grams = new RecipeIngredient("Oats", 90, null, null, new Nutrition(300, 12, 55, null));
        var servings = grams with { Amount = 1, Serving = "1 bowl", Unit = PortionUnit.Servings };
        Require(FoodPreferences.ScaleOnce(grams, .5) is { Amount: 45, Nutrition.Calories: 150, Nutrition.Fat: null }
            && FoodPreferences.ScaleOnce(servings, 2) is { Amount: 2, Nutrition.Calories: 600, Unit: PortionUnit.Servings }
            && grams.Amount == 90 && servings.Amount == 1 && FoodPreferences.ScaleOnce(grams, 0) == null,
            "Temporary portions scale nutrients in the current unit and preserve unknowns.");
        DiaryEntry[] latest = [new(1, day, "Lunch", "Banana bread", 100, null, new(150, 4, 30, 2)),
            new(2, day, "Breakfast", "Banana", 120, null, new(102, 1, 20, 0)),
            new(3, day, "Dinner", "Banana bread", 60, null, new(90, 2, 18, 1))];
        Require(FoodSearchHistory.Matches(latest, "banana", i => i).Select(i => i.Id).SequenceEqual([2L, 1L, 3L])
            && FoodSearchHistory.Matches(latest, "", i => i).SequenceEqual(latest),
            "An exact repeat ranks first while ties and unfiltered results retain their original order.");

        const string upc = "036000291452";
        const string other = "4006381333931";
        var prior = GlobalTradeItemNumber.Normalize(upc);
        Require(BarcodeLookup.SelectFrame([null, "999", upc, "0" + upc], null) == (upc, null)
            && BarcodeLookup.SelectFrame([upc, other], null) is (null, not null)
            && BarcodeLookup.SelectFrame([other, upc], prior) is (null, not null)
            && BarcodeLookup.SelectFrame(["0" + upc], prior) is (null, not null)
            && BarcodeLookup.SelectFrame([other], prior) == (other, null)
            && BarcodeLookup.SelectFrame(["12345678", null], prior) == (null, null),
            "Camera frames distinguish equivalent, duplicate, invalid and conflicting product codes.");
        var compact = new WidgetInstance(1, HomeWidgetKind.Compact, 180, 110);
        var quick = new WidgetInstance(2, HomeWidgetKind.Quick, 230, 70);
        var hidden = new WidgetOptions { Totals = false, Water = false };
        var scan = new WidgetOptions { Actions = [WidgetAction.Scan], Totals = true };
        Require(WidgetOptions.Requirements([(compact, hidden), (quick, scan)]) == (false, false)
            && WidgetOptions.Requirements([(compact, hidden), (quick, new())]) == (false, true)
            && WidgetOptions.Requirements([(quick, scan), (compact, hidden with { Totals = true })]) == (true, true),
            "Only the data required by installed widget instances is requested.");
        CheckWidgets380(folder, day);
        Require(ReviewPeriod.Week(new(2027, 1, 1), ReviewWeek.Monday) == new ReviewPeriod(new(2026, 12, 28), new(2027, 1, 3))
            && ReviewPeriod.Week(day, ReviewWeek.Rolling).Last == day, "Jumping between weeks preserves the week boundary.");

        // Check capacity at both boundaries, including document providers that cannot seek.
        foreach (bool android in new[] { false, true })
        {
            using var source = new MemoryStream(new byte[32000]);
            using var zip = new MemoryStream();
            if (android) DiaryBackupArchive.WriteAndroid(source, zip, DateTimeOffset.UtcNow);
            else DiaryBackupArchive.Write(source, zip, DateTimeOffset.UtcNow);
            using var output = new MemoryStream();
            using var streamed = new StreamingBackup(zip.ToArray());
            RequireThrows<InvalidDataException>(() => BackupInput.Extract(streamed, output, folder, android, () => 0),
                "Insufficient space stops the temporary copy.");
            Require(!File.Exists(Path.Combine(folder, "backup.zip")), "An interrupted picker copy must be removed.");
            using var staged = new StreamingBackup(zip.ToArray());
            RequireThrows<InvalidDataException>(() => BackupInput.Extract(staged, output, folder, android, () => 31999),
                "Uncompressed size must fit even if the archive fits.");
            Require(output.Length == 0 && !File.Exists(Path.Combine(folder, "backup.zip")), "Refuse before writing a partial diary.");
            zip.Position = 0;
            BackupInput.Extract(zip, output, folder, android, () => 32000);
            Require(output.ToArray().SequenceEqual(source.ToArray()), "Allow exact-fit, valid backups of both formats.");
        }
        Console.WriteLine("Android 0.7.318 · adaptive links, food search and portions, camera frames, widget reads, dates and backup storage passed.");
    }

    private sealed class StreamingBackup(byte[] bytes) : MemoryStream(bytes, writable: false)
    {
        public override bool CanSeek => false;
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    }
}
