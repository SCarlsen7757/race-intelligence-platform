# How pages are built

Space, lines, fills, text and states, for every frontend: the dashboard, the admin portal and the landing page. Read the
part you are about to change. If you want to do it differently, change this page in the same pull request.

What the pages should be like, what the colours mean and how charts are drawn is in
[design.md](design.md). How the code is written is in [patterns.md](patterns.md#web). This page has the
building blocks, and says nothing about a single chart or widget.

The names are in [`tokens.css`](../web/packages/shared/src/ui/tokens.css). What every heading, table, field
and button looks like is in [`base.css`](../web/packages/shared/src/ui/base.css), and the frame of a page in
[`page.css`](../web/packages/shared/src/ui/page.css). A stylesheet beside a component only says how it differs.

**Checked by** says what finds a mistake. "Review" means that only a person does.

---

## Space

### Every space is a step on one scale
Before there was a scale, there were 20 different paddings, and things that belong together were never quite in
line. If no step seems right, take the nearest.

| Step | Goes |
|---|---|
| `--space-2` | Between a name and the value right below it |
| `--space-4` | Above and below the text in a button or field. Between a label and its field |
| `--space-6` | Left and right in the cells of a narrow table. Between two things on a line that are one thing |
| `--space-8` | Left and right in cells and fields. Between buttons and fields on a line. Around a chart, above and below |
| `--space-12` | Left and right in a button and a pane. Between groups on a line. The edge of a page on a phone |
| `--space-16` | The edge of a page, and inside a dialog. Between the parts of the page header |
| `--space-24` | Between sections, and between columns of text |
| `--space-48` | Between things that have nothing to do with each other |

- **Example:** `.page__header` in `web/packages/shared/src/ui/page.css`
- **Not for:** what is drawn on a canvas or placed over one, because charts below each other have to line up.
  `em` and `cqh` are right for text that follows its pane, such as on the pit board
- **Checked by:** `web/look.test.ts`

### The parent decides the distance
`gap` is between things in a row, column or grid. `padding` is between an edge and what is inside it. `margin` is
only between blocks of text, and to push something to the other end of a line (`margin-left: auto`). A component
has no margin around itself, or it only fits in the place it was made for.
- **Example:** `.parts :is(header, footer)` in `web/packages/shared/src/layout/layout.css`
- **Checked by:** Review

### Everything on a page starts at the same line
The header, the tabs and the content have the same distance to the edge of the window. Only panes go closer,
since they have padding of their own.
- **Example:** `.page__main` in `web/packages/shared/src/ui/page.css`
- **Checked by:** Review

## Lines

### A line has one of four jobs

| Line | Between or around |
|---|---|
| `1px solid var(--grid)` | Rows of a table or a list |
| `1px solid var(--rule)` | Areas: panes, the parts of a dialog, a plot and what is beside it |
| `1px solid var(--muted)` | What can be pressed or typed in |
| `2px solid var(--ink)` | What stands out: the focus, the chosen tab, the line below the page header, and what lies on top of the page |

Space separates things first, and a line only where space is not enough. A box around something that cannot be
pressed looks like a button, so there are none. Rows have a line above them and not below, so that a list does not
end with one.
- **Example:** `:where(tbody tr)` and `.button` in `web/packages/shared/src/ui/base.css`
- **Not for:** the marks and lines of a chart, such as the stop between two stints
- **Checked by:** `web/look.test.ts` for the width, and that no corner is round

### Edges that touch are one edge
Buttons that are one control share the line between them, with `margin-left: -1px`.
- **Example:** `.replay .button + .button` in `web/packages/shared/src/ui/page.css`
- **Checked by:** Review

## Fills

### Only three, and each means something

| Fill | Means |
|---|---|
| `--ground` | The page, and everything that lies on it. A dialog has it too, and a 2 px line around it |
| `--surface` | The mouse is here, or a bar that is only there in Edit |
| `--ink`, with `--ground` for the text | Chosen, or the one thing that has to be seen now |

What lies on a chart or on a fill already, such as the question mark and the bar in Edit, is inverted under the mouse.
Any other fill is data, and then [design.md](design.md#colour) says what it means. Behind a dialog, the page is covered
with 70 % of the ground, unless the dialog changes something that has to be seen meanwhile.
- **Example:** `tbody tr[data-selected='true']` and `.button:hover` in `web/packages/shared/src/ui/base.css`
- **Checked by:** `web/look.test.ts` for colours without a name, shadows and gradients. Review for the rest

## Text

### Seven sizes and three weights

| Size | For |
|---|---|
| `--small` | Units, details below a number, axes |
| `--normal` | Everything else |
| `--title` | The name of a chart or a section |
| `--section` | A part of a page, such as Stored in the list of sessions |
| `--page` | The heading of the page, and of an article in the guide |
| `--figure` | A number that is read at a glance |
| `--board-…` | The pit board, which is read from across the room |

`normal` is for text and numbers, `--strong` for names and headings and what is chosen, and `--heavy` for the one that
matters most among many. What matters less is `--muted` and not smaller. The height of a line is 1.2 for headings,
tables and numbers and 1.35 for the rest, but 1.5 in the forms of the portal. Sentences are at most 65 characters
wide. Tables use the narrow font.
- **Example:** `web/packages/shared/src/ui/base.css`
- **Checked by:** `web/look.test.ts` for sizes, weights and the font. Review for the rest

## States

### Every state looks the same everywhere

| State | Looks like |
|---|---|
| Under the mouse | `--surface` |
| Focus from the keyboard | A 2 px line 2 px away, or inside where there is no room around it. Only a place that the page itself moved the focus to has none, such as the heading, because it cannot be pressed |
| Chosen or pressed | Inverted. A tab has a 2 px line below it |
| Cannot be used now | 60 % |
| Old, because the connection was lost | 80 %, so that it can still be read |
| Went wrong | The words say what and what to do. In a form the border and the text are `--error` |
| Loading, empty or not there | Words in `--muted`, in the place where the thing would have been |

Chosen is also in the HTML, as `aria-pressed`, `aria-current` or `aria-selected`, and the style follows from that. There is
no class called `active`, so what is seen and what is read out cannot disagree. A row of a table has `data-selected`,
because the button in it is what is pressed.
- **Example:** `.button` in `web/packages/shared/src/ui/base.css`, and `.tabs a[aria-current]` in
  `web/packages/shared/src/layout/layout.css`
- **Checked by:** Review

## Pictures

### A picture never moves anything
It comes after the data, from the game's own site. So the stylesheet gives it a size before it is there, and it is as
high as what is beside it. `Picture` is for a page: it goes away when it cannot be loaded. `useLoaded` is for a chart, which
draws something else until the picture is there. In a list, the place for it stays when there is none, so that the
names are in line. The browser keeps the pictures for as long as the site allows.
- **Example:** `web/packages/shared/src/ui/Picture.tsx`, and `ClassSymbol` in
  `web/packages/shared/src/race/ClassMark.tsx`
- **Not for:** an address in shared code. The app gives it through `pictures` in `SimBase`, and allows the site in
  `headers.mjs`
- **Checked by:** `web/apps/raceroom/app/pictures.test.tsx`. Review for the size

## Size

### Rows and buttons have one height each
`--row` for a row that can be chosen, and `--control` for buttons and fields. The tabs and what is only there in Edit
have the lower `--low-control`, because the charts need the room. All three are larger on a phone and wherever there is
a finger and not a mouse, which `(pointer: coarse)` tells: a tablet is as wide as a small laptop. What is drawn smaller
than 24 px, such as a mark for lost time, gets an `::after` that is easier to hit than it is to see. A text in a button may take two lines, so it is `min-height` and never `height`.
- **Example:** `:where(th, td)` in `web/packages/shared/src/ui/base.css`
- **Not for:** the numbers in Corners, where the button fills the cell, and a table that must show the whole field at
  once (`.fits`). With a mouse its rows can be as low as 20 px, because the list of drivers at the top does the same
- **Checked by:** Review

### Everything follows the size of text that the reader has chosen
Outside the charts a size is one from `tokens.css` or in `rem`. Spaces and lines stay in px. A chart is one drawing, with
sizes that belong together, so in it everything is in px and `zoom` makes the whole of it larger. The Laps view
(`.compare`) is one drawing too. Corners and the other tables beside it are not. `--px` in `tokens.css`
is what makes a name such as `--normal` right in both. A media query is in `em`, and code asks with the same words
(`isPhone`), or with `textSize()` when it needs a number.
- **Why:** Somebody who cannot read small text sets it once in the browser, and not on each page. Chrome and Edge also follow
  the size of the phone or of Windows, because of `text-scale` in the head
- **Example:** `:root` in `web/packages/shared/src/ui/tokens.css`, and `web/packages/shared/src/ui/textSize.ts`
- **Not for:** what is drawn on a canvas. It is in px, and `useCanvas` draws it as sharp as it is shown
- **Checked by:** `web/look.test.ts` for media queries. For the rest look at it with the text of the browser at 200 %, on a
  phone too: nothing is cut off, and the page does not scroll sideways

### A thing fits the room it has, and not the window
A chart asks for the size of its pane with a container query. A media query is for the page itself: one column on a
phone, below 47.5em (760 px), and everything larger on a large screen.
- **Example:** `@container` in `web/packages/shared/src/compare/compare.css`
- **More:** [design.md](design.md#tabs-and-panes)
- **Checked by:** Review, on a phone and at 1366 and 1920 px

### A contrast theme keeps every meaning
Somebody can replace all colours with a few of their own, and Windows has such themes. Then the names in `tokens.css`
stand for the colours of the system, and the charts read them from there too. A part that is inverted sets
`forced-color-adjust: none`, because the browser would else paint the ground behind its text.
- **Example:** `@media (forced-colors: active)` in `web/packages/shared/src/ui/tokens.css` and `ui/base.css`
- **Checked by:** Review, in Edge or Chrome started with `--force-high-contrast`

## The web itself

### The guide comes before the code
Before building or changing something in a page, look up how it is done now, with the Modern Web Guidance
(`npx modern-web-guidance search "<what it does>"`). The browser can often do it already, and does it better for the
keyboard and for people who listen to the page.
- **Example:** `<dialog>` with `showModal()` in `web/packages/shared/src/layout/PartsDialog.tsx`
- **Checked by:** Review

### Only what works in every current browser
The newest Chrome, Edge, Firefox and Safari can all do it, or the page also works without it. Nothing is added to make
old browsers work.
- **Checked by:** Review

### CSS first, then the browser, then our own code
A hover, a size or a place is CSS. A number that is only known while running goes to CSS as a custom property in
`style`, and CSS decides what it does.
- **Example:** `--from` and `--to` in `web/packages/shared/src/compare/LapTable.tsx`
- **Checked by:** `web/look.test.ts` for sizes, spaces and fonts in the code

## For those who cannot see the page, or use no mouse

### Everything has a name
A page has a title of its own, which begins with what it is about. A table has a `<caption>`, a column has a heading even
when that is only read out, and a row has a `<th scope="row">`. A part of a chart that has a name is a
`role="group"`, because only a pane is a region of the page.
- **Why:** The tabs of a browser, its history and the list of tables in a screen reader show nothing but these names
- **Example:** `web/packages/shared/src/race/TimingTable.tsx`, and `tab` in `web/packages/shared/src/ui/Page.tsx`
- **Checked by:** `expectAccessible()` in `web/packages/shared/src/testing/accessible.ts`, which also runs `axe-core`. A
  new screen or tab calls it in one of its tests

### The place of a message is there before the message
A `role="status"` is always on the page, and only its words come and go. While it is empty it takes no room, but it is
never `display: none`. A list that grows is `aria-live="polite"` and stays a list, so that only the new line is read
out. A line with a number that changes is `aria-atomic`, or the number would be read out alone. "Loading…" is not a
message.
- **Why:** A screen reader only notices words that come into a place it knows
- **Example:** `web/packages/shared/src/ui/ErrorBanner.tsx`, and `[role='status']` in `web/packages/shared/src/ui/base.css`
- **Checked by:** Review

### A field says itself what is wrong with it
Below the box, when somebody leaves it or sends the form, and not while they are typing for the first time. The form then
goes to the first field that is wrong. What the field needs is above the box, so that it is read before typing. What
the server answers is an `ErrorText` at the end of the form. The browser's own bubbles are off, because they are gone after a
few seconds.
- **Why:** The words are beside what has to be changed, and a screen reader reads them with the field
- **Example:** `Field` and `Form` in `web/apps/admin/app/Form.tsx`
- **Checked by:** `web/apps/admin/app/app.test.tsx`

### What can be clicked is a button or a link
A whole row may be clickable for the mouse, but then there is a button in it that does the same.
- **Example:** `SectorTable` in `web/packages/shared/src/race/BestSectors.tsx`
- **Checked by:** Review

### The keyboard always has a place to go on from
On another page that is its heading, and the next Tab leads past the rest of the header and the tabs. A button that
cannot be used just now is a `MaybeButton` and never `disabled`, because that throws the focus away. When a button is
gone once it is pressed, the focus goes to what it was in (`passFocusOn`), or to the button that comes in its place. A
chart with a scroll bar and nothing to press in it can be reached with Tab, so that the arrow keys scroll it.
- **Example:** `useFocusOnArrival` in `web/packages/shared/src/ui/Page.tsx`, and `TabRow` in
  `web/packages/shared/src/layout/TabRow.tsx`
- **Not for:** a choice in a list or a box that this session never has. There `disabled` is right
- **Checked by:** `arrival.test.tsx` and `race/layout.test.tsx` in `web/apps/raceroom/app`, and `StoredSessions.test.tsx`.
  What scrolls is only known in a browser, so look there

### What is dragged can also be pressed, and moved with the keyboard
Dragging is made of pointer events, which are the same for a mouse, a finger and a pen. Whoever cannot drag presses the
thing and then its place. The arrow keys do it too, and what happened is read out with `useSaid`. A key together with
Alt, Ctrl or Meta belongs to the browser (`isShortcut`), but for Ctrl where a longer step is needed.
- **Example:** `Bar` in `web/packages/shared/src/layout/Panes.tsx`
- **Checked by:** `web/apps/raceroom/app/race/layout.test.tsx`

### A drawing also says it in words
A canvas is `aria-hidden`. Beside it is a hidden sentence with what somebody would read from it at a glance: where each
line begins and ends, or where most time was lost. It is not read out by itself when it changes. When the numbers are
also in a table or beside the drawing, that is enough.
- **Example:** `lapLinesInWords` in `web/packages/shared/src/race/lapLinesInWords.ts`
- **Checked by:** Review
