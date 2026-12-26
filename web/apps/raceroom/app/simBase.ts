import type { SimBase, SimPictures } from '@race-intelligence/shared/sim/sim.ts';
import { classGroups } from './classGroups';
import { CAR_CLASSES, MANUFACTURERS } from './names.gen';

/**
 * What RaceRoom's developer gives as the address of a picture. An id is enough, because no two things have the same
 * one. It leads to another host, so both are in the content policy in headers.mjs.
 */
const pictureOf = (id: string | number | undefined, size: 'thumb' | 'small') =>
  // What the game does not know is -1.
  /^[1-9]\d*$/.test(String(id))
    ? `https://game.raceroom.com/store/image_redirect?id=${id}&size=${size}`
    : null;

/** What the connector sends about the car, as `RaceRoomVehicleDetails`. */
interface Details {
  readonly vehicle?: { readonly liveryId?: number; readonly manufacturerId?: number };
}

const pictures: SimPictures = {
  carClass: (id) => pictureOf(id, 'thumb'),
  layout: (id) => {
    const [small, large] = [pictureOf(id, 'thumb'), pictureOf(id, 'small')];
    return small === null || large === null ? null : { small, large };
  },
  livery: (id) => pictureOf(id, 'small'),
  recorded: (details) => {
    const { vehicle } = (details ?? {}) as Details;
    return {
      livery: pictureOf(vehicle?.liveryId, 'small'),
      manufacturer: {
        logo: pictureOf(vehicle?.manufacturerId, 'thumb'),
        name: MANUFACTURERS.get(String(vehicle?.manufacturerId)),
      },
    };
  },
};

/** RaceRoom, as far as a page without its charts needs it. */
export const RACEROOM_BASE: SimBase = {
  gameKey: 'raceroom',
  name: 'RaceRoom',
  // RaceRoom's own `session_type` codes, where 0 is practice.
  sessionTypeNames: ['Practice', 'Qualifying', 'Race', 'Warmup'],
  raceSessionType: 2,
  carClassName: (id) => CAR_CLASSES.get(id),
  carClassGroup: classGroups(globalThis.__RIP_CONFIG__?.carClasses ?? __CAR_CLASSES__),
  pictures,
  loadGuidePanel: async () => (await import('./RaceRoomGuide')).RaceRoomGuide,
};
