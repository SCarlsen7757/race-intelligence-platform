import { MaybeButton } from '../ui/MaybeButton';
import { useState } from 'react';
import { fetchLapsTelemetry, ReadApiError } from '../history/client';
import { download } from '../ui/download';
import { channelsOf, lapsCsv, type CsvContent } from './lapsCsv';
import type { StoredSessionData } from './storedSession';
import type { ComparedLaps } from './useComparedLaps';

/** Excel reads the file as something else than UTF-8 without it, and the units have signs. */
const UTF8_MARK = '\uFEFF';

const fileName = (parts: readonly string[]) =>
  `${parts
    .join(' ')
    .toLowerCase()
    .replace(/[^\p{L}\p{N}]+/gu, '-')
    .replace(/^-|-$/g, '')}.csv`;

/** For the button's `key`, so that a problem with some laps is not said of others. */
export const exportKey = ({ lap, reference, other }: ComparedLaps) =>
  `${lap?.number} ${other?.id} ${reference?.number}`;

/** Saves the laps on screen with these channels as a file. */
export function ExportButton({
  data,
  compared: { track, lap, lapFrom, reference, referenceFrom, isOther, other, otherProblem },
  content,
}: {
  data: StoredSessionData;
  compared: ComparedLaps;
  content: CsvContent;
}) {
  const [state, setState] = useState<'ready' | 'busy' | { readonly problem: string }>('ready');
  if (lap === null || content.columns.length === 0) {
    return null;
  }

  const chosen = [
    { of: data, from: lapFrom, number: lap.number },
    { of: other?.data ?? data, from: referenceFrom, number: reference?.number ?? 0 },
  ].flatMap(({ from, ...rest }) => (from === null ? [] : [{ from, ...rest }]));

  const save = async () => {
    setState('busy');
    try {
      const channels = channelsOf(content);
      const laps = await Promise.all(
        chosen.map(async ({ of, from, number }) => {
          const { laps: found } = await fetchLapsTelemetry(from.recordingId, [number], channels);
          return found.map((samples) => ({
            sessionStart: of.session.startedAtUtc,
            driver: of.driver?.displayName ?? '',
            simDriverId: from.simDriverId,
            samples,
          }));
        }),
      );
      const name = fileName([
        data.session.trackName ?? '',
        data.session.layoutName ?? '',
        ...chosen.map(({ number }) => `lap ${number}`),
      ]);
      download(name, 'text/csv', UTF8_MARK + lapsCsv(track, content, laps.flat()));
      setState('ready');
    } catch (cause) {
      const isRefused = cause instanceof ReadApiError && cause.status < 500;
      setState({ problem: isRefused ? cause.message : 'The laps could not be exported.' });
    }
  };

  return (
    <div className="lap-picker__set">
      <span role="status">{typeof state === 'object' && state.problem}</span>
      <MaybeButton
        className="button"
        isPossible={state !== 'busy' && !(isOther && other === null && otherProblem === null)}
        onClick={() => void save()}
      >
        {state === 'busy' ? 'Exporting…' : 'Export CSV'}
      </MaybeButton>
    </div>
  );
}
