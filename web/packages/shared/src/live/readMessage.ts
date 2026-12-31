import type { LiveViewMessage, TowerRow, TowerSnapshotMessage } from './contracts';

/**
 * The rows of the timing as the hub writes them: the names once, and an array of values for each car. The hub sends
 * the timing ten times a second, and with the names in every row it was too long to be compressed well.
 *
 * What is not known is null here, as leaving it out would move the values after it.
 */
export interface TowerTable {
  columns: (keyof TowerRow)[];
  rows: unknown[][];
}

/** The timing as it is sent. */
export type SentTower = Omit<TowerSnapshotMessage, 'drivers'> & { drivers: TowerTable };

/** Reads what the hub sent. The only place that knows that the timing is sent as a table. */
export function readMessage(text: string): LiveViewMessage {
  const message = JSON.parse(text) as Exclude<LiveViewMessage, TowerSnapshotMessage> | SentTower;
  return message.type === 'towerSnapshot'
    ? { ...message, drivers: rowsOf(message.drivers) }
    : message;
}

function rowsOf({ columns, rows }: TowerTable): TowerRow[] {
  return rows.map((values) => {
    if (values.length !== columns.length) {
      throw new Error(
        `A row of the timing has ${values.length} values for ${columns.length} columns.`,
      );
    }

    // Not one assignment by name after the other: objects made like that take three times the memory. What is null is
    // left out, as in every other message.
    return Object.fromEntries(
      columns.map((name, i) => [name, values[i]]).filter(([, value]) => value !== null),
    ) as unknown as TowerRow;
  });
}
