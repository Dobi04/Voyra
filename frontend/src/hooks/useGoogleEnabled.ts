import { useEffect, useState } from 'react';
import { isGoogleEnabled } from '../api/google';

/** False until the API confirms that Google sign-in is configured. */
export function useGoogleEnabled() {
  const [isEnabled, setIsEnabled] = useState(false);

  useEffect(() => {
    let isCurrent = true;
    // Without an answer, the other ways to sign in still work.
    isGoogleEnabled().then((value) => { if (isCurrent) setIsEnabled(value); }).catch(() => undefined);
    return () => { isCurrent = false; };
  }, []);

  return isEnabled;
}
