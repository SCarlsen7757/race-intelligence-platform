import { TIME } from '../compare/Measures';
import type { SimLaps, TraceRow } from '../compare/simLaps';
import { chartsOf } from '../layout/pane';
import { BEST, dashed, LOST, solid, Strip, WHEELS, WON } from './marks';
import type { GuidePage } from './page';

const group = 'Comparing laps';

/** What the rows look like on the track map. */
function explain(rows: readonly TraceRow[]): string {
  const [first, second] = rows;
  if (first?.fill !== true) {
    return 'The brighter, the higher.';
  }

  return `The harder it is pressed, the stronger the colour.${second === undefined ? '' : ` ${first.name} is wide and ${second.name.toLowerCase()} is thin.`}`;
}

/** The pages about laps against each other, with what the simulator records in them. */
export function lapPages({
  singles,
  sets,
  rows,
  map,
  measures,
  distributions,
  relations,
  conditions,
}: SimLaps): readonly GuidePage[] {
  const hasHistograms = distributions.charts.length > 0;
  const hasScatter = relations.charts.length > 0;
  const hasMoments = hasHistograms || hasScatter;
  /** A simulator can have more than its screen shows. */
  const shown = [distributions, relations].flatMap(({ pane }) =>
    chartsOf(pane).map(({ chart }) => chart),
  );
  const histograms = distributions.charts.filter(({ id }) => shown.includes(id));
  const scatters = relations.charts.filter(({ id }) => shown.includes(id));

  return [
    {
      id: 'compare',
      title: 'Comparing two laps',
      group,
      about: 'Find out where a lap lost time to another one, and why.',
      sections: [
        {
          heading: 'Step by step',
          terms: [
            {
              name: 'Choose the lap',
              about:
                'From the list of laps. It opens with the last valid one, or the last one when none is valid.',
            },
            {
              name: 'Choose the reference',
              about:
                'What it is compared with. It begins with the fastest other valid lap. It can also be a lap of another driver who sent data, or from another session on the same layout.',
            },
            {
              name: 'Click on a loss',
              about: 'The yellow bars above the traces are the places to look at first.',
            },
            {
              name: 'Read the traces',
              page: 'traces',
              about: 'What the driver did differently there.',
            },
          ],
        },
        {
          heading: 'Colours and lines',
          terms: [
            solid('The lap.'),
            dashed('The reference.'),
            LOST,
            WON,
            { ...BEST, about: 'The fastest valid lap of the session.' },
            {
              name: 'Coloured strip',
              mark: <Strip />,
              about:
                'A lap from start to finish against the reference. Yellow is where it lost time, and blue, at half the height, where it won. The stronger the colour, the more.',
            },
            {
              name: 'Yellow bar',
              mark: <span className="guide__loss" />,
              about:
                'One of the largest losses: up to three, of 0.05 s or more. None goes on into the braking for the next corner.',
            },
          ],
        },
        {
          heading: 'Mark a part of the lap',
          text: 'Then all numbers are about that part.',
          terms: [
            {
              name: 'Drag',
              about: 'On the traces or the track map. On the traces the edges can be dragged too.',
            },
            { name: 'Double-click, or Enter', about: 'Zooms in on the part, and out again.' },
            { name: 'Escape', about: 'Zooms out.' },
            { name: 'Left and right', about: 'Move the cursor 10 m. With Ctrl 80 m.' },
            { name: 'Shift, left and right', about: 'Mark a part from the cursor.' },
          ],
        },
        {
          heading: 'Numbers about the marked part',
          terms: [TIME, ...measures].map(({ name, unit, about }) => ({ name, unit, about })),
        },
        {
          heading: 'Good to know',
          terms: [
            {
              name: 'Send the address',
              about: 'Whoever opens it sees the same laps, the same part and the same moments.',
            },
            {
              name: 'By the samples',
              about:
                'The recorded samples give another difference than the official lap times do. Shown when they are more than 0.02 s apart. Do not trust the traces to the hundredth then.',
            },
          ],
        },
      ],
      see: [
        'traces',
        'corners',
        ...(hasHistograms ? ['histograms'] : []),
        ...(hasScatter ? ['scatter'] : []),
        ...(hasMoments ? ['moments'] : []),
        'export',
      ],
    },
    {
      id: 'traces',
      title: 'Traces',
      group,
      about: 'What the driver and the car did at each place on the lap.',
      sections: [
        {
          heading: 'How to read it',
          terms: [
            {
              name: 'Time lost',
              unit: 's',
              about:
                'How far the lap is behind the reference. Where the line rises, time is being lost.',
            },
            {
              name: 'Numbers to the right',
              about: 'At the cursor, or else at the end of the marked part.',
            },
            { name: 'Gap in a line', about: 'Missing data.' },
            WHEELS,
            {
              name: 'Calculated',
              about:
                'Worked out from other channels, because the game did not report it on one of the laps.',
            },
            {
              name: 'Not recorded',
              about: 'Neither lap has it. Sessions from an older collector have fewer channels.',
            },
          ],
        },
        ...(singles.length === 0
          ? []
          : [
              {
                heading: 'One at a time',
                terms: singles.map(({ name, rows: [row] }) => ({
                  name,
                  unit: row!.unit,
                  about: row!.about,
                })),
              },
            ]),
        ...(sets.length === 0
          ? []
          : [
              {
                heading: 'Several together',
                terms: sets.map((set) => ({
                  name: set.name,
                  about: `${[...new Set(set.rows.map((row) => row.group ?? row.name))].join(', ')}.`,
                })),
              },
            ]),
      ],
      see: ['compare', 'corners', ...(map === undefined ? [] : ['track-map'])],
    },
    ...(map === undefined
      ? []
      : [
          {
            id: 'track-map',
            title: 'Track map',
            group,
            about: 'The same on the circuit from above.',
            sections: [
              {
                heading: 'What it can show',
                terms: [
                  {
                    name: 'Time lost',
                    about:
                      'Yellow and wide is where the lap lost time to the reference, and blue and thin where it won. The stronger the colour, the more.',
                  },
                  ...map.colours.map((colour) => ({
                    name: colour.name,
                    about: explain(rows.filter(({ key }) => colour.rows.includes(key))),
                  })),
                ],
              },
              {
                heading: 'How to read it',
                terms: [
                  {
                    name: 'Numbers',
                    about:
                      'The corners, as on the Corners tab. With a value that jumps, such as the gear, they are that value.',
                  },
                  {
                    name: 'Line across',
                    about: 'The start line, with a triangle that shows the way.',
                  },
                  {
                    name: 'Not recorded',
                    about:
                      'Nobody has driven a timed lap here with a collector that records where the car is. One such lap gives a map to every session on the same layout.',
                  },
                ],
              },
            ],
            see: ['traces', 'corners'],
          },
        ]),
    {
      id: 'corners',
      title: 'Corners',
      group,
      about: 'Every lap in every corner, so that you see where time is lost again and again.',
      sections: [
        {
          heading: 'Where to start',
          terms: [
            {
              name: 'Usually high',
              about: 'Time is lost there on most laps. That is where there is most to win.',
            },
            { name: 'Usually high, Varies low', about: 'The same mistake on every lap.' },
            {
              name: 'A number',
              about: 'Click on it to see that lap and the best one in that corner.',
            },
          ],
        },
        {
          heading: 'How to read it',
          terms: [
            {
              name: 'Corner',
              about:
                'From just before the braking until just before the braking for the next one, so the straight after a corner belongs to it. A corner without braking is part of the one before it. The fastest lap decides where they are.',
            },
            { name: 'Line', about: 'From the start line to the first corner.' },
            {
              name: 'Lap',
              about:
                'The whole lap by the samples. The first lap of a race counts from where the car crosses the line, so it is shorter than its official time.',
            },
            {
              name: 'Best',
              unit: 's',
              about:
                'The least time in that corner on a valid lap. They are rarely all from the same lap.',
            },
            {
              name: 'Usually',
              unit: 's',
              about:
                'What the middle one of the valid laps loses to the best. It needs three valid laps.',
            },
            {
              name: 'Varies',
              unit: 's',
              about:
                'How far apart the middle half of the valid laps are. One bad lap hardly changes it.',
            },
            {
              name: 'Loss in a corner',
              mark: <span className="lost">+0.12</span>,
              about:
                'What a lap loses to the best in that corner. The stronger the colour, the more, up to 0.3 s. A grey lap is not valid.',
            },
          ],
        },
      ],
      see: ['compare', 'traces'],
    },
    ...(!hasHistograms
      ? []
      : [
          {
            id: 'histograms',
            title: 'Histograms',
            group,
            about: 'How often each value came on the lap, such as each speed of the suspension.',
            sections: [
              {
                heading: 'How to read it',
                terms: [
                  {
                    name: 'Height',
                    about:
                      'How much of the time each value came. The rarest values, one in 400 at each end, are outside the chart.',
                  },
                  { name: 'Filled', about: 'The lap.' },
                  { name: 'Dashed', about: 'The reference.' },
                  {
                    name: 'Bold number',
                    about:
                      'The middle value of the lap: half of the time it was higher. The grey one is of the reference.',
                  },
                  ...(histograms.some(({ limits }) => limits !== undefined)
                    ? [
                        {
                          name: 'Several numbers',
                          about:
                            'In a chart with lines at fixed values: how many percent of the time was on each side of them.',
                        },
                      ]
                    : []),
                  {
                    name: 'Part',
                    about: 'Only one corner, or the part that is marked on the traces.',
                  },
                ],
              },
              {
                heading: 'The charts',
                terms: histograms.map(({ name, about, rows: [row] }) => ({
                  name,
                  unit: row!.unit,
                  about: about === undefined ? row!.about : `${row!.about} ${about}`,
                })),
              },
            ],
            see: ['stints', 'moments', ...(hasScatter ? ['scatter'] : []), 'traces'],
          },
        ]),
    ...(!hasScatter
      ? []
      : [
          {
            id: 'scatter',
            title: 'Scatter',
            group,
            about: 'One value against another, such as the power by the engine speed.',
            sections: [
              {
                heading: 'How to read it',
                terms: [
                  {
                    name: 'Dots',
                    about:
                      'Every sample of the lap: one value upwards, and the other across. Those outside the scale are on its edge.',
                  },
                  {
                    name: 'Lines',
                    about:
                      'The middle value along the way. The lap is solid, and the reference is dashed. They are broken where there are too few samples.',
                  },
                  ...(scatters.some(({ line }) => line === 'reach')
                    ? [
                        {
                          name: 'Line around the dots',
                          about: 'How far out they reach in each direction, instead of the middle.',
                        },
                      ]
                    : []),
                  ...(scatters.some(({ line }) => line === 'none')
                    ? [
                        {
                          name: 'Only dots',
                          about: `${scatters
                            .filter(({ line }) => line === 'none')
                            .map(({ name }) => name)
                            .join(
                              ', ',
                            )}: one line can't stand for all of them, so there is none, and the reference is not drawn.`,
                        },
                      ]
                    : []),
                ],
              },
              {
                heading: 'The charts',
                terms: scatters.map(({ name, about }) => ({ name, about })),
              },
            ],
            see: ['stints', 'moments', ...(hasHistograms ? ['histograms'] : []), 'traces'],
          },
        ]),
    ...(!hasMoments
      ? []
      : [
          {
            id: 'stints',
            title: 'Charts over a stint',
            group,
            about:
              'The histograms and scatter charts of many laps at once, such as one stint against another.',
            sections: [
              {
                heading: 'Over',
                terms: [
                  { name: 'The lap', about: 'Only the chosen lap, against the reference.' },
                  {
                    name: 'Its stint',
                    about:
                      'All laps between two stops. The reference is the stint of the other lap, so choose a lap from each. When both are from the same stint, there is no reference.',
                  },
                  {
                    name: 'All laps',
                    about:
                      'The whole session. The reference has to be another driver, or from another session.',
                  },
                ],
              },
              {
                heading: 'Which laps count',
                text: 'Those with telemetry, also when they are not valid. The first lap, and those into and out of the pits, do not. When the timing of the session was not stored, nobody knows which those are, so All laps has them too.',
              },
              {
                heading: 'What is different',
                terms: [
                  {
                    name: 'Fewer samples',
                    about:
                      'One part in so many from every lap, so that there are about 20,000 for each side. How often a value came is an estimate then, usually within one percentage point, and the very highest value can be missing.',
                  },
                  {
                    name: 'No marks and no export',
                    about: 'Moments are marked on one lap, and it is one lap that is exported.',
                  },
                ],
              },
            ],
            see: [
              ...(hasHistograms ? ['histograms'] : []),
              ...(hasScatter ? ['scatter'] : []),
              'moments',
            ],
          },
          {
            id: 'moments',
            title: 'Moments',
            group,
            about:
              'Mark some values in a histogram or a scatter chart, and see where on the lap they came.',
            sections: [
              {
                heading: 'Mark them',
                terms: [
                  {
                    name: 'Drag in a chart',
                    about:
                      'A range in a histogram, or a box in a scatter chart. Up to the edge of a chart, everything beyond it is marked too.',
                  },
                  {
                    name: 'Arrows',
                    about:
                      'Move a place in the chart. With Shift they mark from it, and with Ctrl they go further.',
                  },
                  { name: 'Escape, or a click', about: 'Removes the marks. So does Clear.' },
                ],
              },
              {
                heading: 'See them',
                terms: [
                  {
                    name: 'Bright',
                    about: 'The marked moments, in every histogram and scatter chart.',
                  },
                  {
                    name: 'On the Laps tab',
                    about:
                      'Bars above the traces, with how long they are together, and an edge along the track map.',
                  },
                  {
                    name: 'Another lap',
                    about: 'Shows the same values there, and not the same places on the lap.',
                  },
                ],
              },
              ...(conditions.length === 0
                ? []
                : [
                    {
                      heading: 'When',
                      text: 'Limits which moments count in the histograms and scatter charts, on both laps.',
                      terms: conditions.map(({ name, about }) => ({ name, about })),
                    },
                  ]),
            ],
            see: [
              ...(hasHistograms ? ['histograms'] : []),
              ...(hasScatter ? ['scatter'] : []),
              'compare',
            ],
          },
        ]),
    {
      id: 'export',
      title: 'Export to a spreadsheet',
      group,
      about: 'Saves both laps, with what is on screen, as a CSV file for other programs.',
      sections: [
        {
          terms: [
            {
              name: 'In Excel',
              about: 'Open it with Data, From Text/CSV. Numbers have a point, with commas between.',
            },
            {
              name: 'Lines',
              about:
                'One for each sample as it was recorded, all along the lap whatever is marked. The time counts from the first sample of the lap.',
            },
            {
              name: 'Driver ID',
              about:
                'Each line says when the session began and who drove. The ID is the one of their account in the game, and stays the same when they change their name.',
            },
          ],
        },
      ],
      see: ['compare', 'traces'],
    },
  ];
}
