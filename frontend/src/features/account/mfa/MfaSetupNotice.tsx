import { Link } from 'react-router-dom';
import { useAuth } from '../../../hooks/useAuth';
import { getFormClasses, getNoticeClasses } from '../../../lib/themeClasses';

/** Tells an administrator or owner why nothing else opens, and what they can do instead. */
export default function MfaSetupNotice({ isDark }: { isDark: boolean }) {
  const classes = getFormClasses(isDark);
  const { logout } = useAuth();

  return (
    <div className={getNoticeClasses(isDark)}>
      <h2 className={`font-bold ${classes.title}`}>Set this up to continue</h2>
      <p className="mt-1">Administrators and owners of organisations need two-factor authentication. Everything else opens again as soon as you turn it on.</p>
      <p className="mt-2">The code does not arrive? Check your spam folder, and send another one after a minute. If that does not help, contact an administrator.</p>
      <div className="mt-3 flex flex-wrap items-center gap-x-5 gap-y-2">
        <button type="button" onClick={() => void logout()} className={classes.link}>Log out</button>
        <Link to="/account/delete" className={classes.link}>Delete my account instead</Link>
      </div>
    </div>
  );
}
