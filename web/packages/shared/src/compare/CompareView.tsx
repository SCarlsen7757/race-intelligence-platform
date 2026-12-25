import { useCallback, useMemo, useRef, useState } from 'react';
import type { Loss } from '../lap/losses';
import { useSim } from '../sim/sim';
import {
  around,
  disagreement,
  findLosses,
  readPart,
  writePart,
  type CompareChange,
  type CompareSearch,
  type Part,
} from './comparison';
import { ComparedPicker, nameOf, nameOfReference, officialDifference } from './ComparedPicker';
import { Cursor } from './cursor';
import { ExportButton, exportKey } from './ExportButton';
import { contentOfSet } from './lapsCsv';
import { LapTable } from './LapTable';
import { timeLost } from './lapTrace';
import { LossList, Measures } from './Measures';
import type { LapTrace, SimLaps } from './simLaps';
import type { StoredSessionData } from './storedSession';
import type { Track } from './track';
import { TraceStack } from './TraceStack';
import { TrackMap } from './TrackMap';
import { useCircuit } from './useCircuit';
import { MomentsLabel } from './MomentsLabel';
import { useMoments } from './useMoments';
import { useSettledCorners } from './useSettledCorners';
import type { ComparedLaps } from './useComparedLaps';
import { SetPicker } from './SetPicker';
import { findSet, useTraceSet } from './useTraceSet';

interface CompareViewProps {
  data: StoredSessionData;
  compared: ComparedLaps;
  search: CompareSearch;
  /** Changes the address, so that a link shows what is on screen. What is undefined is taken out. */
  onSearch: (change: CompareChange) => void;
}

const NO_LOSSES: readonly Loss[] = [];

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

/** Any two laps on top of each other, and where the time between them went. */
export function CompareView({ data, compared, search, onSearch }: CompareViewProps) {
  const sim = useSim();
  const { session } = data;
  const { track, entries, lap, lapFrom, isOther, other, reference, own, source } = compared;
  const trace = lap === null ? undefined : own.traces.get(lap.number);
  const referenceTrace = reference === null ? null : (source.traces.get(reference.number) ?? null);

  const set = findSet(sim.laps, search.traces);
  const shown = useTraceSet(
    set,
    track,
    { of: data, number: lap?.number, trace: trace ?? null },
    {
      of: isOther ? (other?.data ?? null) : data,
      number: reference?.number,
      trace: referenceTrace,
    },
  );

  const circuit = useCircuit(sim.laps, track, session.recordings[0]!.recordingId);
  const corners = useSettledCorners(compared);
  const found = useMoments(lapFrom?.recordingId ?? null, lap?.number, search);
  const [cursor] = useState(() => new Cursor());
  const { delta, losses, sectors } = useDifference(sim.laps, track, trace ?? null, referenceTrace);

  /** The last part marked here. The address gets it a moment later, when it is final. */
  const [draft, setDraft] = useState<Part | null>(null);
  /** The same, for when the button is let go before React has shown it. */
  const latest = useRef<Part | null>(null);
  const [zoom, setZoom] = useState<Part | null>(null);
  const marked = readPart(track, search.part);
  const part = draft ?? marked ?? (losses[0] === undefined ? null : [losses[0].from, losses[0].to]);
  const view = useMemo((): Part => zoom ?? [0, track.end], [zoom, track]);

  const selectLap = useCallback((number: number) => onSearch({ lap: number }), [onSearch]);
  /** Names both laps, so that a link to a place does not depend on what the defaults become. */
  const markPart = (next: Part) =>
    onSearch({
      lap: lap?.number,
      // The one that was asked for stays, while its session is loading.
      ref: reference?.number ?? search.ref,
      part: writePart(track, next),
    });

  /** Moves the zoom, when it is somewhere else. */
  const showPart = (next: Part) => {
    if (zoom !== null && (next[0] < zoom[0] || next[1] > zoom[1])) {
      setZoom(around(track, next));
    }
  };

  const drawPart = (next: Part) => {
    latest.current = next;
    setDraft(next);
  };
  const finishPart = () => {
    const { current } = latest;
    if (current !== null && writePart(track, current) !== search.part) {
      markPart(current);
      showPart(current);
    }
  };
  const selectLoss = (loss: Loss) => {
    const next: Part = [loss.from, loss.to];
    drawPart(next);
    markPart(next);
    showPart(next);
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

  const lapName = lap === null ? '' : nameOf(lap);
  const referenceName = reference === null ? null : nameOfReference(sim, data, compared, reference);
  const official = officialDifference(compared);

  const problem = (() => {
    if (own.failed || source.failed) {
      return 'The laps could not be loaded.';
    }
    if (compared.otherProblem !== null) {
      return compared.otherProblem;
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
      <ComparedPicker
        data={data}
        compared={compared}
        sampled={delta === null ? null : disagreement(official, delta)}
        onSearch={onSearch}
      >
        <MomentsLabel marked={found} onSearch={onSearch} />
        <SetPicker laps={sim.laps} set={set} onSet={(traces) => onSearch({ traces })} />
        <ExportButton
          key={exportKey(compared)}
          session={session}
          compared={compared}
          content={contentOfSet(sim.laps, set)}
        />
      </ComparedPicker>

      <div className="compare__state" role="status">
        {loading && <p>Loading laps…</p>}
        {problem !== null && <p>{problem}</p>}
        {(own.failed || source.failed || compared.otherFailed) && (
          <button type="button" className="button" onClick={compared.retry}>
            Try again
          </button>
        )}
      </div>

      {trace != null && (
        <>
          <div className="compare__traces">
            <TraceStack
              track={track}
              rows={set.rows}
              lap={shown.lap ?? trace}
              lapName={lapName}
              reference={shown.reference}
              referenceName={referenceName}
              comparing={reference !== null || (isOther && other === null)}
              delta={delta}
              sectors={sectors}
              losses={losses}
              moments={found.moments}
              part={part}
              view={view}
              cursor={cursor}
              onPart={drawPart}
              onPartDone={finishPart}
              onLoss={selectLoss}
              onZoom={toggleZoom}
              onEscape={() => setZoom(null)}
            />
            {shown.problem !== null && (
              <div className="compare__state" role="status">
                <p>{shown.problem}</p>
                {shown.failed && (
                  <button type="button" className="button" onClick={shown.retry}>
                    Try again
                  </button>
                )}
              </div>
            )}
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

      <div className="compare__side">
        <TrackMap
          track={track}
          circuit={circuit}
          colour={search.map}
          onColour={(map) => onSearch({ map })}
          lap={trace ?? null}
          delta={delta}
          corners={corners}
          losses={losses}
          moments={found.moments}
          part={part}
          cursor={cursor}
          onPart={drawPart}
          onPartDone={finishPart}
          onLoss={selectLoss}
        />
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
    </div>
  );
}
