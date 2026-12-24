import { formatClock } from '../format/format';
import type { ReplayStatus } from './client';

const SPEEDS = [1, 2, 4];

interface ReplayControlsProps {
  status: ReplayStatus;
  onChange: (change: { paused?: boolean; speed?: number }) => void;
}

/** What everybody who watches a replay can do with it. There is no going back. */
export function ReplayControls({ status, onChange }: ReplayControlsProps) {
  const paused = status.state === 'Paused';

  return (
    <div className="replay" role="group" aria-label="Replay">
      <button type="button" className="button" onClick={() => onChange({ paused: !paused })}>
        {paused ? 'Play' : 'Pause'}
      </button>
      {SPEEDS.map((speed) => (
        <button
          key={speed}
          type="button"
          className="button"
          aria-pressed={status.speed === speed}
          onClick={() => onChange({ speed })}
        >
          {speed}×
        </button>
      ))}
      <span>
        {formatClock(status.positionSeconds)} of {formatClock(status.durationSeconds)}
      </span>
    </div>
  );
}
