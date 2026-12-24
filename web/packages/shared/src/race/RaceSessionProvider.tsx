import { useMemo, useState, type ReactNode } from 'react';
import { createTrack } from '../compare/track';
import type { SessionStateMessage, TowerRow } from '../live/contracts';
import { useLapHistory, useLive } from '../live/useLive';
import { useSim } from '../sim/sim';
import { lapsToGo, lapsToLine, type RaceEnd } from './lapsToGo';
import { carClasses, shortNames } from './names';
import type { RaceState } from './RaceTracker';
import { rejoin } from './rejoin';
import { followRunningLap } from './runningLap';
import { RaceSessionContext } from './session';
import { standings } from './standings';
import { usualLoss } from './stopLoss';

interface RaceSessionProviderProps {
  rows: readonly TowerRow[];
  race: RaceState;
  state: SessionStateMessage | null;
  end: RaceEnd | null;
  isRace: boolean;
  selected: string;
  telemetry: boolean;
  stale: boolean;
  select: (driverKey: string) => void;
  children: ReactNode;
}

/** Works out what the charts of a live session share. */
export function RaceSessionProvider(props: RaceSessionProviderProps) {
  const { rows, race, state, end, isRace, selected, telemetry, stale, select, children } = props;
  const table = standings(rows, race);
  const driver = table.find(({ row }) => row.driverKey === selected);
  const { names, classes } = useField(rows);
  const laps = useLapHistory(selected)?.laps ?? [];
  const runningLap = useRunningLap(selected, telemetry, state?.layoutLengthMeters ?? undefined);

  const [typed, type] = useState('');
  const measured = usualLoss(race.stops, driver?.row.simCarClassId ?? null);
  const lossSeconds = typed === '' ? (measured?.seconds ?? null) : Number(typed);
  // After the flag there is no stop to plan, and the finished cars are not there to compare with.
  const possible = isRace && !race.flagged;

  return (
    <RaceSessionContext
      value={{
        race,
        state,
        isRace,
        stale,
        standings: table,
        names,
        classes,
        selected,
        select,
        driver,
        telemetry,
        laps,
        runningLap,
        end,
        lapsToGo: race.flagged
          ? lapsToLine(driver?.car ?? null)
          : end === null
            ? null
            : lapsToGo(race.cars, selected, end),
        stop: {
          possible,
          typed,
          type,
          measured,
          lossSeconds,
          rejoin:
            possible && lossSeconds !== null ? rejoin(race.cars, selected, lossSeconds) : null,
        },
      }}
    >
      {children}
    </RaceSessionContext>
  );
}

/** Names and classes. Only who is in the session decides these, and not how they are doing. */
function useField(rows: readonly TowerRow[]) {
  const field = rows
    .map((row) => `${row.driverKey}\t${row.displayName}\t${row.simCarClassId ?? ''}`)
    .sort()
    .join('\n');

  return useMemo(() => {
    const cars = field.split('\n').map((line) => {
      const [driverKey = '', displayName = '', classId = ''] = line.split('\t');
      return { driverKey, displayName, simCarClassId: classId === '' ? null : classId };
    });

    return { names: shortNames(cars), classes: carClasses(cars) };
  }, [field]);
}

function useRunningLap(driverKey: string, telemetry: boolean, lengthMeters: number | undefined) {
  const { store } = useLive();
  const sim = useSim().laps;
  const track = useMemo(() => createTrack(lengthMeters), [lengthMeters]);

  return useMemo(
    () => (telemetry ? followRunningLap(store, driverKey, sim, track) : null),
    [telemetry, store, driverKey, sim, track],
  );
}
