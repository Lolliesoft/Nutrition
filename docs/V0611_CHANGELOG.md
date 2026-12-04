# CalorieContext v0.6.11 — Compact daily targets and accessibility

## Daily targets

- Carbs, fat, protein, fibre, exercise, and fluid sit in one row below the **Food Calories** bar, including at the minimum window width. The percentage appears inside each ring, with the recorded amount and units underneath. Use **Set targets** to adjust your budgets and minimums.
- A budget can show a percentage above 100% and a red amount over. A minimum uses green at or above its goal. The labels carry the same meaning in Windows contrast themes.
- Unknown amounts show a dash. Partial fibre totals show the recorded percentage as a lower bound and include the number of foods that contributed.
- The **− / +** buttons beside **Fluid** remove or add one cup for the selected diary date.

## Keyboard and assistive technology

- Press **Ctrl+F** to focus library search, **Enter** to search, and **Down Arrow** to enter the results. **Shift+F10** opens the selected food’s action menu. **F1** includes these shortcuts.
- Keyboard focus has a two-tone outline on the updated controls. Windows contrast themes also use a thinner background ring so the recorded portion stays distinguishable.
- Screen readers can read each target’s name, recorded amount, target, percentage, and status through Windows UI Automation. Form labels identify serving, quantity, daily targets, and check-in inputs. Search results, water and diary updates, and invalid portion messages use polite announcements.

This release addresses selected requirements for keyboard access, visible focus, use of colour, control labels, and status messages in CAN/ASC-EN 301 549, section 11. [Accessibility Standards Canada](https://accessible.canada.ca/standards-and-technical-guides/standards-and-technical-guides-database/can-asc-en-301-5492024-accessibility-requirements-ict-products-and-services-en-301-5492021-idt/11-software) · [Microsoft WPF accessibility guidance](https://learn.microsoft.com/en-us/accessibility-tools-docs/items/wpf/text_livesetting)
