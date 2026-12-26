import type { Chart } from '../layout/catalogue';
import { liveCharts } from '../race/charts';
import type { SimDefinition } from '../sim/sim';
import { STORED_CHARTS } from '../stored/charts';
import { lapPages } from './laps';
import {
  BEST,
  CLASSES,
  COMPUTER,
  GREEN,
  LOST,
  NOT_VALID,
  TELEMETRY,
  WHEELS,
  WON,
  YELLOW,
} from './marks';
import { pageOf, type GuidePage, type GuideTerm, type Screen } from './page';

/** Where the guide opens. */
export const START = 'start';

const BEGIN = 'Start here';
const LIVE = 'Live';
const CAR = 'The car, live';
const STORED = 'Stored sessions';
const STORED_CAR = 'The car, stored';
const OWN = 'Your own layout';

/** Only what a chart says about itself, whatever session it is for. */
type Explained = Pick<
  Chart<never>,
  'id' | 'name' | 'subject' | 'about' | 'parts' | 'terms' | 'Example' | 'needs' | 'guide' | 'see'
>;

/** Made from its entry in the list of charts, so a new chart has a page at once. */
function chartPage(screen: Screen, chart: Explained, group: string): GuidePage {
  const { name, about, parts = [], terms = [], Example, needs, see = [] } = chart;
  const canMove = parts.some(({ fixed }) => fixed !== true);

  return {
    id: pageOf(screen, chart),
    title: name,
    group,
    about,
    sections: [
      ...(Example === undefined ? [] : [{ Picture: Example }]),
      ...(terms.length === 0 ? [] : [{ heading: 'How to read it', terms }]),
      ...(parts.length === 0
        ? []
        : [
            {
              heading: 'What is in it',
              text: `In Edit, choose which of these to show${canMove ? ', and in which order' : ''}.`,
              terms: parts.map(({ name, about, always }) => ({
                name,
                about: always === true ? `${about} Always there.` : about,
              })),
            },
          ]),
      ...(needs === undefined ? [] : [{ heading: 'What it needs', text: needs }]),
    ],
    see,
  };
}

/** The charts of each subject, each with a way to its page. */
const listOf = (screen: Screen, charts: readonly Explained[]) =>
  [...new Set(charts.map(({ subject }) => subject))].map((subject) => ({
    heading: subject,
    terms: charts
      .filter((chart) => chart.subject === subject)
      .map((chart): GuideTerm => ({
        name: chart.name,
        about: chart.about,
        page: pageOf(screen, chart),
      })),
  }));

const isOwnPage = ({ guide }: Explained) => guide === undefined;

const known = new WeakMap<SimDefinition, readonly GuidePage[]>();

/** Every page of the guide, in the order of the list. */
export function guidePages(sim: SimDefinition): readonly GuidePage[] {
  const pages = known.get(sim) ?? makePages(sim);
  known.set(sim, pages);
  return pages;
}

function makePages(sim: SimDefinition): readonly GuidePage[] {
  const live: readonly Explained[] = liveCharts(sim);
  const ofCar = (chart: Explained) => sim.race.charts.some(({ id }) => id === chart.id);
  const own = live.filter(isOwnPage);
  const pages: readonly GuidePage[] = [
    ...beginPages(sim),
    {
      id: 'live',
      title: 'Watch a session live',
      group: LIVE,
      about: 'Timing of every car, and telemetry of those who send it, while they drive.',
      sections: [
        {
          terms: [
            {
              name: 'Choose a driver',
              about:
                'Click on one in the timing or the Circle of Doom, or use the list beside the tabs. All charts then show that driver, on every tab.',
            },
            {
              name: 'Pictures at the top',
              about:
                'The layout of the track, and the car of the driver that is chosen. They are only there when there is room for them.',
            },
            {
              name: 'Tabs',
              page: 'layout',
              about: 'Each has charts of its own. You can change them and make new ones.',
            },
            {
              name: 'No new timing',
              about:
                'No collector has sent anything for three seconds. What is on the screen is old, and dimmed.',
            },
            {
              name: 'After the race',
              page: 'stored',
              about:
                'A button that opens the same session as it was stored, with the same driver when they sent data. It is there from the end of a race, and otherwise when the session has closed. Practice and qualifying say After the session.',
            },
            {
              name: 'Since this page was opened',
              about:
                'The dashboard sees what happens while the page is open. Open it before the start to have the whole race.',
            },
          ],
        },
        ...listOf('live', own),
      ],
      see: ['live-circle-of-doom', 'pit-board', 'layout'],
    },
    {
      id: 'pit-board',
      title: 'Pit board',
      group: LIVE,
      about: 'A few large numbers, to be read from across the room.',
      sections: [
        {
          text: 'Each number is a chart of its own and grows with its place, so the fewer there are, the larger they get.',
        },
        ...listOf(
          'live',
          live.filter(({ subject }) => subject === 'Pit board'),
        ),
      ],
      see: ['live-figures', 'layout'],
    },
    ...own.filter((chart) => !ofCar(chart)).map((chart) => chartPage('live', chart, LIVE)),
    ...own.filter(ofCar).map((chart) => chartPage('live', chart, CAR)),
    ...lapPages(sim.laps),
    {
      id: 'stored',
      title: 'A stored session',
      group: STORED,
      about: 'How it went for everybody, after the session. Every lap is from line to line.',
      sections: [
        {
          terms: [
            {
              name: 'Choose a driver',
              about:
                'Click on one in a table, or use the list beside the tabs. The address then says who it is, so you can send it to somebody.',
            },
            {
              name: 'Pictures at the top',
              about:
                'The layout of the track, who made the car, and the car of the driver that is chosen. The layout and the car are only there when there is room for them.',
            },
            {
              name: 'Laps and Corners',
              page: 'compare',
              about: 'Compare the laps of a driver who sent telemetry.',
            },
            {
              name: 'Your own tabs',
              page: 'layout',
              about:
                'Race, Pace and Car can be changed, and you can make new ones with charts from all of them. They are the same for every stored session, and Race is only there when it was one.',
            },
            {
              name: 'The other cars were not saved',
              about:
                'The session is from before their timing was stored. Only the lap times of the driver are there.',
            },
          ],
        },
        ...listOf('stored', STORED_CHARTS),
      ],
      see: [...(sim.stored.charts.length === 0 ? [] : ['stored-car']), 'compare', 'sessions'],
    },
    ...STORED_CHARTS.map((chart) => chartPage('stored', chart, STORED)),
    ...(sim.stored.charts.length === 0
      ? []
      : [
          {
            id: 'stored-car',
            title: 'The car of a stored session',
            group: STORED_CAR,
            about: 'Tyres, brakes, fuel and engine of one driver, lap by lap.',
            sections: [
              {
                terms: [
                  {
                    name: 'Lap',
                    about:
                      'The numbers in all of the charts are about this lap, and most are from the end of it. Choose it from the list, or click on a lap in a chart.',
                  },
                  {
                    name: '—',
                    about:
                      'There is no number for that lap. Where the chart has one for each lap, at least half of it has to be driven.',
                  },
                  {
                    name: 'Not recorded',
                    about:
                      'The car does not report it, or the recording is from before it was saved.',
                  },
                ],
              },
              ...listOf('stored', sim.stored.charts),
            ],
            see: ['stored', 'compare'],
          },
          ...sim.stored.charts.map((chart) => chartPage('stored', chart, STORED_CAR)),
        ]),
    LAYOUT,
    LAYOUT_AI,
    WIDGETS,
  ];

  // Positions of a live race leads to those of a stored one, and back.
  const twinOf = ({ id }: GuidePage) =>
    pages
      .map((page) => page.id)
      .filter(
        (other) =>
          other !== id && other.replace(/^stored-/, 'live-') === id.replace(/^stored-/, 'live-'),
      );
  return pages.map((page) => ({
    ...page,
    see: [...new Set([...(page.see ?? []), ...twinOf(page)])],
  }));
}

const beginPages = (sim: SimDefinition): readonly GuidePage[] => [
  {
    id: START,
    title: 'Start here',
    group: BEGIN,
    about:
      'Follow a race live as the engineer of a friend, and find out afterwards where the time went.',
    sections: [
      {
        heading: 'What do you want to do?',
        terms: [
          {
            name: 'Watch a race',
            page: 'live',
            about: 'Choose it under Live now. Then choose a driver.',
          },
          {
            name: 'Plan a pit stop',
            page: 'live-circle-of-doom',
            about: 'The Circle of Doom shows where the driver comes out.',
          },
          {
            name: 'Get faster',
            page: 'compare',
            about: 'Open a stored session, and compare two laps.',
          },
          {
            name: 'See how a race went',
            page: 'stored',
            about: 'Results, stops and the pace of everybody.',
          },
          {
            name: 'Make the screen your own',
            page: 'layout',
            about: 'Choose the charts, where they are, and what is in them.',
          },
          {
            name: 'Look up a colour or a word',
            page: 'words',
            about: 'What is the same on every screen.',
          },
        ],
      },
      {
        heading: 'Help on the screens',
        terms: [
          {
            name: 'Question mark',
            about:
              'In the corner of every chart, when the mouse or the keyboard is on it. It opens the page about that chart beside it.',
          },
          {
            name: 'Guide',
            about: 'At the top of every screen. It opens the page about that screen.',
          },
        ],
      },
      {
        heading: 'Who can be seen',
        terms: [
          {
            name: 'Drivers with a collector',
            about: `A small program beside ${sim.name} on their computer. It sends their telemetry: pedals, tyres, fuel and more.`,
          },
          {
            name: 'Everybody else',
            about: 'Is in the timing of the same session, but without telemetry.',
          },
        ],
      },
    ],
    see: ['sessions', 'live', 'words'],
  },
  {
    id: 'sessions',
    title: 'Sessions and replay',
    group: BEGIN,
    about: 'The first page: what is going on now, and everything that has been stored.',
    sections: [
      {
        terms: [
          {
            name: 'Live now',
            page: 'live',
            about:
              'Appears when a driver starts the collector, and closes shortly after the last one has left.',
          },
          {
            name: 'Stored',
            page: 'stored',
            about: 'Appears once a collector has uploaded it.',
          },
          {
            name: 'Account not linked to the uploader',
            about: `Driven with a ${sim.name} account that does not belong to whoever uploaded the session.`,
          },
        ],
      },
      {
        heading: 'Replay',
        text: 'Plays a stored session on the live screens, up to four times as fast. The button is on the page of the session.',
        terms: [
          {
            name: 'Shared',
            about:
              'Everybody who watches sees the same moment, and anyone of them can pause it or change the speed.',
          },
          { name: 'Only forward', about: 'It cannot go back.' },
          { name: 'The end', about: 'It stops two minutes after the last one has left.' },
          {
            name: 'With one car',
            about:
              'Sessions stored before the timing of everybody was saved only have the car of the driver.',
          },
        ],
      },
    ],
    see: ['live', 'stored'],
  },
  {
    id: 'words',
    title: 'Words and colours',
    group: BEGIN,
    about: 'What means the same on every screen.',
    sections: [
      { heading: 'Drivers', terms: [TELEMETRY, COMPUTER, CLASSES] },
      { heading: 'Times', terms: [BEST, LOST, WON, NOT_VALID] },
      { heading: 'Flags', terms: [YELLOW, GREEN] },
      {
        heading: 'Words',
        terms: [
          { name: 'Collector', about: 'The program that sends the data of a driver.' },
          { name: 'Telemetry', about: 'What only the own car knows, such as pedals and tyres.' },
          { name: 'Valid lap', about: 'One that the game counts. Only those can be the best.' },
          { name: 'Reference', about: 'The lap that another one is compared with.' },
          { name: 'Stint', about: 'The laps between two stops.' },
          {
            name: 'Estimate',
            about: 'Worked out from what has happened so far, so it can change.',
          },
          WHEELS,
          { name: '—', about: 'Not known, or not reported by the game.' },
        ],
      },
    ],
    see: ['start', 'live', 'compare'],
  },
];

const LAYOUT: GuidePage = {
  id: 'layout',
  title: 'Tabs and charts',
  group: OWN,
  about: 'Decide which charts are on the screen, and where.',
  sections: [
    {
      heading: 'Change it',
      text: 'Press Edit. The charts can only be moved while it is on.',
      terms: [
        {
          name: 'Move a chart',
          about:
            'Drag it by its name, or press the name and then the place. Near the edge of another chart it goes beside that one, and in the middle the two change places. The arrow keys move it too, with Shift one step at a time.',
        },
        {
          name: 'Change the size',
          about: 'Drag the line between two charts, or go to it and use the arrow keys.',
        },
        {
          name: 'Add, change or remove',
          about: 'With the buttons to the right of its name.',
        },
        {
          name: 'Choose what is in it',
          page: 'widgets',
          about: 'Rows, columns and numbers can be shown, hidden and moved.',
        },
      ],
    },
    {
      heading: 'Take it back',
      text: 'Every change is saved at once in this browser.',
      terms: [
        { name: 'Undo', about: 'The last change.' },
        {
          name: 'Cancel',
          about:
            'Everything since Edit was pressed. A tab that you have also changed in another window stays as it is there.',
        },
        {
          name: 'Back to the original',
          about:
            'Everything you have ever done to a tab that comes with the dashboard. One that you have not changed gets new charts by itself.',
        },
      ],
    },
    {
      heading: 'Share or import',
      text: 'With the button of that name in Edit. What comes in is shown first, and Cancel takes it back.',
      terms: [
        {
          name: 'Make it with an AI',
          page: 'layout-ai',
          about: 'Say what you want to see, and paste the answer.',
        },
        {
          name: 'Save as a file',
          about:
            'One tab or all of them, to keep or to send to a friend. In a practice session, Race goes along although it is not shown.',
        },
        {
          name: 'Open a file',
          about:
            'Every tab in it becomes a new one. When there is only one, its charts can also take the place of those on screen.',
        },
        {
          name: 'Laps, Corners, Histograms and Scatter',
          about:
            'These are the same for everybody. They cannot be saved or changed, but a layout can be opened from them as a new tab.',
        },
      ],
    },
    {
      heading: 'Tabs',
      terms: [
        {
          name: 'New tab',
          about: 'Press +. It can be renamed, moved, copied and deleted in Edit.',
        },
        {
          name: 'Live and stored',
          about:
            'A live session and a stored one have tabs of their own, because their charts are not the same. In a stored one Laps, Corners, Histograms and Scatter can only be moved in the row.',
        },
        {
          name: 'Two screens',
          about:
            'Which tab is on screen is in the address, so two windows can show different ones.',
        },
        {
          name: 'On a phone',
          about: 'The charts are below each other, and cannot be moved.',
        },
      ],
    },
    {
      heading: 'With the keyboard',
      terms: [
        { name: 'Arrows on a name', about: 'The chart changes places with the next one.' },
        {
          name: 'Shift and arrows on a name',
          about:
            'The chart goes to that side of what it shares its room with. Again, and it goes further.',
        },
        { name: 'Arrows on a line', about: 'Move the line between two charts.' },
      ],
    },
  ],
  see: ['widgets', 'layout-ai', 'live', 'stored', 'pit-board'],
};

const LAYOUT_AI: GuidePage = {
  id: 'layout-ai',
  title: 'Make a layout with an AI',
  group: OWN,
  about: 'Any AI that you can chat with can arrange the charts for you.',
  sections: [
    {
      heading: 'How to do it',
      terms: [
        {
          name: 'Copy for an AI',
          about:
            'Press Edit, and then Share or import. The text that is copied says everything the dashboard can show, how large your window is, and what the tab has now. Paste it into the chat.',
        },
        {
          name: 'Say what you want',
          about:
            'For example: I want a large Circle of Doom, the timing to the left, and only fuel and tyre wear.',
        },
        {
          name: 'Paste the answer',
          about:
            'All of it, also the words around it. You see where everything goes, and choose a new tab or the one on screen, which then keeps its name. Several tabs always become new ones.',
        },
        {
          name: 'Change it again',
          about: 'Go on in the same chat, and paste the new answer.',
        },
      ],
    },
    {
      heading: 'When something is wrong',
      terms: [
        {
          name: 'This layout cannot be used',
          about: 'It says what is wrong and where. Copy that for the AI, and it corrects it.',
        },
        {
          name: 'You have to scroll',
          about: 'The charts need more room than your window has. Ask for fewer of them.',
        },
      ],
    },
    {
      heading: 'What the AI gets',
      text: 'What the dashboard can show, the size of your window, and the charts and the name of the tab on screen, unless it is one that can only be moved. So do not put anything private in that name. The session, the drivers and your server are not in it, and the dashboard itself never talks to an AI.',
    },
  ],
  see: ['layout', 'widgets'],
};

const WIDGETS: GuidePage = {
  id: 'widgets',
  title: 'What is in a chart',
  group: OWN,
  about: 'Show only what you look at, such as the turbo but not the oil.',
  sections: [
    {
      terms: [
        {
          name: 'Open the list',
          about:
            'Press Edit, and then the button with the check marks beside the name of the chart.',
        },
        { name: 'Show or hide', about: 'With the check mark. Something always stays.' },
        { name: 'Move', about: 'With the arrows. A few things have a place of their own.' },
        {
          name: 'Two of the same',
          about: 'The same chart can be on the screen twice, with something else in each.',
        },
        {
          name: 'Little room',
          about:
            'A small chart leaves out what matters least. What you have chosen yourself is never left out, so the chart cannot be made as small.',
        },
      ],
    },
  ],
  see: ['layout', 'live-timing', 'live-figures'],
};
