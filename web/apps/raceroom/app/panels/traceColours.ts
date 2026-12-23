import { SERIES_COLOURS } from '@race-intelligence/shared/chart/colours.ts';

/**
 * One colour per channel, for the canvas painters and the legends beside them.
 *
 * In one module so the throttle line and the throttle bar cannot drift into two different greens,
 * which would read as two different measurements. The axis, grid and window colours are shared by
 * every app and live in `chart/colours.ts`.
 */
export const TRACE_COLOURS = {
  throttle: '#3ddc84',
  brake: '#ff5c5c',
  clutch: '#ffc35c',
  steering: '#5aa9ff',

  // Speed, gear and RPM each carry their own units and so their own
  // scale, which is exactly why they need their own hues too: four lines sharing an axis are told
  // apart by position, and three that do not share one can only be told apart by colour.
  speed: '#e8eaf0',
  gear: '#b388ff',
  rpm: '#ff9f45',

  // The assist markers, drawn as a baseline near the foot of the plot rather than as a channel.
  // Deliberately quieter than any measured line: an assist intervening is context for the pedal
  // trace above it, not a reading competing with it.
  abs: '#7dd3fc',
  tractionControl: '#fbbf6e',
} as const;

/**
 * The tread heatmap's scale, coldest to hottest.
 *
 * Blue through green to red, because the reading it encodes is one an engineer already thinks about
 * in those terms — a cold tyre and an overheating one are the two failures, and the good state is
 * between them. A single-hue ramp would make "wrong" and "wrong in the other direction" look like
 * more and less of the same thing.
 */
export const TREAD_HEAT_COLOURS = ['#4a7fd4', '#4fd1c5', '#3ddc84', '#ffb454', '#ff5c5c'] as const;

/** One colour per wheel, in the wire's order: FL, FR, RL, RR. For the labels and the lines both. */
export const WHEEL_COLOURS = SERIES_COLOURS;
