import { Link } from 'react-router-dom';
import { MFA_SETUP_PATH } from '../../lib/mfaSetup';
import { getFormClasses, getNoticeClasses } from '../../lib/themeClasses';

/** Says that nobody becomes an owner without two-factor authentication. The text says what to do next. */
export default function OwnerMfaNotice({ isDark, children }: { isDark: boolean; children: string }) {
  return (
    <p className={getNoticeClasses(isDark)}>
      Owners need two-factor authentication. {children}{' '}
      <Link to={MFA_SETUP_PATH} className={getFormClasses(isDark).link}>Set up two-factor authentication</Link>
    </p>
  );
}
