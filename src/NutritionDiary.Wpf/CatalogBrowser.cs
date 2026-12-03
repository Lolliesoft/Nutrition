using Microsoft.Data.Sqlite;
using System.Text.RegularExpressions;
namespace NutritionDiary.Wpf;

// Read-only presentation layer: the source tree, food IDs, servings and favorites are unchanged.
public sealed class CatalogBrowser(SqliteConnection db)
{
    public const int PageSize=200;
    public const long OtherRoot=-1;
    const long UsdaRoot = 90_000_000_000, CanadaRoot = 90_000_000_001, OpenFoodFactsRoot = 90_000_000_002, RestaurantRoot = 90_000_000_003;
    const long Restaurants = 71888, Alcohol = 71889, Drinks = 71890, Fats = 71891, Sauces = 71892, Meat = 71893,
        Dairy = 71894, Produce = 71895, Bread = 71896, Prepared = 71897, Baking = 71898, Snacks = 71899,
        Grains = 71900, Candy = 71901, PoultryAndSeafood = 71902, FrozenDesserts = 71903, Desserts = 71904, Sweeteners = 71905;
    static readonly long[] SourceRoots = [UsdaRoot, CanadaRoot, OpenFoodFactsRoot, RestaurantRoot, CatalogUpdater.CofidRoot, CatalogUpdater.AfcdRoot];
    static readonly Dictionary<long, string> RootLabels = new()
    {
        [Restaurants] = "Restaurants & takeout",
        [Alcohol] = "Beer, wine & spirits",
        [Drinks] = "Drinks & shakes",
        [Fats] = "Cheese, fats & spreads",
        [Sauces] = "Soups, sauces & seasonings",
        [Meat] = "Meat, deli & eggs",
        [Dairy] = "Milk, yogurt & alternatives",
        [Produce] = "Produce, legumes, nuts & juice",
        [Bread] = "Bread, crackers & cookies",
        [Prepared] = "Prepared meals, pizza & tofu",
        [Baking] = "Cakes, pastries & baking",
        [Snacks] = "Snacks & bars",
        [Grains] = "Cereals, grains & pasta",
        [Candy] = "Candy & chocolate",
        [PoultryAndSeafood] = "Poultry, fish & seafood",
        [FrozenDesserts] = "Ice cream & frozen desserts",
        [Desserts] = "Puddings, pancakes & desserts",
        [Sweeteners] = "Sugar, syrups & toppings"
    };

    // Match specific category names before their broader food words, such as fish sauce before fish.
    static readonly (long Group, Regex Pattern)[] CategoryRules = new (long Group, string Pattern)[]
    {
        (Restaurants, @"restaurants?|fast ?foods?|take ?out"),
        (Drinks, @"non ?alcoholic|alcohol free|dealcoholi[sz]ed|root beers?"),
        (Alcohol, @"alcohol|alcoholic|beers?|wines?|spirits|liqueurs?|cocktails?"),
        (FrozenDesserts, @"ice creams?|frozen yog(?:h)?urts?|frozen desserts?|sorbets?|sherbets?|ice pops"),
        (Sweeteners, @"pancake syrups?|maple syrups?"),
        (Candy, @"milk chocolate|chocolate cand(?:y|ies)"),
        (Dairy, @"dairy and egg products|coffee creamers?|milk substitutes|milk alternatives|plant based milks?|soy drinks?|rice drinks?"),
        (Prepared, @"pizzas?|frozen meals?|prepared meals?|mixed dishes|ready meals?|tofu|tempeh|entr[ée]es?|meat (?:substitutes|alternatives)"),
        (Sauces, @"soups?|broths?|stocks|sauces?|grav(?:y|ies)|condiments?|dressings?|spices?|herbs?|seasonings?"),
        (Snacks, @"fruit snacks?|snack mixes|popcorn|(?:potato|tortilla|corn) chips|breakfast bars?|granola bars?|protein bars?"),
        (Fats, @"cheeses?|cream|butters?|margarine|fats?|oils?|dips?|spreads"),
        (Dairy, @"milks?|yog(?:h)?urts?|dairy"),
        (PoultryAndSeafood, @"chickens?|turkey|poultry|fish|seafood|shellfish|finfish|crustaceans?"),
        (Meat, @"beef|pork|lamb|veal|meats?|game|eggs?|sausages?|deli|luncheon meats?"),
        (Produce, @"juices?|fruits?|vegetables?|nuts?|seeds?|legumes?|beans?|pulses"),
        (Drinks, @"beverages?|drinks?|waters?|coffee|teas?|sodas?|energy drinks?|shakes"),
        (Baking, @"cakes?|muffins?|pastr(?:y|ies)|pies?|baking|baked (?:goods|products)"),
        (Bread, @"breads?|bagels?|rolls?|crackers?|cookies|biscuits?|tortillas?"),
        (Snacks, @"snacks?|chips"),
        (Grains, @"cereals?|grains?|rice|pasta|noodles?|spaghetti|oats|flour"),
        (Candy, @"cand(?:y|ies)|chocolate|confectionery"),
        (Desserts, @"puddings?|desserts?|gelatin|pancakes?|waffles"),
        (Sweeteners, @"sugars?|syrups?|jams?|honey|sweeteners?|toppings")
    }.Select(rule => (rule.Group, new Regex(@"\b(?:" + rule.Pattern + @")\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))).ToArray();

    Dictionary<long,List<CatalogNode>>? imported;
    static (string Category, string? Edition) SourceCategory(string label, long source)
    {
        int separator = source == UsdaRoot ? label.IndexOf(" / ", StringComparison.Ordinal) : -1;
        return separator < 0
            ? (label.Trim(), null)
            : (label[(separator + 3)..].Trim(), label[..separator].Trim());
    }

    public static long Group(string category, long source) => GroupCategory(SourceCategory(category, source).Category, source);

    static long GroupCategory(string category, long source)
    {
        if (source == RestaurantRoot) return Restaurants;
        var words = Regex.Replace(category, @"[^\p{L}\p{M}\p{N}]+", " ");
        foreach (var (group, pattern) in CategoryRules)
            if (pattern.IsMatch(words)) return group;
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
                var (category, edition) = SourceCategory(r.GetString(1), source);
                long group = GroupCategory(category, source);
                if (!map.TryGetValue(group, out var list)) map[group] = list = new();
                string sourceName = source switch
                {
                    UsdaRoot => "USDA",
                    CanadaRoot => "Health Canada",
                    OpenFoodFactsRoot => "Open Food Facts",
                    CatalogUpdater.CofidRoot => "UK CoFID",
                    CatalogUpdater.AfcdRoot => Food.AfcdSource,
                    _ => "Restaurant"
                };
                var attribution = edition is null ? sourceName : $"{sourceName} · {edition}";
                list.Add(new(r.GetInt64(0), $"{category} ({attribution})", null));
            }
        }
        imported=map;
    }
    public List<CatalogNode> Page(string library,long? parent,long after=long.MinValue)
    {
        if(library!="food")return Read(library,parent,after,PageSize+1);
        EnsureMapped();
        if (parent is null)
        {
            var roots = Read(library, null, after, PageSize + 1)
                .Where(node => !SourceRoots.Contains(node.NodeId))
                .Select(node => RootLabels.TryGetValue(node.NodeId, out var label) ? node with { Label = label } : node)
                .ToList();
            if (after == long.MinValue && imported!.ContainsKey(OtherRoot))
                roots.Add(new(OtherRoot, "Other & unclassified foods", null));
            return roots;
        }
        var rows=parent==OtherRoot?new List<CatalogNode>():Read(library,parent,after,PageSize+1);
        if(imported!.TryGetValue(parent.Value,out var mapped))rows.AddRange(mapped.Where(x=>x.NodeId>after));
        return rows.OrderBy(x=>x.NodeId).Take(PageSize+1).ToList();
    }
}
