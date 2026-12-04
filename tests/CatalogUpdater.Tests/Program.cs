using System.IO.Compression;
using System.Security.Cryptography;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using Microsoft.Data.Sqlite;
using NutritionDiary.Wpf;

// Offline tests of the actual C# importer; no personal files or network needed.
var dir=Path.Combine(Path.GetTempPath(),"caloriecontext-tests-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(dir);
try{
    var catalog=Path.Combine(dir,"catalog.sqlite");File.Copy(Path.Combine(AppContext.BaseDirectory,"catalog.sqlite"),catalog);
    void Assert(bool condition,string message){if(!condition)throw new Exception(message);}
    void Zip(string path,params (string Name,string Content)[] entries){using var z=ZipFile.Open(path,ZipArchiveMode.Create);foreach(var e in entries){using var w=new StreamWriter(z.CreateEntry(e.Name).Open());w.Write(e.Content);}}
    object? Scalar(string sql){using var db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=catalog,Mode=SqliteOpenMode.ReadOnly,Pooling=false}.ToString());db.Open();using var c=db.CreateCommand();c.CommandText=sql;return c.ExecuteScalar();}
    string Digest()=>Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(catalog)));
    Assert(CatalogUpdater.InstalledSources(catalog).Count==0,"Fresh seed has no installed update markers");
    Assert(!CatalogUpdater.CanSelectSource(true,false,false),"Installed source is locked by default");
    Assert(CatalogUpdater.CanSelectSource(true,true,false),"Explicit refresh unlocks installed source");
    Assert(CatalogUpdater.CanSelectSource(false,false,false),"New source can be selected");
    Assert(!CatalogUpdater.CanSelectSource(false,true,true),"Running update disables selection");
    var p=new InlineProgress(_=>{});
    var usda=Path.Combine(dir,"usda.zip");Zip(usda,
        ("nested/food.csv","fdc_id,data_type,description,food_category_id,publication_date\n123,branded_food,\"Test, cereal\",1,2026-10-29\n124,foundation_food,Test fruit,1,2026-10-29\n125,foundation_food,No energy,1,2026-10-29\n"),
        ("nested/food_category.csv","id,description\n1,Fruit\n"),
        ("nested/branded_food.csv","fdc_id,brand_name,brand_owner,branded_food_category,serving_size,serving_size_unit,household_serving_fulltext,gtin_upc,ingredients,market_country\n123,Test Brand,,Cereal,30,g,1 cup,036000291452,\"Milk, oats, \"\"crème\"\"\",United States\n124,,,,,,,,Wrong generic label,United States\n999,,,,,,,,Unmatched label,Canada\n"),
        ("nested/food_nutrient.csv","fdc_id,nutrient_id,amount\n123,1008,400\n123,1003,10\n123,1093,250\n123,1235,36\n123,1092,0\n123,1091,-2\n124,2048,90\n124,1005,22\n124,1092,285\n124,1091,18\n124,2000,12\n125,1003,1\n125,1092,50\n"));
    var cnf=Path.Combine(dir,"cnf.zip");Zip(cnf,
        ("food_name.csv","Food_Code,Food_Description_EN,CNF_Food_Group_Code\n123,Test Canadian food,1\n"),
        ("cnf_food_group.csv","CNF_Food_Group_Code,CNF_Food_Group_Description_EN\n1,Test group\n"),
        ("nutrient_name.csv","Nutrient_Code,Nutrient_Unit,Nutrient_Symbol,Nutrient_Name_EN\n208,Kilocalories,KCAL,Energy (kilocalories)\n268,kJ,KJ,Energy (kJ)\n307,mg,NA,Sodium\n203,g,PROT,Protein\n306,Milligram,K,Potassium\n305,Milligram,P,Phosphorus\n"),
        ("nutrient_amount.csv","Food_Code,Nutrient_Code,Nutrient_Amount\n123,268,500\n123,208,89\n123,307,10\n123,203,2\n123,306,0\n123,305,42\n"));
    var off=Path.Combine(dir,"off.gz");using(var f=File.Create(off))using(var gz=new GZipStream(f,CompressionMode.Compress))using(var w=new StreamWriter(gz))w.Write("code\tproduct_name\tcountries_tags\tenergy-kcal_100g\tsodium_100g\tserving_size\n0012345\tTest snack\ten:canada\t300\t0.25\t30 g\n0012346\tTest drink\ten:canada\t40\t0.1\t250 ml\n0012347\tFrance only\ten:france\t100\t0.1\t30 g\n");
    var rest=Path.Combine(dir,"rest.csv");File.WriteAllText(rest,"source_id,restaurant,name,source_url,serving_g,calories,carbs,fat,protein,fiber,satfat,cholesterol,sodium,sugar,calcium\ntest,Test restaurant,Test meal,https://example.org/label,200,500,50,20,30,5,2,50,500,3,30\n");
    for(int i=0;i<2;i++){
        Assert(CatalogUpdater.ImportFile(catalog,"USDA",usda,p,default)==2,"USDA count");Assert(CatalogUpdater.ImportFile(catalog,"Health Canada",cnf,p,default)==1,"CNF count");Assert(CatalogUpdater.ImportFile(catalog,"Open Food Facts",off,p,default)==1,"OFF filter");Assert(CatalogUpdater.ImportFile(catalog,"Restaurant",rest,p,default)==1,"restaurant count");
    }
    var installed=CatalogUpdater.InstalledSources(catalog);
    Assert(installed.Count==3&&installed["USDA"]=="usda.zip"&&installed["Health Canada"]=="cnf.zip"&&installed["Open Food Facts"]=="off.gz","Successful imports recorded, restaurant excluded");
    Assert(Convert.ToInt64(Scalar("SELECT count(*) FROM foods"))==62268,"Stable repeat imports");
    Assert(Convert.ToDouble(Scalar("SELECT f.calories*s.amount/f.reference FROM foods f JOIN servings s ON f.id=s.food_id WHERE f.id=10000000123 AND s.ordinal=0"))==120,"USDA serving");
    Assert(Convert.ToDouble(Scalar("SELECT calories FROM foods WHERE id=10000000124"))==90,"Energy fallback");
    Assert(Scalar("SELECT sugar FROM foods WHERE id=10000000123")==DBNull.Value,"Missing nutrient must stay null");
    Assert(Convert.ToDouble(Scalar("SELECT sodium FROM foods WHERE id=100000000012345"))==250,"OFF grams to mg");
    Assert(Convert.ToDouble(Scalar("SELECT calories FROM foods WHERE id>=1000000000000000"))==250,"Restaurant normalization");
    Assert(Convert.ToDouble(Scalar("SELECT protein FROM foods WHERE id=20000000123"))==2,"CNF nutrient mapping");
    Assert(Convert.ToDouble(Scalar("SELECT calories FROM foods WHERE id=20000000123"))==89,"Prefer kcal over kJ");
    Assert(Convert.ToDouble(Scalar("SELECT potassium FROM catalog_nutrient_values WHERE food_id=20000000123")) == 0 &&
        Convert.ToDouble(Scalar("SELECT phosphorus FROM catalog_nutrient_values WHERE food_id=20000000123")) == 42 &&
        ((string)Scalar("SELECT source_title FROM catalog_nutrient_values WHERE food_id=20000000123")!).EndsWith("Food code 123"),
        "Canadian minerals use official units and preserve zero and source");
    Assert(Equals(Scalar("SELECT gtin FROM product_metadata WHERE food_id=10000000123"),"00036000291452"),"Imported USDA GTIN");
    Assert(Equals(Scalar("SELECT published FROM product_metadata WHERE food_id=10000000123"),"2026-10-29"),"Imported publication date");
    const string ingredients = "Milk, oats, \"crème\"";
    Assert(Equals(Scalar("SELECT ingredients FROM product_metadata WHERE food_id=10000000123"), ingredients), "Quoted USDA ingredients survive a repeat import");
    Assert(Equals(Scalar("SELECT market_country FROM product_metadata WHERE food_id=10000000123"), "United States"), "Imported market country");
    Assert(Convert.ToInt32(Scalar("SELECT count(*) FROM product_metadata")) == 1, "Only an exact installed branded ID receives a label");
    using (var database = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = catalog, Pooling = false }.ToString()))
    {
        database.Open();
        using var command = database.CreateCommand();
        command.CommandText = "ALTER TABLE product_metadata DROP COLUMN ingredients; ALTER TABLE product_metadata DROP COLUMN market_country;";
        command.ExecuteNonQuery();
    }
    Assert(CatalogUpdater.BackfillUsdaMetadata(catalog,usda,p,default)==1,"Metadata-only repair");
    Assert(Equals(Scalar("SELECT ingredients FROM product_metadata WHERE food_id=10000000123"), ingredients), "Metadata repair upgrades the old schema and imports ingredients");
    Assert(Convert.ToDouble(Scalar("SELECT calories FROM foods WHERE id=10000000123"))==400,"Metadata repair leaves nutrients unchanged");
    Assert(CatalogUpdater.InstalledSources(catalog)["USDA"]=="usda.zip","Metadata repair leaves installed release unchanged");
    Assert(Convert.ToDouble(Scalar("SELECT added_sugars FROM usda_nutrient_values WHERE food_id=10000000123")) == 36 &&
        Convert.ToDouble(Scalar("SELECT potassium FROM usda_nutrient_values WHERE food_id=10000000123")) == 0 &&
        Scalar("SELECT phosphorus FROM usda_nutrient_values WHERE food_id=10000000123") == DBNull.Value &&
        Scalar("SELECT added_sugars FROM usda_nutrient_values WHERE food_id=10000000124") == DBNull.Value,
        "Reported amounts, missing values, explicit zero and total sugar remain distinct");
    Assert(Equals(Scalar("SELECT published FROM usda_nutrient_values WHERE food_id=10000000124"), "2026-10-29"),
        "Generic USDA nutrient rows retain the FDC publication date");
    var nutrientRepair = Path.Combine(dir, "nutrient-only.zip");
    Zip(nutrientRepair,
        ("food.csv", "fdc_id,data_type,publication_date\n123,branded_food,2026-10-29\n124,branded_food,2026-10-29\n125,foundation_food,2026-10-29\n"),
        ("food_nutrient.csv", "fdc_id,nutrient_id,amount\n123,1235,36\n123,1092,0\n123,1091,70\n124,1091,500\n125,1091,135\n"));
    Assert(CatalogUpdater.BackfillUsdaNutrientValues(catalog, nutrientRepair, p, default) == 1 &&
        Convert.ToDouble(Scalar("SELECT phosphorus FROM usda_nutrient_values WHERE food_id=10000000123")) == 70 &&
        Convert.ToDouble(Scalar("SELECT phosphorus FROM usda_nutrient_values WHERE food_id=10000000124")) == 18 &&
        Convert.ToInt32(Scalar("SELECT count(*) FROM usda_nutrient_values")) == 2 &&
        CatalogUpdater.InstalledSources(catalog)["USDA"] == "usda.zip",
        "Nutrient-only refresh matches installed FDC versions and preserves the installed release and other data");
    var noMatch = Path.Combine(dir, "wrong-version.zip");
    Zip(noMatch, ("food.csv", "fdc_id,data_type\n126,branded_food\n"),
        ("food_nutrient.csv", "fdc_id,nutrient_id,amount\n126,1235,45\n"));
    var beforeNoMatch = Digest();
    try
    {
        CatalogUpdater.BackfillUsdaNutrientValues(catalog, noMatch, p, default);
        throw new Exception("Expected an unmatched archive to fail");
    }
    catch (InvalidDataException) { }
    Assert(beforeNoMatch == Digest(), "An unmatched archive leaves the original catalog available");
    foreach (var (label, source, group) in new (string, long, long)[]
    {
        ("Branded foods / Non-Alcoholic Beer", 90_000_000_000, 71890),
        ("Branded foods / Root Beer", 90_000_000_000, 71890),
        ("Branded foods / Fish Sauces", 90_000_000_000, 71892),
        ("Branded foods / Milk Chocolate", 90_000_000_000, 71901),
        ("Branded foods / Chocolate Milk", 90_000_000_000, 71894),
        ("Branded foods / Fruit Snacks", 90_000_000_000, 71899),
        ("Branded foods / Tortilla Chips", 90_000_000_000, 71899),
        ("Branded foods / Pancake Syrup", 90_000_000_000, 71905),
        ("SR Legacy / Dairy and Egg Products", 90_000_000_000, 71894),
        ("Legume / Legume Products", 90_000_000_001, 71895),
        ("Meat Alternatives", 90_000_000_002, 71897),
        ("Ice Creams & Frozen Desserts", 90_000_000_002, 71903),
        ("Pizza", 90_000_000_003, 71888),
        ("Other foods", 90_000_000_001, CatalogBrowser.OtherRoot)
    })
        Assert(CatalogBrowser.Group(label, source) == group, $"Browse category for {label}");
    string wrong=Path.Combine(dir,"different-release.zip");File.Copy(usda,wrong);var beforeWrong=Digest();
    try{CatalogUpdater.BackfillUsdaMetadata(catalog,wrong,p,default);throw new Exception("Expected wrong-release rejection");}catch(InvalidDataException){}
    Assert(beforeWrong==Digest(),"Wrong-release repair leaves catalog untouched");
    // Simulate a large source category without re-importing a live archive.
    using(var db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=catalog,Pooling=false}.ToString())){
        db.Open();using var c=db.CreateCommand();c.CommandText="SELECT parent_id FROM catalog_tree WHERE library='food' AND item_id=10000000123";long category=Convert.ToInt64(c.ExecuteScalar());
        c.CommandText=$"WITH RECURSIVE n(x) AS (SELECT 1 UNION ALL SELECT x+1 FROM n WHERE x<1001) INSERT INTO catalog_tree SELECT 'food',80000000000+x,{category},'Page test '||x,80000000000+x FROM n";c.ExecuteNonQuery();
        var browser=new CatalogBrowser(db);var roots=browser.Page("food",null);
        Assert(!roots.Any(x=>x.NodeId>=90000000000),"No source-specific roots");
        Assert(roots.Any(x=>x.NodeId==71895)&&roots.Any(x=>x.NodeId==CatalogBrowser.OtherRoot),"Original groups and fallback");
        Assert(roots.Any(x => x.NodeId == 71900 && x.Label == "Cereals, grains & pasta"), "Readable grain group label");
        Assert(browser.Page("food", 71900).Any(x => x.NodeId == category && x.Label == "Cereal (USDA · Branded foods)"),
            "Cereal folder starts with its category and retains USDA edition");
        var seen=new HashSet<long>();long cursor=long.MinValue;while(true){var page=browser.Page("food",category,cursor);Assert(page.Count<=201,"Bounded page");foreach(var x in page.Take(200))Assert(seen.Add(x.NodeId),"No page duplicates");if(page.Count<=200)break;cursor=page[199].NodeId;}
        Assert(seen.Count==1002,"All category leaves reachable");
        c.CommandText="DELETE FROM catalog_tree WHERE node_id>80000000000 AND node_id<=80000001001";c.ExecuteNonQuery();
    }
    Assert(Equals(Scalar("PRAGMA integrity_check"),"ok"),"Integrity");
    Assert(File.Exists(Path.ChangeExtension(catalog,".before-update.sqlite")),"Backup");
    var before=Digest();using var cancel=new CancellationTokenSource();
    try{CatalogUpdater.ImportFile(catalog,"USDA",usda,new InlineProgress(v=>{if(v.Message.Contains("reading nutrient"))cancel.Cancel();}),cancel.Token);throw new Exception("Expected cancellation");}catch(OperationCanceledException){}
    Assert(before==Digest(),"Cancellation must preserve catalog");
    File.WriteAllText(rest,"bad,header\na,b\n");try{CatalogUpdater.ImportFile(catalog,"Restaurant",rest,p,default);throw new Exception("Expected failure");}catch(InvalidDataException){}
    Assert(before==Digest(),"Failed source must preserve catalog");
    Assert(CatalogUpdater.DiscoverUsdaUrl("<a href='/fdc-datasets/FoodData_Central_csv_2026-04-30.zip'>a</a><a href='/fdc-datasets/FoodData_Central_csv_2026-10-29.zip'>b</a>").EndsWith("2026-10-29.zip"),"Latest USDA archive discovery");
    // Release checks use only official links, with no live HTTP or archive downloads in these tests.
    string current="FoodData_Central_csv_2026-10-29.zip", older="FoodData_Central_csv_2026-04-30.zip";
    Assert(CatalogReleaseManager.Compare("USDA",older,current)=="Update available","New USDA release");
    Assert(CatalogReleaseManager.Compare("USDA",current,current)=="Up to date","Same USDA release");
    Assert(CatalogReleaseManager.Compare("USDA",current,older)=="Installed release newer","No downgrade");
    Assert(CatalogReleaseManager.Compare("USDA","unknown.zip",current)=="Unknown","Unknown marker not assumed current");
    Assert(CatalogReleaseManager.Compare("Health Canada","cnf_fcen_all-files-data_2026.zip","cnf_fcen_all-files-data_2027.zip")=="Update available","New CNF year");
    var dataset="https://open.canada.ca/data/en/dataset/1b6139bd-ed7e-4043-bc28-ff00e10f3109";
    Assert(CatalogReleaseManager.DiscoverCnfDataset($"<a href='{dataset}'>2026 Canadian Nutrient File</a><a href='https://example.com/'>2027 Canadian Nutrient File</a>")==dataset,"Official CNF landing link");
    Assert(CatalogReleaseManager.DiscoverCnfArchive("<a href='/data/dataset/1b6139bd-ed7e-4043-bc28-ff00e10f3109/resource/019f2a90-e3a9-489d-b6e1-f74f4ba1d006/download/cnf_fcen_all-files-data_2026.zip'>All Resource Data</a>",dataset).EndsWith("2026.zip"),"CNF archive discovery");
    string cnf2026=dataset+"/resource/019f2a90-e3a9-489d-b6e1-f74f4ba1d006/download/cnf_fcen_all-files-data_2026.zip";
    string cnf2027=cnf2026.Replace("2026.zip","2027.zip");
    string ApiFixture(int count=2)=>System.Text.Json.JsonSerializer.Serialize(new { success=true,result=new {count,results=new[]{new {title="Canadian Nutrient File, 2026",resources=new[]{new {url=cnf2026}}},new {title="Canadian Nutrient File, 2027",resources=new[]{new {url=cnf2027},new {url=cnf2027.Replace("open.canada.ca","example.com")}}}}}});
    Assert(CatalogReleaseManager.DiscoverCnfApiArchive(ApiFixture())==cnf2027,"API chooses newest official archive");
    try{CatalogReleaseManager.DiscoverCnfApiArchive(ApiFixture(101));throw new Exception("Expected incomplete metadata rejection");}catch(InvalidDataException){}
    var requested=new List<string>();
    var apiUrl=await CatalogReleaseManager.LatestCnfUrl((url,_,ct)=>{requested.Add(url);return Task.FromResult(ApiFixture());},default);
    Assert(apiUrl==cnf2027&&requested.Count==1&&requested[0].Contains("package_search"),"API success needs one metadata request only");
    // Direct record response (package_show), with a bilingual or year-first title.
    string DirectFixture()=>System.Text.Json.JsonSerializer.Serialize(new {success=true,result=new {title="2026 Canadian Nutrient File / Fichier canadien",resources=new[]{new {url=cnf2026}}}});
    Assert(CatalogReleaseManager.DiscoverCnfApiArchive(DirectFixture())==cnf2026,"Direct record and year-first title");
    requested.Clear();
    var partial=await CatalogReleaseManager.ProbeCnf((url,_,ct)=>{requested.Add(url);if(url.Contains("package_search"))throw new TimeoutException("fixture timeout");return Task.FromResult(DirectFixture());},default);
    Assert(partial.Url==cnf2026&&!partial.LatestVerified&&requested.Count==2&&requested[1].Contains("package_show"),"Direct record confirms edition only");
    requested.Clear();
    var pageProbe=await CatalogReleaseManager.ProbeCnf((url,_,ct)=>{requested.Add(url);if(url.Contains("/api/"))throw new TimeoutException("fixture timeout");return Task.FromResult($"<a href='{cnf2026}'>All Resource Data</a>");},default);
    Assert(pageProbe.Url==cnf2026&&!pageProbe.LatestVerified&&requested.Count==3&&requested.All(x=>!x.EndsWith(".zip"))&&requested[2]==dataset,"Direct official listing, no archive downloaded");
    try{await CatalogReleaseManager.LatestCnfUrl((url,_,ct)=>url.Contains("package_search")?Task.FromResult("{\"success\":false}"):Task.FromResult(DirectFixture()),default);throw new Exception("Expected unverified latest rejection");}catch(IOException){}
    using(var stop=new CancellationTokenSource()){requested.Clear();try{await CatalogReleaseManager.ProbeCnf((url,_,ct)=>{requested.Add(url);stop.Cancel();ct.ThrowIfCancellationRequested();return Task.FromResult("");},stop.Token);throw new Exception("Expected cancelled metadata check");}catch(OperationCanceledException){}Assert(requested.Count==1,"Cancellation prevents fallback");}
    try{await CatalogReleaseManager.ProbeCnf((url,_,ct)=>throw new TimeoutException("offline fixture"),default);throw new Exception("Expected total metadata failure");}catch(IOException ex){Assert(ex.Message.Contains("Search")&&ex.Message.Contains("Dataset API")&&ex.Message.Contains("Dataset page"),"All failures explained");}
    var now=DateTimeOffset.UtcNow;var settings=new ReleaseSettings();
    Assert(CatalogReleaseManager.IsDue("USDA",current,settings,now),"First check due");
    settings.Results["USDA"]=new("USDA",current,current,"Up to date",now.AddDays(-6),"");
    Assert(!CatalogReleaseManager.IsDue("USDA",current,settings,now),"Weekly interval");
    Assert(CatalogReleaseManager.IsDue("USDA",current,settings,now.AddDays(2)),"Weekly check due");
    settings.Results["Health Canada"]=new("Health Canada","cnf.zip","cnf.zip","Published edition verified",now.AddDays(-2),"");
    Assert(CatalogReleaseManager.IsDue("Health Canada","cnf.zip",settings,now),"Partial verification retries next day");
    settings.Automatic=false;Assert(!CatalogReleaseManager.IsDue("USDA",current,settings,now.AddDays(30)),"Auto check off");
    CatalogReleaseManager.Save(catalog,settings);var restored=CatalogReleaseManager.Load(catalog);
    Assert(!restored.Automatic&&restored.Results["USDA"].Installed==current,"Release preferences roundtrip");
    var cofid = Path.Combine(dir, "cofid.xlsx");
    using (var document = SpreadsheetDocument.Create(cofid, DocumentFormat.OpenXml.SpreadsheetDocumentType.Workbook))
    {
        var workbook = document.AddWorkbookPart();
        var sheets = new Sheets();
        workbook.Workbook = new Workbook(sheets);
        WriteSheet(workbook, sheets, "1.3 Proximates", 1,
            ["Food Code", "Food Name", "Description", "Group", "Energy (kcal) (kcal)", "Fat (g)", "Protein (g)", "AOAC fibre (g)", "Satd FA /100g fd (g)", "Cholesterol (mg)", "Carbohydrate (g)", "Total sugars (g)"],
            ["13-669", "Watercress, fixture", "", "DG", "12", "0.1", "2.4", "0.4", "0", "0", "3", "1"],
            ["13-669", "Aubergine, fixture", "", "DG", "70", "3.2", "1.8", "2.9", "0.2", "0", "10", "3"],
            ["17-123", "Wine, fixture", "", "QE", "82", "0", "Tr", "N", "0", "0", "8", "7"]);
        WriteSheet(workbook, sheets, "1.4 Inorganics", 2,
            ["", "Food Name", "Sodium (mg)", "Potassium (mg)", "Calcium (mg)", "Phosphorus (mg)"],
            ["13-669", "Aubergine, fixture", "Tr", "0", "25", "N"],
            ["17-123", "Wine, fixture", "14", "100", "0", "14"],
            ["13-669", "Watercress, fixture", "42", "330", "170", "20"]);

    }
    Assert(CatalogUpdater.ImportFile(catalog, "UK CoFID", cofid, p, default) == 3, "Imports distinct CoFID names for a repeated food code");
    var firstCofidId = Scalar("SELECT id FROM foods WHERE name='Watercress, fixture'");
    Assert(CatalogUpdater.ImportFile(catalog, "UK CoFID", cofid, p, default) == 3 &&
        Equals(firstCofidId, Scalar("SELECT id FROM foods WHERE name='Watercress, fixture'")) &&
        CatalogReleaseManager.Counts(catalog, CatalogUpdater.InstalledSources(catalog))["UK CoFID"] == 3,
        "Repeat imports keep stable CoFID IDs and source totals");
    Assert(Convert.ToDouble(Scalar("SELECT potassium FROM catalog_nutrient_values n JOIN foods f ON f.id=n.food_id WHERE f.name='Watercress, fixture'")) == 330 &&
        Scalar("SELECT phosphorus FROM catalog_nutrient_values n JOIN foods f ON f.id=n.food_id WHERE f.name='Aubergine, fixture'") == DBNull.Value &&
        Scalar("SELECT carbs FROM foods WHERE name='Watercress, fixture'") == DBNull.Value,
        "CoFID joins minerals to the exact food, preserves unknowns and keeps UK carbohydrate equivalents separate");
    Assert(Equals(Scalar("SELECT s.label FROM servings s JOIN foods f ON f.id=s.food_id WHERE f.name='Wine, fixture' AND s.ordinal=0"), "100 mL"),
        "The CoFID beverage serving keeps the publisher's volume basis");

    var afcd = Path.Combine(dir, "afcd.xlsx");
    var wrongUnits = Path.Combine(dir, "afcd-wrong-units.xlsx");
    WriteAfcdWorkbook(afcd, "mg");
    WriteAfcdWorkbook(wrongUnits, "g");
    Assert(CatalogUpdater.ImportFile(catalog, Food.AfcdSource, afcd, p, default) == 2, "AFCD joins mass and volume profiles into two foods");
    Assert(CatalogUpdater.ImportFile(catalog, Food.AfcdSource, afcd, p, default) == 2 &&
        CatalogUpdater.InstalledSources(catalog)[Food.AfcdSource] == "Release 3" &&
        CatalogReleaseManager.Counts(catalog, CatalogUpdater.InstalledSources(catalog))[Food.AfcdSource] == 2,
        "AFCD refresh uses stable IDs and retains its publication and count");
    long jam = Food.AfcdIdBase + 1, beverage = Food.AfcdIdBase + 2;
    Assert(Equals(Scalar($"SELECT label FROM servings WHERE food_id={jam} AND ordinal=0"), "100 g") &&
        Equals(Scalar($"SELECT label FROM servings WHERE food_id={beverage} AND ordinal=0"), "100 mL") &&
        Math.Abs(Convert.ToDouble(Scalar($"SELECT calories FROM foods WHERE id={beverage}")) - 60) < 1e-8 &&
        Equals(Scalar($"SELECT carbs FROM foods WHERE id={beverage}"), 14d) &&
        Equals(Scalar($"SELECT satfat FROM foods WHERE id={beverage}"), 0.4d),
        "AFCD uses the matching per-100 mL values, converts energy, and reads saturated fat in grams");
    Assert(Equals(Scalar($"SELECT added_sugars FROM catalog_nutrient_values WHERE food_id={jam}"), 0d) &&
        Equals(Scalar($"SELECT added_sugars FROM catalog_nutrient_values WHERE food_id={beverage}"), 8d) &&
        Equals(Scalar($"SELECT potassium FROM catalog_nutrient_values WHERE food_id={beverage}"), 20d) &&
        Equals(Scalar($"SELECT phosphorus FROM catalog_nutrient_values WHERE food_id={beverage}"), 17d) &&
        Equals(Scalar($"SELECT potassium FROM catalog_nutrient_values WHERE food_id={jam}"), DBNull.Value) &&
        Equals(Scalar($"SELECT source_url FROM catalog_nutrient_values WHERE food_id={beverage}"),
            "https://www.foodstandards.gov.au/science-data/food-nutrient-databases/afcd/search/food/F000002"),
        "AFCD retains separate added sugars, recorded zero, unknown minerals, and exact food provenance");
    string beforeRejectedAfcd = Digest();
    try
    {
        CatalogUpdater.ImportFile(catalog, Food.AfcdSource, wrongUnits, p, default);
        throw new Exception("Expected the invalid AFCD sodium unit to be rejected");
    }
    catch (InvalidDataException) { }
    Assert(Digest() == beforeRejectedAfcd, "A rejected AFCD workbook preserves the installed catalog");
    if (args.Length == 2)
    {
        int canada = CatalogUpdater.ImportFile(catalog, "Health Canada", args[0], p, default);
        int uk = CatalogUpdater.ImportFile(catalog, "UK CoFID", args[1], p, default);
        Assert(canada >= 5_000 && uk >= 2_800, "Both official releases loaded their published food records");
        Assert(Convert.ToDouble(Scalar("SELECT potassium FROM catalog_nutrient_values WHERE food_id=20000001704")) == 358 &&
            Convert.ToDouble(Scalar("SELECT phosphorus FROM catalog_nutrient_values WHERE food_id=20000001704")) == 22,
            "Official Canadian banana mineral values match the archive");
        Assert(Convert.ToDouble(Scalar("SELECT potassium FROM catalog_nutrient_values WHERE source_title LIKE 'UK CoFID 2021%14-318%'")) == 330 &&
            Convert.ToDouble(Scalar("SELECT phosphorus FROM catalog_nutrient_values WHERE source_title LIKE 'UK CoFID 2021%14-318%'")) == 23,
            "Official UK banana mineral values match the workbook");
        Console.WriteLine($"PASS: official releases imported {canada:N0} Canadian foods and {uk:N0} UK foods.");
    }
    Console.WriteLine("PASS: native C# source fixtures, Canadian minerals, UK CoFID, Australia AFCD, repeated imports, conversions, backup, rollback, and USDA discovery.");
}finally{Directory.Delete(dir,true);}

static void WriteAfcdWorkbook(string path, string sodiumUnit)
{
    using var document = SpreadsheetDocument.Create(path, DocumentFormat.OpenXml.SpreadsheetDocumentType.Workbook);
    var workbook = document.AddWorkbookPart();
    var sheets = new Sheets();
    workbook.Workbook = new Workbook(sheets);
    string[] headings = ["Public Food Key", "Food Name", "Classification", "Energy with dietary fibre, equated \n(kJ)",
        "Available carbohydrate, with sugar alcohols (g)", "Fat, total (g)", "Protein (g)", "Total dietary fibre (g)",
        "Total saturated fatty acids, equated (g)", "Cholesterol (mg)", $"Sodium (Na) ({sodiumUnit})", "Total sugars (g)",
        "Calcium (Ca) (mg)", "Added sugars (g)", "Potassium (K) (mg)", "Phosphorus (P) (mg)", "Total saturated fatty acids, equated (%T)"];
    WriteSheet(workbook, sheets, "All solids & liquids per 100 g", 1,
        ["Release 3 - Nutrient profiles (per 100 g)"], [], headings,
        ["F000001", "AFCD jam fixture", "27201", "418.4", "27", "0", "0.4", "1.2", "0", "0", "", "25", "2", "0", "", "", "0"],
        ["F000002", "AFCD drink fixture", "11103", "209.2", "12", "1", "0", "0", "0.3", "0", "15", "10", "3", "6", "18", "15", "30"]);
    WriteSheet(workbook, sheets, "Liquids only per 100 mL", 2,
        ["Release 3 - Nutrient profiles (per 100 mL)"], [], headings,
        ["F000002", "AFCD drink fixture", "11103", "251.04", "14", "1.2", "0", "0", "0.4", "0", "19", "12", "4", "8", "20", "17", "33"]);
}

static void WriteSheet(WorkbookPart workbook, Sheets sheets, string name, uint number, params string[][] rows)
{
    var part = workbook.AddNewPart<WorksheetPart>();
    var sheetData = new SheetData();
    for (int r = 0; r < rows.Length; r++)
    {
        var row = new Row { RowIndex = (uint)(r + 1) };
        for (int c = 0; c < rows[r].Length; c++)
            row.Append(new Cell { CellReference = $"{(char)('A' + c)}{r + 1}", DataType = CellValues.InlineString,
                InlineString = new InlineString(new Text(rows[r][c])) });
        sheetData.Append(row);
    }
    part.Worksheet = new Worksheet(sheetData);
    sheets.Append(new Sheet { Name = name, SheetId = number, Id = workbook.GetIdOfPart(part) });
}
sealed class InlineProgress(Action<UpdateProgress> report):IProgress<UpdateProgress>{public void Report(UpdateProgress value)=>report(value);}
