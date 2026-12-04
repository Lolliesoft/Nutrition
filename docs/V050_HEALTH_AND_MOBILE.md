# v0.5.0 Health Advisor foundation

Build CalorieContext.sln as usual. Health Advisor on the ribbon opens a local opt-in profile and daily summary. Food guidance is visible via the selected-food review button and on the add confirmation (drag/drop or Add button). No food is automatically blocked. Configured targets are optional and are not prescribed by the app. The 20% portion-budget flag is a UI heuristic, not a medical cutoff. Unknown nutrient values are never assumed zero. The diary and catalog databases are unchanged. Profile JSON is saved beside diary.sqlite; local file is not encrypted, so protect Windows account access and backups.

Evidence: https://www.niddk.nih.gov/health-information/liver-disease/nafld-nash/eating-diet-nutrition and https://www.niddk.nih.gov/health-information/urologic-diseases/kidney-stones/eating-diet-nutrition. Reviewed 2026-11-28. This is educational guidance only, not clinically validated. Do not treat active obstruction with diet, or use automatic fluid targets. Added sugar, oxalate and purines are not in this catalog. No per-food definitive safe/unsafe classification. Additional conditions, nutrient sources, meal plans, symptoms and laboratory tracking remain planned.

## Mobile architecture
CalorieContext.Core targets net10.0 with no WPF dependency. It contains health models, health guidance and rules. WPF integration maps the existing Nutrients model into this library. Next extract common food models, SQLite repositories (inject platform-specific paths), diary services and catalog import services. Add a separate CalorieContext.Mobile .NET MAUI project targeting Android and iOS. Keep the Windows WPF application intact. Mobile UI should use touch-friendly diary/search/health pages rather than desktop drag/drop. Build Android on Windows with MAUI tooling, iOS with a Mac/Xcode build host. https://learn.microsoft.com/en-us/dotnet/maui/get-started/installation?view=net-maui-10.0

Start offline; implement explicit encrypted transfer/sync only after consent, conflict handling, and security review. Mobile catalog can use a compact subset or user-selected downloads, not mandatory multi-GB archives. No mobile app or sync has been implemented in this release.

## Tests
Run `dotnet run --project tests/HealthAdvisor.Tests` on your machine. In WPF: check disabled profile, enable each condition, blank targets, invalid targets, change serving quantity in drop dialog, cancel vs save profile, restart, unknown nutrients, and check existing entries and catalog updater. No .NET SDK or Windows runtime was available to execute tests here.
