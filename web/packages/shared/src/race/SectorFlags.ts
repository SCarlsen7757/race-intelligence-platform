import type { TrackSectorState } from '../live/contracts';

/** How long a sector that has cleared stays green. */
const GREEN_SECONDS = 3;

export interface SectorFlag {
  /** From 1, as in S1. */
  readonly number: number;
  readonly flag: 'yellow' | 'green';
  /** Its part of the lap, by distance. Null when the simulator does not say where the sectors are. */
  readonly part: { readonly from: number; readonly to: number } | null;
}

/** Which sectors are under yellow, and which have just cleared. */
export class SectorFlags {
  private readonly yellow = new Set<number>();
  private readonly clearedAt = new Map<number, number>();

  push(at: number, sectors: readonly TrackSectorState[]): readonly SectorFlag[] {
    const flags: SectorFlag[] = [];

    for (const [i, { yellow }] of sectors.entries()) {
      if (yellow === true) {
        this.yellow.add(i);
        this.clearedAt.delete(i);
      } else {
        // Only what was seen to clear turns green. A yellow that is no longer known about has not.
        if (yellow === false && this.yellow.has(i)) {
          this.clearedAt.set(i, at);
        }
        this.yellow.delete(i);
      }

      const cleared = this.clearedAt.get(i);
      if (
        yellow === true ||
        (yellow === false && cleared !== undefined && at - cleared < GREEN_SECONDS)
      ) {
        flags.push({
          number: i + 1,
          flag: yellow === true ? 'yellow' : 'green',
          part: partOf(sectors, i),
        });
      } else {
        this.clearedAt.delete(i);
      }
    }

    // The list itself can go away, when another collector takes over that does not have it.
    for (const i of [...this.yellow, ...this.clearedAt.keys()]) {
      if (i >= sectors.length) {
        this.yellow.delete(i);
        this.clearedAt.delete(i);
      }
    }

    return flags;
  }

  reset(): void {
    this.yellow.clear();
    this.clearedAt.clear();
  }
}

function partOf(sectors: readonly TrackSectorState[], i: number): SectorFlag['part'] {
  const from = sectors[i]!.start;
  const next = i + 1 < sectors.length ? sectors[i + 1]!.start : sectors[0]!.start;
  if (from == null || next == null) {
    return null;
  }

  return { from, to: i + 1 < sectors.length ? next : next + 1 };
}
