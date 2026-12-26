import { useSimBase } from '../sim/sim';
import { Picture } from '../ui/Picture';

/** What a car is called, with the logo of who made it. The details are those of a recording. */
export function CarName({ name, details }: { name: string; details: unknown }) {
  const { manufacturer } = useSimBase().pictures.recorded(details);

  return (
    <span className="car-name">
      <Picture src={manufacturer} className="maker-logo" lazy />
      {name}
    </span>
  );
}
