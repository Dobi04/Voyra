import { useEffect, useState } from 'react';
import { Link } from 'react-router-dom';
import { getMfaStatus } from '../../../api/mfa';
import { getFormClasses } from '../../../lib/themeClasses';
import type { MfaStatus } from '../../../types/mfa';

/** The state of two-factor authentication on the account page, with a link to its settings. */
export default function MfaCard({ isDark }: { isDark: boolean }) {
  const [status, setStatus] = useState<MfaStatus | null>(null);
  const classes = getFormClasses(isDark);
  const isOn = Boolean(status?.enabledAt);

  useEffect(() => {
    let isCurrent = true;
    // Without the status, the card still links to the settings, which show the error.
    getMfaStatus().then((data) => { if (isCurrent) setStatus(data); }).catch(() => undefined);
    return () => { isCurrent = false; };
  }, []);

  return (
    <li className={`rounded-2xl border p-4 ${isDark ? 'border-slate-700' : 'border-slate-200'}`}>
      <div className="flex items-start justify-between gap-3">
        <h3 className={`text-sm font-bold ${classes.title}`}>Two-factor authentication</h3>
        {status && <span className={classes.badge}>{isOn ? 'On' : 'Off'}</span>}
      </div>
      <p className={`mt-2 text-sm leading-6 ${classes.text}`}>Protect your account with a code from an authenticator app.</p>
      <Link to="/account/mfa" className={`mt-3 inline-block ${classes.secondaryButton}`}>{isOn ? 'Manage' : 'Set up'}</Link>
    </li>
  );
}
