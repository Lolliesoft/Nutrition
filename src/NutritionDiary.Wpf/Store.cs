using Microsoft.Data.Sqlite;
using System.IO;
namespace NutritionDiary.Wpf;
public sealed partial class Store : IDisposable
{
    const string Fields="calories,carbs,fat,protein,fiber,satfat,cholesterol,sodium,sugar,calcium";
    const string EntryColumns = "day,meal,name,serving,quantity," + Fields + ",food_id,food_kind," + HealthSnapshotFields;
    const string EntryFields = "id," + EntryColumns;
    const string ExerciseFields = "id,name,minutes,calories,energy_method,estimate_weight,estimate_rate,estimate_met";
    const string ReadCheckIns = """
        SELECT c.day,c.weight,c.steps,c.note,s.fatigue,s.joint_symptoms
        FROM checkins c LEFT JOIN checkin_symptoms s ON c.day=s.day
        """;
    const string Defs="calories REAL,carbs REAL,fat REAL,protein REAL,fiber REAL,satfat REAL,cholesterol REAL,sodium REAL,sugar REAL,calcium REAL";
    const string Params="$n0,$n1,$n2,$n3,$n4,$n5,$n6,$n7,$n8,$n9";
    readonly SqliteConnection local, catalog;
    readonly CatalogBrowser browser;
    public string LocalPath {get;}
    public string CatalogPath {get;}
    internal static string DataDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NutritionDiaryRebuilt");

    public Store() : this(DataDirectory) { }

    internal Store(string dir)
    {
        Directory.CreateDirectory(dir);
        LocalPath=Path.Combine(dir,"diary.sqlite");
        local=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=LocalPath,ForeignKeys=true}.ToString());local.Open();
        string seed=Path.Combine(AppContext.BaseDirectory,"Data","catalog.sqlite");
        CatalogPath=Path.Combine(dir,"catalog.sqlite");
        if(!File.Exists(CatalogPath)){
            if(!File.Exists(seed))throw new FileNotFoundException("Recovered catalog is missing.",seed);
            string staging=CatalogPath+"."+Guid.NewGuid().ToString("N")+".seed";
            try{File.Copy(seed,staging);try{File.Move(staging,CatalogPath);}catch(IOException) when(File.Exists(CatalogPath)){} }finally{if(File.Exists(staging))File.Delete(staging);}
        }
        catalog=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=CatalogPath,Mode=SqliteOpenMode.ReadOnly,Pooling=false}.ToString());catalog.Open();browser=new CatalogBrowser(catalog);
        using (var tables = Cmd(catalog, "SELECT name FROM sqlite_master WHERE type='table' AND name IN ('usda_nutrient_values','catalog_nutrient_values')"))
        using (var rows = tables.ExecuteReader())
            while (rows.Read())
            {
                hasUsdaNutrientValues |= rows.GetString(0) == "usda_nutrient_values";
                hasCatalogNutrientValues |= rows.GetString(0) == "catalog_nutrient_values";
            }
        Execute(local,$"""
        CREATE TABLE IF NOT EXISTS entries(id INTEGER PRIMARY KEY,day TEXT NOT NULL,meal TEXT NOT NULL,name TEXT NOT NULL,serving TEXT NOT NULL,quantity REAL NOT NULL CHECK(quantity>0),{Defs});
        CREATE INDEX IF NOT EXISTS idx_entries_day ON entries(day);
        CREATE TABLE IF NOT EXISTS custom_foods(id INTEGER PRIMARY KEY,name TEXT NOT NULL,unit TEXT NOT NULL,{Defs});
        CREATE TABLE IF NOT EXISTS exercises(id INTEGER PRIMARY KEY,day TEXT NOT NULL,name TEXT NOT NULL,minutes REAL NOT NULL,calories REAL NOT NULL);
        CREATE TABLE IF NOT EXISTS custom_exercises(id INTEGER PRIMARY KEY,name TEXT NOT NULL,rate REAL);
        CREATE TABLE IF NOT EXISTS daily(day TEXT PRIMARY KEY,water INTEGER NOT NULL DEFAULT 0);
        CREATE TABLE IF NOT EXISTS checkins(day TEXT PRIMARY KEY,weight REAL,steps INTEGER,note TEXT NOT NULL DEFAULT '');
        CREATE TABLE IF NOT EXISTS checkin_symptoms(
            day TEXT PRIMARY KEY REFERENCES checkins(day) ON DELETE CASCADE,
            fatigue INTEGER CHECK(fatigue BETWEEN 0 AND 3),
            joint_symptoms INTEGER CHECK(joint_symptoms BETWEEN 0 AND 3));
        CREATE TABLE IF NOT EXISTS lab_results(
            id INTEGER PRIMARY KEY, day TEXT NOT NULL, test_name TEXT NOT NULL, result TEXT NOT NULL,
            unit TEXT NOT NULL DEFAULT '', reference_range TEXT NOT NULL DEFAULT '');
        CREATE INDEX IF NOT EXISTS idx_lab_results_day ON lab_results(day);
        CREATE TABLE IF NOT EXISTS settings(key TEXT PRIMARY KEY,value REAL NOT NULL);
        CREATE TABLE IF NOT EXISTS favorites(food_id INTEGER NOT NULL,kind TEXT NOT NULL,PRIMARY KEY(food_id,kind));
        CREATE TABLE IF NOT EXISTS food_triggers(food_id INTEGER NOT NULL,kind TEXT NOT NULL,PRIMARY KEY(food_id,kind));
        CREATE TABLE IF NOT EXISTS recent_foods(food_id INTEGER NOT NULL,kind TEXT NOT NULL,name TEXT NOT NULL,used INTEGER NOT NULL,PRIMARY KEY(food_id,kind));
        """);
        CreateSavedMealTables();
        CreateFoodHealthTables();
        CreateMealPlanTable();
        CreateHealthRecordTables();
        CreateHealthScheduleTables();
        CreateCalendarSyncTables();
        // Additive migration: old diary snapshots remain untouched.
        var columns=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using(var c=Cmd(local,"PRAGMA table_info(entries)"))using(var r=c.ExecuteReader())while(r.Read())columns.Add(r.GetString(1));
        if(!columns.Contains("food_id"))Execute(local,"ALTER TABLE entries ADD COLUMN food_id INTEGER");
        if(!columns.Contains("food_kind"))Execute(local,"ALTER TABLE entries ADD COLUMN food_kind TEXT");
        columns.Clear();using(var c=Cmd(local,"PRAGMA table_info(exercises)"))using(var r=c.ExecuteReader())while(r.Read())columns.Add(r.GetString(1));
        foreach(var (name,definition) in new (string,string)[]{("energy_method","TEXT NOT NULL DEFAULT 'unspecified'"),("estimate_weight","REAL"),("estimate_rate","REAL"),("estimate_met","REAL")})
            if(!columns.Contains(name))Execute(local,$"ALTER TABLE exercises ADD COLUMN {name} {definition}");
    }
    static SqliteCommand Cmd(SqliteConnection c,string sql,params (string,object?)[] args){var cmd=c.CreateCommand();cmd.CommandText=sql;foreach(var (k,v) in args)cmd.Parameters.AddWithValue(k,v??DBNull.Value);return cmd;}
    static int Execute(SqliteConnection c,string sql,params (string,object?)[] args){using var cmd=Cmd(c,sql,args);return cmd.ExecuteNonQuery();}
    static Nutrients ReadNutrition(SqliteDataReader r,int start)=>Nutrients.From(Enumerable.Range(start,10).Select(i=>r.IsDBNull(i)?(double?)null:r.GetDouble(i)).ToArray());
    static Nutrients ReadNutritionSnapshot(SqliteDataReader row, int start, int healthStart) => ReadNutrition(row, start) with
    {
        AddedSugars = Amount(row, healthStart),
        Oxalate = Amount(row, healthStart + 1),
        Potassium = Amount(row, healthStart + 2),
        Phosphorus = Amount(row, healthStart + 3),
        Sources = ReadNutrientSources(row, healthStart + 4)
    };

    static DiaryEntry ReadEntry(SqliteDataReader row) =>
        new(row.GetInt64(0), row.GetString(1), row.GetString(2), row.GetString(3), row.GetString(4), row.GetDouble(5), ReadNutritionSnapshot(row, 6, 18))
        {
            FoodId = row.IsDBNull(16) ? null : row.GetInt64(16),
            FoodKind = row.IsDBNull(17) ? null : row.GetString(17)
        };

    static Exercise ReadExercise(SqliteDataReader row) =>
        new(row.GetInt64(0), row.GetString(1), row.GetDouble(2), row.GetDouble(3))
        {
            Method = row.GetString(4), Weight = row.IsDBNull(5) ? null : row.GetDouble(5),
            Rate = row.IsDBNull(6) ? null : row.GetDouble(6), Met = row.IsDBNull(7) ? null : row.GetDouble(7)
        };
    static void AddNutrition(SqliteCommand cmd,Nutrients n){var v=n.Values();for(int i=0;i<v.Length;i++)cmd.Parameters.AddWithValue("$n"+i,(object?)v[i]??DBNull.Value);}
    public List<string> ExerciseNames(){using var c=Cmd(catalog,"SELECT DISTINCT name FROM exercises ORDER BY name COLLATE NOCASE");using var r=c.ExecuteReader();var result=new List<string>();while(r.Read())result.Add(r.GetString(0));return result;}
    public long CountCatalog(){using var cmd=Cmd(catalog,"SELECT count(*) FROM foods");return Convert.ToInt64(cmd.ExecuteScalar());}
    public List<Food> Search(string query,string filter,bool onlyFavorites)
    {
        var list=new List<Food>();var favorites=new HashSet<(long,string)>();
        if(onlyFavorites){using var c=Cmd(local,"SELECT food_id,kind FROM favorites");using var r=c.ExecuteReader();while(r.Read())favorites.Add((r.GetInt64(0),r.GetString(1)));}
        var words=query.Split(' ',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries).Take(8).ToArray();
        var conditions=words.Select((w,i)=>$"instr(lower(name),lower($w{i}))>0").ToList();
        var args=words.Select((w,i)=>($"$w{i}",(object?)w)).ToArray();
        string clause=conditions.Count==0?"1=1":string.Join(" AND ",conditions);
        void Read(SqliteConnection conn,string sql){using var cmd=Cmd(conn,sql,args);using var r=cmd.ExecuteReader();while(r.Read()){var food=new Food(r.GetInt64(0),r.GetString(1),r.GetString(2),r.GetString(3),r.GetDouble(4),ReadNutrition(r,5));if(!onlyFavorites||favorites.Contains((food.Id,food.Kind)))list.Add(food);}}
        if(filter is "All" or "Custom")Read(local,$"SELECT id,name,'Custom',unit,1,{Fields} FROM custom_foods WHERE {clause} ORDER BY name COLLATE NOCASE");
        if(filter!="Custom"){
            string kind = FoodSearch.SourceFilter(filter, prefix: "");
            Read(catalog,$"SELECT id,name,kind,unit,reference,{Fields} FROM foods WHERE {clause}{kind} ORDER BY CASE WHEN id>=10000000000 THEN 0 ELSE 1 END, CASE kind WHEN 'Generic' THEN 0 ELSE 1 END,name COLLATE NOCASE{(onlyFavorites?"":" LIMIT 500")}");
        }
        return list.Take(500).ToList();
    }
    public List<Serving> Servings(Food f){if(f.Kind=="Custom")return [new(f.Unit,1)];using var cmd=Cmd(catalog,"SELECT label,amount FROM servings WHERE food_id=$id ORDER BY ordinal",("$id",f.Id));using var r=cmd.ExecuteReader();var list=new List<Serving>();while(r.Read())list.Add(new(r.GetString(0),r.GetDouble(1)));return list;}
    public HashSet<(long,string)> FavoriteKeys(){using var c=Cmd(local,"SELECT food_id,kind FROM favorites");using var r=c.ExecuteReader();var keys=new HashSet<(long,string)>();while(r.Read())keys.Add((r.GetInt64(0),r.GetString(1)));return keys;}
    public void SetFavorite(long id,string kind,bool favorite){if(favorite)Execute(local,"INSERT OR IGNORE INTO favorites(food_id,kind) VALUES($id,$k)",("$id",id),("$k",kind));else Execute(local,"DELETE FROM favorites WHERE food_id=$id AND kind=$k",("$id",id),("$k",kind));}
    internal bool IsFoodTrigger(Food food)
    {
        using var command = Cmd(local, "SELECT 1 FROM food_triggers WHERE food_id=$id AND kind=$kind",
            ("$id", food.Id), ("$kind", food.Kind));
        return command.ExecuteScalar() is not null;
    }

    internal void SetFoodTrigger(Food food, bool marked)
    {
        if (marked)
            Execute(local, """
                INSERT INTO food_triggers(food_id,kind,name) VALUES($id,$kind,$name)
                ON CONFLICT(food_id,kind) DO UPDATE SET name=excluded.name
                """, ("$id", food.Id), ("$kind", food.Kind), ("$name", food.Name));
        else RemoveProblemFood(food.Id, food.Kind);
    }

    public void LinkEntry(DiaryEntry row,Food food)=>Execute(local,"UPDATE entries SET food_id=$f,food_kind=$k WHERE id=$id",("$f",food.Id),("$k",food.Kind),("$id",row.Id));
    public Food? ResolveDiaryFood(DiaryEntry row)
    {
        if(row.FoodId is long id && row.FoodKind is string kind){
            Food? linked;
            if(kind=="Custom"){
                using var c=Cmd(local,$"SELECT id,name,'Custom',unit,1,{Fields} FROM custom_foods WHERE id=$id",("$id",id));using var r=c.ExecuteReader();linked=r.Read()?new Food(r.GetInt64(0),r.GetString(1),r.GetString(2),r.GetString(3),r.GetDouble(4),ReadNutrition(r,5)):null;
            }else linked=CatalogFood(id);
            return linked!=null&&linked.Kind==kind&&linked.Name.Equals(row.Name,StringComparison.OrdinalIgnoreCase)?linked:null;
        }
        // Historical entries have no ID. Resolve only one exact name, serving and nutrient snapshot match.
        var candidates=new List<Food>();
        void Read(SqliteConnection db,string sql){using var c=Cmd(db,sql,("$name",row.Name));using var r=c.ExecuteReader();while(r.Read())candidates.Add(new(r.GetInt64(0),r.GetString(1),r.GetString(2),r.GetString(3),r.GetDouble(4),ReadNutrition(r,5)));}
        Read(local,$"SELECT id,name,'Custom',unit,1,{Fields} FROM custom_foods WHERE name=$name COLLATE NOCASE LIMIT 501");
        Read(catalog,$"SELECT id,name,kind,unit,reference,{Fields} FROM foods WHERE name=$name COLLATE NOCASE LIMIT 501");
        if(candidates.Count>500)return null;
        Food? match=null;
        foreach(var f in candidates){if(f.Reference<=0)continue;
            bool matches=Servings(f).Any(s=>s.Label==row.Serving&&NutrientsEqual(f.Nutrition.Scale(row.Quantity*s.Amount/f.Reference),row.Nutrition));
            if(!matches)continue;if(match!=null)return null;match=f;
        }
        return match is { Kind: not "Custom" } ? ProductIdentity.WithMetadata(match, catalog) : match;
    }
    static bool NutrientsEqual(Nutrients a,Nutrients b)=>a.Values().Zip(b.Values()).All(v=>v.First.HasValue==v.Second.HasValue&&(!v.First.HasValue||Math.Abs(v.First.Value-v.Second!.Value)<=1e-6*Math.Max(1,Math.Abs(v.First.Value))));
    public void ToggleFavorite(Food f){if(Execute(local,"DELETE FROM favorites WHERE food_id=$id AND kind=$k",("$id",f.Id),("$k",f.Kind))==0)Execute(local,"INSERT INTO favorites VALUES($id,$k)",("$id",f.Id),("$k",f.Kind));}
    public void AddCustom(string name,string unit,Nutrients n){using var cmd=Cmd(local,$"INSERT INTO custom_foods(name,unit,{Fields}) VALUES($name,$unit,{Params})",("$name",name),("$unit",unit));AddNutrition(cmd,n);cmd.ExecuteNonQuery();}
    public void UpdateCustom(long id, string name, string unit, Nutrients nutrition)
    {
        using var transaction = local.BeginTransaction();
        var assignments = string.Join(",", Fields.Split(',').Select((field, index) => $"{field}=$n{index}"));
        using var update = Cmd(local, $"UPDATE custom_foods SET name=$name,unit=$unit,{assignments} WHERE id=$id",
            ("$id", id), ("$name", name), ("$unit", unit));
        update.Transaction = transaction;
        AddNutrition(update, nutrition);
        if (update.ExecuteNonQuery() != 1) throw new InvalidOperationException("This custom food is no longer available.");

        using var recent = Cmd(local, "UPDATE recent_foods SET name=$name WHERE food_id=$id AND kind='Custom'",
            ("$name", name), ("$id", id));
        recent.Transaction = transaction;
        recent.ExecuteNonQuery();
        transaction.Commit();
    }
    public List<DiaryEntry> Entries(string date) => ReadDayEntries("entries", date);

    private List<DiaryEntry> ReadDayEntries(string table, string date, SqliteTransaction? transaction = null)
    {
        using var command = Cmd(local, $"""
            SELECT {EntryFields} FROM {table} WHERE day=$day
            ORDER BY CASE meal WHEN 'Breakfast' THEN 0 WHEN 'Morning snack' THEN 1 WHEN 'Lunch' THEN 2
                WHEN 'Afternoon snack' THEN 3 WHEN 'Dinner' THEN 4 WHEN 'Evening snack' THEN 5 ELSE 6 END, id
            """, ("$day", date));
        command.Transaction = transaction;
        using var rows = command.ExecuteReader();
        var entries = new List<DiaryEntry>();
        while (rows.Read()) entries.Add(ReadEntry(rows));
        return entries;
    }
    internal DiaryReport ReadReport(ReportRange range) => DiaryReport.Read(local, range, Fields);

    internal IReadOnlyList<DiaryPrintDay> ReadDiaryForPrint(ReportRange range)
    {
        using var transaction = local.BeginTransaction(deferred: true);
        var days = new SortedDictionary<string, DiaryPrintDay>(StringComparer.Ordinal);
        Read($"SELECT {EntryFields} FROM entries WHERE day BETWEEN $start AND $end ORDER BY day,id",
            row => Day(row.GetString(1)).Entries.Add(ReadEntry(row)));
        Read($"SELECT {ExerciseFields},day FROM exercises WHERE day BETWEEN $start AND $end ORDER BY day,id",
            row => Day(row.GetString(8)).Exercises.Add(ReadExercise(row)));
        Read("SELECT day,water FROM daily WHERE day BETWEEN $start AND $end",
            row => Day(row.GetString(0)).Water = row.GetInt32(1));
        transaction.Commit();
        return days.Values.ToArray();

        DiaryPrintDay Day(string key)
        {
            if (!days.TryGetValue(key, out var day))
            {
                day = new(DateOnly.ParseExact(key, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
                days.Add(key, day);
            }
            return day;
        }

        void Read(string sql, Action<SqliteDataReader> consume)
        {
            using var command = Cmd(local, sql, ("$start", ReportRange.Key(range.Start)), ("$end", ReportRange.Key(range.End)));
            command.Transaction = transaction;
            using var rows = command.ExecuteReader();
            while (rows.Read()) consume(rows);
        }
    }
    public void AddEntry(string date, string meal, Food food, Serving serving, double quantity) =>
        AddEntry(date, meal, food, serving, quantity, HealthFacts(food).Nutrition);

    internal void AddEntry(string date, string meal, Food food, Serving serving, double quantity, Nutrients referenceNutrition)
    {
        var entry = SnapshotFood(date, meal, food, serving, quantity, referenceNutrition);
        using var transaction = local.BeginTransaction();
        InsertEntry(transaction, entry);

        using var recent = Cmd(local, """
            INSERT INTO recent_foods(food_id,kind,name,used) VALUES($id,$kind,$name,$time)
            ON CONFLICT(food_id,kind) DO UPDATE SET name=excluded.name,used=excluded.used
            """, ("$id", food.Id), ("$kind", food.Kind), ("$name", food.Name),
            ("$time", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()));
        recent.Transaction = transaction;
        recent.ExecuteNonQuery();
        using var prune = Cmd(local, "DELETE FROM recent_foods WHERE rowid IN (SELECT rowid FROM recent_foods ORDER BY used DESC,rowid DESC LIMIT -1 OFFSET 500)");
        prune.Transaction = transaction;
        prune.ExecuteNonQuery();
        transaction.Commit();
    }

    private static DiaryEntry SnapshotFood(string date, string meal, Food food, Serving serving, double quantity,
        Nutrients referenceNutrition)
    {
        double factor = quantity * serving.Amount / food.Reference;
        if (!double.IsFinite(quantity) || quantity <= 0 || !double.IsFinite(factor) || factor <= 0)
            throw new ArgumentException("This serving or quantity is outside the supported range.");
        var nutrition = referenceNutrition.Scale(factor);
        if (!nutrition.IsFinite) throw new ArgumentException("This quantity is outside the supported range.");
        return new(0, date, meal, food.Name, serving.Label, quantity, nutrition) { FoodId = food.Id, FoodKind = food.Kind };
    }

    void InsertEntry(SqliteTransaction transaction, DiaryEntry entry, string table = "entries")
    {
        using var command = Cmd(local,
            $"INSERT INTO {table}({EntryColumns}) VALUES($d,$m,$name,$s,$q,{Params},$fid,$kind,{HealthSnapshotParams})",
            ("$d", entry.Date), ("$m", entry.Meal), ("$name", entry.Name), ("$s", entry.Serving),
            ("$q", entry.Quantity), ("$fid", entry.FoodId), ("$kind", entry.FoodKind));
        command.Transaction = transaction;
        AddNutrition(command, entry.Nutrition);
        AddHealthSnapshot(command, entry.Nutrition);
        command.ExecuteNonQuery();
    }
    public void ChangeEntry(DiaryServingEdit edit,string meal,Serving serving,double quantity)
    {
        if (UpdateEntryPortion("entries", edit, meal, serving, quantity) != 1)
            throw new InvalidOperationException("The diary entry could not be updated.");
    }

    private int UpdateEntryPortion(string table, DiaryServingEdit edit, string meal, Serving serving, double quantity,
        SqliteTransaction? transaction = null)
    {
        var row=edit.Original;var nutrition=edit.Calculate(serving,quantity);
        string nutrients = string.Join(",", Fields.Split(',').Select((field, index) => field + "=$n" + index));
        using var cmd = Cmd(local, $"""
            UPDATE {table} SET meal=$m,serving=$s,quantity=$q,food_id=$fid,food_kind=$kind,{nutrients},
                added_sugars=$added,oxalate=$oxalate,potassium=$potassium,phosphorus=$phosphorus,nutrient_sources=$sources
            WHERE id=$id AND day=$d
            """, ("$id", row.Id), ("$d", row.Date), ("$m", meal), ("$s", serving.Label), ("$q", quantity),
            ("$fid", edit.VerifiedFood?.Id ?? row.FoodId), ("$kind", edit.VerifiedFood?.Kind ?? row.FoodKind));
        cmd.Transaction = transaction;
        AddNutrition(cmd, nutrition);
        AddHealthSnapshot(cmd, nutrition);
        return cmd.ExecuteNonQuery();
    }
    public void RemoveEntry(long id)=>Execute(local,"DELETE FROM entries WHERE id=$id",("$id",id));
    public void CopyDay(string from,string to)=>Execute(local,$"INSERT INTO entries(day,meal,name,serving,quantity,{Fields},food_id,food_kind,{HealthSnapshotFields}) SELECT $to,meal,name,serving,quantity,{Fields},food_id,food_kind,{HealthSnapshotFields} FROM entries WHERE day=$from",("$from",from),("$to",to));
    public List<Exercise> Exercises(string d){using var c=Cmd(local,$"SELECT {ExerciseFields} FROM exercises WHERE day=$d ORDER BY id",("$d",d));using var r=c.ExecuteReader();var list=new List<Exercise>();while(r.Read())list.Add(ReadExercise(r));return list;}
    public void AddExercise(string d,string name,double min,double cal,string method="unspecified",double? weight=null,double? rate=null,double? met=null)=>Execute(local,"INSERT INTO exercises(day,name,minutes,calories,energy_method,estimate_weight,estimate_rate,estimate_met) VALUES($d,$n,$m,$c,$method,$w,$r,$met)",("$d",d),("$n",name),("$m",min),("$c",cal),("$method",method),("$w",weight),("$r",rate),("$met",met));
    public void RemoveExercise(long id)=>Execute(local,"DELETE FROM exercises WHERE id=$id",("$id",id));
    public int Water(string d){using var c=Cmd(local,"SELECT water FROM daily WHERE day=$d",("$d",d));return Convert.ToInt32(c.ExecuteScalar()??0);}
    public void SetWater(string d,int cups)=>Execute(local,"INSERT INTO daily VALUES($d,$w) ON CONFLICT(day) DO UPDATE SET water=excluded.water",("$d",d),("$w",cups));
    public CheckIn CheckInFor(string date)
    {
        using var command = Cmd(local, ReadCheckIns + " WHERE c.day=$day", ("$day", date));
        using var row = command.ExecuteReader();
        return row.Read() ? ReadCheckIn(row) : new(date, null, null, "");
    }

    public List<CheckIn> CheckIns()
    {
        using var command = Cmd(local, ReadCheckIns + " ORDER BY c.day DESC");
        using var rows = command.ExecuteReader();
        var checkIns = new List<CheckIn>();
        while (rows.Read()) checkIns.Add(ReadCheckIn(rows));
        return checkIns;
    }

    private static CheckIn ReadCheckIn(SqliteDataReader row) =>
        new(row.GetString(0), row.IsDBNull(1) ? null : row.GetDouble(1), row.IsDBNull(2) ? null : row.GetInt32(2), row.GetString(3))
        {
            Fatigue = row.IsDBNull(4) ? null : (SymptomLevel)row.GetInt32(4),
            JointSymptoms = row.IsDBNull(5) ? null : (SymptomLevel)row.GetInt32(5)
        };

    public void SaveCheckIn(CheckIn checkIn)
    {
        using var transaction = local.BeginTransaction();
        using var command = Cmd(local, """
            INSERT INTO checkins(day,weight,steps,note) VALUES($day,$weight,$steps,$note)
            ON CONFLICT(day) DO UPDATE SET weight=excluded.weight,steps=excluded.steps,note=excluded.note;
            INSERT INTO checkin_symptoms(day,fatigue,joint_symptoms) VALUES($day,$fatigue,$joints)
            ON CONFLICT(day) DO UPDATE SET fatigue=excluded.fatigue,joint_symptoms=excluded.joint_symptoms;
            """, ("$day", checkIn.Date), ("$weight", checkIn.Weight), ("$steps", checkIn.Steps), ("$note", checkIn.Note),
            ("$fatigue", (int?)checkIn.Fatigue), ("$joints", (int?)checkIn.JointSymptoms));
        command.Transaction = transaction;
        command.ExecuteNonQuery();
        transaction.Commit();
    }
    public double? Target(){using var c=Cmd(local,"SELECT value FROM settings WHERE key='calorie_target'");var result=c.ExecuteScalar();return result==null?null:Convert.ToDouble(result);}
    public void SetTarget(double? target){if(target is null)Execute(local,"DELETE FROM settings WHERE key='calorie_target'");else Execute(local,"INSERT INTO settings VALUES('calorie_target',$v) ON CONFLICT(key) DO UPDATE SET value=excluded.value",("$v",target));}
    public List<CatalogNode> Children(string library,long? parent,long after=long.MinValue)=>browser.Page(library,parent,after);
    public Food? CatalogFood(long id){using var c=Cmd(catalog,$"SELECT id,name,kind,unit,reference,{Fields} FROM foods WHERE id=$id",("$id",id));using var r=c.ExecuteReader();if(!r.Read())return null;var food=new Food(r.GetInt64(0),r.GetString(1),r.GetString(2),r.GetString(3),r.GetDouble(4),ReadNutrition(r,5));r.Close();return ProductIdentity.WithMetadata(food,catalog);}
    public List<Activity> Activities(bool custom,string query="",bool favoritesOnly=false){
        using var c=Cmd(custom?local:catalog,custom?"SELECT id,name,rate FROM custom_exercises ORDER BY name COLLATE NOCASE":"SELECT id,name,raw_rate FROM exercises ORDER BY name COLLATE NOCASE");
        using var r=c.ExecuteReader();var list=new List<Activity>();while(r.Read())list.Add(new(r.GetInt64(0),r.GetString(1),custom,r.IsDBNull(2)?null:r.GetDouble(2)));
        var words=query.Split(' ',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries);return list.Where(a=>words.All(w=>a.Name.Contains(w,StringComparison.OrdinalIgnoreCase))&&(!favoritesOnly||IsFavorite(a.Id,custom?"CustomExercise":"Exercise"))).ToList();
    }
    public Activity? CatalogActivity(long id){using var c=Cmd(catalog,"SELECT id,name,raw_rate FROM exercises WHERE id=$id",("$id",id));using var r=c.ExecuteReader();return r.Read()?new(r.GetInt64(0),r.GetString(1),false,r.GetDouble(2)):null;}
    public bool IsFavorite(long id,string kind){using var c=Cmd(local,"SELECT 1 FROM favorites WHERE food_id=$id AND kind=$k",("$id",id),("$k",kind));return c.ExecuteScalar()!=null;}
    public void ToggleActivityFavorite(Activity a){string k=a.IsCustom?"CustomExercise":"Exercise";if(Execute(local,"DELETE FROM favorites WHERE food_id=$id AND kind=$k",("$id",a.Id),("$k",k))==0)Execute(local,"INSERT INTO favorites VALUES($id,$k)",("$id",a.Id),("$k",k));}
    public void SaveActivity(long? id,string name,double? rate){if(id is null)Execute(local,"INSERT INTO custom_exercises(name,rate) VALUES($n,$r)",("$n",name),("$r",rate));else Execute(local,"UPDATE custom_exercises SET name=$n,rate=$r WHERE id=$id",("$n",name),("$r",rate),("$id",id));}
    public void DeleteActivity(long id){using var t=local.BeginTransaction();using var c=Cmd(local,"DELETE FROM favorites WHERE food_id=$id AND kind='CustomExercise'; DELETE FROM custom_exercises WHERE id=$id",("$id",id));c.Transaction=t;c.ExecuteNonQuery();t.Commit();}
    public void ChangeExercise(long id,double minutes,double calories,string method,double? weight,double? rate,double? met)=>Execute(local,"UPDATE exercises SET minutes=$m,calories=$c,energy_method=$method,estimate_weight=$w,estimate_rate=$r,estimate_met=$met WHERE id=$id",("$m",minutes),("$c",calories),("$id",id),("$method",method),("$w",weight),("$r",rate),("$met",met));
    public double? Goal(string key){using var c=Cmd(local,"SELECT value FROM settings WHERE key=$k",("$k",key));var v=c.ExecuteScalar();return v is null?null:Convert.ToDouble(v);}
    public void SetGoals(IEnumerable<(string Key,double? Value)> goals){using var t=local.BeginTransaction();foreach(var (key,value) in goals){using var c=Cmd(local,value is null?"DELETE FROM settings WHERE key=$k":"INSERT INTO settings VALUES($k,$v) ON CONFLICT(key) DO UPDATE SET value=excluded.value",value is null?new (string,object?)[]{("$k",key)}:new (string,object?)[]{("$k",key),("$v",value)});c.Transaction=t;c.ExecuteNonQuery();}t.Commit();}

    internal string LoadHealthProfileJson() => HealthProfileStorage.Load(local, LocalPath);
    internal void SaveHealthProfileJson(string json) => HealthProfileStorage.Save(local, json);

    public void Dispose(){catalog.Dispose();local.Dispose();}
}
