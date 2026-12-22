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

## Finding a label in Android v0.7.139

**Foods → All → All sources** routes a normalized UPC, EAN, GTIN or branded FDC ID directly to the saved and packaged labels. It skips ordinary text catalogs for these lookups. A saved USDA edition suppresses that same FDC ID in the packaged group. Other editions, including older labels, remain available. The dedicated Branded filter still searches the complete package.

The scanner checks the local diary and the packaged catalog concurrently. Each open catalog can reuse the last eight successful barcode lookups with up to 32 editions each. Larger sets still return every edition and bypass this cache. The cache contains only packaged data. Saved labels and previous portions are refreshed on every lookup. The five recent name searches and last source choice use app preferences, separate from diary backups.

The opt-in food benchmark reports the first barcode lookup separately from repeated lookups of that code. It measures the catalog reader on the development machine. Camera detection, saved portions and screen rendering require a device test.

## Rebuild and verify

Use Python 3 and the .NET 10 SDK or newer. From the repository root, place the full USDA archive under `publish/usda-data`. Use a dedicated scratch directory with several GB of free space. The staging script recreates the scratch product table.

```powershell
python tools/build_android_branded.py publish/usda-data/FoodData_Central_csv_2026-10-29.zip publish/branded-work
dotnet run -c Release --project tools/PackBranded -- publish/branded-work/branded.tsv publish/branded-work/usda-branded.ccb 11
dotnet run -c Release --project tools/PackBranded -- --verify publish/branded-work/branded.tsv publish/branded-work/usda-branded.ccb
Get-FileHash -Algorithm SHA256 publish/branded-work/usda-branded.ccb
```

Before replacing the shipped resource, verify row counts, units, record dates and the decoded values. Update `BrandedCatalog.Digest`, release labels, counts and test fixtures with the new edition. Rebuild the signed APK, check its byte size and confirm the ZIP entry `assets/usda-branded.ccb` is stored uncompressed. The file already uses Brotli. The normal release build seeks directly into the APK, without copying the catalog to the diary. A compressed or split deployment can use an on-demand, checksum-verified copy in the disposable app cache.

## Packaging Android test APKs

Starting with v0.7.138 the test distribution includes three standalone APKs built from a single unsigned Release output. The 100 MB size goal is approximate. Keep the catalog, supported features and notices intact as the app grows.

From the repository root with 7-Zip and Android Build Tools on PATH, use a fresh output folder. The clean step ensures the dependency notices are packaged.

```powershell
$project = "src/CalorieContext.Mobile/CalorieContext.Mobile.csproj"
dotnet clean $project -c Release
dotnet publish $project -c Release -p:AndroidPackageFormats=apk
New-Item -ItemType Directory -Path publish/android-test
python tools/compact_android_apk.py src/CalorieContext.Mobile/bin/Release/net10.0-android/com.lolliesoft.caloriecontext.apk publish/android-test/unsigned.apk --native --split-abis
```

| Unsigned output | Install target after signing |
| --- | --- |
| `unsigned-arm64-v8a.apk` | 64-bit ARM phone or tablet |
| `unsigned-x86_64.apk` | x86_64 Android emulator |
| `unsigned.apk` | Either of those two architectures |

The two smaller packages omit only the other architecture's native library directory. The tool verifies all retained entries byte for byte with the same ZIP storage method, including the uncompressed CCB2 file. Omitting `--split-abis` produces only the dual-architecture APK. All three packages have the same application ID and version code. Sign **each** aligned APK with the same test key as the preceding build. Check `apksigner verify --print-certs`, `zipalign -c -P 16 4` and `aapt dump badging` on each signed output. Compare the signing certificate with the preceding signed APK before testing an upgrade. Install just one matching APK per device.

For a local performance comparison, run `dotnet run -c Release --project tests/DiaryReports.Tests -- --benchmark-food-search`. Compare runs on the same machine under similar load. The benchmark uses the packaged catalogs and prints a checksum of ranked food IDs, timings and managed memory allocations in the .NET test process. Run the same command without the benchmark argument for the regression suite.

## Packaging the v0.7.127 test APK

The standard dual-architecture Release build can exceed 100,000,000 bytes by a small amount. The distributed v0.7.127 test APK uses an additional compression step before signing. With 7-Zip and Android SDK Build Tools on the path, run the following from the repository root after publishing. Choose a fresh output path.

```powershell
python tools/compact_android_apk.py src/CalorieContext.Mobile/bin/Release/net10.0-android/com.lolliesoft.caloriecontext.apk publish/compact-unsigned.apk --native
```

Use the unsigned APK as input. The script recompresses the existing compressed DEX files using Deflate, runs `zipalign -P 16 4`, and checks every entry's name, storage method and uncompressed bytes. Use `--seven-zip` and `--zipalign` for explicit executable paths. Sign the aligned output with the existing Android test key using `apksigner`. Verify the signature and certificate against the previous test release, run `zipalign -c -P 16 4`, and check the signed file size and catalog checksum before distribution. The test APK includes both arm64-v8a and x86_64.

The optional `--native` flag also recompresses already-deflated native libraries of at least 512 KiB compressed size. It leaves stored files, including the offline catalog, untouched.

Check for `META-INF/NOTICE.txt` and `assets/third-party-notices.txt` before packaging. Incremental builds during v0.7.120 and v0.7.122 omitted Java library metadata, including the first notice. Use a clean build if these files are missing.

For v0.7.336, the same incremental packaging problem dropped 379 entries. Setting aside the generated intermediate `src/CalorieContext.Mobile/obj/Release/net10.0-android/android/bin/com.lolliesoft.caloriecontext.apk` and repeating the Release publish regenerated all 1,607 entries, including both notices, directly from the build inputs. Check that the new unsigned APK has the expected entries before compression. If the package is still incomplete, rebuild from clean Release outputs.

The final v0.7.122 publish produced all 1,601 unsigned entries directly, including both notices. All three DEX files matched v0.7.121 byte for byte.

The v0.7.127 incremental output had 1,222 unsigned entries. For this test package the three DEX files matched v0.7.122 byte for byte. The 379 missing dependency files were identical in v0.7.121 and v0.7.122. Restoring those verified files to a separate unsigned copy preserved all the current build's original entries. The copy went through the same compression, alignment and signing process. Use a clean publish to reproduce from source without previous APKs.

## CCB2 layout

Each block of up to 16,384 rows contains a count, first and last numeric GTIN, and three independently compressed chunks. The last block is followed by a zero count. Each chunk has the uncompressed and compressed byte lengths before its Brotli bytes. The three chunks hold name and brand lines, numeric label fields and ingredient strings in identical order. A name search reads just the first chunk of each block. A barcode search reads only blocks whose GTIN range can contain the requested value. An FDC ID lookup scans the numeric chunks until a match. Ingredients are decoded on selection.

The packer uses delta-coded GTIN and FDC IDs. Numbers are tagged as missing, an exact hundredth or an unrounded binary double. The verifier checks all three decoded chunks against the staged rows, including missing values. Keep the binary resource, tools, tests and documentation in source control. The staging files and USDA archive are local build inputs.
