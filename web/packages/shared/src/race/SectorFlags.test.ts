import { describe, expect, it } from 'vitest';
import { SectorFlags } from './SectorFlags';

const sectors = (...yellow: (boolean | null)[]) =>
  yellow.map((value, i) => ({ start: i / yellow.length, yellow: value }));

const seen = (flags: SectorFlags, at: number, ...yellow: (boolean | null)[]) =>
  flags.push(at, sectors(...yellow)).map(({ number, flag }) => `${flag} S${number}`);

describe('the flags of the sectors', () => {
  it('turns green for three seconds when a yellow clears', () => {
    const flags = new SectorFlags();

    expect(seen(flags, 0, false, false, false)).toEqual([]);
    expect(seen(flags, 10, false, true, false)).toEqual(['yellow S2']);
    expect(seen(flags, 20, true, true, false)).toEqual(['yellow S1', 'yellow S2']);
    expect(seen(flags, 21, true, false, false)).toEqual(['yellow S1', 'green S2']);
    expect(seen(flags, 23.9, true, false, false)).toEqual(['yellow S1', 'green S2']);
    expect(seen(flags, 24, true, false, false)).toEqual(['yellow S1']);
  });

  it('goes straight back to yellow', () => {
    const flags = new SectorFlags();
    seen(flags, 0, true);
    seen(flags, 1, false);

    expect(seen(flags, 2, true)).toEqual(['yellow S1']);
    expect(seen(flags, 9, false)).toEqual(['green S1']);
  });

  it('never calls a track clear because nothing is known about it any more', () => {
    const flags = new SectorFlags();
    seen(flags, 0, true, true);

    expect(seen(flags, 1, null, true)).toEqual(['yellow S2']);
    expect(seen(flags, 2, false, true)).toEqual(['yellow S2']);
    expect(flags.push(3, [])).toEqual([]);
    expect(seen(flags, 4, false, false)).toEqual([]);
  });

  it('says where a sector is, also the one that goes over the line', () => {
    const flags = new SectorFlags().push(0, [
      { start: 0.1, yellow: true },
      { start: 0.4, yellow: false },
      { start: 0.7, yellow: true },
    ]);

    expect(flags.map(({ part }) => part)).toEqual([
      { from: 0.1, to: 0.4 },
      { from: 0.7, to: 1.1 },
    ]);
  });

  it('has a flag without a place when the simulator does not say where the sectors are', () => {
    expect(new SectorFlags().push(0, [{ yellow: false }, { yellow: true }])).toEqual([
      { number: 2, flag: 'yellow', part: null },
    ]);
  });
});
