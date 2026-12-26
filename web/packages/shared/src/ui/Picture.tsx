import { useLayoutEffect, useRef, useState } from 'react';

interface PictureProps {
  /** Null when there is none, and then nothing is drawn. */
  src: string | null;
  /** The same one for a screen with twice as many pixels. */
  large?: string | null;
  className?: string;
  /** What it shows, when that is not in words beside it. */
  alt?: string;
  /** For a list, where most of them are further down. */
  lazy?: boolean;
}

/**
 * A picture from the game's own site. The stylesheet gives it a size, so nothing moves when it comes. One that
 * cannot be loaded goes away, because what it shows is in words as well.
 */
export function Picture({ src, large = null, className, alt = '', lazy = false }: PictureProps) {
  const picture = useRef<HTMLImageElement>(null);
  const [failed, setFailed] = useState<string | null>(null);
  useLayoutEffect(() => {
    // It can fail before React listens, when the server has written the page.
    const { complete, naturalWidth, src: address } = picture.current ?? {};
    if (complete === true && naturalWidth === 0 && address !== '') {
      setFailed(src);
    }
  }, [src]);
  if (src === null || failed === src) {
    return null;
  }

  return (
    <img
      ref={picture}
      // Without it, the old one would stay until the new one is there.
      key={src}
      className={className}
      src={src}
      {...(large !== null && { srcSet: `${src}, ${large} 2x` })}
      alt={alt}
      loading={lazy ? 'lazy' : 'eager'}
      // The data comes first.
      fetchPriority="low"
      decoding="async"
      onError={() => setFailed(src)}
    />
  );
}
