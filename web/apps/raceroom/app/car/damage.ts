/**
 * The four damage channels RaceRoom reports, in the order a race engineer triages them.
 *
 * Engine and transmission first because they end a race; aerodynamics and suspension after,
 * because they cost lap time and can be driven around.
 */
export const DAMAGE_PARTS = [
  { key: 'damageEngine', id: 'engine', label: 'Engine' },
  { key: 'damageTransmission', id: 'gearbox', label: 'Gearbox' },
  { key: 'damageAerodynamics', id: 'aero', label: 'Aero' },
  { key: 'damageSuspension', id: 'suspension', label: 'Suspension' },
] as const;

/**
 * Turns one RaceRoom damage value into a condition fraction, or null.
 *
 * The connector turns RaceRoom's `-1` into a null before the sample leaves the collector, so an
 * unreported channel is simply absent rather than a number that reads as "destroyed".
 *
 * What is left is specific to damage. RaceRoom's scale runs the other way from the word: 1.0 is a
 * pristine component and 0.0 is a broken one. This keeps the simulator's direction and calls it
 * condition, rather than inverting into a "damage" number that would then have to be inverted back
 * to read a bar.
 */
export function toCondition(value: number | undefined): number | null {
  return value === undefined ? null : Math.min(1, value);
}
