import { useEffect, useRef } from 'react';

/**
 * For the heading of what somebody has just gone to. What they pressed can be gone, and the keyboard would
 * begin at the top again without anything being read out. `times` is how often they went there, or whether.
 */
export function useArrival(times: number | boolean) {
  const heading = useRef<HTMLHeadingElement>(null);
  useEffect(() => {
    if (Number(times) > 0) {
      // It is not there while a driver is being renamed.
      heading.current?.focus();
    }
  }, [times]);

  return heading;
}
