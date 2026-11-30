# v0.3.1 — Ribbon refinement

User feedback: the previous toolbar looked like ordinary text buttons; the four right-hand library tabs should move into the ribbon.

## Changes
- Native WPF radio buttons with custom templates provide mutually exclusive library navigation.
- Original vector icons, labels below icons, explicit hover/pressed/focus/selected states, grouped ribbon and horizontal scrolling at narrow widths.
- Right-hand panel heading updates with the selected library. Right-hand TabControl removed; left diary tabs intentionally retained.
- Custom creation and Exercise Log use the same centralized library selector. Existing storage and catalog are unchanged.

## Windows smoke test
1. Build and launch; Foods should be highlighted and the right side should show the original food tree without tabs.
2. Click each of the four library buttons. Check matching heading, contents, filters, and details panel; only one button should remain highlighted.
3. Search a food, then click Foods again: the search should remain. Switch to Exercise: search should clear. Drag an exercise to Exercises in the left diary, enter minutes/calories, save.
4. Drag a food to any meal and confirm serving/quantity. Check previously saved diary entries are still present on their dates.
5. Create a custom food and a custom exercise using ribbon actions; verify the appropriate library becomes highlighted and the new record appears in search results.
6. Check keyboard Tab/Space and arrow navigation, hover/focus states, and horizontal scrolling at narrow window widths.
7. Click Check-in, Exercise log, Targets, Copy day, Edit, Delete, Export and Help to verify old actions still work.

Static verification only: no Windows WPF runtime or .NET SDK available in the preparation environment.
