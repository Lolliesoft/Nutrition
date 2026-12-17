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
            "Only explicitly allowed barcode requests can go online");
        Check(BarcodeLookup.OtherLabels(versions, [old], [new(2744380, oil.Name, null, null, oil.Barcode)])
            .Length == versions.Length - 2, "Deduplicate online and saved label results");
        Console.WriteLine("Android label search, version filters, unit-aware comparison and barcode privacy passed.");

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
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            directory.Delete(true);
        }
    }
}
