using System.Net;
using System.Text.Json;
using CalorieContext.Core;

namespace CalorieContext.Mobile;

internal static class MedicationPackageLookup
{
    private const string Canada = "https://health-products.canada.ca/api/";
    private const string Fda = "https://api.fda.gov/drug/ndc.json";
    private const int MaxMatches = 12;
    private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(12);
    private static readonly HttpClient Shared = new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
    {
        Timeout = Deadline,
        MaxResponseContentBufferSize = 2 * 1024 * 1024
    };

    internal static Task<MedicationLookupResult> FindAsync(MedicationPackageCode code, CancellationToken token) =>
        FindAsync(Shared, code, token);

    internal static async Task<MedicationLookupResult> FindAsync(HttpClient client, MedicationPackageCode code,
        CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(Deadline);
        var ct = deadline.Token;
        var lookups = new List<Task<MedicationLookupResult>>();
        string value = code.Value;
        switch (code.Kind)
        {
            case PackageCodeKind.Barcode when value.Length == 14 && GlobalTradeItemNumber.Normalize(value) == value:
                lookups.Add(Attempt(() => FindFdaAsync(client, code, ct), token));
                lookups.Add(Attempt(async () =>
                    new(await SupplementPackageLookup.FindAsync(client, value, ct).ConfigureAwait(false), false), token));
                break;
            case PackageCodeKind.Ndc when MedicationPackageCode.Parse($"NDC {value}") == code:
                lookups.Add(Attempt(() => FindFdaAsync(client, code, ct), token));
                break;
            case PackageCodeKind.CanadianNumber or PackageCodeKind.Din or PackageCodeKind.Npn
                when value.Length == 8 && value.All(char.IsAsciiDigit):
                if (code.Kind != PackageCodeKind.Npn)
                    lookups.Add(Attempt(() => FindDrugAsync(client, value, ct), token));
                if (code.Kind != PackageCodeKind.Din)
                    lookups.Add(Attempt(() => FindLicenceAsync(client, value, ct), token));
                break;
        }
        var results = await Task.WhenAll(lookups).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        return new(results.SelectMany(r => r.Matches).Distinct().ToArray(), results.Any(r => r.Incomplete));
    }

    // A failed service must not erase another service's matches or appear to be a confirmed miss.
    private static async Task<MedicationLookupResult> Attempt(Func<Task<MedicationLookupResult>> action, CancellationToken token)
    {
        try { return await action().ConfigureAwait(false); }
        catch (Exception e) when (ServiceFailure(e))
        {
            token.ThrowIfCancellationRequested();
            return new([], true);
        }
    }

    private static bool ServiceFailure(Exception e) =>
        e is HttpRequestException or IOException or JsonException or InvalidDataException or OperationCanceledException
            or InvalidOperationException;

    private static async Task<JsonDocument?> GetAsync(HttpClient client, string url, CancellationToken token, bool fda = false)
    {
        using var response = await client.GetAsync(url, token).ConfigureAwait(false);
        bool noMatch = fda && response.StatusCode == HttpStatusCode.NotFound;
        if (!noMatch && response.StatusCode != HttpStatusCode.OK) throw new HttpRequestException();
        await using var body = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
        var document = await JsonDocument.ParseAsync(body, new JsonDocumentOptions { MaxDepth = 24 }, token)
            .ConfigureAwait(false);
        if (!noMatch) return document;
        using (document)
        {
            if (Text(Get(document.RootElement, "error"), "code") == "NOT_FOUND") return null;
            throw new InvalidDataException();
        }
    }

    // Canada accepts DINs and licence numbers separately. Never infer one from part of a UPC.
    // https://health-products.canada.ca/api/documentation/lnhpd-documentation-en.html
    private static async Task<MedicationLookupResult> FindLicenceAsync(HttpClient client, string number, CancellationToken token)
    {
        using var data = await GetAsync(client, $"{Canada}natural-licences/productlicence/?id={number}", token)
            .ConfigureAwait(false);
        var matches = new List<MedicationPackageMatch>();
        foreach (var row in Rows(data!.RootElement, "licence_number").OrderByDescending(r => Text(r, "flag_primary_name") == "1"))
        {
            if (Text(row, "licence_number") != number || Text(row, "flag_product_status") == "0" ||
                Get(row, "flag_product_status").ValueKind == JsonValueKind.False) continue;
            matches.Add(new(Required(row, "product_name"), "Health Canada · LNHPD", $"NPN {number}",
                Details(Text(row, "dosage_form"), Text(row, "company_name"))));
        }
        return new(matches.Distinct().Take(MaxMatches).ToArray(), matches.Count > MaxMatches);
    }

    // https://health-products.canada.ca/api/documentation/dpd-documentation-en.html
    private static async Task<MedicationLookupResult> FindDrugAsync(HttpClient client, string din, CancellationToken token)
    {
        using var data = await GetAsync(client, $"{Canada}drug/drugproduct/?din={din}", token).ConfigureAwait(false);
        foreach (var row in Rows(data!.RootElement, "drug_identification_number"))
        {
            if (Text(row, "drug_identification_number") != din ||
                !string.Equals(Required(row, "class_name"), "Human", StringComparison.OrdinalIgnoreCase)) continue;
            var name = Required(row, "brand_name");
            var company = Text(row, "company_name");
            var code = Text(row, "drug_code");
            if (code is not { Length: > 0 and <= 10 } || !code.All(char.IsAsciiDigit) || code.All(c => c == '0'))
                return new([new(name, "Health Canada · DPD", $"DIN {din}", company)], true);
            var form = DrugDetailAsync(client, code, "form", token);
            var ingredients = DrugDetailAsync(client, code, "activeingredient", token);
            var details = await Task.WhenAll(form, ingredients).ConfigureAwait(false);
            return new([new(name, "Health Canada · DPD", $"DIN {din}",
                Details(details[0].Value, details[1].Value, company))], details.Any(d => d.Failed));
        }
        return new([], false);
    }

    private static async Task<(string? Value, bool Failed)> DrugDetailAsync(HttpClient client, string code,
        string resource, CancellationToken token)
    {
        try
        {
            using var data = await GetAsync(client, $"{Canada}drug/{resource}/?id={code}", token).ConfigureAwait(false);
            var values = Rows(data!.RootElement, "drug_code").Where(r => Text(r, "drug_code") == code)
                .Select(r => resource == "form" ? Text(r, "pharmaceutical_form_name") : Ingredient(r, canadian: true));
            return (ListDetails(values), false);
        }
        catch (Exception e) when (ServiceFailure(e)) { return (null, true); }
    }

    // A ten-digit number without separators has three possible package splits. Reverse 5-4-2
    // and 6-4-2 padding only where a leading zero was possible. Always verify the complete package.
    private static string[] NdcVariants(string value)
    {
        string digits = value.Replace("-", "");
        if (digits.Length == 10)
            return value.Contains('-') ? [value] :
                [$"{digits[..4]}-{digits[4..8]}-{digits[8..]}", $"{digits[..5]}-{digits[5..8]}-{digits[8..]}",
                    $"{digits[..5]}-{digits[5..9]}-{digits[9..]}"];
        string a = digits[..^6], b = digits[^6..^2], c = digits[^2..];
        var variants = new List<string> { $"{a}-{b}-{c}" };
        if (a.Length == 6)
        {
            if (a[0] != '0') return [.. variants];
            a = a[1..];
            variants.Add($"{a}-{b}-{c}");
        }
        if (a[0] == '0') variants.Add($"{a[1..]}-{b}-{c}");
        if (b[0] == '0') variants.Add($"{a}-{b[1..]}-{c}");
        if (c[0] == '0') variants.Add($"{a}-{b}-{c[1..]}");
        return [.. variants];
    }

    // https://open.fda.gov/apis/drug/ndc/understanding-the-api-results/
    private static async Task<MedicationLookupResult> FindFdaAsync(HttpClient client, MedicationPackageCode code,
        CancellationToken token)
    {
        bool barcode = code.Kind == PackageCodeKind.Barcode;
        string field = barcode ? "openfda.upc" : "packaging.package_ndc";
        var values = barcode ? new[] { 14, 13, 12, 8 }.Where(n => code.Value.TrimStart('0').Length <= n)
            .Select(n => code.Value[^n..]).ToArray() : NdcVariants(code.Value);
        var terms = string.Join(" OR ", values.Select(v => $"{field}:\"{v}\""));
        string query = Uri.EscapeDataString($"product_type:\"HUMAN OTC DRUG\" AND ({terms})");
        using var data = await GetAsync(client, $"{Fda}?search={query}&limit={MaxMatches}", token, fda: true)
            .ConfigureAwait(false);
        if (data == null) return new([], false);
        JsonElement rows = Get(data.RootElement, "results");
        if (rows.ValueKind != JsonValueKind.Array) throw new InvalidDataException();
        bool incomplete = int.TryParse(Text(Get(Get(data.RootElement, "meta"), "results"), "total"), out int count) &&
            count > rows.GetArrayLength();
        var matches = new List<MedicationPackageMatch>();
        if (rows.GetArrayLength() > MaxMatches) incomplete = true;
        foreach (var row in rows.EnumerateArray().Take(MaxMatches))
        {
            if (Required(row, "product_type") != "HUMAN OTC DRUG") continue;
            string identifier;
            if (barcode)
            {
                var upcs = Get(Get(row, "openfda"), "upc");
                if (upcs.ValueKind != JsonValueKind.Array) { incomplete = true; continue; }
                if (!upcs.EnumerateArray().Any(u => u.ValueKind == JsonValueKind.String &&
                    u.GetString() is { Length: <= 48 } raw && GlobalTradeItemNumber.Normalize(raw) == code.Value)) continue;
                identifier = $"GTIN {code.Value}";
            }
            else
            {
                var packages = Get(row, "packaging");
                if (packages.ValueKind != JsonValueKind.Array) { incomplete = true; continue; }
                var found = packages.EnumerateArray().Select(p => Text(p, "package_ndc"))
                    .FirstOrDefault(v => v != null && values.Contains(v));
                if (found == null) continue;
                identifier = $"NDC {found}";
            }
            var ingredients = Elements(Get(row, "active_ingredients")).Select(r => Ingredient(r, canadian: false));
            matches.Add(new(Text(row, "brand_name") ?? Required(row, "generic_name"), "US · openFDA OTC", identifier,
                Details(Text(row, "dosage_form"), ListDetails(ingredients), Text(row, "labeler_name"))));
        }
        return new(matches.ToArray(), incomplete);
    }

    private static string? Ingredient(JsonElement row, bool canadian)
    {
        var name = Text(row, canadian ? "ingredient_name" : "name");
        if (name == null || Text(row, "strength") is not { } strength) return name;
        if (!canadian) return $"{name} {strength}";
        var unit = Text(row, "strength_unit");
        var basis = Text(row, "dosage_value");
        var basisUnit = Text(row, "dosage_unit");
        if (unit == null || (basis == null) != (basisUnit == null)) return name;
        return $"{name} {strength} {unit}" + (basis != null ? $" / {basis} {basisUnit}" : "");
    }

    private static string? ListDetails(IEnumerable<string?> values)
    {
        var items = values.OfType<string>().Distinct().Take(4).ToArray();
        return items.Length == 0 ? null : string.Join(", ", items.Take(3)) + (items.Length > 3 ? ", …" : "");
    }

    private static string? Details(params string?[] parts) =>
        string.Join(" · ", parts.OfType<string>()) is { Length: > 0 } text ? text : null;

    private static IEnumerable<JsonElement> Rows(JsonElement root, string key)
    {
        if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty(key, out _)) return [root];
        if (root.ValueKind != JsonValueKind.Array || root.EnumerateArray().Any(r =>
            r.ValueKind != JsonValueKind.Object || !r.TryGetProperty(key, out _))) throw new InvalidDataException();
        return root.EnumerateArray();
    }

    private static IEnumerable<JsonElement> Elements(JsonElement element) =>
        element.ValueKind == JsonValueKind.Array ? element.EnumerateArray() : [];

    private static JsonElement Get(JsonElement row, string key) =>
        row.ValueKind == JsonValueKind.Object && row.TryGetProperty(key, out var field) ? field : default;

    private static string Required(JsonElement row, string key) => Text(row, key) ?? throw new InvalidDataException();

    private static string? Text(JsonElement row, string key)
    {
        var element = Get(row, key);
        string? value = element.ValueKind switch
        {
            JsonValueKind.String => element.GetString()?.Trim(),
            JsonValueKind.Number => element.GetRawText(),
            _ => null
        };
        return value is { Length: > 0 and <= 240 } && !value.Any(char.IsControl) ? value : null;
    }
}
