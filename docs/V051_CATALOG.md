# v0.5.1 catalog fixes

## Health Canada
The screenshot reports successful USDA import of 1,885,939 rows and a CNF failure at energy unit validation. The previous code required nutrient 208 to have an exact normalized `kcal` unit. Revised importer recognizes explicit calorie/kilojoule units, accepts documented energy symbols/names for identification, prioritizes kcal and converts kJ if necessary. Unknown units are not assumed to be kcal. See official CNF metadata: https://open.canada.ca/data/en/dataset/1b6139bd-ed7e-4043-bc28-ff00e10f3109/resource/e0aca283-16b5-4eba-a54a-4994490a3262 and Health Canada CNF guide https://www.canada.ca/en/health-canada/services/food-nutrition/healthy-eating/nutrient-data/canadian-nutrient-file-compilation-canadian-food-composition-data-users-guide.html . Actual 2026 CSV contents could not be fetched (network access blocked). If the retry fails, copy the new error log and upload the downloaded CNF ZIP or nutrient_name.csv for exact diagnosis.

## Integrated browser
Virtual read-only grouping uses source category names to map into the original 18 roots. Original IDs, food nutrient values, source metadata and favorites remain unchanged. No catalog migration is needed. Ambiguous categories are not guessed and appear under Other & unclassified foods. Source category folders remain distinguishable inside the integrated roots. There is no deduplication of multiple versions of the same food. Existing and new imports use the same browser. Pagination is 200 children plus one look-ahead; query uses idx_tree_parent. WPF recycling virtualization is enabled. No guarantee of actual UI latency; search remains a substring scan.

## Verification
- XML parse of all XAML, csproj and publish profiles: passed.
- Seed database SHA256 unchanged from v0.5.0; 62,263 rows; SQLite integrity and FK checks passed.
- Python SQLite test of indexed query with 1,900,000 synthetic leaf rows: page returned 201 records; query plan uses idx_tree_parent; timing only for SQLite in memory, not Windows rendering.
- C# regression fixtures added for kcal/kJ preference and multi-page browse, not executed: .NET SDK/WPF unavailable.
- Full 2026 CNF import and Windows runtime untested.

## Smoke test
Close old app, back up local files, open solution, build. Existing USDA results should be searchable without a new download. In Foods / All expand original categories, then an imported subfolder, and the Show next items row. Drag an imported food into diary; verify source, serving, and nutrition. Select Health Canada only in Update Database; check log and count. If CNF fails, prior catalog is retained. Verify Health Advisor still opens. 
