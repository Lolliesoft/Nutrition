# v0.5.3.2 — Canadian release discovery

- Broaden the official CKAN search and accept additional title formats, relative resource URLs and direct dataset metadata responses, while validating the official complete archive path.
- Fall back to the official known CNF dataset by ID (package_show, then its Open Government listing), rather than the slow Canada.ca landing page. No archive downloads during checks. Per-request budgets 20/15/15 seconds; cancellation is respected.
- A known published edition is not proof that it is the latest: display `Published edition verified` in amber, retain the installed lock and retry after one day. A complete search can mark an edition up to date or detect a newer one. No same-filename revision detection.
- Explicit manual repair may use the verified known archive if its filename matches the installed release. Refuse a downgrade; do not install an unverified latest release otherwise. No change to nutritional imports, diary or OFF policy.
- Offline C# test fixtures added/updated; not executed here (no .NET SDK). Live API not accessible in packaging environment; user runtime testing required.
