import { useState } from 'react';
import { fetchLapsTelemetry, ReadApiError } from '../history/client';
import type { StoredRecording } from '../history/contracts';
import { download } from '../ui/download';
import { channelsOf, lapsCsv, type CsvContent } from './lapsCsv';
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
  session,
  compared: { track, lap, reference, isOther, other, otherFailed },
  content,
}: {
  session: StoredRecording;
  compared: ComparedLaps;
  content: CsvContent;
}) {
  const [state, setState] = useState<'ready' | 'busy' | { readonly problem: string }>('ready');
  if (lap === null || content.columns.length === 0) {
    return null;
  }

  const referenceSession = isOther ? other?.session : session;
  const chosen = [
    { from: session, number: lap.number },
    ...(reference === null || referenceSession === undefined
      ? []
      : [{ from: referenceSession, number: reference.number }]),
  ];

  const save = async () => {
    setState('busy');
    try {
      const channels = channelsOf(content);
      const laps = await Promise.all(
        chosen.map(async ({ from, number }) => {
          const { laps: found } = await fetchLapsTelemetry(from.recordingId, [number], channels);
          return found.map((samples) => ({ sessionStart: from.startedAtUtc, samples }));
        }),
      );
      const name = fileName([
        session.trackName ?? '',
        session.layoutName ?? '',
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
      <button
        type="button"
        className="button"
        disabled={state === 'busy' || (isOther && other === null && !otherFailed)}
        onClick={() => void save()}
      >
        {state === 'busy' ? 'Exporting…' : 'Export CSV'}
      </button>
    </div>
  );
}
