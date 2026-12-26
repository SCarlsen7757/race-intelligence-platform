import { useState } from 'react';

interface PictureProps {
  /** Null when there is none, and then nothing is drawn. */
  src: string | null;
  /** The same one for a screen with twice as many pixels. */
  large?: string | null;
  className?: string;
  /** What it shows, when that is not in words beside it. Also said when the mouse is on it. */
  alt?: string;
  /** For a list, where most of them are further down. */
  lazy?: boolean;
}

/**
 * A picture from the game's own site. The stylesheet gives it a size, so nothing moves when it comes. One that
 * cannot be loaded goes away, because what it shows is in words as well.
 */
export function Picture({ src, ...picture }: PictureProps) {
  // Another one starts afresh. Without the key, the old one would also stay until the new one is there.
  return src !== null && <Loading key={src} src={src} {...picture} />;
}

function Loading({
  src,
  large = null,
  className,
  alt = '',
  lazy = false,
}: PictureProps & { src: string }) {
  const [failed, setFailed] = useState(false);

  return (
    !failed && (
      <img
        className={className}
        src={src}
        {...(large !== null && { srcSet: `${src}, ${large} 2x` })}
        alt={alt}
        {...(alt !== '' && { title: alt })}
        loading={lazy ? 'lazy' : 'eager'}
        // The data comes first.
        fetchPriority="low"
        decoding="async"
        onError={() => setFailed(true)}
      />
    )
  );
}
