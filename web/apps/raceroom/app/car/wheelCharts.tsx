import { formatNumber, NOT_REPORTED } from '@race-intelligence/shared/format/format.ts';
import type { TrendLine } from '@race-intelligence/shared/race/drawTrend.ts';
import { brakeWindow, tyreWindow } from '../telemetry/slowChannels';
import {
  changePerLap,
  higher,
  isKnown,
  lastStep,
  ofLaps,
  type CarChannel,
  type CarSamples,
  type Corner,
} from './CarHistory';
import { expect } from './trends';
import type { WheelChart } from './WheelTrends';

const line = (samples: CarSamples, name: CarChannel): TrendLine => ({
  laps: samples.laps,
  values: samples.channels[name],
  count: samples.count,
});

const latest = (samples: CarSamples, name: CarChannel) =>
  samples.channels[name][samples.count - 1]!;

/** The rest of a percentage is what `WheelTrends` says once for all four. */
const percent = (value: number) => Number((value * 100).toPrecision(6)).toString();
const whole = (value: number) => (Number.isNaN(value) ? NOT_REPORTED : value.toFixed(0));

function stateOf(
  highest: number,
  lowest: number,
  { cold, hot }: { cold?: number | null; hot?: number | null },
): string | null {
  return hot != null && highest > hot ? 'Hot' : cold != null && lowest < cold ? 'Cold' : null;
}

export const TYRE_TEMPERATURE: WheelChart = {
  name: 'Tyre temperature',
  unit: '\u00b0C',
  scale: { least: 20 },
  read(corner, wheel, { samples, windows }) {
    const parts = (['Inner', 'Middle', 'Outer'] as const).map(
      (part) => `tyreTemp${corner}${part}` as const,
    );
    if (!parts.some((name) => isKnown(samples, name))) {
      return null;
    }

    const values = parts.map((name) => latest(samples, name));
    const known = values.filter((value) => !Number.isNaN(value));
    const window = tyreWindow(windows, wheel);
    // As they are seen from above, so the inner sides of a pair face each other.
    const across = corner.endsWith('l') ? values.toReversed() : values;

    return {
      now: across.map(whole).join('\u2002'),
      state: stateOf(Math.max(...known), Math.min(...known), window),
      line: line(samples, parts[1]!),
      spread: [line(samples, parts[0]!), line(samples, parts[2]!)],
      window,
    };
  },
};

/** One channel as it is. */
const plain =
  (channel: (corner: Corner) => CarChannel, format: (value: number) => string) =>
  (corner: Corner, _: number, { samples }: { samples: CarSamples }) =>
    isKnown(samples, channel(corner))
      ? { now: format(latest(samples, channel(corner))), line: line(samples, channel(corner)) }
      : null;

export const TYRE_PRESSURE: WheelChart = {
  name: 'Tyre pressure',
  unit: 'kPa',
  scale: { least: 10 },
  read: plain((corner) => `tyrePressure${corner}`, whole),
};

export const TYRE_GRIP: WheelChart = {
  name: 'Tyre grip',
  unit: '%',
  scale: { least: 0.2, within: [0, 1], label: percent },
  read(corner, _, { samples, lap }) {
    const name = `tyreGrip${corner}` as const;
    if (!isKnown(samples, name)) {
      return null;
    }

    // It comes and goes in every corner, so one moment says nothing about the tyre.
    const steps = ofLaps(samples, samples.channels[name], 'average', lap !== undefined);
    return { now: whole(lastStep(steps, lap) * 100), line: steps };
  },
};

export const TYRE_DIRT: WheelChart = {
  name: 'Dirt on the tyres',
  unit: '%',
  scale: { least: 0.2, with: [0], within: [0, 1], label: percent },
  read: plain(
    (corner) => `tyreDirt${corner}`,
    (value) => whole(value * 100),
  ),
};

export const TYRE_WEAR: WheelChart = {
  name: 'Tyre wear',
  unit: '%',
  scale: { least: 0.1, with: [0], within: [0, 1], label: percent },
  toFinish: true,
  read(corner, _, { samples, finish }) {
    const name = `tyreWear${corner}` as const;
    if (!isKnown(samples, name)) {
      return null;
    }

    const now = latest(samples, name);
    const expected = expect(samples, now, changePerLap(samples, samples.channels[name]), finish, 1);

    return {
      now: whole(now * 100),
      state: latest(samples, `tyreFlatspot${corner}`) > 0 ? 'Flat spot' : null,
      detail:
        expected &&
        (expected.reached
          ? `gone on lap ${Math.floor(expected.lap)}`
          : `${whole(expected.value * 100)} at the end`),
      line: line(samples, name),
      expected,
    };
  },
};

/** The highest since the same place a lap ago, and whether all of that was seen. */
function highestLately({ laps, count, channels }: CarSamples, name: CarChannel) {
  const now = laps[count - 1]!;
  let highest = Number.NaN;
  for (let i = count - 1; i >= 0; i--) {
    const value = channels[name][i]!;
    if (Number.isNaN(value)) {
      break;
    }

    highest = higher(highest, value);
    if (laps[i]! <= now - 1) {
      return { highest, whole: true };
    }
  }

  return { highest, whole: false };
}

export const BRAKE_TEMPERATURE: WheelChart = {
  name: 'Brake temperature',
  unit: '\u00b0C',
  scale: { least: 100 },
  read(corner, wheel, { samples, windows, lap }) {
    const name = `brakeTemp${corner}` as const;
    if (!isKnown(samples, name)) {
      return null;
    }

    const window = brakeWindow(windows, wheel);
    const steps = ofLaps(samples, samples.channels[name], 'highest', lap !== undefined);
    if (lap !== undefined) {
      const highest = lastStep(steps, lap);
      return { now: whole(highest), state: stateOf(highest, highest, window), line: steps, window };
    }

    const { highest, whole: seen } = highestLately(samples, name);

    return {
      now: whole(latest(samples, name)),
      // Every brake is cold at the end of a straight, so it is the warmest of the lap that counts.
      state: stateOf(highest, seen ? highest : Number.NaN, window),
      line: steps,
      window,
    };
  },
};

export const HARDEST_BRAKING: WheelChart = {
  name: 'Hardest braking',
  unit: 'kN',
  scale: { least: 2, with: [0], within: [0, Infinity] },
  read(corner, _, { samples, lap }) {
    const name = `brakePressure${corner}` as const;
    if (!isKnown(samples, name)) {
      return null;
    }

    const steps = ofLaps(samples, samples.channels[name], 'highest', lap !== undefined);
    return { now: formatNumber(lastStep(steps, lap), 1), line: steps };
  },
};
