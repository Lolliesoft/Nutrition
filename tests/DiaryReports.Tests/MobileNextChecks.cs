using System.Net;
using System.Text;
using CalorieContext.Mobile;
using Microsoft.Data.Sqlite;

internal static class MobileNextChecks
{
    private static readonly DateOnly Day = new(2026, 12, 15);

    internal static async Task RunAsync()
    {
        CheckReminders();
        CheckWeight();
        var draft = await CheckImportsAsync();
        var folder = Directory.CreateTempSubdirectory("CalorieContext-recipes-");
        try
        {
            var store = new DiaryStore(Path.Combine(folder.FullName, "diary.sqlite"));
            CheckDashboardAndShopping(store);
            CheckBackup(store, folder.FullName, draft);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            folder.Delete(recursive: true);
        }
    }

    private static void CheckReminders()
    {
        var utc = TimeZoneInfo.Utc;
        var start = new DateTimeOffset(2026, 12, 14, 20, 0, 0, TimeSpan.Zero);
        var plan = new FastingPlan(new(20, 0), new(8, 0), true, start.AddMinutes(-2));
        var end = start.AddHours(12);
        var at = end.AddMinutes(-15);
        Require(plan.CheckAdvanceReminder(start.AddMinutes(-1), utc, null).NextAlert == at &&
            plan.CheckAdvanceReminder(start, utc, null).NextAlert == at, "Arm before and during overnight fast");
        var result = plan.CheckAdvanceReminder(at, utc, at);
        Require(result.EndingSoon == end && result.NextAlert == at.AddDays(1) &&
            plan.CheckAdvanceReminder(at, utc, result.NextAlert).EndingSoon is null &&
            plan.CheckAdvanceReminder(at.AddMinutes(2), utc, at).EndingSoon == end &&
            plan.CheckAdvanceReminder(end, utc, at).EndingSoon is null &&
            plan.CheckCompletion(end, utc, end).Due, "Independent advance, delayed and completion alerts");
        Require(plan.StopNow(at.AddMinutes(-2), utc).CheckAdvanceReminder(at, utc, at).EndingSoon is null &&
            (plan with { End = new(7, 55) }).CheckAdvanceReminder(at, utc, at).EndingSoon is null,
            "Do not alert for stopped or edited fast");
        var manual = (plan with { Automatic = false }).StartNow(start, utc);
        Require(manual.CheckAdvanceReminder(start, utc, null).NextAlert == at &&
            manual.CheckAdvanceReminder(at, utc, at) == new FastingAdvanceReminder(end, null) &&
            manual.StopNow(start.AddHours(2), utc).CheckAdvanceReminder(at, utc, at) == default,
            "Manual reminders and cancellation");
        var shortFast = plan with { End = new(20, 15), StartDay = Day.AddDays(-1), RepeatDaily = false };
        Require(shortFast.CheckAdvanceReminder(start, utc, null) == default &&
            (shortFast with { End = new(20, 16) }).CheckAdvanceReminder(start, utc, null).NextAlert == start.AddMinutes(1),
            "Only schedule inside the fast");
        Console.WriteLine("Android 15-minute fast reminders passed for automatic, edited, cancelled, manual and short windows.");
    }

    private static void CheckWeight()
    {
        WeightCheckIn Reading(int days, double kg) => new(Day.AddDays(days), kg, WeightUnit.Kilograms);
        var current = Reading(0, 80);
        var loss = new BodyProfileStatus(new BodyProfile(WeightUnit: WeightUnit.Kilograms, TargetKg: 75, BaselineKg: 85), current);
        WeightCheckIn[] falling = [Reading(-10, 82), Reading(-5, 81), current];
        var progress = WeightMilestones.Describe(loss, falling, Day)!;
        Require(progress.Next.Contains("75%") && progress.Estimate == Day.AddDays(25) &&
            WeightMilestones.Describe(loss, [falling[0], current], Day)!.Estimate is null &&
            WeightMilestones.Describe(loss, [Reading(-6, 82), falling[1], current], Day)!.Estimate is null &&
            WeightMilestones.Describe(loss, falling, Day.AddDays(8))!.Estimate is null, "Trend and sample requirements");
        var gain = loss with { Settings = new(WeightUnit: WeightUnit.Pounds, TargetKg: 85, BaselineKg: 75) };
        var rising = WeightMilestones.Describe(gain, [Reading(-10, 78), Reading(-5, 79), current, Reading(1, 90)], Day)!;
        Require(rising.Estimate == Day.AddDays(25) && rising.Remaining.Contains("lb") &&
            WeightMilestones.Describe(gain, falling, Day)!.Estimate is null &&
            WeightMilestones.Describe(loss, [Reading(-10, 80), Reading(-5, 80), current], Day)!.Estimate is null,
            "Pounds, gain, opposite and flat trends");
        Require(WeightMilestones.Describe(loss with { Current = Reading(0, 74) }, falling, Day)!.Next == "Goal reached" &&
            WeightMilestones.Describe(loss with { Settings = new(TargetKg: 80, BaselineKg: 80) }, falling, Day)!.Next == "Weight maintenance" &&
            WeightMilestones.Describe(loss with { Current = null }, falling, Day) is null, "Goal states");
        Require(progress.Steps.Select(s => s.Percent).SequenceEqual([25, 50, 75, 100]) &&
            progress.Steps.Count(s => s.Reached && s.Estimate == null) == 2 &&
            progress.Steps.Single(s => s.Next).Estimate == Day.AddDays(13) &&
            progress.Steps.Last().Estimate == progress.Estimate && progress.Trend!.Contains("kg") &&
            rising.Steps.All(s => s.Weight.Contains("lb")) && rising.Trend!.Contains("lb"),
            "Quarter milestones use the current goal, elapsed calendar days and preferred units.");
        Require(WeightMilestones.Describe(loss, [falling[0], falling[0], current], Day)!.Estimate == null &&
            WeightMilestones.Describe(loss with { Current = Reading(0, 73) }, falling, Day)!.Steps
                .All(s => s.Reached && s.Estimate == null && !s.Next) &&
            WeightMilestones.Describe(loss with { Settings = new(TargetKg: 80, BaselineKg: 80) }, falling, Day)!.Steps.Length == 0,
            "Repeated dates cannot manufacture a trend. Completed and maintenance goals need no forecasts.");
        var mixed = new WeightCheckIn(falling[0].Day, falling[0].AmountIn(WeightUnit.Pounds), WeightUnit.Pounds);
        Require(WeightMilestones.Describe(loss, [mixed, falling[1], current], Day)!.Estimate == progress.Estimate &&
            WeightMilestones.Describe(loss, falling, Day.AddDays(8))!.Steps.All(s => s.Estimate == null),
            "Mixed units preserve projections. Stale data clears every date.");
        var last = DateOnly.MaxValue;
        Require(WeightMilestones.Describe(loss with { Current = current with { Day = last } },
            [falling[0] with { Day = last.AddDays(-10) }, falling[1] with { Day = last.AddDays(-5) }], last)!
            .Steps.All(s => s.Estimate == null), "Projection dates cannot exceed the calendar.");
        Console.WriteLine("Android weight milestones passed for gain, loss, maintenance, missing and stale data.");
    }

    private static void CheckDashboardAndShopping(DiaryStore store)
    {
        var initial = store.ReadDailyOverview(Day, Day);
        var dashboard = initial with { FirstName = "Sam" };
        Require(initial.GreetingAt(new(12, 0)) is null && dashboard.GreetingAt(new(5, 0)) == "Good morning, Sam" &&
            dashboard.GreetingAt(new(12, 0)) == "Good afternoon, Sam" && dashboard.GreetingAt(new(18, 0)) == "Good evening, Sam",
            "Optional local greeting");
        var milk = ShoppingItem.Manual("Milk", new(2, "L"));
        var apples = new ShoppingItem("apple", "Apples", 400, null, null, Adjustment: new(3, "each"));
        Require(ShoppingList.ToBuyText([milk, apples, milk.Toggled, apples with { State = ShoppingState.Have }]) ==
            "3 Apples\n2 L Milk" && ShoppingList.ToBuyText([milk.Toggled]) == "", "Copy only outstanding adjusted quantities");
        Console.WriteLine("Android dashboard greetings and copy-to-buy passed for local time and shopping states.");
    }

    private static async Task<ImportedRecipe> CheckImportsAsync()
    {
        const string html = """
            <script type="application/ld+json">{broken}</script>
            <SCRIPT class="recipe" type="application/ld+json">
            [{"@graph":[{"@type":"Page"},{"@type":["Thing","https://schema.org/Recipe"],
              "name":"Oats &amp; apples","recipeYield":["4 servings","4 bowls"],
              "recipeIngredient":["1½ cups oats, rolled", "100 g apple", "100 g apple"],
              "recipeInstructions":[{"@type":"HowToSection","itemListElement":[{"text":"<b>Mix.</b>"},{"text":"Serve."}]}]}]}]
            </SCRIPT>
            """;
        const string url = "https://example.org/recipe";
        int requests = 0;
        using var http = new HttpClient(new Fixture(request =>
        {
            requests++;
            if (request.RequestUri!.AbsolutePath == "/start") return Redirect("/recipe#ingredients");
            return new(HttpStatusCode.OK) { Content = new StringContent(html, Encoding.UTF8, "text/html") };
        }));
        var draft = await new RecipeLinkClient(http).FetchAsync("https://example.org/start", default);
        Require(requests == 2 && draft.Name == "Oats & apples" && draft.Servings == 4 && draft.Lines.Count == 3 &&
            draft.Source == new RecipeReference(url, "Mix.\n\nServe.") && draft.Lines[0].Query == "oats", "Structured data and redirects");
        var oats = new CatalogFood(123, "Rolled oats", new(380, 12, 60, 7)) { Portions = [new("1 cup", 80)] };
        Require(draft.Lines[0].Grams(oats) == 120 && draft.Lines[0].Grams(null) is null &&
            draft.Lines[0].Grams(oats with { Portions = [new("1 cup", 80), new("1 cup", 95)] }) is null &&
            draft.Lines[1].Grams(null) == 100 && ImportedLine.Parse("1 1/2 oz cheese").Grams(null) == 42.524 &&
            ImportedLine.Parse("1-2 cups oats").Grams(oats) is null && ImportedLine.Parse("0.5 kg flour").Grams(null) == 500 &&
            ImportedLine.Parse("1/0 kg flour").Grams(null) is null && ImportedLine.Parse("2 cans tomatoes").Grams(null) is null,
            "Use unambiguous units and food-specific portions only");
        Require(ImportedRecipe.FromLines("", null, "\n 1/2 lb apples\r\n\nsalt to taste").Lines.Count == 2 &&
            ImportedRecipe.FromHtml(html.Replace("4 servings", "4-6"), new Uri(url)).Servings is null &&
            ImportedRecipe.FromHtml(html.Replace("recipeYield", "missing"), new Uri(url)).Servings is null,
            "Allow review of unknown yields and unmeasured ingredients");
        foreach (string blocked in new[] { "http://example.org", "https://127.0.0.1", "https://device.local", "https://me@example.org", "https://example.org:4321" })
            Require(!RecipeLinkClient.IsAllowed(new Uri(blocked)), "Unsupported recipe link");
        foreach (string address in new[] { "127.0.0.1", "192.168.0.1", "10.2.0.1", "169.254.1.1", "::1", "fd00::1", "::ffff:172.16.0.1" })
            Require(!RecipeLinkClient.IsPublic(IPAddress.Parse(address)), "Non-public destination");
        Require(RecipeLinkClient.IsPublic(IPAddress.Parse("8.8.8.8")), "Public address");
        await Reject(_ => Redirect("https://127.0.0.1/"));
        await Reject(_ => Redirect("/loop"));
        await Reject(_ => new(HttpStatusCode.OK) { Content = new StringContent("<html>no recipe</html>", Encoding.UTF8, "text/html") });
        await Reject(_ => new(HttpStatusCode.OK) { Content = new StringContent(html, Encoding.UTF8, "text/plain") });
        await Reject(_ => new(HttpStatusCode.OK) { Content = new ByteArrayContent(new byte[4 * 1024 * 1024 + 1]) });
        await Reject(_ => new(HttpStatusCode.Forbidden));
        Console.WriteLine("Android recipe import passed for redirects, structured data, measures, fallback and page limits.");
        return draft;

        static HttpResponseMessage Redirect(string path) => new(HttpStatusCode.Found)
            { Headers = { Location = new Uri(path, UriKind.RelativeOrAbsolute) } };

        static async Task Reject(Func<HttpRequestMessage, HttpResponseMessage> handler)
        {
            using var http = new HttpClient(new Fixture(handler));
            try { await new RecipeLinkClient(http).FetchAsync(url, default); }
            catch (Exception e) when (e is InvalidDataException or HttpRequestException) { return; }
            throw new InvalidOperationException("An unsupported page was accepted.");
        }
    }

    private sealed class Fixture(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(respond(request));
    }

    private static void CheckBackup(DiaryStore store, string folder, ImportedRecipe draft)
    {
        var apple = new RecipeIngredient("Apple", 100, null, 123, new(52, 0.3, 14, 0.2));
        var recipe = new Recipe(Guid.NewGuid().ToString("N"), draft.Name, 2, null, [apple, apple]) { Reference = draft.Source };
        store.SaveRecipe(recipe, editing: false);
        var saved = store.ReadRecipes().Single();
        Require(saved.Reference == draft.Source && saved.Ingredients.Count == 2 && saved.BatchNutrition.Calories == 104,
            "Read references once for duplicate ingredients");
        var scaled = saved.ScaleToServings(4)!;
        store.SaveRecipe(scaled, editing: true);
        using var archive = new MemoryStream();
        store.ExportBackup(archive, folder, DateTimeOffset.UnixEpoch);
        archive.Position = 0;
        using var preview = DiaryStore.PrepareAndroidBackup(archive, folder);
        var copy = new DiaryStore(Path.Combine(folder, "copy.sqlite"));
        copy.RestoreAndroidBackup(preview, folder, null);
        var restored = copy.ReadRecipes().Single();
        Require(restored.Reference == draft.Source && restored.BatchNutrition.Calories == 208, "Backup of scaled recipe source");
        copy.DeleteRecipe(restored);
        copy.SaveRecipe(recipe with { Reference = null }, editing: false);
        Require(copy.ReadRecipes().Single().Reference is null, "No stale recipe source");
        Console.WriteLine("Android recipe sources passed for save, edit, scaling, backup, restore and removal.");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
