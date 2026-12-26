import { useSimBase } from '../sim/sim';
import { Picture } from '../ui/Picture';

/** The layout before its name. The place for it is always there, so that the names are in line. */
export function TrackPicture({ layoutId }: { layoutId: string | null | undefined }) {
  const { pictures } = useSimBase();
  const layout = layoutId == null ? null : pictures.layout(layoutId);

  return (
    <span className="track-picture">
      <Picture src={layout?.small ?? null} className="track-picture__layout" lazy />
    </span>
  );
}
