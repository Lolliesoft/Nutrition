using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;

namespace NutritionDiary.Wpf;

public record ReleaseStatus(string Source,string? Installed,string? Available,string State,DateTimeOffset CheckedAt,string Detail);
public record CnfRelease(string Url,bool LatestVerified,string Detail);
public sealed class ReleaseSettings
{
    public bool Automatic {get;set;}=true;
    public Dictionary<string,ReleaseStatus> Results {get;set;}=new(StringComparer.Ordinal);
}

// Only release pages are retrieved by the checker, never a food archive.
public static class CatalogReleaseManager
{
    const string UsdaPage="https://fdc.nal.usda.gov/download-datasets/";
    const string CnfPage="https://www.canada.ca/en/health-canada/services/food-nutrition/healthy-eating/nutrient-data/canadian-nutrient-file-about-us.html";
    const string CnfApi="https://open.canada.ca/data/en/api/3/action/package_search?q=Canadian%20Nutrient%20File&fq=owner_org%3Ahc-sc&rows=100";
    const string CnfDatasetId="1b6139bd-ed7e-4043-bc28-ff00e10f3109";
    const string CnfDatasetApi="https://open.canada.ca/data/en/api/3/action/package_show?id="+CnfDatasetId;
    const string CnfDatasetPage="https://open.canada.ca/data/en/dataset/"+CnfDatasetId;
    static readonly HttpClient Http=new(){Timeout=Timeout.InfiniteTimeSpan,MaxResponseContentBufferSize=8*1024*1024};
    static CatalogReleaseManager(){Http.DefaultRequestHeaders.UserAgent.ParseAdd("CalorieContext/0.5.5 (food catalog release checker)");}
    static IEnumerable<(Uri Url,string Label)> Links(string html,Uri origin)
    {
        foreach(Match m in Regex.Matches(html,"<a\\b[^>]*\\bhref\\s*=\\s*[\"']([^\"']+)[\"'][^>]*>(.*?)</a\\s*>",RegexOptions.IgnoreCase|RegexOptions.Singleline))
            if(Uri.TryCreate(origin,WebUtility.HtmlDecode(m.Groups[1].Value),out var u)&&u.Scheme=="https")
                yield return (u,WebUtility.HtmlDecode(Regex.Replace(m.Groups[2].Value,"<[^>]*>"," ")));
    }
    public static string DiscoverCnfDataset(string html)
    {
        var matches=Links(html,new Uri(CnfPage)).Where(x=>x.Url.Host=="open.canada.ca"&&Regex.IsMatch(x.Url.AbsolutePath,@"^/data/(?:en/)?dataset/[a-f0-9-]{36}/?$",RegexOptions.IgnoreCase))
          .Where(x=>Regex.IsMatch(x.Label,@"Canadian\s+Nutrient\s+File",RegexOptions.IgnoreCase))
          .Select(x=>(x.Url,Year:Regex.Matches(x.Label,@"\b20\d{2}\b").Cast<Match>().Select(y=>int.Parse(y.Value,CultureInfo.InvariantCulture)).DefaultIfEmpty(0).Max())).Where(x=>x.Year>=2026).OrderByDescending(x=>x.Year).ToList();
        return matches.FirstOrDefault().Url?.AbsoluteUri??throw new InvalidDataException("Current Canadian Nutrient File dataset link not found.");
    }
    public static string DiscoverCnfArchive(string html,string dataset)
    {
        var candidates=Links(html,new Uri(dataset)).Where(x=>x.Url.Host=="open.canada.ca")
            .Select(x=>(x.Url,Match:Regex.Match(x.Url.AbsolutePath,@"/cnf_fcen_all-files-data_(20\d{2})\.zip$",RegexOptions.IgnoreCase)))
            .Where(x=>x.Match.Success).OrderByDescending(x=>x.Match.Groups[1].Value,StringComparer.Ordinal).ToList();
        return candidates.FirstOrDefault().Url?.AbsoluteUri??throw new InvalidDataException("Canadian Nutrient File complete ZIP link not found.");
    }
    // Accept the search envelope or a direct package_show record. English titles may
    // be year-first, bilingual, or have additional text. Validate the actual ZIP URL.
    static bool CnfTitle(JsonElement package)
    {
        static bool MatchTitle(string? value)=>value!=null&&Regex.IsMatch(value,@"\bCanadian\s+Nutrient\s+File\b",RegexOptions.IgnoreCase);
        if(package.TryGetProperty("title",out var title)&&title.ValueKind==JsonValueKind.String&&MatchTitle(title.GetString()))return true;
        return package.TryGetProperty("title_translated",out var translated)&&translated.ValueKind==JsonValueKind.Object&&translated.TryGetProperty("en",out var english)&&english.ValueKind==JsonValueKind.String&&MatchTitle(english.GetString());
    }
    public static string DiscoverCnfApiArchive(string json)
    {
        using var doc=JsonDocument.Parse(json);
        var root=doc.RootElement;
        if(!root.TryGetProperty("success",out var success)||success.ValueKind!=JsonValueKind.True)
            throw new InvalidDataException("Canadian metadata API did not report success.");
        var result=root.GetProperty("result");
        var packages=new List<JsonElement>();
        if(result.TryGetProperty("results",out var rows)){
            if(rows.ValueKind!=JsonValueKind.Array||result.GetProperty("count").GetInt32()>rows.GetArrayLength())
                throw new InvalidDataException("Canadian metadata search was incomplete.");
            packages.AddRange(rows.EnumerateArray());
        }else packages.Add(result);
        var candidates=new List<(string Year,string Url)>();
        foreach(var package in packages){
            if(!CnfTitle(package))continue;
            if(!package.TryGetProperty("resources",out var resources)||resources.ValueKind!=JsonValueKind.Array)continue;
            foreach(var resource in resources.EnumerateArray()){
                if(!resource.TryGetProperty("url",out var value)||value.ValueKind!=JsonValueKind.String||!Uri.TryCreate(new Uri("https://open.canada.ca/"),value.GetString(),out var uri)||uri.Scheme!="https"||uri.Host!="open.canada.ca"||!uri.IsDefaultPort||uri.UserInfo.Length!=0)continue;
                var m=Regex.Match(Uri.UnescapeDataString(uri.AbsolutePath),@"^/data/(?:en/)?dataset/[a-f0-9-]{36}/resource/[a-f0-9-]{36}/download/cnf_fcen_all-files-data_(20\d{2})\.zip$",RegexOptions.IgnoreCase);
                if(m.Success&&string.CompareOrdinal(m.Groups[1].Value,"2026")>=0)candidates.Add((m.Groups[1].Value,uri.AbsoluteUri));
            }
        }
        return candidates.OrderByDescending(x=>x.Year,StringComparer.Ordinal).FirstOrDefault().Url??throw new InvalidDataException($"No complete CNF archive recognized in {packages.Count} metadata record(s).");
    }
    static async Task<string> FetchMetadata(string url,TimeSpan timeout,CancellationToken ct)
    {
        using var limit=CancellationTokenSource.CreateLinkedTokenSource(ct);limit.CancelAfter(timeout);
        try{return await Http.GetStringAsync(url,limit.Token).ConfigureAwait(false);}
        catch(OperationCanceledException) when(!ct.IsCancellationRequested){throw new TimeoutException($"Metadata request timed out after {timeout.TotalSeconds:0} seconds ({new Uri(url).Host}).");}
    }
    // A direct dataset lookup confirms that an edition is published, but cannot
    // prove a different dataset (a newer edition) does not exist.
    public static async Task<CnfRelease> ProbeCnf(Func<string,TimeSpan,CancellationToken,Task<string>> fetch,CancellationToken ct)
    {
        var errors=new List<string>();
        ct.ThrowIfCancellationRequested();
        try{
            var json=await fetch(CnfApi,TimeSpan.FromSeconds(20),ct).ConfigureAwait(false);ct.ThrowIfCancellationRequested();
            return new(DiscoverCnfApiArchive(json),true,"Official metadata search verified the named edition.");
        }catch(OperationCanceledException) when(ct.IsCancellationRequested){throw;}
        catch(Exception ex){errors.Add("Search: "+ex.Message);}
        ct.ThrowIfCancellationRequested();
        try{
            var json=await fetch(CnfDatasetApi,TimeSpan.FromSeconds(15),ct).ConfigureAwait(false);ct.ThrowIfCancellationRequested();
            return new(DiscoverCnfApiArchive(json),false,"Known edition confirmed via official dataset metadata; newer editions could not be ruled out. "+errors[0]);
        }catch(OperationCanceledException) when(ct.IsCancellationRequested){throw;}
        catch(Exception ex){errors.Add("Dataset API: "+ex.Message);}
        ct.ThrowIfCancellationRequested();
        try{
            var html=await fetch(CnfDatasetPage,TimeSpan.FromSeconds(15),ct).ConfigureAwait(false);ct.ThrowIfCancellationRequested();
            return new(DiscoverCnfArchive(html,CnfDatasetPage),false,"Known edition confirmed via official dataset listing; newer editions could not be ruled out. "+errors[0]);
        }catch(OperationCanceledException) when(ct.IsCancellationRequested){throw;}
        catch(Exception ex){errors.Add("Dataset page: "+ex.Message);}
        throw new IOException("Canadian release verification unavailable. "+string.Join("; ",errors));
    }
    public static async Task<string> LatestCnfUrl(Func<string,TimeSpan,CancellationToken,Task<string>> fetch,CancellationToken ct)
    {
        var result=await ProbeCnf(fetch,ct).ConfigureAwait(false);
        if(!result.LatestVerified)throw new IOException("Latest Canadian release not verified; automatic archive selection stopped. "+result.Detail);
        return result.Url;
    }
    public static async Task<string> LatestUrl(string source,CancellationToken ct,string? installed=null)
    {
        if(source=="USDA")return CatalogUpdater.DiscoverUsdaUrl(await FetchMetadata(UsdaPage,TimeSpan.FromSeconds(25),ct).ConfigureAwait(false));
        if(source=="Health Canada"){
            var probe=await ProbeCnf(FetchMetadata,ct).ConfigureAwait(false);
            var filename=Path.GetFileName(new Uri(probe.Url).AbsolutePath);
            if(Compare(source,installed,filename)=="Installed release newer")throw new IOException("Refusing to replace a newer installed Canadian edition with an older archive.");
            if(!probe.LatestVerified&&!string.Equals(installed,filename,StringComparison.OrdinalIgnoreCase))throw new IOException("Latest Canadian release not verified; automatic archive selection stopped. "+probe.Detail);
            return probe.Url;
        }
        throw new ArgumentException("Automatic release discovery is not enabled for this source.");
    }
    static string? Version(string source,string? file)
    {
        if(file is null)return null;
        var m=Regex.Match(file,source=="USDA"?@"^FoodData_Central_csv_(\d{4}-\d{2}-\d{2})\.zip$":@"^cnf_fcen_all-files-data_(20\d{2})\.zip$",RegexOptions.IgnoreCase);
        if(!m.Success)return null;
        if(source=="USDA"&&!DateOnly.TryParseExact(m.Groups[1].Value,"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out _))return null;
        return m.Groups[1].Value;
    }
    public static string DisplayRelease(string source,string? file)=>Version(source,file)??file??"—";
    public static string Compare(string source,string? installed,string? available)
    {
        var a=Version(source,installed);var b=Version(source,available);
        if(b==null)return "Unknown";if(installed==null)return "Not installed";if(a==null)return "Unknown";
        int cmp=string.CompareOrdinal(b,a);return cmp>0?"Update available":cmp==0?"Up to date":"Installed release newer";
    }
    public static bool IsDue(string source,string installed,ReleaseSettings settings,DateTimeOffset now)
    {
        if(!settings.Automatic)return false;
        return !settings.Results.TryGetValue(source,out var old)||old.Installed!=installed||old.CheckedAt>now||now-old.CheckedAt>=TimeSpan.FromDays((old.State is "Check failed" or "Published edition verified")?1:source=="USDA"?7:30);
    }
    static string SettingsPath(string catalog)=>Path.Combine(Path.GetDirectoryName(catalog)!,"catalog-release-settings.json");
    public static ReleaseSettings Load(string catalog)
    {
        var file=SettingsPath(catalog);if(!File.Exists(file))return new();
        try{return JsonSerializer.Deserialize<ReleaseSettings>(File.ReadAllText(file))??new();}catch(JsonException){return new(){Automatic=false};}catch(IOException){return new(){Automatic=false};}
    }
    public static void Save(string catalog,ReleaseSettings settings)
    {
        var file=SettingsPath(catalog);var tmp=file+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{File.WriteAllText(tmp,JsonSerializer.Serialize(settings,new JsonSerializerOptions{WriteIndented=true}));File.Move(tmp,file,true);}finally{if(File.Exists(tmp))File.Delete(tmp);}
    }
    public static Dictionary<string,long> Counts(string catalog,Dictionary<string,string> installed)
    {
        using var db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=catalog,Mode=SqliteOpenMode.ReadOnly,Pooling=false}.ToString());db.Open();
        var counts=new Dictionary<string,long>();
        foreach(var (source,lo,hi) in new[]{("USDA",10_000_000_000L,20_000_000_000L),("Health Canada",20_000_000_000L,30_000_000_000L),("UK CoFID",Food.CofidIdBase,Food.CofidIdLimit),(Food.AfcdSource,Food.AfcdIdBase,Food.AfcdIdLimit),("Open Food Facts",100_000_000_000_000L,1_000_000_000_000_000L)}){
            if(!installed.ContainsKey(source))continue;using var cmd=db.CreateCommand();cmd.CommandText="SELECT count(*) FROM foods WHERE id >= $lo AND id < $hi";cmd.Parameters.AddWithValue("$lo",lo);cmd.Parameters.AddWithValue("$hi",hi);counts[source]=Convert.ToInt64(cmd.ExecuteScalar());
        }return counts;
    }
    public static async Task<ReleaseStatus> Check(string source,string? installed,CancellationToken ct)
    {
        try{
            if(source=="Health Canada"){
                var probe=await ProbeCnf(FetchMetadata,ct).ConfigureAwait(false);string name=Path.GetFileName(new Uri(probe.Url).AbsolutePath);
                return new(source,installed,name,probe.LatestVerified?Compare(source,installed,name):"Published edition verified",DateTimeOffset.UtcNow,probe.Detail+" Same-name corrections cannot be detected.");
            }
            string url=await LatestUrl(source,ct).ConfigureAwait(false);string available=Path.GetFileName(new Uri(url).AbsolutePath);
            return new(source,installed,available,Compare(source,installed,available),DateTimeOffset.UtcNow,"Compared published archive release names; same-name revisions cannot be detected.");
        }catch(OperationCanceledException) when(ct.IsCancellationRequested){throw;}
        catch(Exception ex){return new(source,installed,null,"Check failed",DateTimeOffset.UtcNow,(installed==null?"Release could not be verified. ":"Release could not be verified. Installed foods are still available; no database was changed. ")+ex.Message);}
    }
}
