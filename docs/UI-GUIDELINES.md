# Ostra desktop UI checklist

Derived from the better-ui, better-colors, better-typography, better-layout and better-accessibility skills in https://github.com/jakubkrehel/skills (MIT), read 2026-11-28. Those skills target web CSS, so each rule is translated to Avalonia. Brand values (name, navy, Allo) are owned by the rebrand work and are not set here.

## Colour
- Components use semantic `Va*` tokens only. No hex literals in views or styles. (`Va*Warning*` tokens added for this.)
- One filled primary action per view; other buttons stay neutral.
- Measure every foreground/background pair on the surface it renders on. Text needs 4.5:1, UI boundaries 3:1 (WCAG 1.4.3, 1.4.11). Report failures; do not silently change colours.
- Status never relies on colour alone (WCAG 1.4.1): errors carry the word "Error:".

## Type
- 13px UI text, 12px captions and labels, 16px page title, 20px KPI. Nothing below 12px. Weight 400 or heavier.
- Tabular numerals (`+tnum`) on all numbers, including text boxes.

## Shape and icons
- Radii: 8 inputs, 10 cards and grids, 12 shell card, 14 buttons at 28px height (full pill). Nested surfaces with uneven padding keep their own radius.
- Hairline borders for structure and inputs; shadows only if elevation is needed later.
- Icons are one library, one 24-unit grid, drawn with the foreground colour so every state recolours one shape. Stroke stays thin by Zero's choice (about 1.1px rendered at 15px); the skill's 1.5px figure for regular text was not adopted.

## Layout
- Gap between groups at least twice the gap within a group.
- Minimum control height 28px, above the 24px WCAG 2.5.8 floor.
- Text containers use min sizes, never fixed heights.

## Keyboard
- Every flow completes without a mouse; focus must be visible on every control.
