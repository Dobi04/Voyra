import { useEffect, useState } from 'react';
import { getMfaStatus } from '../api/mfa';

/** Whether two-factor authentication is off. After a failed request it says no, because the API checks it anyway. */
export function useMfaStatus() {
  const [isOff, setIsOff] = useState<boolean | null>(null);

  useEffect(() => {
    let isCurrent = true;
    getMfaStatus()
      .then(({ enabledAt }) => { if (isCurrent) setIsOff(!enabledAt); })
      .catch(() => { if (isCurrent) setIsOff(false); });
    return () => { isCurrent = false; };
  }, []);

  return { isLoading: isOff === null, isOff: isOff === true };
}
