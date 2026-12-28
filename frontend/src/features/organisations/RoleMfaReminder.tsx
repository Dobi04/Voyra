import { Link } from 'react-router-dom';
import { MFA_SETUP_PATH } from '../../lib/mfaSetup';
import { getFormClasses, getNoticeClasses } from '../../lib/themeClasses';

/** Shown with every organisation where the user's own role waits for two-factor authentication. It cannot be closed. */
export default function RoleMfaReminder({ isDark, className = '' }: { isDark: boolean; className?: string }) {
  return (
    <p className={`${getNoticeClasses(isDark)} ${className}`}>
      Your Manager role works only with two-factor authentication. Until you turn it on, you can do the same as a participant.{' '}
      <Link to={MFA_SETUP_PATH} className={getFormClasses(isDark).link}>Set up two-factor authentication</Link>
    </p>
  );
}
