import { useSimBase } from '../sim/sim';
import { Picture } from '../ui/Picture';

/** What a car is called, with the logo of who made it. The details are those of a recording. */
export function CarName({ name, details }: { name: string; details: unknown }) {
  const { logo, name: maker = '' } = useSimBase().pictures.recorded(details).manufacturer;

  // The name of a car mostly begins with it, and then the logo has nothing to add for a screen reader.
  const isNamed = name.toLowerCase().includes(maker.toLowerCase());

  return (
    <span className="car-name">
      <Picture src={logo} className="maker-logo" alt={isNamed ? '' : maker} lazy />
      {name}
    </span>
  );
}
