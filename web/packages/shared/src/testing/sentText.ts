import type { LiveViewMessage, TowerRow } from '../live/contracts';
import type { SentTower } from '../live/readMessage';

/** The text that the hub sends for a message. */
export function sentText(message: LiveViewMessage): string {
  if (message.type !== 'towerSnapshot') {
    return JSON.stringify(message);
  }

  const { drivers } = message;
  const columns = [...new Set(drivers.flatMap((row) => Object.keys(row) as (keyof TowerRow)[]))];
  const sent: SentTower = {
    ...message,
    drivers: { columns, rows: drivers.map((row) => columns.map((name) => row[name] ?? null)) },
  };
  return JSON.stringify(sent);
}
