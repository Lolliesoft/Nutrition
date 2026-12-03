using Microsoft.Data.Sqlite;

namespace NutritionDiary.Wpf;

internal enum AlternativeOrder { Name, Calories, Sodium, Fibre }

internal sealed record FoodAlternatives(string? Category, IReadOnlyList<Food> Foods, bool HasMore = false);

public sealed partial class FoodSearch
{
    private const int AlternativeLimit = 200;

    internal async Task<FoodAlternatives> AlternativesAsync(Food reference, AlternativeOrder order, CancellationToken request)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(request, lifetime.Token);
        var cancellation = linked.Token;
        await gate.WaitAsync(cancellation).ConfigureAwait(false);
        try
        {
            return await Task.Run(() => ReadAlternatives(reference, order, cancellation), cancellation).ConfigureAwait(false);
        }
        finally { gate.Release(); }
    }

    private FoodAlternatives ReadAlternatives(Food reference, AlternativeOrder order, CancellationToken cancellation)
    {
        if (reference.Kind == "Custom") return new(null, []);
        using var connection = Open(catalogPath, SqliteOpenMode.ReadOnly);
        // Imported foods use their ID for tree nodes. Legacy tree IDs are independent of food IDs.
        string node = reference.Id < Food.UsdaIdBase ? $"child.node_id < {Food.UsdaIdBase}" : "child.node_id = $id";
        using var categoryQuery = Cmd(connection, $"""
            SELECT parent.node_id,parent.label
            FROM catalog_tree child
            JOIN catalog_tree parent ON parent.library=child.library AND parent.node_id=child.parent_id
            WHERE child.library='food' AND {node} AND child.item_id=$id AND parent.item_id IS NULL
            ORDER BY child.node_id LIMIT 1
            """, ("$id", reference.Id));
        long categoryId;
        string category;
        using (var reader = categoryQuery.ExecuteReader())
        {
            if (!reader.Read()) return new(null, []);
            categoryId = reader.GetInt64(0);
            category = reader.GetString(1);
        }
        cancellation.ThrowIfCancellationRequested();

        string? nutrient = order switch
        {
            AlternativeOrder.Calories => "calories",
            AlternativeOrder.Sodium => "sodium",
            AlternativeOrder.Fibre => "fiber",
            _ => null
        };
        string? unit = reference.MeasurementUnit;
        if (nutrient is not null && unit is null) return new(category, []);
        string constraint = nutrient is null ? "" : $" AND f.unit=$unit COLLATE NOCASE AND f.{nutrient}>=0 AND f.reference>0";
        string rank = nutrient is null ? "" : $"f.{nutrient}/f.reference {(order == AlternativeOrder.Fibre ? "DESC" : "ASC")},";
        var fields = string.Join(",", Fields.Split(',').Select(field => "f." + field));
        var metadata = ProductIdentity.MetadataProjection(connection, "m.");
        string projection = metadata is null ? "" : "," + metadata;
        string join = metadata is null ? "" : " LEFT JOIN product_metadata m ON m.food_id=f.id";
        using var matches = Cmd(connection, $"""
            SELECT f.id,f.name,f.kind,f.unit,f.reference,{fields}{projection}
            FROM catalog_tree child
            JOIN foods f ON f.id=child.item_id{join}
            WHERE child.library='food' AND child.parent_id=$category AND f.id<>$id{constraint}
            ORDER BY {rank} f.name COLLATE NOCASE, f.id LIMIT $limit
            """, ("$category", categoryId), ("$id", reference.Id), ("$limit", AlternativeLimit + 1));
        if (nutrient is not null) matches.Parameters.AddWithValue("$unit", unit!);
        using var rows = matches.ExecuteReader();
        var foods = new List<Food>();
        while (rows.Read())
        {
            cancellation.ThrowIfCancellationRequested();
            if (foods.Count == AlternativeLimit) return new(category, foods, true);
            foods.Add(Read(rows));
        }
        return new(category, foods);
    }
}
