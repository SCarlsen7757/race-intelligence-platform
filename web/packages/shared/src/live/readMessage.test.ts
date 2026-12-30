import { describe, expect, it } from 'vitest';
import { readMessage } from './readMessage';
import example from './towerSnapshot.gen.json';

/** The example is written by the tests of the hub, with the message as it is sent and the rows that went into it. */
describe('readMessage', () => {
  it('makes the rows of the hub from its table, and leaves out what is not known', () => {
    const message = readMessage(JSON.stringify(example.message));

    // Strict, so that a field that is there without a value is not the same as one that is left out.
    expect(message).toStrictEqual({ ...example.message, drivers: example.rows });
    expect(example.rows).toHaveLength(3);
    expect(example.rows[2]).not.toHaveProperty('bestLapMs');
  });

  it('does not touch the other messages', () => {
    const history = {
      type: 'lapHistory',
      roomId: 'room-1',
      driverKey: '7',
      laps: [{ lapNumber: 1, sectorMs: [30_000, null, null] }],
      truncated: false,
    };

    expect(readMessage(JSON.stringify(history))).toStrictEqual(history);
  });
});
