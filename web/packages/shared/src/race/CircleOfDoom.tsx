import { isShortcut } from '../ui/buttons';
import { useEffect, useRef, useState, type KeyboardEvent, type MouseEvent } from 'react';
import type { ChartProps } from '../layout/catalogue';
import type { ChartPart } from '../layout/parts';
import { useSimBase } from '../sim/sim';
import { ClassSymbol, classColour } from './ClassMark';
import {
  labelAt,
  nearest,
  PIT_LABELS,
  pointAt,
  spreadLabels,
  TRACK_LABELS,
  trackLabels,
  type LabelRing,
  type Point,
} from './labels';
import type { RaceCar, RaceState } from './RaceTracker';
import type { SectorFlag } from './SectorFlags';
import { useRaceSession, type PlannedStop, type RaceSession } from './session';
import { secondsBehind, wrap, type Neighbour, type Rejoin } from './rejoin';

const TRACK = 165;
const PITS = 122;
/** How wide the place after a stop is drawn: this many seconds to each side. */
const UNSURE_SECONDS = 1;
/** Marks are small, and a press this near to one is meant for it. */
const REACH = 14;
/** Room for all three sectors. */
const FLAG_WIDTH = 92;

/** Part of a circle, clockwise. */
function arc(from: number, to: number, radius: number): string {
  const [x, y] = pointAt(from, radius);
  const [u, v] = pointAt(to, radius);
  return `M${x} ${y}A${radius} ${radius} 0 ${to - from > 0.5 ? 1 : 0} 1 ${u} ${v}`;
}

const FLAG_WORDS = { yellow: 'Yellow', green: 'Green' } as const;

/** Such as "Yellow S1 S3". */
function flagTexts(flags: readonly SectorFlag[]) {
  return (['yellow', 'green'] as const).flatMap((flag) => {
    const sectors = flags.filter((sector) => sector.flag === flag);
    return sectors.length === 0
      ? []
      : [
          {
            flag,
            text: [FLAG_WORDS[flag], ...sectors.map(({ number }) => `S${number}`)].join(' '),
          },
        ];
  });
}

const part = (id: string, name: string, about: string): ChartPart => ({
  id,
  name,
  about,
  fixed: true,
});

export const CIRCLE_PARTS: readonly ChartPart[] = [
  { ...part('circle', 'Circle', 'The field round the lap.'), always: true },
  part(
    'seconds',
    'Seconds on the labels',
    'How far each car is behind the driver on the track. Only where the labels have room for them.',
  ),
  part('stop-loss', 'Lost in a stop', 'What a stop costs, as measured or as typed in.'),
  part('list', 'List below', 'Who the driver comes out between, and what would change it.'),
];

export function useAbsentInCircle(): ReadonlyMap<string, string> {
  const { race, stop } = useRaceSession();
  return new Map([
    ...(trackLabels(race.cars.length) === TRACK_LABELS
      ? []
      : [['seconds', 'No room with this many cars'] as const]),
    ...(stop.possible
      ? []
      : (['stop-loss', 'list'] as const).map((id) => [id, 'Only in a race'] as const)),
  ]);
}

/** The field round the lap, and where the driver would be in it after a stop. */
export function CircleOfDoom({ show }: ChartProps) {
  const session = useRaceSession();
  const { race, stop } = session;
  const unplaced = race.cars.filter((car) => car.share === null);

  return (
    <div className="doom">
      {show.includes('stop-loss') && stop.possible && <StopLoss {...stop} />}
      <CircleDrawing {...session} seconds={show.includes('seconds')} />
      {show.includes('list') && stop.rejoin !== null && <RejoinList rejoin={stop.rejoin} />}
      {unplaced.length > 0 && (
        <p className="race__state">
          No position: {unplaced.map((car) => car.row.displayName).join(', ')}
        </p>
      )}
    </div>
  );
}

/** What a stop costs, as measured or as typed in. */
function StopLoss({ typed, type, measured }: PlannedStop) {
  return (
    <div className="doom__stop">
      <label>
        Lost in a stop{' '}
        <input
          type="number"
          min={0}
          max={300}
          step={0.5}
          value={typed}
          placeholder={measured?.seconds.toFixed(1)}
          onChange={(event) => type(event.target.value)}
        />{' '}
        s
      </label>
      <span>
        {typed !== ''
          ? 'typed in'
          : measured === null
            ? 'no stop measured'
            : `${measured.stops} ${measured.stops === 1 ? 'stop' : 'stops'} measured`}
      </span>
    </div>
  );
}

const placeOf = (car: RaceCar) => pointAt(car.share!, car.inPit ? PITS : TRACK);

/** Where on the drawing somebody pressed. */
function pointOf(event: MouseEvent<SVGElement>): Point | null {
  const matrix = event.currentTarget.ownerSVGElement?.getScreenCTM?.();
  if (matrix == null) {
    return null;
  }

  const { x, y } = new DOMPoint(event.clientX, event.clientY).matrixTransform(matrix.inverse());
  return [x, y];
}

const NEXT: Readonly<Record<string, 1 | -1>> = {
  ArrowRight: 1,
  ArrowDown: 1,
  ArrowLeft: -1,
  ArrowUp: -1,
};

interface CircleDrawingProps extends Pick<
  RaceSession,
  'selected' | 'select' | 'names' | 'classes' | 'stale'
> {
  readonly race: Pick<RaceState, 'cars' | 'byTime' | 'flags'>;
  readonly stop: Pick<PlannedStop, 'rejoin' | 'lossSeconds'>;
  /** Whether the labels say how far each car is behind the driver. */
  readonly seconds: boolean;
}

/** Only the circle. The guide draws one too, with cars that do not exist. */
export function CircleDrawing({
  race,
  selected,
  select,
  names,
  classes,
  stop,
  stale,
  seconds,
}: CircleDrawingProps) {
  const { carClassName } = useSimBase();
  const { cars, byTime } = race;
  const { rejoin, lossSeconds } = stop;
  // Old timing cannot say that the track is clear.
  const flags = stale ? race.flags.filter(({ flag }) => flag === 'yellow') : race.flags;
  const driver = cars.find((car) => car.row.driverKey === selected) ?? null;
  const from = driver?.share ?? 0;
  // Always in the same order. What is chosen or has the keyboard would lose it if it was moved in the page.
  const placed = cars
    .filter((car) => car.share !== null)
    .sort((a, b) => (a.row.driverKey < b.row.driverKey ? -1 : 1));

  // In order from the driver's car, so that nothing jumps when a car crosses the line.
  const labelled = [
    ...placed.filter((car) => !car.inPit).map((car) => ({ car, share: car.share! })),
    ...(rejoin === null ? [] : [{ car: null, share: rejoin.share }]),
  ]
    .map(({ car, share }) => ({ car, share: from + wrap(share - from) }))
    .sort((a, b) => a.share - b.share);
  // All cars count, so that the labels don't change size when one of them stops.
  const ring = trackLabels(cars.length);
  const small = ring !== TRACK_LABELS;
  const spread = spreadLabels(
    labelled.map(({ share }) => share),
    ring,
  );
  const inPits = placed
    .filter((car) => car.inPit)
    .map((car) => ({ car, share: from + wrap(car.share! - from) }))
    .sort((a, b) => a.share - b.share);
  const pitSpread = spreadLabels(
    inPits.map(({ share }) => share),
    PIT_LABELS,
  );
  const labels = new Map(labelled.map(({ car }, i) => [car, labelAt(spread[i]!, ring)]));
  const pitLabels = new Map(inPits.map(({ car }, i) => [car, labelAt(pitSpread[i]!, PIT_LABELS)]));
  const near = [rejoin?.ahead?.car, rejoin?.behind?.car];
  const classOf = (car: RaceCar) => classes.get(car.row.simCarClassId ?? '');
  const classNameOf = (car: RaceCar) =>
    classOf(car) === undefined ? undefined : carClassName(car.row.simCarClassId ?? '');
  const pace = driver?.pace ?? null;
  const texts = flagTexts(flags);

  // One stop for the Tab key, and from there the arrow keys go round the circle.
  const [focused, setFocused] = useState<string | null>(null);
  const stopAt =
    placed.find((car) => car.row.driverKey === focused) ??
    placed.find((car) => car === driver) ??
    placed[0];
  const drawing = useRef<SVGSVGElement>(null);
  const gone = focused !== null && !placed.some((car) => car.row.driverKey === focused);
  useEffect(() => {
    // The car that had the keyboard has left, and the page would start from the top again.
    if (gone && document.activeElement === document.body) {
      drawing.current?.querySelector<SVGGElement>('[data-car][tabindex="0"]')?.focus();
    }
  }, [gone]);

  // Marks lie over each other, and the one on top is not always the one that was meant.
  const pick = (car: RaceCar) => (event: MouseEvent<SVGElement>) => {
    const at = pointOf(event);
    select((at === null ? car : placed[nearest(at, placed.map(placeOf))]!).row.driverKey);
  };
  const press = (car: RaceCar) => (event: KeyboardEvent<SVGGElement>) => {
    if (event.key === 'Enter' || event.key === ' ') {
      event.preventDefault();
      select(car.row.driverKey);
      return;
    }

    const by = NEXT[event.key];
    if (by === undefined || isShortcut(event) || event.shiftKey) {
      return;
    }

    event.preventDefault();
    const round = placed.toSorted((a, b) => a.share! - b.share!);
    const next = round.at((round.indexOf(car) + by) % round.length)!;
    event.currentTarget.ownerSVGElement
      ?.querySelector<SVGGElement>(`[data-car="${CSS.escape(next.row.driverKey)}"]`)
      ?.focus();
  };
  const tooltipOf = (car: RaceCar) =>
    [car.row.displayName, classNameOf(car)].filter((part) => part != null).join(', ');
  const option = (car: RaceCar) => ({
    role: 'option',
    'aria-selected': car === driver,
    'aria-label': [
      car.row.displayName,
      // What is on the screen, for somebody who chooses by saying it.
      names.get(car.row.driverKey),
      car.row.position == null ? null : `position ${car.row.position}`,
      classNameOf(car),
      car.inPit ? 'in the pits' : null,
      car.row.tier === 'Self' ? 'with telemetry' : null,
    ]
      .filter((part) => part != null)
      .join(', '),
    'data-car': car.row.driverKey,
    'data-telemetry': car.row.tier === 'Self',
    tabIndex: car === stopAt ? 0 : -1,
    onClick: () => select(car.row.driverKey),
    onFocus: () => setFocused(car.row.driverKey),
    onBlur: () => setFocused(null),
    onKeyDown: press(car),
  });

  return (
    <svg
      ref={drawing}
      className="doom__circle"
      data-small={small}
      viewBox="-236 -218 472 436"
      role={placed.length === 0 ? 'img' : 'listbox'}
      aria-label={[
        rejoin === null ? 'The field round the lap' : `After a stop: position ${rejoin.position}`,
        ...texts.map(({ text }) => text),
      ].join(', ')}
    >
      <circle className="doom__track" r={TRACK} />
      {flags.map(
        ({ number, flag, part }) =>
          part !== null && (
            <path
              key={`${number} ${flag}`}
              className="doom__sector"
              data-flag={flag}
              d={arc(part.from, Math.min(part.to, part.from + 0.999), TRACK)}
            />
          ),
      )}
      <line className="doom__line" x1={0} x2={0} y1={-TRACK - 9} y2={-TRACK + 9} />

      {rejoin !== null && pace !== null && lossSeconds !== null && (
        <>
          <path
            className="doom__loss"
            d={arc(rejoin.share, rejoin.share + Math.min(0.999, lossSeconds / pace), TRACK)}
          />
          <path
            className="doom__rejoin"
            d={arc(
              rejoin.share - UNSURE_SECONDS / pace,
              rejoin.share + UNSURE_SECONDS / pace,
              TRACK,
            )}
          />
        </>
      )}

      {labelled.map(({ car, share }, i) => {
        const [x, y] = pointAt(share, TRACK);
        const [u, v] = labelAt(spread[i]!, ring);
        return (
          <line
            key={car?.row.driverKey ?? 'rejoin'}
            className="doom__lead"
            data-rejoin={car === null}
            x1={x}
            y1={y}
            x2={u}
            y2={v}
          />
        );
      })}

      {placed.map((car) => {
        const isDriver = car === driver;
        const [x, y] = placeOf(car);
        return (
          <g key={car.row.driverKey} className="doom__mark" onClick={pick(car)}>
            <title>{tooltipOf(car)}</title>
            <circle className="doom__reach" cx={x} cy={y} r={REACH} />
            {isDriver && <circle className="doom__halo" cx={x} cy={y} r={15} />}
            <ClassSymbol
              id={car.row.simCarClassId}
              index={classOf(car)}
              x={x}
              y={y}
              size={isDriver ? 9 : 6}
              logoSize={isDriver ? 12 : 9}
            />
          </g>
        );
      })}

      {placed.map((car) => {
        if (car.inPit) {
          const [x, y] = pitLabels.get(car)!;
          const { width, height } = PIT_LABELS;
          return (
            <g key={car.row.driverKey} className="doom__pit" {...option(car)}>
              <title>{tooltipOf(car)}</title>
              <rect x={x - width / 2} y={y - height / 2} width={width} height={height} />
              <text x={x} y={y + 4}>
                {names.get(car.row.driverKey)}
              </text>
            </g>
          );
        }

        const [x, y] = labels.get(car)!;
        const isDriver = car === driver;
        const index = classOf(car);
        const behind = driver === null || small || !seconds ? null : secondsBehind(car, driver);
        const down =
          driver?.laps == null || car.laps === null ? 0 : Math.floor(driver.laps - car.laps);

        return (
          <g
            key={car.row.driverKey}
            className="doom__label"
            data-plain={index === undefined}
            data-near={near.includes(car)}
            style={{ color: classColour(index) }}
            {...option(car)}
          >
            <title>{tooltipOf(car)}</title>
            <rect {...boxAt(x, y, ring)} />
            <text
              className={isDriver || behind === null ? 'doom__alone' : 'doom__name'}
              x={x}
              y={isDriver || behind === null ? y + (small ? 4 : 5) : y - 1}
            >
              {names.get(car.row.driverKey)}
            </text>
            {!isDriver && behind !== null && (
              <text className="doom__gap" x={x} y={y + 10.5}>
                {down > 0 && `${down}L `}+{behind.toFixed(1)}
              </text>
            )}
          </g>
        );
      })}

      {rejoin !== null && <RejoinLabel at={labels.get(null)!} ring={ring} {...rejoin} />}

      {texts.map(({ flag, text }, i) => {
        const x = (i - (texts.length - 1) / 2) * (FLAG_WIDTH + 4);
        return (
          <g key={flag} className="doom__flag" data-flag={flag}>
            <rect x={x - FLAG_WIDTH / 2} y={-66} width={FLAG_WIDTH} height={22} />
            <text x={x} y={-50.5}>
              {text}
            </text>
          </g>
        );
      })}

      {rejoin !== null ? (
        <>
          <text className="doom__position" y={14}>
            P{rejoin.position}
          </text>
          <text className="doom__note" y={36}>
            now P{driver?.row.position}
          </text>
        </>
      ) : (
        driver?.row.position != null && (
          <text className="doom__position" y={14}>
            P{driver.row.position}
          </text>
        )
      )}
      {!byTime && (
        <text className="doom__note" y={62}>
          By distance
        </text>
      )}
    </svg>
  );
}

const boxAt = (x: number, y: number, { width, height }: LabelRing) => ({
  x: x - width / 2,
  y: y - height / 2,
  width,
  height,
});

/** Where the driver comes out after a stop. It is not a car, so it cannot be chosen. */
function RejoinLabel({
  at: [x, y],
  ring,
  position,
}: {
  at: Point;
  ring: LabelRing;
  position: number;
}) {
  return (
    <g className="doom__label" data-rejoin="true">
      <rect {...boxAt(x, y, ring)} />
      <text className="doom__alone" x={x} y={y + (ring === TRACK_LABELS ? 5 : 4)}>
        P{position}
      </text>
    </g>
  );
}

const laps = (count: number) => `${count} ${count === 1 ? 'lap' : 'laps'}`;

function lapWords({ lapsDown }: Neighbour): string {
  return lapsDown > 0 ? `, ${laps(lapsDown)} down` : lapsDown < 0 ? `, ${laps(-lapsDown)} up` : '';
}

/** The same in words: who the driver comes out between, and what would change it. */
function RejoinList({ rejoin }: { rejoin: Rejoin }) {
  const { ahead, behind, change, position, worst } = rejoin;

  return (
    <dl className="doom__list">
      {ahead !== null && (
        <div>
          <dt>Behind</dt>
          <dd>
            <b>{ahead.car.row.displayName}</b> {ahead.seconds.toFixed(1)} s{lapWords(ahead)}
          </dd>
        </div>
      )}
      {behind !== null && (
        <div>
          <dt>Ahead of</dt>
          <dd>
            <b>{behind.car.row.displayName}</b> {behind.seconds.toFixed(1)} s{lapWords(behind)}
          </dd>
        </div>
      )}
      {change !== null && (
        <div>
          <dt>P{change.position}</dt>
          <dd>
            {Math.abs(change.seconds).toFixed(1)} s {change.seconds < 0 ? 'shorter' : 'longer'} stop
          </dd>
        </div>
      )}
      {worst !== position && (
        <div>
          <dt>P{worst}</dt>
          <dd>behind the cars now in the pits</dd>
        </div>
      )}
    </dl>
  );
}
