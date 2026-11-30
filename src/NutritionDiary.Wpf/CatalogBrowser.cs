using Microsoft.Data.Sqlite;
using System.Text.RegularExpressions;
namespace NutritionDiary.Wpf;

// Read-only presentation layer: the source tree, food IDs, servings and favorites are unchanged.
public sealed class CatalogBrowser(SqliteConnection db)
{
    public const int PageSize=200;
    public const long OtherRoot=-1;
    static readonly long[] SourceRoots=[90000000000,90000000001,90000000002,90000000003];
    Dictionary<long,List<CatalogNode>>? imported;
    static bool Has(string s,string pattern)=>Regex.IsMatch(s,pattern,RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    public static long Group(string category,long source)
    {
        if(source==90000000003)return 71888;
        var s=category.Contains(" / ")?category[(category.IndexOf(" / ",StringComparison.Ordinal)+3)..]:category;
        // Classify source categories, never infer nutrients or merge food records.
        if(Has(s,@"\b(restaurant|fast[ -]?food|fast foods)\b"))return 71888;
        if(Has(s,@"\b(alcoholic|beer|wine|spirits|liqueur|cocktails)\b")&&!Has(s,@"non[ -]?alcohol"))return 71889;
        if(Has(s,@"\b(ice cream|frozen yogurt|frozen desserts|sorbet|sherbet)\b"))return 71903;
        if(Has(s,@"\b(pudding|puddings|gelatin desserts|pancakes|waffles|desserts)\b"))return 71904;
        if(Has(s,@"\b(pizza|pizzas|frozen meals|prepared meals|mixed dishes|ready meals|tofu|entrees|entrées)\b"))return 71897;
        if(Has(s,@"\b(chicken|turkey|poultry|fish|seafood|shellfish|finfish|crustaceans)\b"))return 71902;
        if(Has(s,@"\b(beef|pork|lamb|veal|meat|meats|game|eggs?|sausages?|deli)\b")&&!Has(s,@"substitutes|alternatives"))return 71893;
        if(Has(s,@"\b(soups?|broths?|sauces?|condiments?|dressings?|spices?|herbs?|seasonings?)\b"))return 71892;
        if(Has(s,@"\b(cheese|cheeses|cream|butter|margarine|fats|oils|dips|spreads)\b"))return 71891;
        if(Has(s,@"\b(milk|yogurt|yoghurt|dairy|soy drinks|rice drinks)\b"))return 71894;
        if(Has(s,@"\b(juice|juices|fruit|fruits|vegetable|vegetables|nuts|seeds|legumes|beans|pulses)\b"))return 71895;
        if(Has(s,@"\b(beverages?|drinks?|water|coffee|tea|soda)\b"))return 71890;
        if(Has(s,@"\b(cakes?|muffins?|pastr(y|ies)|pies?|baking|baked goods)\b"))return 71898;
        if(Has(s,@"\b(breads?|bagels?|rolls?|crackers?|cookies|biscuits|tortillas)\b"))return 71896;
        if(Has(s,@"\b(snacks?|popcorn|chips|granola bars|protein bars)\b"))return 71899;
        if(Has(s,@"\b(cereals?|grains?|rice|pasta|noodles|spaghetti|oats|flour)\b"))return 71900;
        if(Has(s,@"\b(candy|candies|chocolate|confectionery)\b"))return 71901;
        if(Has(s,@"\b(sugars?|syrups?|jam|jams|honey|sweeteners|toppings)\b"))return 71905;
        return OtherRoot;
    }
    List<CatalogNode> Read(string library,long? parent,long after,int limit)
    {
        using var c=db.CreateCommand();c.CommandText="SELECT node_id,label,item_id FROM catalog_tree WHERE library=$l AND parent_id IS $p AND node_id>$a ORDER BY node_id LIMIT $n";
        c.Parameters.AddWithValue("$l",library);c.Parameters.AddWithValue("$p",(object?)parent??DBNull.Value);c.Parameters.AddWithValue("$a",after);c.Parameters.AddWithValue("$n",limit);
        using var r=c.ExecuteReader();var rows=new List<CatalogNode>();while(r.Read())rows.Add(new(r.GetInt64(0),r.GetString(1),r.IsDBNull(2)?null:r.GetInt64(2)));return rows;
    }
    void EnsureMapped()
    {
        if(imported!=null)return;
        var map=new Dictionary<long,List<CatalogNode>>();
        foreach(var source in SourceRoots){
            // These are category metadata only, not the millions of leaf food rows.
            using var c=db.CreateCommand();c.CommandText="SELECT node_id,label FROM catalog_tree WHERE library='food' AND parent_id=$p AND item_id IS NULL ORDER BY node_id";c.Parameters.AddWithValue("$p",source);
            using var r=c.ExecuteReader();while(r.Read()){
                var label=r.GetString(1);long group=Group(label,source);if(!map.TryGetValue(group,out var list))map[group]=list=new();
                string suffix=source switch{90000000000=>"USDA",90000000001=>"Canada",90000000002=>"Open Food Facts",_=>"Restaurant"};
                list.Add(new(r.GetInt64(0),$"{label} ({suffix})",null));
            }
        }
        imported=map;
    }
    public List<CatalogNode> Page(string library,long? parent,long after=long.MinValue)
    {
        if(library!="food")return Read(library,parent,after,PageSize+1);
        EnsureMapped();
        if(parent is null){var roots=Read(library,null,after,PageSize+1).Where(n=>!SourceRoots.Contains(n.NodeId)).ToList();if(after==long.MinValue&&imported!.ContainsKey(OtherRoot))roots.Add(new(OtherRoot,"Other & unclassified foods",null));return roots;}
        var rows=parent==OtherRoot?new List<CatalogNode>():Read(library,parent,after,PageSize+1);
        if(imported!.TryGetValue(parent.Value,out var mapped))rows.AddRange(mapped.Where(x=>x.NodeId>after));
        return rows.OrderBy(x=>x.NodeId).Take(PageSize+1).ToList();
    }
}
