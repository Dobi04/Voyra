import { Link } from 'react-router-dom';
import { useGoogleEnabled } from '../../../hooks/useGoogleEnabled';
import { getFormClasses } from '../../../lib/themeClasses';

/** Whether Google is connected, with a link to its settings. Hidden when it is neither connected nor configured. */
export default function GoogleCard({ isDark, connectedAt }: { isDark: boolean; connectedAt: string | null }) {
  const isEnabled = useGoogleEnabled();
  const classes = getFormClasses(isDark);
  if (!isEnabled && !connectedAt) return null;

  return (
    <li className={`rounded-2xl border p-4 ${isDark ? 'border-slate-700' : 'border-slate-200'}`}>
      <div className="flex items-start justify-between gap-3">
        <h3 className={`text-sm font-bold ${classes.title}`}>Google account</h3>
        <span className={classes.badge}>{connectedAt ? 'Connected' : 'Not connected'}</span>
      </div>
      <p className={`mt-2 text-sm leading-6 ${classes.text}`}>Sign in with Google instead of your password.</p>
      <Link to="/account/google" className={`mt-3 inline-block ${classes.secondaryButton}`}>{connectedAt ? 'Manage Google' : 'Connect Google'}</Link>
    </li>
  );
}
