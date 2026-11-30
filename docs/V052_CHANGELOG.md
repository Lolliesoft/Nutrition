# v0.5.2 — Installed database protection

Installed sources are detected using existing success markers, not downloaded archive presence. All installed public sources start unchecked and disabled; a session-only refresh override enables deliberate re-import. After success, partial success, cancellation or failure, the override resets and markers are reread. If metadata cannot be read, updates are disabled. The successful CNF energy validation message is now concise; no nutrition calculation changes.

Validation: XML parsed; bundled catalog SQLite integrity passed and catalog bytes, Store.cs, CatalogBrowser.cs and health engine are unchanged from v0.5.1. SQLite marker selection exercised with synthetic records. C# regression tests added but not executed; .NET SDK and Windows runtime unavailable. Actual UI behavior needs testing. Existing persistent catalog and diary paths are unchanged.
