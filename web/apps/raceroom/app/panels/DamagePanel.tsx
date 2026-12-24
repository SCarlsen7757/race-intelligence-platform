import { NOT_REPORTED } from '@race-intelligence/shared/format/format.ts';
import { DAMAGE_PARTS, toCondition } from '../car/damage';
import { useSlowFrame } from '../telemetry/hooks';
import type { SimPanelProps } from './props';

/**
 * Car damage, from the low-rate slow channel.
 *
 * Updated at roughly 1 Hz and rendered through React on purpose: damage changes on contact, not per
 * frame, and giving it its own slow channel is what keeps the 60 Hz path free of it.
 *
 * A meter is a glanceable state, not a measurement, so the bars are a fixed width rather than the
 * panel's. Four of them stretched across a full-width strip is a great deal of green to say "100%",
 * and no more legible for it — what has to be readable is the difference between fine, hurt, and
 * about to end the race.
 */
export function DamagePanel({ driverKey }: SimPanelProps) {
  const sample = useSlowFrame(driverKey)?.message.sample;

  return (
    <div className="damage">
      {DAMAGE_PARTS.map((part) => {
        const condition = toCondition(sample?.[part.key]);

        return (
          <div key={part.key} className="damage__part">
            <span className="damage__label">{part.label}</span>

            <div
              className="damage__track"
              role="meter"
              aria-label={part.label}
              aria-valuemin={0}
              aria-valuemax={100}
              {...(condition === null ? {} : { 'aria-valuenow': Math.round(condition * 100) })}
            >
              {condition !== null && (
                <div
                  className={`damage__fill ${condition < 0.5 ? 'damage__fill--critical' : ''}`}
                  style={{ width: `${condition * 100}%` }}
                />
              )}
            </div>

            <span className="damage__value">
              {condition === null ? NOT_REPORTED : `${Math.round(condition * 100)}%`}
            </span>
          </div>
        );
      })}
    </div>
  );
}
