# Design

How the dashboards and the admin portal look, and why. The palette is in
[`tokens.css`](../web/packages/shared/src/ui/tokens.css), and `tokens.test.ts` holds it to the rules
below.

The live view is for friends acting as race engineers. After the session it is for finding where the
time went. Everything lines up along the lap, so the same place is in the same position on every
chart.

## The interface

- **No colour of its own.** Colour is for racing and for data. Selected means inverted.
- **No decoration.** No cards, shadows, gradients, pills, icons, all-caps labels, carbon fibre,
  chequered flags, slanted fonts or fake gauges. A line separates things, and space groups them.
- **One font, Archivo**, narrower in tables. Its digits are equally wide, so numbers that change do
  not move. It is served by the app itself.
- **Dark and light are both designed.** The page follows the system until someone chooses.
- **It says what is wrong, not that all is well.** A lost connection is written on the page. A working
  one has no mark.

## Colour

- **One colour, one meaning.** Time lost and time won have their own colours, which no channel may use,
  and always a plus or minus sign. Purple is the best lap.
- **A channel's colour appears only in its own labelled row.** Channels belong to one game, so their
  colours do too.
- **Never colour alone.** Every meaning also has a word, a sign, a shape or a place.
- Text has a contrast of at least 4.5 in both themes. Colours that share a plot must stay apart for
  red-green colour-blind readers.

## Charts

- One channel per row, one scale per chart, real units. Never a hidden or a second axis.
- The selected lap is a solid line and the reference is dashed. Both are labelled with their lap.
- Missing data is a gap, never zero. Old data is marked as old.
- No generated advice. The screen shows measurements, and people decide why.

## Until the pit wall is gone

`legacy.css` holds the pit wall and its panels as they were. A page that shows them passes `legacy` to
`Page`, which keeps it dark. Nothing new belongs in there.
