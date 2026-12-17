# Offline USDA Branded foods

The Android resource `Resources/Raw/usda-branded.ccb` contains 2,010,212 records from the branded tables in the October 2026 [USDA FoodData Central full CSV release](https://fdc.nal.usda.gov/download-datasets/). This is a snapshot of the fields used by CalorieContext. It includes historical records and discontinued products. The [USDA documentation](https://fdc.nal.usda.gov/GBFPD_Documentation/) describes the differences between bulk releases and the more frequent online updates.

| October 2026 snapshot | Count |
| --- | ---: |
| Label records | 2,010,212 |
| With one or more supported nutrient values | 1,906,510 |
| With a valid barcode | 1,958,037 |
| Distinct valid barcodes | 431,464 |
| With source ingredient text | 2,004,844 |
| Total compressed bytes | 42,535,862 |

## What travels with the APK

The pack keeps the FDC ID, normalized barcode digits for supported lengths, product name, brand or fallback owner, publication date, discontinued flag, household serving, mass or volume, available ingredient text and 24 supported energy and nutrient fields plus a kJ fallback. Text whitespace is normalized. A record can have no usable GTIN or no nutrient amounts. Photos, unrelated USDA metadata, additional nutrients, search infrastructure and the original CSV tables are omitted.

The numeric barcode index covers GTIN-8, UPC-A, EAN-13 and GTIN-14 with leading zeros restored at lookup. Both sides must pass the check digit test. Each result retains its FDC ID. A grouped name and brand is a way to browse, and can include different barcodes or formulations. Only the selected version supplies ingredients and nutrition. Match the product to the physical package. An ingredient list that is missing, a placeholder or longer than the app's existing 4,000-character limit stays unavailable for ingredient checks.

Reported amounts per 100 g or 100 mL are multiplied by the declared serving in that unit divided by 100. If the serving cannot be scaled, the app shows the reference amount. Blank values stay blank. No mass to volume conversion is assumed. Saved labels and food logs keep their own nutrition snapshot. Newer app catalog versions cannot silently rewrite a past log.

## Rebuild and verify

Use Python 3 and the .NET 10 SDK or newer. From the repository root, place the full USDA archive under `publish/usda-data`. Use a dedicated scratch directory with several GB of free space. The staging script recreates the scratch product table.

```powershell
python tools/build_android_branded.py publish/usda-data/FoodData_Central_csv_2026-10-29.zip publish/branded-work
dotnet run -c Release --project tools/PackBranded -- publish/branded-work/branded.tsv publish/branded-work/usda-branded.ccb 11
dotnet run -c Release --project tools/PackBranded -- --verify publish/branded-work/branded.tsv publish/branded-work/usda-branded.ccb
Get-FileHash -Algorithm SHA256 publish/branded-work/usda-branded.ccb
```

Before replacing the shipped resource, verify row counts, units, record dates and the decoded values. Update `BrandedCatalog.Digest`, release labels, counts and test fixtures with the new edition. Rebuild the signed APK, check its byte size and confirm the ZIP entry `assets/usda-branded.ccb` is stored uncompressed. The file already uses Brotli. The normal release build seeks directly into the APK, without copying the catalog to the diary. A compressed or split deployment can use an on-demand, checksum-verified copy in the disposable app cache.

## Packaging the v0.7.120 test APK

The standard dual-architecture Release build can exceed 100,000,000 bytes by a small amount. The distributed v0.7.120 test APK uses an additional compression step before signing. With 7-Zip and Android SDK Build Tools on the path, run the following from the repository root after publishing. Choose a fresh output path.

```powershell
python tools/compact_android_apk.py src/CalorieContext.Mobile/bin/Release/net10.0-android/com.lolliesoft.caloriecontext.apk publish/compact-unsigned.apk
```

Use the unsigned APK as input. The script recompresses the existing compressed DEX files using Deflate, runs `zipalign -P 16 4`, and checks every entry's name, storage method and uncompressed bytes. Use `--seven-zip` and `--zipalign` for explicit executable paths. Sign the aligned output with the existing Android test key using `apksigner`. Verify the signature and certificate against the previous test release, run `zipalign -c -P 16 4`, and check the signed file size and catalog checksum before distribution. The test APK includes both arm64-v8a and x86_64.

Check for `META-INF/NOTICE.txt` and `assets/third-party-notices.txt` before packaging. An incremental Android publish during this iteration omitted Java library metadata, including the first notice. The delivered APK restores those entries from the complete v0.7.120 build with byte-identical DEX files. All restored entries also matched v0.7.114. For new releases, use a clean build if these files are missing.

## CCB2 layout

Each block of up to 16,384 rows contains a count, first and last numeric GTIN, and three independently compressed chunks. The last block is followed by a zero count. Each chunk has the uncompressed and compressed byte lengths before its Brotli bytes. The three chunks hold name and brand lines, numeric label fields and ingredient strings in identical order. A name search reads just the first chunk of each block. A barcode search reads only blocks whose GTIN range can contain the requested value. An FDC ID lookup scans the numeric chunks until a match. Ingredients are decoded on selection.

The packer uses delta-coded GTIN and FDC IDs. Numbers are tagged as missing, an exact hundredth or an unrounded binary double. The verifier checks all three decoded chunks against the staged rows, including missing values. Keep the binary resource, tools, tests and documentation in source control. The staging files and USDA archive are local build inputs.
