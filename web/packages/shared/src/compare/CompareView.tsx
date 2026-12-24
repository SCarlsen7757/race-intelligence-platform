import { useCallback, useMemo, useState } from 'react';
import type { Loss } from '../lap/losses';
import { trackLabel } from '../sessions/trackLabel';
import { ReplayButton } from '../replay/ReplayButton';
import { sessionTypeName, useSim } from '../sim/sim';
import { Page } from '../ui/Page';
import {
  around,
  defaultLap,
  defaultReference,
  disagreement,
  fastestLap,
  findLosses,
  lapEntries,
  readPart,
  writePart,
  type CompareChange,
  type CompareSearch,
  type LapEntry,
  type Part,
} from './comparison';
import { LapPicker } from './LapPicker';
import { LapTable } from './LapTable';
import { timeLost } from './lapTrace';
import { LossList, Measures } from './Measures';
import type { StoredSessionData } from './storedSession';
import type { LapTrace, SimLaps } from './simLaps';
import { createTrack, type Track } from './track';
import { TraceStack } from './TraceStack';
import { useLapTraces } from './useLapTraces';
import { useOtherSessions, useReferenceSession } from './useOtherSessions';

interface CompareViewProps extends StoredSessionData {
  search: CompareSearch;
  /** Changes the address, so that a link shows what is on screen. What is undefined is taken out. */
  onSearch: (change: CompareChange) => void;
}

/** One stored session: any two laps on top of each other, and where the time between them went. */
export function CompareView(props: CompareViewProps) {
  const sim = useSim();
  const { session } = props;

  return (
    <Page
      title={trackLabel(session.trackName, session.layoutName)}
      details={[
        sessionTypeName(sim, session.sessionType),
        session.carName,
        session.playerName ?? session.driverName ?? 'Unknown driver',
        session.driverMismatch ? 'account not linked to the uploader' : undefined,
      ]
        .filter((part) => part !== undefined)
        .join(', ')}
      guide="compare"
      links={props.sampledLapNumbers.length > 0 && <ReplayButton sessionId={session.sessionId} />}
    >
      {props.sampledLapNumbers.length === 0 ? (
        <p className="compare__state">No telemetry stored</p>
      ) : (
        <Comparison {...props} />
      )}
    </Page>
  );
}

const NO_LAPS: readonly number[] = [];
const NO_LOSSES: readonly Loss[] = [];

const lapWithNumber = (laps: readonly LapEntry[], number: number | undefined): LapEntry | null =>
  laps.find((lap) => lap.recorded && lap.number === number) ?? null;

/** Where the lap lost and won time. */
function useDifference(
  sim: SimLaps,
  track: Track,
  lap: LapTrace | null,
  reference: LapTrace | null,
) {
  const delta = useMemo(
    () => (lap === null || reference === null ? null : timeLost(lap, reference)),
    [lap, reference],
  );
  const losses = useMemo(
    () =>
      delta === null || reference === null ? NO_LOSSES : findLosses(sim, track, delta, reference),
    [sim, track, delta, reference],
  );
  const sectors = useMemo(() => (lap === null ? [] : sim.sectors(lap)), [sim, lap]);

  return { delta, losses, sectors };
}

function Comparison({ session, laps, sampledLapNumbers, search, onSearch }: CompareViewProps) {
  const sim = useSim();
  const track = useMemo(
    () => createTrack(session.layoutLengthMeters),
    [session.layoutLengthMeters],
  );
  const entries = useMemo(() => lapEntries(laps, sampledLapNumbers), [laps, sampledLapNumbers]);
  const lap = lapWithNumber(entries, search.lap) ?? defaultLap(entries);

  const otherSessions = useOtherSessions(session);
  const isOther = search.refSession !== undefined && search.refSession !== session.sessionId;
  const answer = useReferenceSession(isOther ? search.refSession : undefined, session.layoutId);
  const other = answer === 'failed' ? null : answer;
  const referenceLaps = !isOther ? entries : (other?.laps ?? []);
  const chosen = lapWithNumber(referenceLaps, search.ref);
  const reference = isOther
    ? (chosen ?? fastestLap(referenceLaps.filter((entry) => entry.recorded)))
    : chosen !== null && chosen !== lap
      ? chosen
      : defaultReference(entries, lap);

  const own = useLapTraces({
    sessionId: session.sessionId,
    recorded: sampledLapNumbers,
    sim: sim.laps,
    track,
    everything: true,
    lap: lap?.number,
    reference: isOther ? undefined : reference?.number,
  });
  const others = useLapTraces({
    sessionId: other?.id ?? null,
    recorded: other?.recorded ?? NO_LAPS,
    sim: sim.laps,
    track,
    everything: false,
    lap: reference?.number,
  });
  const source = isOther ? others : own;
  const trace = lap === null ? undefined : own.traces.get(lap.number);
  const referenceTrace = reference === null ? null : (source.traces.get(reference.number) ?? null);

  const { delta, losses, sectors } = useDifference(sim.laps, track, trace ?? null, referenceTrace);

  /** The last part marked here. The address gets it a moment later, when it is final. */
  const [draft, setDraft] = useState<Part | null>(null);
  const [zoom, setZoom] = useState<Part | null>(null);
  const marked = readPart(track, search.part);
  const part = draft ?? marked ?? (losses[0] === undefined ? null : [losses[0].from, losses[0].to]);
  const view = useMemo((): Part => zoom ?? [0, track.end], [zoom, track]);

  const selectLap = useCallback((number: number) => onSearch({ lap: number }), [onSearch]);
  /** Names both laps, so that a link to a place does not depend on what the defaults become. */
  const markPart = (next: Part) =>
    onSearch({ lap: lap?.number, ref: reference?.number, part: writePart(track, next) });

  const finishPart = () => {
    if (draft !== null && writePart(track, draft) !== search.part) {
      markPart(draft);
    }
  };
  const selectLoss = (loss: Loss) => {
    const next: Part = [loss.from, loss.to];
    setDraft(next);
    markPart(next);
    if (zoom !== null && (loss.from < zoom[0] || loss.to > zoom[1])) {
      setZoom(around(track, next));
    }
  };
  const toggleZoom = () => {
    if (zoom !== null || part === null) {
      setZoom(null);
    } else {
      setZoom(around(track, part));
      // What is zoomed in on stays marked when another lap is chosen.
      markPart(part);
    }
  };

  const nameOf = (entry: LapEntry) => `Lap ${entry.number}`;
  const nameOfReference = (entry: LapEntry) =>
    other === null
      ? nameOf(entry)
      : `${sessionTypeName(sim, other.session.sessionType)} lap ${entry.number}`;
  const lapName = lap === null ? '' : nameOf(lap);
  const referenceName = reference === null ? null : nameOfReference(reference);
  const official =
    lap?.timeMs == null || reference?.timeMs == null
      ? null
      : (lap.timeMs - reference.timeMs) / 1000;

  const problem = (() => {
    if (own.failed || source.failed) {
      return 'The laps could not be loaded.';
    }
    if (answer === 'failed') {
      return 'The session of the reference could not be loaded.';
    }

    const refusal =
      (lap === null ? undefined : own.refused.get(lap.number)) ??
      (reference === null ? undefined : source.refused.get(reference.number));
    if (refusal !== undefined) {
      return refusal;
    }

    const unplaced =
      trace === null
        ? lapName
        : reference !== null && source.traces.get(reference.number) === null
          ? referenceName
          : null;

    return unplaced === null ? null : `${unplaced} has no positions, so it cannot be compared.`;
  })();
  const loading =
    problem === null &&
    (trace === undefined ||
      (isOther && other === null) ||
      (reference !== null && referenceTrace === null));

  return (
    <div className="compare">
      <LapPicker
        laps={entries}
        lap={lap}
        onLap={selectLap}
        referenceLaps={referenceLaps}
        reference={reference}
        lapName={nameOf}
        referenceLapName={nameOfReference}
        onReference={(number) => onSearch({ ref: number })}
        fromOtherSession={isOther}
        referenceSession={other?.session ?? null}
        otherSessions={otherSessions}
        onReferenceSession={(id) => onSearch({ refSession: id ?? undefined, ref: undefined })}
        total={official}
        sampled={delta === null ? null : disagreement(official, delta)}
      />

      <div className="compare__state" role="status">
        {loading && <p>Loading laps…</p>}
        {problem !== null && <p>{problem}</p>}
        {(own.failed || source.failed) && (
          <button
            type="button"
            className="button"
            onClick={() => {
              own.retry();
              others.retry();
            }}
          >
            Try again
          </button>
        )}
      </div>

      {trace != null && (
        <>
          <div className="compare__traces">
            <TraceStack
              track={track}
              rows={sim.laps.rows.filter(({ alone }) => alone !== true)}
              lap={trace}
              lapName={lapName}
              reference={referenceTrace}
              referenceName={referenceName}
              delta={delta}
              sectors={sectors}
              losses={losses}
              part={part}
              view={view}
              onPart={setDraft}
              onPartDone={finishPart}
              onLoss={selectLoss}
              onZoom={toggleZoom}
              onEscape={() => setZoom(null)}
            />
          </div>
          <div className="compare__details">
            <div>
              {delta !== null && (
                <LossList track={track} losses={losses} part={part} onLoss={selectLoss} />
              )}
              {(part !== null || zoom !== null) && (
                <button type="button" className="button" onClick={toggleZoom}>
                  {zoom === null ? 'Zoom' : 'Whole lap'}
                </button>
              )}
            </div>
            {part !== null && (
              <Measures
                track={track}
                measures={sim.laps.measures}
                part={part}
                lap={trace}
                lapName={lapName}
                reference={referenceTrace}
                referenceName={referenceName}
              />
            )}
          </div>
        </>
      )}

      <LapTable
        track={track}
        part={part}
        laps={entries}
        selected={lap?.number ?? null}
        reference={isOther ? null : (reference?.number ?? null)}
        referenceName={referenceName}
        referenceTrace={referenceTrace}
        loaded={own.traces}
        refused={own.refused}
        onSelect={selectLap}
      />
    </div>
  );
}
