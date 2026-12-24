using System.Net;
using CalorieContext.Mobile;

internal static class MobileMedicationLookupChecks
{
    public static void Run() => RunAsync().GetAwaiter().GetResult();

    private static void Check(bool value, string reason)
    {
        if (!value) throw new InvalidOperationException(reason);
    }

    private sealed class Handler(Func<Uri, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Check(request.Method == HttpMethod.Get && request.Content == null && request.RequestUri?.Scheme == "https",
                "Medication lookups must use a secure, code-only GET.");
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(respond(request.RequestUri!));
        }
    }

    private static HttpResponseMessage Json(string body, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(body) };

    private static async Task<MedicationLookupResult> Find(string input, Func<Uri, HttpResponseMessage> respond,
        CancellationToken token = default)
    {
        var code = MedicationPackageCode.Parse(input) ?? throw new InvalidOperationException("Bad fixture code");
        using var client = new HttpClient(new Handler(respond)) { MaxResponseContentBufferSize = 2048 };
        return await MedicationPackageLookup.FindAsync(client, code, token);
    }

    private static async Task RunAsync()
    {
        const string drug = """
            [{"drug_code":1,"drug_identification_number":"00326921","brand_name":"Other","class_name":"Human"},
             {"drug_code":2049,"drug_identification_number":"00326925","brand_name":"Example","class_name":"Human","company_name":"Company"}]
            """;
        const string licences = """
            [{"licence_number":"00326925","product_name":"Inactive","flag_product_status":0},
             {"licence_number":"00326924","product_name":"Other","flag_product_status":1},
             {"licence_number":"00326925","product_name":"Example supplement","dosage_form":"Tablet","flag_product_status":1}]
            """;
        static HttpResponseMessage Canada(Uri uri)
        {
            Check(uri.Host == "health-products.canada.ca", "Only Health Canada can receive a Canadian product number.");
            return uri.PathAndQuery switch
            {
                "/api/drug/drugproduct/?din=00326925" => Json(drug),
                "/api/drug/form/?id=2049" => Json("""[{"drug_code":2049,"pharmaceutical_form_name":"Liquid"}]"""),
                "/api/drug/activeingredient/?id=2049" => Json("""
                    [{"drug_code":77,"ingredient_name":"Unrelated"},
                     {"drug_code":2049,"ingredient_name":"Sample","strength":"2","strength_unit":"MG","dosage_value":"5","dosage_unit":"ML"}]
                    """),
                "/api/natural-licences/productlicence/?id=00326925" => Json(licences),
                _ => throw new Exception("Unexpected Canadian request")
            };
        }

        var both = await Find("00326925", Canada);
        Check(!both.Incomplete && both.Matches is [{ Identifier: "DIN 00326925", Name: "Example",
                Details: "Liquid · Sample 2 MG / 5 ML · Company" }, { Identifier: "NPN 00326925", Name: "Example supplement" }],
            "Preserve leading zeros and only display details associated with the matching human product.");
        var npn = await Find("NPN 00326925", Canada);
        Check(!npn.Incomplete && npn.Matches is [{ Identifier: "NPN 00326925" }], "An explicit NPN only checks licences.");
        var partly = await Find("DIN 00326925", uri => uri.AbsolutePath.Contains("activeingredient")
            ? Json("", HttpStatusCode.ServiceUnavailable) : Canada(uri));
        Check(partly.Incomplete && partly.Matches is [{ Details: "Liquid · Company" }],
            "Retain the exact product and valid form if ingredient information is unavailable.");
        var vet = await Find("DIN 00326925", _ => Json(drug.Replace("Human", "Veterinary")));
        Check(!vet.Incomplete && vet.Matches.Length == 0, "Never return veterinary products.");
        var missing = await Find("00326925", _ => Json("[]"));
        Check(!missing.Incomplete && missing.Matches.Length == 0, "Confirmed Canadian misses should permit manual entry.");
        var malformed = await Find("00326925", uri => uri.AbsolutePath.Contains("drugproduct") ? Json("{}") : Canada(uri));
        Check(malformed.Incomplete && malformed.Matches is [{ Name: "Example supplement" }],
            "One malformed service response must not hide the other match.");

        const string fda = """
            {"results":[
             {"product_type":"HUMAN PRESCRIPTION DRUG","brand_name":"Prescription","openfda":{"upc":["0036800054332"]},
              "packaging":[{"package_ndc":"76162-028-01"}]},
             {"product_type":"HUMAN OTC DRUG","brand_name":"Different","product_ndc":"76162-028",
              "packaging":[{"package_ndc":"76162-028-05"}],"openfda":{"upc":["012345678905"]}},
             {"product_type":"HUMAN OTC DRUG","brand_name":"Sample OTC","dosage_form":"Pastille","labeler_name":"Example",
              "packaging":[{"package_ndc":"76162-028-01"}],"openfda":{"upc":["0036800054332"]},
              "active_ingredients":[{"name":"Ingredient","strength":"7.6 mg/1"}]}]}
            """;
        foreach (var code in new[] { "76162-028-01", "7616202801", "76162002801", "NDC 076162002801" })
        {
            var ndc = await Find(code, uri =>
            {
                var query = Uri.UnescapeDataString(uri.Query);
                Check(uri.Host == "api.fda.gov" && query.Contains("packaging.package_ndc:\"76162-028-01\"") &&
                    query.Contains("product_type:\"HUMAN OTC DRUG\""), "Query full NDC alternatives for OTC products only.");
                return Json(fda);
            });
            Check(!ndc.Incomplete && ndc.Matches is [{ Identifier: "NDC 76162-028-01", Name: "Sample OTC",
                Details: "Pastille · Ingredient 7.6 mg/1 · Example" }], "Match only exact NDC packages and preserve the strength.");
        }
        var different = await Find("76162-0280-1", _ => Json(fda));
        Check(!different.Incomplete && different.Matches.Length == 0, "Honor explicit NDC boundaries even with identical digits.");
        const string upc = "036800054332";
        var retail = await Find(upc, uri => uri.Host switch
        {
            "api.fda.gov" when Uri.UnescapeDataString(uri.Query).Contains("openfda.upc:\"0036800054332\"") => Json(fda),
            "api.ods.od.nih.gov" => Json("""{"hits":[]}"""),
            _ => throw new Exception("Unexpected UPC disclosure")
        });
        Check(!retail.Incomplete && retail.Matches is [{ Name: "Sample OTC" }], "Compare normalized UPC values, not product names.");
        var supplement = await Find(upc, uri => uri.Host == "api.fda.gov"
            ? Json("""{"error":{"code":"NOT_FOUND"}}""", HttpStatusCode.NotFound)
            : uri.AbsolutePath switch
            {
                "/dsld/v9/search-filter" => Json("""{"hits":[{"_id":"77"},{"_id":"78"}]}"""),
                "/dsld/v9/label/77" => Json("""{"id":77,"upcSku":"012345678905","fullName":"Wrong label"}"""),
                "/dsld/v9/label/78" => Json("""{"id":78,"upcSku":"036800054332","fullName":"Sample vitamins"}"""),
                _ => throw new Exception("Unexpected NIH lookup")
            });
        Check(!supplement.Incomplete && supplement.Matches is [{ Identifier: "DSLD 78", Name: "Sample vitamins" }],
            "Only display NIH search candidates with a verified matching label barcode.");
        var limited = await Find(upc, uri => uri.Host == "api.fda.gov" ? Json(fda) : Json("", HttpStatusCode.TooManyRequests));
        Check(limited.Incomplete && limited.Matches is [{ Name: "Sample OTC" }], "Keep a match when a different provider times out or throttles.");
        var none = await Find("76162-028-01", _ => Json("""{"error":{"code":"NOT_FOUND"}}""", HttpStatusCode.NotFound));
        Check(!none.Incomplete && none.Matches.Length == 0, "Recognize the FDA no-match response.");
        foreach (var bad in new Func<Uri, HttpResponseMessage>[]
            {
                _ => Json("{}", HttpStatusCode.NotFound), _ => Json(fda, HttpStatusCode.PartialContent),
                _ => Json("not json"), _ => Json(new string('x', 3000)), _ => throw new TaskCanceledException()
            })
        {
            var result = await Find("76162-028-01", bad);
            Check(result.Incomplete && result.Matches.Length == 0, "Errors and timeouts are distinct from a confirmed miss.");
        }
        using var stop = new CancellationTokenSource();
        try
        {
            await Find("76162-028-01", _ => { stop.Cancel(); return Json(fda); }, stop.Token);
            throw new InvalidOperationException("Caller cancellation must propagate.");
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        Console.WriteLine("Medication lookup passed for DIN, NPN, OTC NDC and UPC, partial results, failures and cancellation.");
    }
}
