using Microsoft.Data.Sqlite;
using System.IO;
using System.Text.RegularExpressions;

namespace NutritionDiary.Wpf;

// Disposable, local-only search cache. The source catalog is never written by this class.
public sealed partial class FoodSearch(string catalogPath,string localPath)
{
    const string Fields="calories,carbs,fat,protein,fiber,satfat,cholesterol,sodium,sugar,calcium";
    readonly SemaphoreSlim gate=new(1,1);
    readonly CancellationTokenSource lifetime=new();
    string IndexPath=>catalogPath+".fts5.sqlite";
    string Stamp(){var f=new FileInfo(catalogPath);return $"v2:{f.Length}:{f.LastWriteTimeUtc.Ticks}";}
    static SqliteConnection Open(string path,SqliteOpenMode mode){var c=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=path,Mode=mode,Pooling=false,DefaultTimeout=5}.ToString());c.Open();return c;}
    static SqliteCommand Cmd(SqliteConnection c,string sql,params (string,object)[] args){var q=c.CreateCommand();q.CommandText=sql;foreach(var (k,v) in args)q.Parameters.AddWithValue(k,v);return q;}
    static void Exec(SqliteConnection c,string sql,params (string,object)[] args){using var q=Cmd(c,sql,args);q.ExecuteNonQuery();}
    // Microsoft.Data.Sqlite need not enable SQLite URI filenames. Pass an ordinary
    // absolute OS path; the old file:///...?mode=ro was treated as a literal filename.
    static void Attach(SqliteConnection c,string path,string alias)
    {
        string full=Path.GetFullPath(path);
        if(!File.Exists(full))throw new FileNotFoundException("Search database file is missing.",full);
        Exec(c,$"ATTACH DATABASE $p AS {alias}",("$p",full));
    }
    public static string MatchExpression(string query)=>string.Join(" AND ",Regex.Matches(query,@"[\p{L}\p{N}\p{M}]+").Cast<Match>().Take(8).Select(m=>"\""+m.Value+"\"*"));
    bool Valid(string stamp){try{using var c=Open(IndexPath,SqliteOpenMode.ReadOnly);using var q=Cmd(c,"SELECT stamp FROM metadata LIMIT 1");return Equals(q.ExecuteScalar(),stamp);}catch(SqliteException){return false;}catch(IOException){return false;}catch(UnauthorizedAccessException){return false;}}
    void EnsureIndex(Action<string> progress,CancellationToken ct)
    {
        var stamp=Stamp();if(Valid(stamp))return;
        string temp=IndexPath+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{
            progress("Building food search index locally — first use only…");
            using(var c=Open(temp,SqliteOpenMode.ReadWriteCreate)){
                Attach(c,catalogPath,"src");
                Exec(c,"CREATE VIRTUAL TABLE food_fts USING fts5(name,tokenize='unicode61 remove_diacritics 2'); CREATE TABLE metadata(stamp TEXT NOT NULL);");
                long last=long.MinValue, count=0;
                while(true){
                    ct.ThrowIfCancellationRequested();
                    long? end;using(var q=Cmd(c,"SELECT max(id) FROM (SELECT id FROM src.foods WHERE id>$last ORDER BY id LIMIT 20000)",("$last",last))){var x=q.ExecuteScalar();end=x is null or DBNull?null:Convert.ToInt64(x);}
                    if(end is null)break;
                    using(var q=Cmd(c,"INSERT INTO food_fts(rowid,name) SELECT id,name FROM src.foods WHERE id>$last AND id<=$end",("$last",last),("$end",end.Value)))count+=q.ExecuteNonQuery();
                    last=end.Value;progress($"Indexing food names: {count:N0}…");
                }
                ct.ThrowIfCancellationRequested();Exec(c,"INSERT INTO metadata VALUES($s)",("$s",stamp));
            }
            ct.ThrowIfCancellationRequested();if(Stamp()!=stamp)throw new IOException("Catalog changed during indexing. Try search again.");
            File.Move(temp,IndexPath,true);
        }finally{if(File.Exists(temp))File.Delete(temp);}
    }
    public async Task<List<Food>> SearchAsync(string query,string filter,bool favorites,string priority,Action<string> progress,CancellationToken request)
    {
        using var linked=CancellationTokenSource.CreateLinkedTokenSource(request,lifetime.Token);
        var ct=linked.Token;await gate.WaitAsync(ct).ConfigureAwait(false);
        try{return await Task.Run(()=>{
            ct.ThrowIfCancellationRequested();
            var match=MatchExpression(query);
            if(ProductIdentity.Gtin(query) is string code && filter!="Custom")return BarcodeSearch(code,filter,favorites,ct);
            bool indexed=match.Length>0&&filter is not ("Custom" or "Recently used");
            if(indexed){
                try{
                    EnsureIndex(progress,lifetime.Token);
                    ct.ThrowIfCancellationRequested();progress("Searching foods…");
                    return Search(query,match,filter,favorites,priority,ct,true);
                }catch(Exception ex) when(ex is SqliteException or IOException or UnauthorizedAccessException){
                    ct.ThrowIfCancellationRequested();
                    progress("Basic search: indexed search unavailable. "+ex.Message);
                    return Search(query,match,filter,favorites,priority,ct,false);
                }
            }
            ct.ThrowIfCancellationRequested();progress("Searching foods…");
            return Search(query,match,filter,favorites,priority,ct,false);
        },ct).ConfigureAwait(false);}finally{gate.Release();}
    }
    public async Task StopAsync(){lifetime.Cancel();await gate.WaitAsync().ConfigureAwait(false);gate.Release();}
    public void Cancel()=>lifetime.Cancel();
    static Food Read(SqliteDataReader row)
    {
        var nutrition = Nutrients.From(Enumerable.Range(5, 10).Select(i => row.IsDBNull(i) ? (double?)null : row.GetDouble(i)).ToArray());
        var food = new Food(row.GetInt64(0), row.GetString(1), row.GetString(2), row.GetString(3), row.GetDouble(4), nutrition);
        return row.FieldCount > 15 ? ProductIdentity.ReadMetadata(food, row, 15) : food;
    }
    internal static string SourceFilter(string filter, string prefix = "f.") => filter switch
    {
        "Generic" => $" AND {prefix}kind='Generic'",
        "Branded" => $" AND {prefix}kind='Branded'",
        "USDA" => $" AND {prefix}id>=10000000000 AND {prefix}id<20000000000",
        "Health Canada" => $" AND {prefix}id>=20000000000 AND {prefix}id<30000000000",
        "UK CoFID" => $" AND {prefix}id>={Food.CofidIdBase} AND {prefix}id<{Food.CofidIdLimit}",
        Food.AfcdSource => $" AND {prefix}id>={Food.AfcdIdBase} AND {prefix}id<{Food.AfcdIdLimit}",
        "Open Food Facts" => $" AND {prefix}id>=100000000000000 AND {prefix}id<1000000000000000",
        "Restaurants" => $" AND {prefix}id>=1000000000000000",
        "Legacy" => $" AND {prefix}id<10000000000",
        _ => ""
    };
    List<Food> BarcodeSearch(string code,string filter,bool favorites,CancellationToken ct)
    {
        using var c = Open(catalogPath, SqliteOpenMode.ReadOnly);
        var metadata = ProductIdentity.MetadataProjection(c, "m.");
        if (metadata is null) return [];
        Exec(c,"PRAGMA query_only=ON");if(favorites||filter=="Recently used")Attach(c,localPath,"diary");
        var where=SourceFilter(filter)+(favorites?" AND EXISTS (SELECT 1 FROM diary.favorites a WHERE a.food_id=f.id AND a.kind=f.kind)":"")+(filter=="Recently used"?" AND EXISTS (SELECT 1 FROM diary.recent_foods h WHERE h.food_id=f.id AND h.kind=f.kind AND h.name=f.name)":"");
        var fields=string.Join(",",Fields.Split(',').Select(f=>"f."+f));
        using var q=Cmd(c,$"SELECT f.id,f.name,f.kind,f.unit,f.reference,{fields},{metadata} FROM product_metadata m JOIN foods f ON f.id=m.food_id WHERE m.gtin=$code{where} ORDER BY {(filter=="Recently used"?"(SELECT h.used FROM diary.recent_foods h WHERE h.food_id=f.id AND h.kind=f.kind) DESC,":"")}m.published DESC,f.id DESC LIMIT {(filter=="Recently used"?100:500)}",("$code",code));
        using var r=q.ExecuteReader();var result=new List<Food>();while(r.Read()){ct.ThrowIfCancellationRequested();result.Add(Read(r));}return result;
    }
    List<Food> Search(string query,string match,string filter,bool favorites,string priority,CancellationToken ct,bool indexed)
    {
        var results=new List<Food>();
        var words=Regex.Matches(query,@"[\p{L}\p{N}\p{M}]+").Cast<Match>().Take(8).Select(m=>m.Value).ToArray();
        if(query.Length>0&&words.Length==0)return results;
        var args=words.Select((w,i)=>($"$w{i}",(object)w)).ToArray();
        string contains=string.Concat(words.Select((_,i)=>$" AND instr(lower(f.name),lower($w{i}))>0"));
        string Columns(string alias)=>string.Join(",",Fields.Split(',').Select(f=>alias+"."+f));
        void ReadRows(SqliteConnection c,string sql,params (string,object)[] parameters){using var q=Cmd(c,sql,parameters);using var r=q.ExecuteReader();while(r.Read()){ct.ThrowIfCancellationRequested();results.Add(Read(r));}}
        if(filter is "All" or "Custom" or "Recently used"){
            using var c=Open(localPath,SqliteOpenMode.ReadOnly);
            var fav=favorites?" AND EXISTS (SELECT 1 FROM favorites a WHERE a.food_id=f.id AND a.kind='Custom')":"";
            var recent=filter=="Recently used"?" JOIN recent_foods h ON h.food_id=f.id AND h.kind='Custom' AND h.name=f.name":"";
            var order=filter=="Recently used"?"h.used DESC":"f.name COLLATE NOCASE";
            ReadRows(c,$"SELECT f.id,f.name,'Custom',f.unit,1,{Columns("f")} FROM custom_foods f{recent} WHERE 1=1{contains}{fav} ORDER BY {order} LIMIT 500",args);
        }
        if(filter=="Custom")return results;
        ct.ThrowIfCancellationRequested();
        using(var c=Open(catalogPath,SqliteOpenMode.ReadOnly)){
            Exec(c,"PRAGMA query_only=ON");
            if(favorites||filter=="Recently used")Attach(c,localPath,"diary");
            var fav=favorites?" AND EXISTS (SELECT 1 FROM diary.favorites a WHERE a.food_id=f.id AND a.kind=f.kind)":"";
            var where=SourceFilter(filter)+fav;
            var metadata = ProductIdentity.MetadataProjection(c, "m.");
            string join = metadata is null ? "" : " LEFT JOIN product_metadata m ON m.food_id=f.id";
            string select = $"SELECT f.id,f.name,f.kind,f.unit,f.reference,{Columns("f")}" + (metadata is null ? "" : "," + metadata);
            if(filter=="Recently used")ReadRows(c,$"{select} FROM diary.recent_foods h JOIN foods f ON f.id=h.food_id AND f.kind=h.kind AND f.name=h.name{join} WHERE 1=1{contains}{fav} ORDER BY h.used DESC LIMIT 500",args);
            else if(match.Length==0&&favorites)ReadRows(c,$"{select} FROM diary.favorites a CROSS JOIN foods f{join} WHERE f.id=a.food_id AND f.kind=a.kind{SourceFilter(filter)} ORDER BY f.name COLLATE NOCASE LIMIT 500");
            else if(match.Length==0)ReadRows(c,$"{select} FROM foods f{join} WHERE 1=1{where} ORDER BY f.id LIMIT 500");
            else if(!indexed)ReadRows(c,$"{select} FROM foods f{join} WHERE 1=1{where}{contains} ORDER BY f.name COLLATE NOCASE LIMIT 2000",args);
            else{
                Attach(c,IndexPath,"idx");
                // Rank and filter in SQLite before materializing a bounded candidate set.
                ReadRows(c,$"{select} FROM idx.food_fts JOIN foods f ON f.id=food_fts.rowid{join} WHERE food_fts MATCH $m{where} ORDER BY rank LIMIT 2000",("$m",match));
            }
        }
        if(filter=="Recently used"){
            using var c=Open(localPath,SqliteOpenMode.ReadOnly);using var q=Cmd(c,"SELECT food_id,kind,used FROM recent_foods");using var r=q.ExecuteReader();var times=new Dictionary<(long,string),long>();while(r.Read())times[(r.GetInt64(0),r.GetString(1))]=r.GetInt64(2);
            return results.OrderByDescending(f=>times.GetValueOrDefault((f.Id,f.Kind))).Take(100).ToList();
        }
        int Pref(Food f)=>priority switch{"Prefer Health Canada"=>f.Source.StartsWith("Health Canada")?0:1,"Prefer newer sources"=>f.Kind=="Custom"||f.Id>=10000000000?0:1,"Prefer legacy"=>f.Kind!="Custom"&&f.Id<10000000000?0:1,_=>0};
        return results.OrderBy(f=>f.Name.Equals(query,StringComparison.OrdinalIgnoreCase)?0:f.Name.StartsWith(query,StringComparison.OrdinalIgnoreCase)?1:2).ThenBy(Pref).Take(500).ToList();
    }
}
