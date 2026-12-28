import { useEffect, useState } from 'react';
import { Link } from 'react-router-dom';
import { getMfaStatus } from '../../api/mfa';
import { getFormClasses, getNoticeClasses } from '../../lib/themeClasses';

type Props = { isDark: boolean; className?: string; children?: string };

/** Asks an owner to turn on two-factor authentication. It blocks nothing, and disappears once it is on. */
export default function OwnerMfaReminder({ isDark, className = '', children = 'You own an organisation, so protect your account with two-factor authentication.' }: Props) {
  const [isOff, setIsOff] = useState(false);

  useEffect(() => {
    let isCurrent = true;
    getMfaStatus().then(({ enabledAt }) => { if (isCurrent) setIsOff(!enabledAt); }).catch(() => undefined);
    return () => { isCurrent = false; };
  }, []);

  if (!isOff) return null;
  return (
    <p className={`${getNoticeClasses(isDark)} ${className}`}>
      {children} <Link to="/account/mfa" className={getFormClasses(isDark).link}>Set up two-factor authentication</Link>
    </p>
  );
}
