# Frontend

How to build pages for the dashboard, admin portal and landing page. To do something differently, change this page in
the same pull request. See [Design](design.md) for appearance and [Patterns](patterns.md#web) for coding conventions.

[`tokens.css`](../web/packages/shared/src/ui/tokens.css) defines the tokens,
[`base.css`](../web/packages/shared/src/ui/base.css) styles headings, tables, fields and buttons, and
[`page.css`](../web/packages/shared/src/ui/page.css) defines the page layout. Component stylesheets contain only
exceptions.

`web/look.test.ts` checks sizes, spaces, line widths, corners, colours, fonts and media queries. A review checks the
rest.

---

## Space

Use one spacing scale. If no value fits exactly, use the nearest.

| Step | Use |
|---|---|
| `--space-2` | Between a name and the value below it |
| `--space-4` | Above and below the text in a button or field. Between a label and its field |
| `--space-6` | Horizontal padding in narrow tables. Between closely related items |
| `--space-8` | Horizontal cell and field padding. Between buttons. Around charts vertically |
| `--space-12` | Horizontal button and pane padding. Between groups in a row. Page margins on phones |
| `--space-16` | The edge of a page, and inside a dialog |
| `--space-24` | Between sections, and between columns of text |
| `--space-48` | Between unrelated elements |

- **The parent sets the spacing.** Use `gap` between children and `padding` inside the parent. Give components no outer
  margin.
- **The header, the tabs and the content** start at the same distance from the edge of the window.
- **Exceptions** include canvas and pane-relative text. Use `em` and `cqh` there.

## Lines

| Line | Use |
|---|---|
| `1px solid var(--grid)` | Rows of a table or list |
| `1px solid var(--rule)` | Areas: panes, the parts of a dialog, a plot |
| `1px solid var(--muted)` | Buttons and input fields |
| `2px solid var(--ink)` | Focus outlines, the active tab, the rule below the header and overlays |

Use spacing first. Avoid borders around non-interactive elements, which can look like buttons. Put borders above rows.
Grouped buttons share a border using `margin-left: -1px`.

## Fills

| Fill | Means |
|---|---|
| `--ground` | The page and its dialogs |
| `--surface` | Hovered elements and bars visible only in Edit |
| `--ink`, with text in `--ground` | Selection or the item needing attention now |

Any other fill is [data](design.md#colour). Invert controls over charts or fills on hover. Use a 70% opaque background
overlay behind dialogs unless the page must remain visible.

## Text

| Size | Use |
|---|---|
| `--small` | Units, details and axes |
| `--normal` | Everything else |
| `--title` | The name of a chart or section |
| `--section` | A part of a page |
| `--page` | The heading of a page |
| `--figure` | A number read at a glance |
| `--board-*` | The pit board |

- **Weights:** `normal`, `--strong` for headings and selections, and `--heavy` for the most important item.
- **Secondary text** uses `--muted` at full size.
- **Line height** is 1.2 for headings, tables and numbers, 1.35 for the rest, and 1.5 in the portal's forms.
- **Text lines** span at most 65 characters. Tables use the narrow font.

## States

| State | Looks like |
|---|---|
| Under the mouse | `--surface` |
| Keyboard focus | A 2 px outline, offset by 2 px or inset if space is tight |
| Chosen or pressed | Inverted. A tab has a 2 px line below it |
| Can't be used now | 60% opacity |
| Old, because the connection was lost | 80% opacity |
| Error | Explain the problem and how to fix it. Use `--error` in forms |
| Loading, empty or missing | A message in `--muted` in place of the content |

Style by `aria-pressed`, `aria-current` or `aria-selected` to match what screen readers announce. Don't add a class such
as `active`. A table row has `data-selected`.

## Pictures

Images load later from the game's site. Set their dimensions in CSS. `Picture` disappears if loading fails. Charts use
`useLoaded` to draw a fallback while images load. Reserve space in lists to keep names aligned.

The app supplies image URLs via `pictures` in `SimBase` and allows the site in `headers.mjs`.

## Size

- **Heights:** `--row` for selectable rows, `--control` for buttons and fields, and `--low-control` for tabs and Edit
  controls. Increase these heights for `(pointer: coarse)`, including on wide tablets. Use `min-height`, as the text may
  take two lines.
- **Small targets** below 24 px use `::after` to enlarge the hit area.
- **Follow the reader's text size.** Outside charts, sizes are from `tokens.css` or in `rem`, and media queries in `em`.
  Spaces and lines are in px. Size charts and `.compare` in px. Use `zoom` to scale each as a unit. Code uses `isPhone`
  and `textSize()`.
- **Size charts to their panes.** Use container queries for charts and media queries for pages. The class `fits` shrinks
  the text and rows of a chart below the width in `--wide`, a number of pixels without a unit. It does nothing when the
  panes are stacked, as on a phone. Use one column below 47.5em.
- **Contrast themes** map tokens in `tokens.css` to system colours. Set `forced-color-adjust: none` on inverted
  elements.

**Test** with browser text at 200%, on a phone, at widths of 1366 and 1920 px, and with `--force-high-contrast`. Nothing
may be cut off, and the page must not scroll sideways.

## The web platform

- **Check current guidance first** with `npx modern-web-guidance search "<what it does>"`.
- **Support current Chrome, Edge, Firefox and Safari.** The page must work without unsupported features.
- **CSS first, then the browser, then our own code.** Pass runtime values to CSS as custom properties.

## Accessibility

`expectAccessible()` in `web/packages/shared/src/testing/accessible.ts` also runs `axe-core`. Call it in a test of every
new screen or tab.

### Everything has a name
Give each page a title. Tables need a `<caption>`, column headings and a `<th scope="row">` for each row. Use
`role="group"` for named chart parts. Only panes are regions.

### Create message regions in advance
Keep `role="status"` on the page. Change only its text. With `display: none`, screen readers miss updates. A growing
list is `aria-live="polite"`. Use `aria-atomic` on lines with live numbers. "Loading…" is not a message.
- **Example:** `web/packages/shared/src/ui/ErrorBanner.tsx`

### Show errors beside the field
Show errors below the field on blur or submission. Focus the first invalid field. Put requirements above the field. Show
server errors in `ErrorText` at the end of the form.
- **Example:** `web/apps/admin/app/Form.tsx`

### Use buttons or links for clicks
A clickable row must contain a button that performs the same action.

### Preserve keyboard focus
- Focus the heading on navigation (`useFocusOnArrival`).
- Use `MaybeButton` for temporary unavailability. `disabled` removes focus. Reserve it for actions unavailable all
  session.
- When a button disappears, move the focus with `passFocusOn`.
- A chart that scrolls must be reachable with Tab. Check this in a browser.

### Support clicks and keyboard controls for dragging
Use pointer events. Let users select an item and its destination or use the arrow keys. Announce moves with `useSaid`.
Leave Alt, Ctrl and Meta shortcuts to the browser (`isShortcut`), except Ctrl for larger steps.
- **Example:** `Bar` in `web/packages/shared/src/layout/Panes.tsx`

### Describe charts in words
Mark the canvas `aria-hidden`. Add a hidden summary unless a table gives the figures.
- **Example:** `web/packages/shared/src/race/lapLinesInWords.ts`
