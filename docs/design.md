# Design

How the pages should look. See [Frontend](frontend.md) for implementation and
[`tokens.css`](../web/packages/shared/src/ui/tokens.css) for colours.

Friends use the live view as race engineers. After the session, they look for lost time.

## The interface

- **Reserve colour for racing and data.** Invert selected items.
- **No decoration.** No cards, shadows, gradients, rounded corners, all-caps labels, chequered flags or fake gauges. Use
  space to group items and lines to separate them.
- **Use icons and pictures only to speed up reading.** Include text. Never use an image in place of a number or as the
  sole warning.
- **Keep the game's images small.** The page must work equally well without them.
- **One font, Archivo**, with fixed-width digits so numbers stay in place as they change.
- **Dark only.**
- **No helper text.** The screens are for a trained race engineer. Each chart's question mark opens its guide page. It
  appears on hover or keyboard focus and stays visible on phones.
- **Report problems only.** Show when the connection is lost.

## Colour

- **One colour, one meaning.** Reserve separate colours for time lost and gained. Always show a plus or a minus. Purple
  marks the best lap.
- **Reserve flag colours for flags.** Name each flag.
- **A channel's colour appears only in its own row.**
- **Never rely on colour alone.** Use text, a sign, shape or position too.
- **Text contrast is at least 4.5:1**, even for dimmed, stale data.
- **Plot colours** must be distinct to readers with red–green colour blindness.

`tokens.test.ts` checks the contrast and the difference between colours. A review checks the rest.

## Charts

- One channel per row, one scale per chart, and real units. Never a hidden or second axis.
- Label both lines by lap number. Draw the chosen lap solid, the reference dashed.
- Missing data is a gap, never zero. Old data is marked as old.
- No generated advice. Show measurements and let people infer the causes.

## Comparing laps

- Compare laps at the same place on the track, never at the same time.
- Each row shows distance from start to finish on the horizontal axis. All rows share one cursor.
- Mark up to three significant time losses.
- Everything the mouse can do, the keyboard can do.

## A live race

- **Every number has a fixed place**, whichever driver is chosen.
- **Let users select drivers wherever their cars appear.** Keep charts in place and say when a collector is required.
- **Warn only of unusual conditions.**
- **Label estimates.** Predict the position after a stop only when a stop has been measured or the engineer has entered
  a time. Show the worst case too, if it differs.
- **The Circle of Doom uses time**, once a whole lap has been seen. Distance understates gaps in slow corners. Labels
  never overlap or change order.
- **Each class has a shape and a colour.** The timing table shows its logo in a matching ring. The tab bar shows all
  classes. The first four have distinct colours. The rest share a grey shape.
- **Grouped classes** share a colour, a shape and a ranking. The server administrator sets the groups.
- **Filled labels on the circle** mark drivers sending telemetry. The selected one is white.

## The car

- Match the car's wheel layout and use one scale for all four.
- Shade the normal range slightly lighter than the background. Invert Hot or Cold for values outside it.
- Draw predictions as dashed lines only when there is enough data.
- Omit missing readings or label them as unavailable.

## Tabs and panes

- **The race engineer decides which charts go where.** Panes fill the window, with one thin line between them.
- **Prevent accidental changes.** Show handles and buttons only in Edit.
- **Every change is saved at once and can be undone.** Cancel reverts all changes since entering Edit, except in tabs
  changed in another window.
- **Only the selected driver's line is white.** Label the others by name at the end instead of colour.
- **Make the pit board legible across the room.** Scale its numbers with the pane.
- **Size charts to their panes, not the window.** Let panes scroll if the charts won't fit at their minimum sizes.
- **Text gets smaller before anything scrolls**, down to 11 px for small text and 12 px for the rest. Then omit the
  least important details. Always keep qualifiers such as *estimate*. Only lists scroll, and only vertically.
- **Users choose what each chart shows.** Keep their choices visible even in small panes.
- **A layout can come from an AI, a file or a friend.** The dashboard generates a prompt without contacting the AI. It
  excludes session and server data. Preview imported layouts before applying them and list each error precisely.
- **Explain missing data where it belongs.** Offer a retry when it might help.
- **Charts along the lap have the same margins**, so that they line up.
