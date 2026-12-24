using CalorieContext.Mobile;

internal static class MobileMedicationPackageChecks
{
    internal static void Run()
    {
        static void Check(bool value, string message)
        {
            if (!value) throw new InvalidOperationException(message);
        }
        Check(MedicationPackageCode.Parse("6 25273 03197 3") is { Kind: PackageCodeKind.Barcode, Value: "00625273031973" } &&
            MedicationPackageCode.RetailDigits("00625273031973") == "625273031973" &&
            MedicationPackageCode.RetailDigits("00033674139417") == "033674139417" &&
            MedicationPackageCode.Barcode("62527303197") is null && MedicationPackageCode.Barcode("625273031974") is null,
            "Webber UPC must be complete with a valid check digit.");
        Check(MedicationPackageCode.Parse("NPN: 80073569") is { Kind: PackageCodeKind.Npn, Value: "80073569" } &&
            MedicationPackageCode.Parse("02212345")?.Kind == PackageCodeKind.CanadianNumber &&
            MedicationPackageCode.Parse("din 02212345")?.Kind == PackageCodeKind.Din,
            "Canadian searches retain leading zeros and explicit types.");
        Check(MedicationPackageCode.FromLabel("50 Billion\nNPN: 80073569\nLOT 12345678\nNPN 80073569\nNDC 12345 – 678 – 90")
            is [{ Kind: PackageCodeKind.Npn, Value: "80073569" }, { Kind: PackageCodeKind.Ndc, Value: "12345-678-90" }],
            "Only explicit printed, unique identifiers should be offered.");
        Check(MedicationPackageCode.FromLabel("Vitamins 50 000 000\nDIN 001234567\nNPN 8007356X\nLOT 625273031973").Length == 0 &&
            MedicationPackageCode.Parse("NDC 12345678") is null && MedicationPackageCode.Parse("DIN 625273031973") is null &&
            MedicationPackageCode.Parse("NPN 00000000") is null, "Reject partial numbers and ambiguous OCR.");
        using var client = new HttpClient(new Labels());
        var matches = SupplementPackageLookup.FindAsync(client, "00033674139417", default).GetAwaiter().GetResult();
        Check(matches is [{ Name: "Demo Multivitamin", Identifier: "DSLD 123", Details: "60 Tablets · Archived label" }],
            "Verify the NIH label UPC, never a match from free text alone.");
        Console.WriteLine("Medication package checks passed for UPC, DIN, NPN, NDC, labelled OCR and exact NIH label validation.");
    }

    private sealed class Labels : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            var uri = request.RequestUri!;
            if (uri.Host != "api.ods.od.nih.gov") throw new InvalidOperationException("Unexpected supplement service.");
            var json = uri.AbsolutePath switch
            {
                "/dsld/v9/search-filter" when Uri.UnescapeDataString(uri.Query).Contains("\"033674139417\"") =>
                    """{"hits":[{"_id":"123"},{"_id":"124"}]}""",
                "/dsld/v9/label/123" =>
                    """{"id":123,"upcSku":"0 33674 13941 7","brandName":"Demo","fullName":"Multivitamin","offMarket":1,"netContents":[{"display":"60 Tablets"}]}""",
                "/dsld/v9/label/124" => """{"id":124,"upcSku":"625273031973","fullName":"Different label"}""",
                _ => throw new InvalidOperationException("Unexpected label query.")
            };
            return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent(json) });
        }
    }
}
