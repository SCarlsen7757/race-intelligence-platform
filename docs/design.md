# Design

How the dashboards, the admin portal and the landing page look, and why. The palette is in
[`tokens.css`](../web/packages/shared/src/ui/tokens.css), and `tokens.test.ts` holds it to the rules
below.

The live view is for friends acting as race engineers. After the session it is for finding where the
time went. Everything lines up along the lap, so the same place is in the same position on every
chart.

## The interface

- **No colour of its own.** Colour is for racing and for data. Selected means inverted.
- **No decoration.** No cards, shadows, gradients, pills, all-caps labels, carbon fibre,
  chequered flags, slanted fonts or fake gauges. A line separates things, and space groups them.
- **An icon or a picture is there when it makes the page quicker to read**, and never when somebody has to guess what
  it means. What it shows is also in words, beside it or when the mouse is on it, and always for a screen reader. It never
  takes the place of a number, and is never the only sign of a warning. One that only repeats the word beside it is
  decoration.
- **The game's own pictures are small.** The logo of a class, the maker of a car, the car as it is painted and the shape of
  the track are what a driver knows by sight. They use space that was there already. When one is missing, the page is
  as it would have been without it.
- **Raw, with sharp edges.** No rounded corners. The space goes to the charts.
- **Every page looks the same.** Which space, line, fill and size goes where is in [frontend.md](frontend.md).
  `web/look.test.ts` holds every page to it and to the rules here.
- **One font, Archivo**, narrower in tables. Its digits are equally wide, so numbers that change do
  not move. It is served by the app itself.
- **Dark only.** One set of colours to keep right, and one to extend.
- **No helper text.** The screens are for a trained race engineer, so they show data and nothing else.
  What needs explaining is explained in the guide, which has a page for every chart and every screen. The
  question mark in the corner of a chart opens it beside the chart, and what is behind goes on. It is only
  there when the mouse or the keyboard is on the chart, and always on a phone. A game's own rows,
  measurements and panels bring their explanation with them as `about`. What went wrong and what is
  missing still belong on the screen, in as few words as possible.
- **It says what is wrong, not that all is well.** A lost connection is written on the page. A working
  one has no mark.

## Colour

- **One colour, one meaning.** Time lost and time won have their own colours, which no channel may use,
  and always a plus or minus sign. Purple is the best lap, in heavier text and with a word for a screen reader.
- **Flag colours are for flags**, always with the word. A yellow flag is close to the colour of time lost,
  so neither may be used without its own sign.
- **A channel's colour appears only in its own labelled row.** Channels belong to one game, so their
  colours do too.
- **Never colour alone.** Every meaning also has a word, a sign, a shape or a place.
- Text has a contrast of at least 4.5. Old data is dimmed, but never so far that it cannot be read.
- Colours that share a plot must stay apart for red-green colour-blind readers.

## Charts

- One channel per row, one scale per chart, real units. Never a hidden or a second axis.
- The selected lap is a solid line and the reference is dashed. Both are labelled with their lap.
- Missing data is a gap, never zero. Old data is marked as old.
- No generated advice. The screen shows measurements, and people decide why.

## Comparing laps

- Laps are compared at the same place on the track, never at the same time or sample.
- Distance goes across, from the start line to the finish, in every row and every strip. One cursor and one
  marked part go through all of them.
- At most three losses are marked, and only what is large enough to look into.
- The address says which laps and which part are shown, so a link shows the same to somebody else.
- Everything the mouse can do, the keyboard can do.

## A live race

- **Fixed places.** Every number is always in the same place, for whichever driver is chosen.
- **Any driver can be chosen.** What needs a collector keeps its place for the others, and says so in a few
  words.
- **Only what is out of the ordinary gets a warning.** When all is well there is none.
- **An estimate says so.** Laps left in a race on the clock is marked, and the place after a stop is a
  range and not a point. Without a stop to go by there is no place after it, never a guess.
- **The circle is by time**, because a gap in metres looks smaller in a slow corner. Labels never
  overlap and never change order.
- **A class has a shape and a colour, and in the timing its logo in a ring of that colour.** On the circle the cars are too
  small for logos. The line with the tabs has the shape, the logo and the name of every class together, so both can be
  read from there. Four classes have a colour. More than that share a grey shape.
- **Classes that count as one look like one.** The one who runs the server chooses which, in a file and never in the code.
  They share the colour, the shape and the places. The logo still tells which class of the game a car is in.
- A filled label on the circle is a driver who sends telemetry, and the others only have a border. The chosen
  one is always white, as in the list. What flashes is the part of the track, and never the words.
- **A car can be chosen wherever it is drawn**, and not only in the list.

## The car

- The four wheels are where they are on the car, all to the same scale, so that one that is different stands out.
- Where a value should be is a band a little lighter than the ground. Outside it is a word, Hot or Cold, on an
  inverted field. No colour says it alone, so there is none.
- What is expected is dashed, and only drawn when there is enough to expect it from.
- What a car does not report is left out or said in words. It is never zero.

## Tabs and panes

- A screen is made of charts from a catalogue, and each race engineer decides where they go. Panes fill the
  window, with one thin line between them and no holes.
- **Nothing moves by accident.** Without Edit there are no handles, and no button on a chart but the question
  mark.
- **Every change is saved at once, and can be undone.** Cancel takes back everything since Edit was
  pressed, except in a tab that another window has changed since. What cannot be saved is said out loud and stays
  in the window.
- **Many lines are one line and a background.** Where every car has a line, only the chosen driver's is white.
  The others are told apart by the name at their end, not by thirty colours.
- **The pit board is read from across the room.** Its numbers grow with their pane, and a name and its number stay
  where they are whatever is below them.
- **A chart fits its pane and not the window.** It says the least size it can be read in, and a line cannot be
  moved past that. When the window is too small for all of them, the panes scroll.
- **Text gets smaller before anything scrolls.** With the class `fits`, a chart's text and rows follow its pane,
  down to 11 px for small text and 12 px for the rest. Below that, what matters least is left out, but never
  a word such as estimate or not valid. Only a list of cars, laps, events or very many warnings scrolls, and only
  down. On a phone the text keeps its size.
- **What is in a chart is the engineer's choice too.** In Edit, rows, columns and numbers can be shown, hidden and
  moved, for each pane by itself. What somebody chose is never left out because the pane is small. The pane gets
  the room it takes instead. Only the seconds on the Circle of Doom need labels large enough for them. What the car does not report is in the list, and says so.
- **A layout can come from an AI, a file or a friend.** The dashboard writes the text for the AI and reads its
  answer, and never talks to one itself. That text has nothing from the session or the server in it, only the charts and the name of the tab. What
  is wrong with an answer is said exactly, because it goes back to the AI, and what comes in is shown before it is
  used.
- **What is missing is said where it is missing.** A chart without data has the reason in its pane, and a way to try
  again when that can help. When a whole tab cannot be shown for one reason, it is said once. In Edit each pane says
  it, because the panes are what is worked on.
- Charts along the lap have the same margins, so they line up when one is below the other.
- Everything the mouse can do in Edit, the keyboard can do.
- What charts share, such as the chosen driver, belongs to the session and not to a chart, so nothing is lost
  when one leaves the screen.
