using CalorieContext.Mobile;
using Microsoft.Data.Sqlite;

internal static class MobileLabelScanChecks
{
    private static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    internal static void Run()
    {
        var catalog = new BrandedCatalog(Path.Combine(AppContext.BaseDirectory, BrandedCatalog.FileName));
        const string upc = "027000612323";
        var versions = catalog.Barcode(upc);
        var oil = catalog.Load(versions[0]);
        var old = catalog.Load(versions.Single(v => v.Product.Key == "1105904"));
        var chips = catalog.Load(catalog.ById(2672241)!);
        var exact = new LabelSearch("0-27000-61232-3");
        Check(exact.IncludeInAll && exact.Matches(oil) && !exact.Matches(chips) &&
            exact.Find(catalog).Sum(g => g.Labels.Count) == versions.Length, "Canonical exact barcode search");
        var repeated = catalog.Barcode("0-27000-61232-3");
        Check(repeated.SequenceEqual(versions) && ReferenceEquals(repeated[0], versions[0]),
            "Equivalent UPC formats reuse the immutable label editions.");
        repeated[0] = repeated[^1];
        Check(catalog.Barcode(upc).SequenceEqual(versions), "A caller cannot reorder cached labels for another lookup.");
        var filtered = exact.Find(catalog, displayed: new HashSet<FoodFavorite> { old.Favorite });
        Check(filtered.SelectMany(hit => catalog.Versions(hit)).OrderBy(v => v.Product.Key)
            .SequenceEqual(versions.Where(v => v.Product.Key != old.Key).OrderBy(v => v.Product.Key)),
            "All foods hides only the saved edition that is already displayed, leaving the other versions available.");
        try
        {
            catalog.Barcode(upc, new CancellationToken(true));
            throw new InvalidOperationException("A cancelled scan must not publish cached editions.");
        }
        catch (OperationCanceledException) { }
        Check(new LabelSearch("fdc 1105904").Matches(old) && !new LabelSearch("FDC 1105904").Matches(oil) &&
            new LabelSearch("2744380").Find(catalog).Single().Labels.Count == 1, "Find a particular label");
        Check(!new LabelSearch("ab").IncludeInAll && new LabelSearch("wesson oil").Matches(oil)
            && new LabelSearch("027000612324").InvalidCode && new LabelSearch("027000612324").Find(catalog).Length == 0,
            "Delay broad searches and reject invalid codes");
        var rows = versions.Select(v => new LabelEdition(v, v.Product.Key == old.Key)).ToArray();
        Check(LabelEdition.Filter(rows, "", false).Single().Version.Product.Key == oil.Key &&
            LabelEdition.Filter(rows, "1105904", true).Single().Saved &&
            LabelEdition.Filter(rows, "1105904", false).Single().Saved, "Version browser can find older saved labels");
        var withoutCode = new LabelEdition(new(0, 0, oil with { Source = ProductSource.UsdaBranded, Nutrition = default }), false);
        Check(LabelEdition.Filter([withoutCode, withoutCode with { Version = new(1, 1, withoutCode.Version.Product with { Key = "2" }) }], "", false).Length == 2,
            "Missing GTIN is not a duplicate");
        var oilChoice = new FoodChoice(oil);
        var oldChoice = new FoodChoice(old);
        var chipsChoice = new FoodChoice(chips);
        var plain = new FoodChoice(new CatalogFood(1, "Oats", new(300, 7, 52, 6)));
        Check(oilChoice.CommonUnit(oldChoice) == "mL" && oilChoice.PerHundred().Calories == 800 &&
            oldChoice.PerHundred().Details.AddedSugars == null && oilChoice.PerHundred().Details.AddedSugars == 0 &&
            chipsChoice.CommonUnit(oilChoice) == null && plain.CommonUnit(chipsChoice) == "g" &&
            chipsChoice.PerHundred().Calories > 0 && plain.PerHundred().Calories == 300,
            "Compare measured labels without guessing density or missing amounts");
        var custom = new FoodChoice(new CustomFood(Guid.NewGuid().ToString("N"), "Cracker", "1 slice", new(100, 1, 2, 3)));
        Check(custom.CommonUnit(plain) == null && oilChoice.Key != oldChoice.Key, "Distinct versions and unmeasured portions");
        Check(!BarcodeLookup.UseNetwork(false, false, false) && !BarcodeLookup.UseNetwork(false, true, true)
            && BarcodeLookup.UseNetwork(true, false, true) && BarcodeLookup.UseNetwork(false, true, false),
            "Automatic barcode lookup respects local matches and saved opt-outs");
        Check(BarcodeLookup.OtherLabels(versions, [old], [new(2744380, oil.Name, null, null, oil.Barcode)])
            .Length == versions.Length - 2, "Deduplicate online and saved label results");
        Console.WriteLine("Android label search, version filters, unit-aware comparison and barcode privacy passed.");

        var timer = System.Diagnostics.Stopwatch.StartNew();
        var initial = catalog.Search("wesson");
        var cold = timer.Elapsed.TotalMilliseconds;
        Check(initial.Length > 0 && catalog.CanReuse("Wesson vegetable oil") && !catalog.CanReuse("vegetable oil"),
            "A complete name match can narrow, but never widen");
        timer.Restart();
        var refined = catalog.Search("Wesson vegetable oil");
        var warm = timer.Elapsed.TotalMilliseconds;
        var direct = new BrandedCatalog(Path.Combine(AppContext.BaseDirectory, BrandedCatalog.FileName)).Search("Wesson vegetable oil");
        Check(refined.Length == direct.Length && direct.Length > 0 && refined.Zip(direct).All(pair =>
            pair.First.Name == pair.Second.Name && pair.First.Brand == pair.Second.Brand && pair.First.Rank == pair.Second.Rank
            && pair.First.Labels.SequenceEqual(pair.Second.Labels)), "Narrowing preserves group order and every edition");
        Check(ReferenceEquals(initial, catalog.Search("WESSON")), "Recent exact search reused");
        using (var cancelled = new CancellationTokenSource())
        {
            cancelled.Cancel();
            try { catalog.Search("wesson", cancelled.Token); throw new Exception("Cancelled cache read"); }
            catch (OperationCanceledException) { }
        }
        Check(catalog.Search("oil").Length == BrandedCatalog.MaxResults && !catalog.CanReuse("oil extra"),
            "A broad search cannot refine a truncated list");
        Console.WriteLine($"Android offline search refinement passed · cold {cold:F1} ms · refinement {warm:F1} ms.");

        var directory = Directory.CreateTempSubdirectory("cc-scans-");
        try
        {
            var path = Path.Combine(directory.FullName, "scans.db");
            var store = new DiaryStore(path);
            var day = new DateOnly(2026, 12, 17);
            var list = new ScanMeal(day, "Lunch", EntryDestination.Diary);
            var first = new ScanPortion(oil, 1.5, PortionUnit.Servings);
            list.Items.Add(first);
            Check(list.Contains(old) && list.Entries(first).Length == 0 && list.Entries()[0].Nutrition.Calories == 180,
                "Same UPC warns even when editions differ and editing excludes the earlier portion");
            var manual = new SavedProduct("00036000291452", "Almonds", "30 g", new Nutrition(180, 6, 7, 15)
                { Details = new NutritionDetails { ServingMeasurements = new(30, null) } });
            list.Items.Add(new(manual, 15, PortionUnit.Grams));
            list.Meal = "Dinner";
            var pending = store.ReviewScans(list.Entries(), list.Destination);
            Check(pending.Total.Calories == 270 && pending.Meal == "Dinner" && store.ReadDay(day).Count == 0,
                "Review applies the meal and leaves the diary untouched");
            store.SetProblemFood(new(ProblemFood.KeyFor(oil.Favorite), oil.Name), true);
            Check(!store.TrySaveScans(pending), "Changed health checks require review");
            pending = store.ReviewScans(list.Entries(), list.Destination);
            Check(pending.Checks.Alerts.Count > 0 && store.TrySaveScans(pending) && !store.TrySaveScans(pending),
                "Show a warning and prevent duplicate submission");
            var planned = store.ReviewScans(list.Entries(), EntryDestination.Draft);
            Check(planned.ProjectedEnergy == "540 kcal" && store.TrySaveScans(planned)
                && store.ReadDay(day).Count == 2 && store.ReadMealPlan(day).Draft.Count == 2, "Draft is separate from consumed foods");
            var tomorrow = day.AddDays(1);
            var fail = store.ReviewScans(list.Entries().Select(e => e with { Day = tomorrow }).ToArray(), list.Destination);
            using (var connection = new SqliteConnection($"Data Source={path}"))
            {
                connection.Open();
                using var command = connection.CreateCommand();
                command.CommandText = "CREATE TRIGGER fail_second BEFORE INSERT ON entries WHEN NEW.name='Almonds' BEGIN SELECT RAISE(ABORT,'test'); END";
                command.ExecuteNonQuery();
                try { store.TrySaveScans(fail); throw new InvalidOperationException("Expected failed second insert"); }
                catch (SqliteException ex) when (ex.SqliteErrorCode == 19) { }
                command.CommandText = "DROP TRIGGER fail_second";
                command.ExecuteNonQuery();
            }
            Check(store.ReadDay(tomorrow).Count == 0, "Failure rolls back the entire meal");
            store.SaveProduct(oil, false);
            store.SaveProduct(old, false);
            store.SaveProduct(chips, false);
            var searchLibrary = store.ReadSearchLibrary();
            Check(searchLibrary.Products.SequenceEqual(store.ReadProducts())
                && store.ReadLibraryKeys().SetEquals(searchLibrary.Products.Select(item => item.Favorite)
                    .Concat(searchLibrary.Custom.Select(item => FoodFavorite.ForCustom(item.Id)))),
                "Recent food keys match the full library, including distinct editions of the same code.");
            using var backup = new MemoryStream();
            store.ExportBackup(backup, directory.FullName, DateTimeOffset.UtcNow);
            backup.Position = 0;
            using var prepared = DiaryStore.PrepareAndroidBackup(backup, directory.FullName);
            var restored = new DiaryStore(Path.Combine(directory.FullName, "restored.db"));
            restored.RestoreAndroidBackup(prepared, directory.FullName, saveRecovery: null);
            Check(restored.ReadDay(day).SequenceEqual(store.ReadDay(day)) &&
                restored.ReadMealPlan(day).Draft.SequenceEqual(store.ReadMealPlan(day).Draft)
                && restored.ReadBarcodeProducts(upc).Count == 2 && restored.ReadProducts().Contains(chips)
                && restored.ReadProducts().Contains(oil), "Backup keeps label versions, measurements, portions and drafts");
            Console.WriteLine("Android multi-scan meal review, changed checks, atomic logging, draft and restore passed.");

            var queue = new ScanMeal(tomorrow, "Lunch", EntryDestination.Diary);
            var draft = new ScanMeal(day, "Dinner", EntryDestination.Draft);
            var grams = new ScanPortion(manual, 25, PortionUnit.Grams);
            store.UpdateScans(queue, [first, grams]);
            store.UpdateScans(draft, [grams]);
            var reopened = new DiaryStore(path);
            var resumed = reopened.ReadScanner(EntryDestination.Diary).Pending!;
            Check(resumed.Day == tomorrow && resumed.Meal == "Lunch" && resumed.Items.SequenceEqual(queue.Items)
                && resumed.Entries().SequenceEqual(queue.Entries()) && reopened.ReadDay(tomorrow).Count == 0,
                "Restart recovers exact portions, label details and units without logging");
            var stale = reopened.ReviewScans(resumed.Entries(), resumed.Destination) with { ScanToken = resumed.Token };
            reopened.UpdateScans(resumed, [grams, first with { Amount = 2 }], "Snacks");
            Check(!store.TrySaveScans(stale), "A stale review cannot consume a newer list");
            try { store.UpdateScans(queue, []); throw new Exception("Stale discard succeeded"); }
            catch (InvalidDataException) { }
            var ready = reopened.ReviewScans(resumed.Entries(), resumed.Destination) with { ScanToken = resumed.Token };
            Check(reopened.TrySaveScans(ready, out var receipt) && receipt != null && !reopened.TrySaveScans(ready)
                && store.ReadScanner(resumed.Destination) == (null, receipt)
                && store.ReadScanner(draft.Destination).Pending!.Items.Single() == grams, "Atomic queue save with separate draft");
            Check(store.ReadScanDefaults(upc)[0] is { Amount: 2, Unit: PortionUnit.Servings } selected
                && selected.Matches(oil) && !selected.Matches(old) && !selected.Matches(oil with { Serving = "changed" })
                && store.ReadScanDefaults(manual.Key)[0] is { Amount: 25, Unit: PortionUnit.Grams },
                "Only the matching label and serving reuse an amount");
            reopened.SaveBarcode(old.ForDiary(tomorrow, "Snacks", 0.5), EntryDestination.Diary);
            var history = store.ReadScanDefaults(upc);
            var selection = store.ReadBarcodeSelection("0-27000-61232-3", true);
            Check(selection.Labels.SequenceEqual(store.ReadBarcodeProducts(upc)) && selection.Defaults.SequenceEqual(history)
                && store.ReadBarcodeSelection(upc, false).Defaults.Length == 0
                && store.ReadBarcodeSelection("invalid", true) is { Labels.Count: 0, Defaults.Length: 0 },
                "The scanner reads editions and portions together, excluding portions in pantry and ingredient mode.");
            Check(history.Length == 2 && history[0].Matches(old) && history[1].Matches(oil), "Last selected edition leads");
            Check(store.TryUndoScans(receipt!) && !store.TryUndoScans(receipt!)
                && store.ReadDay(tomorrow).Single().Quantity == 0.5, "Undo affects only unchanged batch IDs");
            store.ForgetScans(upc);
            Check(store.ReadScanDefaults(upc).Length == 0 && store.ReadScanDefaults(manual.Key).Length == 1
                && store.ReadBarcodeSelection(upc, true).Defaults.Length == 0,
                "Forget only this barcode");
            reopened.UpdateScans(draft, []);
            Check(store.ReadScanner(draft.Destination).Pending == null, "Discard removes persisted list");
            var existingDraftCount = store.ReadMealPlan(day).Draft.Count;
            Check(store.TrySaveScans(store.ReviewScans(list.Entries(), EntryDestination.Draft), out var draftUndo)
                && store.TryUndoScans(draftUndo!) && store.ReadMealPlan(day).Draft.Count == existingDraftCount, "Undo planned scans");
            Check(store.TrySaveScans(store.ReviewScans(list.Entries(), EntryDestination.Diary), out var locked), "Add second batch");
            var changed = store.ReadDay(day).MaxBy(e => e.Id)!;
            store.Save(changed with { Meal = "Lunch" });
            Check(!store.TryUndoScans(locked!) && store.ReadScanner(EntryDestination.Diary).Undo == null,
                "Editing a member invalidates undo for the whole group");
            Console.WriteLine("Android scan recovery, last labels, units, guarded undo and discard passed.");
            Check(first.IncreaseServing(oil)?.Amount == 2.5 && grams.IncreaseServing(manual)?.Amount == 55
                && first.IncreaseServing(old) == null && first.IncreaseServing(oil with { Serving = "Changed" }) == null,
                "Increase the same label by one serving, including weighed portions, without combining other editions");
            var mixed = new ScanMeal(day, "Breakfast", EntryDestination.Diary);
            var oats = new ScanPortion(new RecipeIngredient("Oats", 50, null, 1, new(150, 3.5, 26, 3)));
            var honey = new ScanPortion(new RecipeIngredient("Honey", 1, "1 tsp", null, new(20, null, 5, null)));
            var myMilk = new CustomFood(Guid.NewGuid().ToString("N"), "My milk", "1 cup", new(100, 8, 10, 3));
            var milk = new ScanPortion(myMilk.ForRecipe().ForPortion(0.5, PortionUnit.Servings)!);
            store.UpdateScans(mixed, [grams, oats, honey, milk]);
            store.UpdateScans(draft, [first]);
            var overview = store.ReadDailyOverview(tomorrow, day);
            Check(overview.ScanReminders.Length == 2 && overview.ScanReminders[0].Meal == "Breakfast",
                "Dashboard shows unfinished lists independently of the displayed date");
            var before = store.ReadDay(day);
            var beforePlan = store.ReadMealPlan(day).Draft;
            var beforeRestore = store.ReviewScans(mixed.Entries(), mixed.Destination) with { ScanToken = mixed.Token };
            var previous = store.ReadScanDefaults(manual.Key);
            Check(previous.Length != 0, "Portions recorded before backup");
            using var localBackup = new MemoryStream();
            store.ExportBackup(localBackup, directory.FullName, DateTimeOffset.UtcNow);
            localBackup.Position = 0;
            using var preparedLocal = DiaryStore.PrepareAndroidBackup(localBackup, directory.FullName);
            using var recovery = new MemoryStream();
            store.RestoreAndroidBackup(preparedLocal, directory.FullName, archive => archive.CopyTo(recovery));
            var afterRestore = store.ReadScanner(EntryDestination.Diary);
            var restoredList = afterRestore.Pending!;
            Check(preparedLocal.Summary.ScanLists == 2 && preparedLocal.Summary.BarcodeChoices >= 1
                && restoredList.Items.SequenceEqual(mixed.Items) && restoredList.Entries().SequenceEqual(mixed.Entries())
                && store.ReadScanner(EntryDestination.Draft).Pending!.Items.Single() == first
                && afterRestore.Undo == null && store.ReadScanDefaults(manual.Key).SequenceEqual(previous)
                && !store.TrySaveScans(beforeRestore), "Recover both queues and defaults, invalidate old reviews and undo");
            ScanReview Review(ScanMeal source, EntryDestination? target = null) =>
                store.ReviewScans(source.Entries(), target ?? source.Destination) with { ScanToken = source.Token, Origin = source.Destination };
            var reviewed = Review(restoredList);
            Check(reviewed.Total.Calories == 370 && reviewed.Total.Protein == null, "Mixed foods retain partial nutrition");
            store.SaveScannedMeal(reviewed, "Breakfast bowl");
            Check(store.ReadScanner(EntryDestination.Diary).Pending == null
                && store.ReadSavedMealEntries(store.ReadSavedMeals().Single(), day).SequenceEqual(mixed.Entries()),
                "Save exact mixed portions and sources without logging");
            try { store.SaveScannedMeal(reviewed, "Stale"); throw new Exception("Stale save succeeded"); }
            catch (InvalidDataException) { }
            var freshList = new ScanMeal(day, "Breakfast", EntryDestination.Diary);
            store.UpdateScans(freshList, [.. mixed.Items]);
            var forRecipe = Review(freshList);
            try { store.SaveScannedMeal(forRecipe, "BREAKFAST BOWL"); throw new Exception("Duplicate name succeeded"); }
            catch (InvalidOperationException) { }
            Check(store.ReadScanner(EntryDestination.Diary).Pending!.Token == freshList.Token, "Duplicate name retains list");
            var recipe = new Recipe(Guid.NewGuid().ToString("N"), "Oat cups", 2, null, forRecipe.Ingredients);
            store.SaveRecipe(recipe, editing: false, scans: forRecipe);
            var savedRecipe = store.ReadRecipes().Single();
            Check(savedRecipe.EnergyPerServing == "185 kcal per serving" && savedRecipe.Ingredients.SequenceEqual(recipe.Ingredients)
                && store.ReadScanner(EntryDestination.Diary).Pending == null && store.ReadDay(day).SequenceEqual(before)
                && store.ReadMealPlan(day).Draft.SequenceEqual(beforePlan), "Recipes and saved meals leave both destinations unchanged");
            try { store.SaveRecipe(recipe with { Id = Guid.NewGuid().ToString("N") }, false, scans: forRecipe); throw new Exception("Stale recipe saved"); }
            catch (InvalidDataException) { }
            var toPlan = new ScanMeal(day, "Lunch", EntryDestination.Diary);
            store.UpdateScans(toPlan, [oats, milk]);
            Check(store.TrySaveScans(Review(toPlan, EntryDestination.Draft), out var plannedBatch)
                && store.ReadScanner(EntryDestination.Diary).Pending == null
                && store.ReadScanner(EntryDestination.Draft).Pending!.Items.Single() == first
                && store.ReadDay(day).SequenceEqual(before) && store.ReadMealPlan(day).Draft.Count == beforePlan.Count + 2
                && store.TryUndoScans(plannedBatch!), "Changing destination preserves the other unfinished list and targets undo");
            var fromPlan = store.ReadScanner(EntryDestination.Draft).Pending!;
            Check(store.TrySaveScans(Review(fromPlan, EntryDestination.Diary), out var loggedBatch)
                && store.ReadDailyOverview(day, day).ScanReminders.Length == 0 && store.TryUndoScans(loggedBatch!),
                "Move plan scans to the diary without leaving reminders");
            Console.WriteLine("Android scan lists passed for mixed portions, duplicate labels, saved meals, recipes, destinations and backup.");

            using var libraryBackup = new MemoryStream();
            store.ExportBackup(libraryBackup, directory.FullName, DateTimeOffset.UtcNow);
            libraryBackup.Position = 0;
            using var library = DiaryStore.PrepareAndroidBackup(libraryBackup, directory.FullName);
            var second = new DiaryStore(Path.Combine(directory.FullName, "second.db"));
            second.RestoreAndroidBackup(library, directory.FullName, saveRecovery: null);
            Check(second.ReadSavedMealEntries(second.ReadSavedMeals().Single(), day).SequenceEqual(mixed.Entries())
                && second.ReadRecipes().Single().Ingredients.SequenceEqual(recipe.Ingredients),
                "Saved meals and recipes made from scans survive backup");
            using var olderRecovery = new MemoryStream();
            second.UpdateScans(new ScanMeal(day, "Dinner", EntryDestination.Diary), [oats]);
            using var older = AlterBackup(preparedLocal, directory.FullName,
                "DROP TABLE scan_pending; DROP TABLE scan_defaults; DROP TABLE scan_undo; PRAGMA user_version=38;");
            second.RestoreAndroidBackup(older, directory.FullName, stream => stream.CopyTo(olderRecovery));
            Check(second.ReadScanner(EntryDestination.Diary) == (null, null)
                && second.ReadScanDefaults(manual.Key).Length == 0 && second.ReadDay(day).SequenceEqual(before),
                "Backups from v0.7.121 still restore without scan tables");
            foreach (var invalid in new[] { "UPDATE scan_pending SET items='[]';", "UPDATE scan_defaults SET amount=-1;" })
            {
                try
                {
                    using var malformed = AlterBackup(preparedLocal, directory.FullName, invalid);
                    throw new Exception("Invalid scan data passed backup preview");
                }
                catch (InvalidDataException) { }
            }
            Console.WriteLine("Android scan backups passed for libraries, schema 38 compatibility and invalid list and portion rejection.");
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            directory.Delete(true);
        }
    }

    internal static PreparedAndroidBackup AlterBackup(PreparedAndroidBackup source, string directory, string sql)
    {
        string path = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".sqlite");
        File.Copy(source.DatabasePath, path);
        using (var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString()))
        {
            db.Open();
            using var cmd = db.CreateCommand();
            cmd.CommandText = sql;
            cmd.ExecuteNonQuery();
        }
        using var file = File.OpenRead(path);
        using var archive = new MemoryStream();
        CalorieContext.Core.DiaryBackupArchive.WriteAndroid(file, archive, DateTimeOffset.UtcNow);
        archive.Position = 0;
        return DiaryStore.PrepareAndroidBackup(archive, directory);
    }
}
