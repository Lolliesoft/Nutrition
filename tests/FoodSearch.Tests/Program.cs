using Microsoft.Data.Sqlite;
using NutritionDiary.Wpf;
using System.Security.Cryptography;
var dir=Path.Combine(Path.GetTempPath(),"caloriecontext search é # &-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(dir);
try{
    var catalog=Path.Combine(dir,"catalog.sqlite");var local=Path.Combine(dir,"diary.sqlite");
    void Exec(string path,string sql){using var c=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=path,Pooling=false}.ToString());c.Open();using var q=c.CreateCommand();q.CommandText=sql;q.ExecuteNonQuery();}
    void Assert(bool ok,string message){if(!ok)throw new Exception(message);}
    const string fields="calories REAL,carbs REAL,fat REAL,protein REAL,fiber REAL,satfat REAL,cholesterol REAL,sodium REAL,sugar REAL,calcium REAL";
    Exec(catalog,$"CREATE TABLE foods(id INTEGER PRIMARY KEY,name TEXT NOT NULL,kind TEXT NOT NULL,unit TEXT NOT NULL,reference REAL NOT NULL,{fields}); INSERT INTO foods(id,name,kind,unit,reference,calories) VALUES(1,'Tuna fish','Generic','g',100,90),(10000000001,'Tuna fish','Branded','g',100,100),(20000000001,'Tuna fish','Generic','g',100,110),(2,'Café latte','Generic','g',100,50);");
    Exec(local,$"CREATE TABLE custom_foods(id INTEGER PRIMARY KEY,name TEXT,unit TEXT,{fields}); CREATE TABLE favorites(food_id INTEGER,kind TEXT,PRIMARY KEY(food_id,kind)); CREATE TABLE recent_foods(food_id INTEGER,kind TEXT,name TEXT,used INTEGER,PRIMARY KEY(food_id,kind)); INSERT INTO custom_foods(id,name,unit,calories) VALUES(1,'Tuna fish custom','serving',99); INSERT INTO favorites VALUES(20000000001,'Generic'); INSERT INTO recent_foods VALUES(1,'Custom','Tuna fish custom',1),(10000000001,'Branded','Tuna fish',2);");
    string Digest()=>Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(catalog)));
    var digest=Digest();var engine=new FoodSearch(catalog,local);
    Task<List<Food>> Find(string text,string filter="All",bool fav=false,string priority="Relevance")=>engine.SearchAsync(text,filter,fav,priority,_=>{},CancellationToken.None);
    Assert((await Find("tun fis")).Count==4,"multi-token prefix and custom search");
    Assert((await Find("Tuna fish",priority:"Prefer Health Canada"))[0].Id==20000000001,"CNF priority");
    Assert((await Find("tuna","USDA")).Single().Id==10000000001,"USDA filter");
    Assert((await Find("tuna",fav:true)).Single().Id==20000000001,"favorites filter");
    Assert((await Find("",fav:true)).Single().Id==20000000001,"empty-query favorites shortcut");
    Assert((await Find("","USDA",fav:true)).Count==0,"favorite shortcut source filter");
    Assert((await Find("cafe")).Single().Id==2,"diacritics");
    Assert((await Find("\" OR * --")).Count==0,"operators treated as literals");
    Assert((await Find("","Recently used"))[0].Id==10000000001,"recent ordering across sources");
    Assert((await Find("","Custom")).Single().Kind=="Custom","custom empty search");
    Assert(digest==Digest(),"source catalog unchanged");
    await engine.StopAsync();
    Exec(catalog,"INSERT INTO foods(id,name,kind,unit,reference) VALUES(3,'Pineapple','Generic','g',100)");File.SetLastWriteTimeUtc(catalog,DateTime.UtcNow.AddSeconds(2));
    engine=new FoodSearch(catalog,local);Assert((await Find("pineapp")).Single().Id==3,"index rebuilt after source changes");await engine.StopAsync();
    // Force an unwritable cache destination without depending on OS permissions.
    string index=catalog+".fts5.sqlite";File.Delete(index);Directory.CreateDirectory(index);
    engine=new FoodSearch(catalog,local);string? fallback=null;
    var basic=await engine.SearchAsync("tuna fish","All",false,"Relevance",m=>{if(m.StartsWith("Basic search:"))fallback=m;},CancellationToken.None);
    Assert(basic.Count==4&&fallback!=null,"failed index build falls back to basic search");
    await engine.StopAsync();Directory.Delete(index);
    engine=new FoodSearch(catalog,local);Assert((await Find("tuna","USDA")).Single().Id==10000000001,"index rebuilt after obstruction removed");await engine.StopAsync();
    Assert(ProductIdentity.Gtin("036000291452")=="00036000291452","UPC normalized with leading zeros");
    Assert(ProductIdentity.Gtin("0036000291452")=="00036000291452","EAN alias");
    Assert(ProductIdentity.Gtin("036000291453")==null,"invalid check digit rejected");
    Exec(catalog,"CREATE TABLE product_metadata(food_id INTEGER PRIMARY KEY,gtin TEXT,published TEXT); CREATE INDEX product_gtin ON product_metadata(gtin,published DESC); INSERT INTO foods(id,name,kind,unit,reference,calories,carbs,fat,protein) VALUES(10000000002,'Tuna fish revised','Branded','g',100,120,1,2,3),(10000000003,'Test cereal','Branded','g',100,200,40,2,4),(10000000004,'Test cereal','Branded','g',100,200,40,2,4),(10000000005,'Test cereal','Branded','g',100,250,40,2,4); INSERT INTO product_metadata VALUES(10000000001,'00036000291452','2024-01-01'),(10000000002,'00036000291452','2026-01-01');");
    engine=new FoodSearch(catalog,local);var bar=await Find("036000291452");
    Assert(bar.Count==2&&bar[0].Id==10000000002&&bar[1].Id==10000000001,"barcode returns both versions newest first");
    Assert(bar.All(food => food.Ingredients is null && food.MarketCountry is null), "Old catalog metadata without label columns remains readable");
    Assert((await Find("0036000291452","USDA")).Count==2,"EAN alias and source filter");
    Assert((await Find("036000291452","Health Canada")).Count==0,"barcode source filtering");
    Assert((await Find("036000291452",fav:true)).Count==0,"barcode favorites filtering");
    Assert((await Find("036000291452","Recently used")).Single().Id==10000000001,"barcode recent filter");
    Assert((await Find("tuna revised")).Single().Published=="2026-01-01","FTS still returns metadata");
    Assert(ProductIdentity.Groups(bar).Single().Count==2,"same GTIN groups differing formulations but retains both");
    var cereal=await Find("test cereal");var groups=ProductIdentity.Groups(cereal);
    Assert(groups.Count==2&&groups.Any(g=>g.Count==2),"exact same name and nutrients grouped, distinct formulation stays separate");
    Assert(ProductIdentity.Groups(cereal.Select(f=>f with{Kind="Generic"})).Count==3,"generic foods never grouped");
    Assert(ProductIdentity.Groups(cereal.Select(f=>f with{Nutrition=f.Nutrition with{Protein=null}})).Count==3,"incomplete key nutrients do not group");
    await engine.StopAsync();

    Exec(catalog, """
        ALTER TABLE product_metadata ADD COLUMN ingredients TEXT;
        ALTER TABLE product_metadata ADD COLUMN market_country TEXT;
        UPDATE product_metadata SET ingredients='Fish, water',market_country='United States' WHERE food_id=10000000001;
        UPDATE product_metadata SET ingredients='Fish, milk',market_country='Canada' WHERE food_id=10000000002;
        """);
    engine = new FoodSearch(catalog, local);
    var labelled = await Find("036000291452");
    Assert(labelled.Select(food => (food.Ingredients, food.MarketCountry)).SequenceEqual(new (string? Ingredients, string? MarketCountry)[]
        { ("Fish, milk", "Canada"), ("Fish, water", "United States") }), "Barcode versions carry their own ingredients and market");
    Assert((await Find("tuna revised")).Single().Ingredients == "Fish, milk", "Search by name also returns ingredient text");
    Assert((await Find("", "Recently used")).Single(food => food.Id == 10000000001).Ingredients == "Fish, water", "Recent search preserves product-version ingredients");
    Assert((await Find("cafe")).Single().Ingredients is null, "An unrelated food has no imported label");
    await engine.StopAsync();

    Exec(catalog, """
        CREATE TABLE catalog_tree(library TEXT NOT NULL,node_id INTEGER NOT NULL,parent_id INTEGER,label TEXT NOT NULL,
            item_id INTEGER, PRIMARY KEY(library,node_id));
        CREATE INDEX idx_tree_parent ON catalog_tree(library,parent_id,node_id);
        INSERT INTO foods(id,name,kind,unit,reference,calories,sodium,fiber) VALUES
            (4,'Less dense tuna','Generic','g',200,160,220,8),
            (5,'Tuna broth','Generic','mL',100,40,35,0),
            (6,'Unreported tuna','Generic','g',100,NULL,NULL,NULL);
        UPDATE foods SET sodium=120,fiber=1 WHERE id=10000000001;
        INSERT INTO catalog_tree VALUES
            ('food',510,NULL,'Tuna alternatives',NULL),
            ('food',601,510,'Legacy tuna',1),('food',602,510,'Less dense tuna',4),
            ('food',603,510,'Tuna broth',5),('food',604,510,'Unreported tuna',6),
            ('food',10000000001,510,'Imported tuna',10000000001);
        """);
    string beforeAlternatives = Digest();
    engine = new FoodSearch(catalog, local);
    var legacyTuna = (await Find("Tuna fish", "Legacy")).Single();
    var category = await engine.AlternativesAsync(legacyTuna, AlternativeOrder.Name, default);
    Assert(category.Category == "Tuna alternatives" && category.Foods.Select(food => food.Id).SequenceEqual([4L, 5L, 10_000_000_001L, 6L]),
        "Legacy category lookup resolves the actual tree parent and excludes the selected food");
    foreach (var order in new[] { AlternativeOrder.Calories, AlternativeOrder.Sodium, AlternativeOrder.Fibre })
    {
        var ranked = await engine.AlternativesAsync(legacyTuna, order, default);
        Assert(ranked.Foods.Select(food => food.Id).SequenceEqual([4L, 10_000_000_001L]),
            "Ranking uses the same per-100 g basis and excludes unreported or mixed-unit values");
    }
    var imported = category.Foods.Single(food => food.Id == 10_000_000_001L);
    Assert(imported.Published == "2024-01-01" && (await engine.AlternativesAsync(imported, AlternativeOrder.Name, default))
        .Foods.Any(food => food.Id == legacyTuna.Id), "Imported alternatives retain publication metadata and resolve their tree node");
    var custom = (await Find("", "Custom")).Single();
    Assert((await engine.AlternativesAsync(custom, AlternativeOrder.Name, default)).Category is null,
        "A custom item with the same ID as a catalog food uses manual search");
    Assert(beforeAlternatives == Digest(), "Category queries leave the source catalog unchanged");
    await engine.StopAsync();
    Console.WriteLine("Food search and category alternatives passed.");
}finally{Directory.Delete(dir,true);}
