using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;
using Microsoft.VisualBasic.FileIO;

namespace NutritionDiary.Wpf;

public record UpdateOptions(bool Usda, bool Cnf, bool Off, string? Restaurant)
{
    public bool Cofid { get; init; }
    public bool Afcd { get; init; }
}
public record UpdateProgress(string Message, double? Percent = null, bool Log = true);
public record UpdateResult(int Succeeded, int Failed, bool Cancelled)
{
    public string Summary => $"{Succeeded} source(s) updated, {Failed} failed." + (Cancelled ? " Cancelled; completed sources retained." : "");
}

// All IO is local to the catalog, never the personal diary. No external process is launched.
public static partial class CatalogUpdater
{
    const string UsdaPage = "https://fdc.nal.usda.gov/download-datasets/";
    const string OffUrl = "https://static.openfoodfacts.org/data/en.openfoodfacts.org.products.csv.gz";
    static readonly string[] Fields = "calories carbs fat protein fiber satfat cholesterol sodium sugar calcium".Split(' ');
    const long UsdaBase = Food.UsdaIdBase;
    const long CnfBase=Food.CnfIdBase, OffBase=100_000_000_000_000, RestBase=1_000_000_000_000_000;
    internal const string CnfDatasetUrl = "https://open.canada.ca/data/en/dataset/1b6139bd-ed7e-4043-bc28-ff00e10f3109";
    static readonly Dictionary<string, string> UsdaTypes = new()
    {
        ["foundation_food"] = "Foundation foods", ["sr_legacy_food"] = "SR Legacy",
        ["survey_fndds_food"] = "Survey foods", ["branded_food"] = "Branded foods"
    };
    // FoodData Central food_nutrient.csv amounts are per 100 g, in g for sugars and mg for minerals.
    static readonly Dictionary<long, string> UsdaSupplementalNutrients = new()
    {
        [1235] = "added_sugars", [1092] = "potassium", [1091] = "phosphorus"
    };
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    static readonly HttpClient Http = MakeHttp();
    static HttpClient MakeHttp(){var h=new HttpClient{Timeout=TimeSpan.FromMinutes(5)};h.DefaultRequestHeaders.UserAgent.ParseAdd("CalorieContext/0.5.5 (desktop nutrition catalog updater)");return h;}
    static double? Number(string? s)=>double.TryParse(s,NumberStyles.Float,Inv,out var x)&&double.IsFinite(x)&&x>=0?x:null;
    static long Id(string s)=>long.Parse(s,NumberStyles.None,Inv);
    static string G(double x)=>x.ToString("G",Inv);
    static long Hash(string s,int bytes){var b=SHA256.HashData(Encoding.UTF8.GetBytes(s));long n=0;for(int i=0;i<bytes;i++)n=(n<<8)|b[i];return n;}
    static string Value(Dictionary<string,string> r,string key)=>r.TryGetValue(key,out var v)?v:"";
    static void Report(IProgress<UpdateProgress> p,string s,double? percent=null,bool log=true)=>p.Report(new(s,percent,log));

    // Success markers are written to the staged catalog and become visible only on installation.
    public static Dictionary<string,string> InstalledSources(string catalog)
    {
        using var db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=catalog,Mode=SqliteOpenMode.ReadOnly,Pooling=false}.ToString());db.Open();
        using var c=db.CreateCommand();c.CommandText="SELECT key,value FROM metadata WHERE key IN ('last_update_USDA','last_update_Health Canada','last_update_Open Food Facts','last_update_UK CoFID',$afcd)";
        c.Parameters.AddWithValue("$afcd", "last_update_" + Food.AfcdSource);
        using var r=c.ExecuteReader();var result=new Dictionary<string,string>(StringComparer.Ordinal);
        while(r.Read())if(!r.IsDBNull(1)&&!string.IsNullOrWhiteSpace(r.GetString(1)))result[r.GetString(0)["last_update_".Length..]]=r.GetString(1);
        return result;
    }
    public static bool CanSelectSource(bool installed,bool allowRefresh,bool running)=>!running&&(!installed||allowRefresh);

    public static string DiscoverUsdaUrl(string html)
    {
        var candidates=new List<(string Date,string Url)>();
        foreach(Match m in Regex.Matches(html,"href\\s*=\\s*[\"']([^\"']+)[\"']",RegexOptions.IgnoreCase)){
            if(!Uri.TryCreate(new Uri(UsdaPage),WebUtility.HtmlDecode(m.Groups[1].Value),out var uri)||uri.Scheme!="https"||uri.Host!="fdc.nal.usda.gov")continue;
            var date=Regex.Match(uri.AbsolutePath,@"FoodData_Central_csv_(\d{4}-\d{2}-\d{2})\.zip$",RegexOptions.IgnoreCase);
            if(date.Success)candidates.Add((date.Groups[1].Value,uri.AbsoluteUri));
        }
        return candidates.OrderByDescending(x=>x.Date,StringComparer.Ordinal).FirstOrDefault().Url??throw new InvalidDataException("USDA full CSV link not found. The provider may have changed its download page.");
    }
    static async Task<string> Download(string url,string folder,IProgress<UpdateProgress> p,CancellationToken ct)
    {
        var name=Path.GetFileName(new Uri(url).AbsolutePath);var file=Path.Combine(folder,name);
        Report(p,"Downloading "+name,0);
        using var response=await Http.GetAsync(url,HttpCompletionOption.ResponseHeadersRead,ct).ConfigureAwait(false);response.EnsureSuccessStatusCode();
        var total=response.Content.Headers.ContentLength;long done=0;var last=System.Diagnostics.Stopwatch.StartNew();
        await using var input=await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        await using var output=new FileStream(file,FileMode.CreateNew,FileAccess.Write,FileShare.None,1024*1024,true);
        var buffer=new byte[1024*1024];int n;
        while((n=await input.ReadAsync(buffer.AsMemory(),ct).ConfigureAwait(false))>0){await output.WriteAsync(buffer.AsMemory(0,n),ct).ConfigureAwait(false);done+=n;
            if(last.ElapsedMilliseconds>=250){Report(p,$"Downloaded {done/1048576.0:N1} MB"+(total>0?$" / {total.Value/1048576.0:N1} MB":""),total>0?Math.Min(100,100.0*done/total.Value):null,false);last.Restart();}}
        if(total.HasValue&&done!=total.Value)throw new IOException("Incomplete download.");
        Report(p,$"Downloaded {done/1048576.0:N1} MB",100);return file;
    }
    public static async Task<UpdateResult> RunAsync(string catalog,UpdateOptions o,IProgress<UpdateProgress> p,CancellationToken ct)
    {
        catalog=Path.GetFullPath(catalog);var parent=Path.GetDirectoryName(catalog)!;
        using var updateLock=new FileStream(catalog+".update.lock",FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
        int ok=0,failed=0;bool cancelled=false;
        var jobs=new List<(string Name,string? Url,string? Local)>();
        if(o.Usda)jobs.Add(("USDA",null,null));if(o.Cnf)jobs.Add(("Health Canada",null,null));if(o.Off)jobs.Add(("Open Food Facts",OffUrl,null));if(o.Restaurant!=null)jobs.Add(("Restaurant",null,o.Restaurant));
        if (o.Cofid) jobs.Add(("UK CoFID", CofidWorkbookUrl, null));
        if (o.Afcd) jobs.Add((Food.AfcdSource, AfcdWorkbookUrl, null));
        foreach(var job in jobs){string dir=Path.Combine(parent,"caloriecontext-update-"+Guid.NewGuid().ToString("N"));
            try{ct.ThrowIfCancellationRequested();Directory.CreateDirectory(dir);Report(p,"Starting "+job.Name);
                var url=job.Url;if(job.Name is "USDA" or "Health Canada")url=await CatalogReleaseManager.LatestUrl(job.Name,ct,InstalledSources(catalog).GetValueOrDefault(job.Name)).ConfigureAwait(false);
                var archive=job.Local??await Download(url!,dir,p,ct).ConfigureAwait(false);
                var count=ImportFile(catalog,job.Name,archive,p,ct);ok++;Report(p,$"{job.Name}: {count:N0} rows imported or refreshed.",100);
            }catch(OperationCanceledException) when(ct.IsCancellationRequested){cancelled=true;break;}
            catch(Exception ex){failed++;Report(p,job.Name+" failed: "+ex.Message);}
            finally{try{if(Directory.Exists(dir))Directory.Delete(dir,true);}catch(IOException ex){Report(p,"Temporary folder cleanup failed: "+ex.Message);}catch(UnauthorizedAccessException ex){Report(p,"Temporary folder cleanup failed: "+ex.Message);}}
        }
        return new(ok,failed,cancelled||ct.IsCancellationRequested);
    }
    static void Copy(string from,string to,CancellationToken ct){using var a=File.OpenRead(from);using var b=new FileStream(to,FileMode.CreateNew,FileAccess.Write,FileShare.None);var buf=new byte[1024*1024];int n;while((n=a.Read(buf,0,buf.Length))>0){ct.ThrowIfCancellationRequested();b.Write(buf,0,n);}b.Flush(true);}
    // Public for offline fixture tests; caller must hold exclusive updater access and close catalog readers.
    public static int ImportFile(string catalog,string source,string archive,IProgress<UpdateProgress> p,CancellationToken ct)
    {
        string stage=catalog+"."+Guid.NewGuid().ToString("N")+".stage",backup=Path.ChangeExtension(catalog,".before-update.sqlite"),tempBackup=stage+".backup";
        try{Report(p,"Preparing a temporary copy of the catalog");Copy(catalog,stage,ct);ct.ThrowIfCancellationRequested();int count;
            using(var db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=stage,Mode=SqliteOpenMode.ReadWrite,Pooling=false}.ToString())){
                db.Open();using(var cmd=db.CreateCommand()){cmd.CommandText="PRAGMA foreign_keys=ON; PRAGMA temp_store=FILE; PRAGMA journal_mode=DELETE;";cmd.ExecuteNonQuery();}
                using(var tx=db.BeginTransaction())using(var w=new Writer(db,tx,ct,p)){
                    count = source switch
                    {
                        "USDA" => ImportUsda(w, archive),
                        "USDA product metadata" => ImportUsdaMetadata(w, archive, true),
                        "USDA nutrient values" => ImportUsdaNutrientValues(w, archive),
                        "Health Canada" => ImportCnf(w, archive),
                        "UK CoFID" => ImportCofid(w, archive),
                        Food.AfcdSource => ImportAfcd(w, archive),
                        "Open Food Facts" => ImportOff(w, archive),
                        "Restaurant" => ImportRestaurant(w, archive),
                        _ => throw new ArgumentException("Unknown source")
                    };
                    if(count==0)throw new InvalidDataException(source == "USDA nutrient values"
                        ? "No installed USDA records matched reported nutrient values in this archive."
                        : "No usable foods; previous catalog retained.");
                    if (source is not ("USDA product metadata" or "USDA nutrient values"))
                        w.Meta("last_update_" + source, source switch
                        {
                            "UK CoFID" => "2021",
                            Food.AfcdSource => AfcdEdition,
                            _ => Path.GetFileName(archive)
                        });
                    ct.ThrowIfCancellationRequested();
                    tx.Commit();
                }
                Report(p,"Checking database integrity (this may take a while)");ct.ThrowIfCancellationRequested();
                using var check=db.CreateCommand();check.CommandText="PRAGMA integrity_check";if(!Equals(check.ExecuteScalar(),"ok"))throw new InvalidDataException("SQLite integrity check failed.");check.CommandText="PRAGMA foreign_key_check";using var r=check.ExecuteReader();if(r.Read())throw new InvalidDataException("SQLite foreign-key check failed.");
            }
            ct.ThrowIfCancellationRequested();if(!File.Exists(backup)){Copy(catalog,tempBackup,ct);ct.ThrowIfCancellationRequested();File.Move(tempBackup,backup);}
            Report(p,"Installing verified catalog");ct.ThrowIfCancellationRequested();File.Replace(stage,catalog,null);return count;
        }finally{foreach(var f in new[]{stage,stage+"-journal",stage+"-wal",stage+"-shm",tempBackup})try{File.Delete(f);}catch(IOException){}catch(UnauthorizedAccessException){}}
    }
    // Stream rows, including quoted delimiters and multiline text. Reject unexpected schemas.
    static IEnumerable<Dictionary<string,string>> Rows(Stream stream,char delimiter,CancellationToken ct,params string[] required)
    {
        using var parser=new TextFieldParser(stream,Encoding.UTF8,true);parser.TextFieldType=FieldType.Delimited;parser.SetDelimiters(delimiter.ToString());parser.HasFieldsEnclosedInQuotes=true;parser.TrimWhiteSpace=false;
        var headers=parser.ReadFields()??throw new InvalidDataException("Missing CSV header.");for(int i=0;i<headers.Length;i++)headers[i]=headers[i].Trim().TrimStart('\uFEFF');
        if(headers.Distinct(StringComparer.OrdinalIgnoreCase).Count()!=headers.Length||required.Any(k=>!headers.Contains(k,StringComparer.OrdinalIgnoreCase)))throw new InvalidDataException("Unexpected source columns: expected "+string.Join(", ",required));
        while(!parser.EndOfData){ct.ThrowIfCancellationRequested();var values=parser.ReadFields();if(values==null)continue;if(values.Length!=headers.Length)throw new InvalidDataException($"CSV row has {values.Length} fields, expected {headers.Length}.");var row=new Dictionary<string,string>(headers.Length,StringComparer.OrdinalIgnoreCase);for(int i=0;i<headers.Length;i++)row.Add(headers[i],values[i]);yield return row;}
    }
    static IEnumerable<Dictionary<string,string>> ZipRows(ZipArchive zip,string name,bool optional,CancellationToken ct,params string[] required)
    {var entries=zip.Entries.Where(e=>Path.GetFileName(e.FullName).Equals(name,StringComparison.OrdinalIgnoreCase)).ToArray();if(entries.Length==0&&optional)yield break;if(entries.Length!=1)throw new InvalidDataException("Expected exactly one "+name);using var s=entries[0].Open();foreach(var r in Rows(s,',',ct,required))yield return r;}

    sealed class Writer:IDisposable
    {
        public readonly SqliteConnection Db;public readonly SqliteTransaction Tx;public readonly CancellationToken Ct;public readonly IProgress<UpdateProgress> P;
        readonly Dictionary<string,SqliteCommand> commands=new();readonly Dictionary<long,(string,long)> categories=new();
        public Writer(SqliteConnection db,SqliteTransaction tx,CancellationToken ct,IProgress<UpdateProgress> p){Db=db;Tx=tx;Ct=ct;P=p;}
        public SqliteCommand Command(string sql){var cmd=Db.CreateCommand();cmd.Transaction=Tx;cmd.CommandText=sql;cmd.CommandTimeout=0;return cmd;}
        public void Exec(string sql,params object?[] values){Ct.ThrowIfCancellationRequested();if(!commands.TryGetValue(sql,out var cmd)){cmd=Command(sql);for(int i=0;i<values.Length;i++)cmd.Parameters.AddWithValue("$p"+i,DBNull.Value);commands.Add(sql,cmd);}for(int i=0;i<values.Length;i++)cmd.Parameters[i].Value=values[i]??DBNull.Value;cmd.ExecuteNonQuery();}
        public void Meta(string k,string v)=>Exec("INSERT OR REPLACE INTO metadata VALUES($p0,$p1)",k,v);
        public void Tick(string label,int n){if(n%10000==0)Report(P,$"{label}: {n:N0} rows processed",null,false);}
        public void PrepareReportedNutrients() => Exec("""
            CREATE TABLE IF NOT EXISTS catalog_nutrient_values (
                food_id INTEGER PRIMARY KEY REFERENCES foods(id) ON DELETE CASCADE,
                added_sugars REAL, potassium REAL, phosphorus REAL, source_title TEXT NOT NULL, source_url TEXT NOT NULL
            );
            """);

        public void PutReportedNutrients(long id, double? potassium, double? phosphorus, string title, string url,
            double? addedSugars = null)
        {
            if (potassium is null && phosphorus is null && addedSugars is null)
            {
                Exec("DELETE FROM catalog_nutrient_values WHERE food_id=$p0", id);
                return;
            }
            Exec("""
                INSERT INTO catalog_nutrient_values(food_id,potassium,phosphorus,source_title,source_url,added_sugars)
                VALUES($p0,$p1,$p2,$p3,$p4,$p5)
                ON CONFLICT(food_id) DO UPDATE SET potassium=excluded.potassium,phosphorus=excluded.phosphorus,
                    source_title=excluded.source_title,source_url=excluded.source_url,added_sugars=excluded.added_sugars
                """, id, potassium, phosphorus, title, url, addedSugars);
        }

        public void Put(long root,string source,long categoryBase,string category,long fid,string name,string kind,double?[] vals,double? serving=null,string? label=null,string unit="g")
        {
            category=string.IsNullOrWhiteSpace(category)?"Other foods":category.Trim();long node=categoryBase+Hash(category,4);
            if(!categories.TryGetValue(node,out var known)){
                Exec("INSERT OR IGNORE INTO catalog_tree VALUES('food',$p0,NULL,$p1,NULL)",root,source);
                Exec("INSERT OR IGNORE INTO catalog_tree VALUES('food',$p0,$p1,$p2,NULL)",node,root,category);
                using var c=Command("SELECT label,parent_id FROM catalog_tree WHERE library='food' AND node_id=$node");c.Parameters.AddWithValue("$node",node);using var r=c.ExecuteReader();if(!r.Read()||r.GetString(0)!=category||r.GetInt64(1)!=root)throw new InvalidDataException("Category ID collision.");categories.Add(node,(category,root));
            }else if(known!=(category,root))throw new InvalidDataException("Category ID collision.");
            var args=new object?[]{fid,name,kind,node,unit}.Concat(vals.Select(v=>(object?)v)).ToArray();
            Exec($"INSERT INTO foods(id,name,kind,category_id,unit,reference,{string.Join(",",Fields)},source_offset) VALUES($p0,$p1,$p2,$p3,$p4,100,{string.Join(",",Enumerable.Range(5,Fields.Length).Select(i=>"$p"+i))},NULL) ON CONFLICT(id) DO UPDATE SET name=excluded.name,kind=excluded.kind,category_id=excluded.category_id,unit=excluded.unit,reference=excluded.reference,{string.Join(",",Fields.Select(f=>f+"=excluded."+f))}",args);
            Exec("DELETE FROM servings WHERE food_id=$p0",fid);int i=0;
            if(serving is double size&&size>0)Exec("INSERT INTO servings VALUES($p0,$p1,$p2,$p3)",fid,i++,label??$"Serving ({G(size)} {unit})",size);
            Exec("INSERT INTO servings VALUES($p0,$p1,$p2,$p3)",fid,i++,$"100 {unit}",100);Exec("INSERT INTO servings VALUES($p0,$p1,$p2,$p3)",fid,i,unit,1);
            Exec("INSERT INTO catalog_tree VALUES('food',$p0,$p1,$p2,$p0) ON CONFLICT(library,node_id) DO UPDATE SET parent_id=excluded.parent_id,label=excluded.label,item_id=excluded.item_id",fid,node,name);
        }
        public void Dispose(){foreach(var c in commands.Values)c.Dispose();}
    }
    static int ImportUsda(Writer w,string path)
    {
        using var z=ZipFile.OpenRead(path);var ct=w.Ct;
        var categories=ZipRows(z,"food_category.csv",true,ct,"id","description").ToDictionary(r=>r["id"],r=>r["description"]);
        var nutrients = new Dictionary<long, string>(UsdaSupplementalNutrients)
        {
            [1008] = "calories", [2048] = "energy_specific", [2047] = "energy_general", [1005] = "carbs",
            [1004] = "fat", [1003] = "protein", [1079] = "fiber", [1258] = "satfat", [1253] = "cholesterol",
            [1093] = "sodium", [2000] = "sugar", [1087] = "calcium"
        };
        w.Exec("CREATE TEMP TABLE stage(id INTEGER PRIMARY KEY,name TEXT,kind TEXT,category TEXT,brand TEXT,serving REAL,servinglabel TEXT,published TEXT);");
        Report(w.P,"USDA: reading food descriptions");int n=0;
        foreach(var r in ZipRows(z,"food.csv",false,ct,"fdc_id","data_type","description")){
            var fid=Id(r["fdc_id"]);var name=r["description"].Trim();if(fid<=0||fid>=UsdaBase||name.Length==0||!UsdaTypes.TryGetValue(r["data_type"],out var typ))continue;
            var cat=categories.GetValueOrDefault(Value(r,"food_category_id"),"Other foods");
            w.Exec("INSERT INTO stage(id,name,kind,category,published) VALUES($p0,$p1,$p2,$p3,$p4)",fid,name,r["data_type"]=="branded_food"?"Branded":"Generic",typ+" / "+cat,ProductIdentity.Publication(Value(r,"publication_date")));w.Tick("USDA foods",++n);
        }
        Report(w.P,"USDA: reading brands and servings");n=0;
        foreach(var r in ZipRows(z,"branded_food.csv",true,ct,"fdc_id")){
            var brand=Value(r,"brand_name").Trim();if(brand.Length==0)brand=Value(r,"brand_owner").Trim();var cat=Value(r,"branded_food_category").Trim();if(cat.Length==0)cat="Other products";
            var size=Number(Value(r,"serving_size"));if(Value(r,"serving_size_unit").Trim().ToLowerInvariant() is not ("g" or "gram" or "grams")||size<=0)size=null;
            var label=Value(r,"household_serving_fulltext").Trim();if(size is double g)label=(label.Length==0?"Serving":label)+$" ({G(g)} g)";
            w.Exec("UPDATE stage SET brand=$p0,category=$p1,serving=$p2,servinglabel=$p3 WHERE id=$p4 AND kind='Branded'",brand,"Branded foods / "+cat,size,label,Id(r["fdc_id"]));w.Tick("USDA brands",++n);
        }
        StageUsdaNutrients(w, z, nutrients);
        Report(w.P,"USDA: merging foods into the offline catalog");
        var pivot=string.Join(",",Fields.Concat(new[]{"energy_specific","energy_general"}).Select(f=>$"MAX(CASE WHEN key='{f}' THEN val END) AS {f}"));
        using var c=w.Command($"SELECT s.id,s.name,s.kind,s.category,s.brand,s.serving,s.servinglabel,COALESCE(n.calories,n.energy_specific,n.energy_general),{string.Join(",",Fields.Skip(1).Select(f=>"n."+f))} FROM stage s JOIN (SELECT id,{pivot} FROM nutr GROUP BY id) n ON s.id=n.id WHERE COALESCE(n.calories,n.energy_specific,n.energy_general) IS NOT NULL ORDER BY s.id");
        using var reader=c.ExecuteReader();int count=0;
        while(reader.Read()){ct.ThrowIfCancellationRequested();var name=reader.GetString(1);if(!reader.IsDBNull(4)&&reader.GetString(4).Length>0)name=reader.GetString(4)+": "+name;
            var values=Enumerable.Range(7,10).Select(i=>reader.IsDBNull(i)?(double?)null:reader.GetDouble(i)).ToArray();
            w.Put(90_000_000_000,"USDA FoodData Central",30_000_000_000,reader.GetString(3),UsdaBase+reader.GetInt64(0),name,reader.GetString(2),values,reader.IsDBNull(5)?null:reader.GetDouble(5),reader.IsDBNull(6)?null:reader.GetString(6));w.Tick("USDA catalog",++count);
        }
        reader.Close();
        MergeUsdaNutrientValues(w);
        ImportUsdaMetadata(w,path,false);w.Meta("usda_import_"+Path.GetFileName(path),count.ToString(Inv));return count;
    }

    public static int BackfillUsdaNutrientValues(string catalog, string archive, IProgress<UpdateProgress> p, CancellationToken ct)
    {
        using var updateLock = new FileStream(catalog + ".update.lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        return ImportFile(catalog, "USDA nutrient values", archive, p, ct);
    }

    static int ImportUsdaNutrientValues(Writer w, string path)
    {
        using var archive = ZipFile.OpenRead(path);
        w.Exec("CREATE TEMP TABLE stage(id INTEGER PRIMARY KEY, kind TEXT, published TEXT);");
        Report(w.P, "USDA: matching FoodData Central records");
        foreach (var row in ZipRows(archive, "food.csv", false, w.Ct, "fdc_id", "data_type"))
        {
            var id = Id(row["fdc_id"]);
            var type = row["data_type"];
            if (id <= 0 || id >= UsdaBase || !UsdaTypes.ContainsKey(type)) continue;
            w.Exec("INSERT INTO stage VALUES($p0,$p1,$p2)", id, type == "branded_food" ? "Branded" : "Generic",
                ProductIdentity.Publication(Value(row, "publication_date")));
        }
        StageUsdaNutrients(w, archive, UsdaSupplementalNutrients);
        return MergeUsdaNutrientValues(w);
    }

    static void StageUsdaNutrients(Writer w, ZipArchive archive, Dictionary<long, string> map)
    {
        w.Exec("CREATE TEMP TABLE nutr(id INTEGER,key TEXT,val REAL,PRIMARY KEY(id,key));");
        Report(w.P, "USDA: reading nutrient rows (large archive)");
        int count = 0;
        foreach (var row in ZipRows(archive, "food_nutrient.csv", false, w.Ct, "fdc_id", "nutrient_id", "amount"))
        {
            if (map.TryGetValue(Id(row["nutrient_id"]), out var key) && Number(row["amount"]) is double amount)
                w.Exec("INSERT OR IGNORE INTO nutr VALUES($p0,$p1,$p2)", Id(row["fdc_id"]), key, amount);
            w.Tick("USDA nutrients", ++count);
        }
    }

    static int MergeUsdaNutrientValues(Writer w)
    {
        Report(w.P, "USDA: updating reported potassium, phosphorus and added sugars");
        w.Exec("""
            CREATE TABLE IF NOT EXISTS usda_nutrient_values(
                food_id INTEGER PRIMARY KEY REFERENCES foods(id) ON DELETE CASCADE,
                added_sugars REAL, potassium REAL, phosphorus REAL, published TEXT
            );
            """);
        w.Exec("""
            DELETE FROM usda_nutrient_values WHERE food_id IN (
                SELECT f.id FROM stage s JOIN foods f ON f.id=$p0+s.id AND f.kind=s.kind AND f.unit='g' AND f.reference=100
            );
            """, UsdaBase);
        using var insert = w.Command("""
            INSERT INTO usda_nutrient_values(food_id,added_sugars,potassium,phosphorus,published)
            SELECT f.id,MAX(CASE WHEN n.key='added_sugars' THEN n.val END),
                MAX(CASE WHEN n.key='potassium' THEN n.val END),MAX(CASE WHEN n.key='phosphorus' THEN n.val END),s.published
            FROM stage s JOIN foods f ON f.id=$base+s.id AND f.kind=s.kind AND f.unit='g' AND f.reference=100
            JOIN nutr n ON n.id=s.id AND n.key IN ('added_sugars','potassium','phosphorus')
            GROUP BY f.id
            """);
        insert.Parameters.AddWithValue("$base", UsdaBase);
        w.Ct.ThrowIfCancellationRequested();
        return insert.ExecuteNonQuery();
    }
    // Metadata-only repair reads the matching local release archive, not nutrient CSVs.
    public static int BackfillUsdaMetadata(string catalog,string archive,IProgress<UpdateProgress> p,CancellationToken ct)
    {
        using var updateLock=new FileStream(catalog+".update.lock",FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
        return ImportFile(catalog,"USDA product metadata",archive,p,ct);
    }
    static int ImportUsdaMetadata(Writer w,string path,bool repair)
    {
        if(repair){using var installed=w.Command("SELECT value FROM metadata WHERE key='last_update_USDA'");if(installed.ExecuteScalar() is not string release||!string.Equals(release,Path.GetFileName(path),StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("Choose the original USDA ZIP matching your installed release filename. A different release requires a normal catalog refresh.");}
        w.Exec("""
            CREATE TABLE IF NOT EXISTS product_metadata(
                food_id INTEGER PRIMARY KEY REFERENCES foods(id), gtin TEXT, published TEXT, ingredients TEXT, market_country TEXT
            );
            CREATE INDEX IF NOT EXISTS product_gtin ON product_metadata(gtin,published DESC);
            CREATE TEMP TABLE product_stage(food_id INTEGER PRIMARY KEY, gtin TEXT, published TEXT, ingredients TEXT, market_country TEXT);
            """);
        var columns = ProductIdentity.MetadataColumns(w.Db, w.Tx);
        foreach (var column in new[] { "ingredients", "market_country" })
            if (!columns.Contains(column)) w.Exec($"ALTER TABLE product_metadata ADD COLUMN {column} TEXT");

        Report(w.P, "Reading USDA ingredient lists, markets, barcodes and publication dates");
        using var z = ZipFile.OpenRead(path);
        int n = 0;
        foreach (var r in ZipRows(z, "branded_food.csv", !repair, w.Ct, "fdc_id"))
        {
            if (!long.TryParse(r["fdc_id"], out var id) || id <= 0 || id >= UsdaBase) continue;
            w.Exec("INSERT OR REPLACE INTO product_stage(food_id,gtin,ingredients,market_country) VALUES($p0,$p1,$p2,$p3)",
                UsdaBase + id, ProductIdentity.Gtin(Value(r, "gtin_upc")), OptionalText(r, "ingredients"), OptionalText(r, "market_country"));
            w.Tick("USDA product metadata", ++n);
        }
        foreach(var r in ZipRows(z,"food.csv",false,w.Ct,"fdc_id")){
            if(!long.TryParse(r["fdc_id"],out var id)||id<=0||id>=UsdaBase||Value(r,"data_type")!="branded_food")continue;
            var date=ProductIdentity.Publication(Value(r,"publication_date"));if(date!=null)w.Exec("UPDATE product_stage SET published=$p0 WHERE food_id=$p1",date,UsdaBase+id);
        }
        w.Exec("""
            INSERT INTO product_metadata(food_id,gtin,published,ingredients,market_country)
            SELECT s.food_id,s.gtin,s.published,s.ingredients,s.market_country
            FROM product_stage s JOIN foods f ON f.id=s.food_id WHERE f.kind='Branded'
            ON CONFLICT(food_id) DO UPDATE SET gtin=excluded.gtin,published=excluded.published,
                ingredients=coalesce(excluded.ingredients,product_metadata.ingredients),
                market_country=coalesce(excluded.market_country,product_metadata.market_country);
            """);
        using var stats = w.Command("""
            SELECT count(*),count(s.ingredients) FROM product_stage s JOIN foods f ON f.id=s.food_id
            WHERE f.kind='Branded' AND (s.gtin IS NOT NULL OR s.published IS NOT NULL OR s.ingredients IS NOT NULL OR s.market_country IS NOT NULL)
            """);
        using var counts = stats.ExecuteReader();
        counts.Read();
        int count = counts.GetInt32(0);
        Report(w.P, $"USDA product details imported for {count:N0} matches, including {counts.GetInt32(1):N0} ingredient lists.");
        return count;

        static string? OptionalText(Dictionary<string, string> row, string key)
        {
            var value = Value(row, key).Trim();
            return value.Length == 0 ? null : value;
        }
    }
    static int ImportCnf(Writer w,string path)
    {
        using var z=ZipFile.OpenRead(path);var ct=w.Ct;Report(w.P,"Health Canada: checking nutrient definitions and units");
        int potassiumIndex = Fields.Length, phosphorusIndex = Fields.Length + 1;
        var mapping=new Dictionary<long,(int Index,string Unit)>{{208,(0,"kcal")},{205,(1,"g")},{204,(2,"g")},{203,(3,"g")},{291,(4,"g")},{606,(5,"g")},{601,(6,"mg")},{307,(7,"mg")},{269,(8,"g")},{301,(9,"mg")},
            {306,(potassiumIndex,"mg")},{305,(phosphorusIndex,"mg")}};
        var defs=ZipRows(z,"nutrient_name.csv",false,ct,"Nutrient_Code","Nutrient_Unit").ToList();
        // Only convert explicitly identified energy units. Do not interpret an unknown unit as kcal.
        static string Unit(string raw){
            var u=Regex.Replace(raw.Normalize(NormalizationForm.FormKC).Trim().ToLowerInvariant(),@"[\s._-]+", "");
            return u switch {"kcal" or "kilocalorie" or "kilocalories" or "kcal/100g" or "kcal(100g)" or "kcal(calories)" or "kcal(cal)"=>"kcal", "kj" or "kilojoule" or "kilojoules" or "kj/100g"=>"kj", "gram" or "grams"=>"g", "milligram" or "milligrams"=>"mg", _=>u};
        }
        var valid=new Dictionary<long,(int Index,double Scale,int Priority)>();
        var energyDetails=new List<string>();
        foreach(var r in defs){
            var code=Id(r["Nutrient_Code"].Trim());var raw=r["Nutrient_Unit"].Trim();var unit=Unit(raw);
            var symbol=Value(r,"Nutrient_Symbol").Trim();var name=Value(r,"Nutrient_Name_EN").Trim();var tag=Value(r,"Tagname").Trim();
            bool energy=code is 208 or 268 || symbol.Equals("KCAL",StringComparison.OrdinalIgnoreCase)||symbol.Equals("KJ",StringComparison.OrdinalIgnoreCase)||tag.Equals("ENERC",StringComparison.OrdinalIgnoreCase)||Regex.IsMatch(name,@"^energy(?:\s*\((?:kcal|kj|kilocalories?|kilojoules?)\))?$",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
            if(energy){
                energyDetails.Add($"code {code}, unit '{raw}', symbol '{symbol}', name '{name}'");
                // Capital-C Calorie is a nutritional kilocalorie; lowercase cal alone is ambiguous.
                if(raw is "Cal" or "Calories" or "Calorie" || unit is "calories" or "calorie")unit="kcal";
                if(unit=="" && (symbol.Equals("KCAL",StringComparison.OrdinalIgnoreCase)||name.Contains("kilocalorie",StringComparison.OrdinalIgnoreCase)||name.Contains("(kcal)",StringComparison.OrdinalIgnoreCase)))unit="kcal";
                if(unit=="" && (symbol.Equals("KJ",StringComparison.OrdinalIgnoreCase)||name.Contains("kilojoule",StringComparison.OrdinalIgnoreCase)||name.Contains("(kJ)",StringComparison.OrdinalIgnoreCase)))unit="kj";
                if(unit=="kcal")valid[code]=(0,1,code==208?3:2);
                else if(unit=="kj")valid[code]=(0,1/4.184,1);
            }else if(mapping.TryGetValue(code,out var m)&&m.Unit==unit)valid[code]=(m.Index,1,1);
        }
        if(!valid.Values.Any(v=>v.Index==0))throw new InvalidDataException("CNF energy code/unit not recognized. Found: "+(energyDetails.Count==0?"no energy definitions":string.Join("; ",energyDetails))+". No data installed.");
        Report(w.P,"Health Canada: energy units validated successfully. Calories preferred; kilojoules converted when needed.");
        var groups=ZipRows(z,"cnf_food_group.csv",false,ct,"CNF_Food_Group_Code","CNF_Food_Group_Description_EN").ToDictionary(r=>r["CNF_Food_Group_Code"].Trim(),r=>r["CNF_Food_Group_Description_EN"]);
        var data=new Dictionary<string,double?[]>();var energyPriority=new Dictionary<string,int>();int n=0;
        foreach(var r in ZipRows(z,"nutrient_amount.csv",false,ct,"Food_Code","Nutrient_Code","Nutrient_Amount")){
            if(valid.TryGetValue(Id(r["Nutrient_Code"].Trim()),out var m)&&Number(r["Nutrient_Amount"]) is double v){
                var key=r["Food_Code"].Trim();if(!data.TryGetValue(key,out var vals))data[key]=vals=new double?[Fields.Length + 2];
                if(m.Index!=0||m.Priority>energyPriority.GetValueOrDefault(key)){vals[m.Index]=v*m.Scale;if(m.Index==0)energyPriority[key]=m.Priority;}
            }w.Tick("CNF nutrients",++n);
        }
        w.PrepareReportedNutrients();
        int count=0;foreach(var r in ZipRows(z,"food_name.csv",false,ct,"Food_Code","Food_Description_EN","CNF_Food_Group_Code")){
            var code=r["Food_Code"].Trim();var name=r["Food_Description_EN"].Trim();var id=Id(code);if(id<=0||id>=10_000_000_000||name.Length==0||!data.TryGetValue(code,out var vals)||vals[0]==null)continue;
            long foodId = CnfBase + id;
            w.Put(90_000_000_001,"Health Canada — Canadian Nutrient File 2026",40_000_000_000,groups.GetValueOrDefault(r["CNF_Food_Group_Code"].Trim(),"Other foods"),foodId,name,"Generic",vals[..Fields.Length]);
            w.PutReportedNutrients(foodId, vals[potassiumIndex], vals[phosphorusIndex], $"Health Canada · Canadian Nutrient File 2026 · Food code {code}", CnfDatasetUrl);
            w.Tick("CNF foods",++count);
        }return count;
    }
    static int ImportOff(Writer w,string path)
    {
        Report(w.P,"Open Food Facts: reading Canada/US packaged foods");using var input=File.OpenRead(path);using var gz=new GZipStream(input,CompressionMode.Decompress);
        string[] cols=["energy-kcal_100g","carbohydrates_100g","fat_100g","proteins_100g","fiber_100g","saturated-fat_100g","cholesterol_100g","sodium_100g","sugars_100g","calcium_100g"];
        int count=0,n=0;var volume=new Regex(@"(?:\b|(?<=\d))(?:ml|cl|litre|liter|fl\.?\s*oz)\b",RegexOptions.IgnoreCase);
        foreach(var r in Rows(gz,'\t',w.Ct,"code","product_name","countries_tags","energy-kcal_100g")){
            w.Tick("Open Food Facts scanned",++n);var countries=r["countries_tags"].Split(',');var code=r["code"];var name=r["product_name"].Trim();
            if(!countries.Contains("en:canada")&&!countries.Contains("en:united-states"))continue;
            if(name.Length==0||code.Length is <1 or >14||code.Any(c=>c<'0'||c>'9'))continue;
            if(Value(r,"nutrition_data_per").Trim().ToLowerInvariant()=="100ml"||volume.IsMatch(Value(r,"serving_size"))||volume.IsMatch(Value(r,"quantity"))||Value(r,"product_quantity_unit").Trim().ToLowerInvariant() is "ml" or "cl" or "l")continue;
            var vals=cols.Select(k=>Number(Value(r,k))).ToArray();if(vals[0]==null||vals[0]>1000||new[]{1,2,3,4,5,8}.Any(i=>vals[i]>100))continue;
            foreach(int i in new[]{6,7,9})vals[i]*=1000;
            var brand=Value(r,"brands").Trim();var cat=Value(r,"main_category");if(cat.StartsWith("en:"))cat=cat[3..];cat=cat.Replace('-',' ');if(cat.Length==0)cat="Other packaged foods";
            w.Put(90_000_000_002,"Open Food Facts (ODbL) — Canada & US",50_000_000_000,cat,OffBase+Id(code),brand.Length>0?brand+": "+name:name,"Branded",vals);w.Tick("Open Food Facts imported",++count);
        }return count;
    }
    static int ImportRestaurant(Writer w,string path)
    {
        Report(w.P,"Reading restaurant CSV");using var input=File.OpenRead(path);int count=0;
        foreach(var r in Rows(input,',',w.Ct,"source_id","restaurant","name","source_url","serving_g","calories")){
            var key=r["source_id"].Trim();var name=r["name"].Trim();var brand=r["restaurant"].Trim();var url=r["source_url"].Trim();var size=Number(r["serving_g"]);var vals=Fields.Select(f=>Number(Value(r,f))).ToArray();
            if(key.Length==0||name.Length==0||brand.Length==0||!Uri.TryCreate(url,UriKind.Absolute,out var uri)||uri.Scheme!="https"||size is not double g||g<=0||vals[0]==null)throw new InvalidDataException("Restaurant CSV needs source_id, name, restaurant, HTTPS source_url, positive serving_g and calories.");
            var fid=RestBase+Hash(brand+"\0"+key,6);var scaled=vals.Select(v=>v*100/g).ToArray();if(scaled.Any(v=>v.HasValue&&!double.IsFinite(v.Value)))throw new InvalidDataException("Restaurant nutrient conversion overflow.");
            w.Put(90_000_000_003,"Restaurant nutrition — imported official labels",60_000_000_000,brand,fid,brand+": "+name,"Branded",scaled,g,$"Serving ({G(g)} g)");w.Meta("restaurant_source_"+fid.ToString(Inv),url);w.Tick("Restaurant foods",++count);
        }return count;
    }
}
