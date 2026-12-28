import { useEffect, useState } from 'react';
import { Link, useOutletContext } from 'react-router-dom';
import { getAccount } from '../api/account';
import GoogleCard from '../features/account/google/GoogleCard';
import MfaCard from '../features/account/mfa/MfaCard';
import ProfileForm from '../features/account/ProfileForm';
import { formatDate } from '../lib/format';
import { getErrorMessage } from '../lib/http';
import type { LayoutOutletContext } from '../layouts/MainLayout';
import { getFormClasses } from '../lib/themeClasses';
import type { Account } from '../types/account';

const plannedSettings = [
  { title: 'Password', description: 'Change your password after confirming your identity.' },
];

export default function AccountPage() {
  const outletContext = useOutletContext<LayoutOutletContext | undefined>();
  const isDark = outletContext?.theme === 'dark';
  const [account, setAccount] = useState<Account | null>(null);
  const [error, setError] = useState<string | null>(null);

  const cardClasses = isDark ? 'border-slate-800 bg-slate-900' : 'border-slate-200 bg-white';
  const titleClasses = isDark ? 'text-white' : 'text-slate-900';
  const textClasses = isDark ? 'text-slate-300' : 'text-slate-600';
  const labelClasses = isDark ? 'text-slate-400' : 'text-slate-500';
  const badgeClasses = isDark ? 'border-brand-500/30 bg-brand-500/10 text-brand-300' : 'border-brand-200 bg-brand-50 text-brand-700';

  useEffect(() => {
    let isCurrent = true;
    getAccount()
      .then((data) => { if (isCurrent) setAccount(data); })
      .catch((requestError: unknown) => { if (isCurrent) setError(getErrorMessage(requestError, 'Failed to load your account.')); });
    return () => { isCurrent = false; };
  }, []);

  if (error) return <p role="alert" className="rounded-2xl border border-rose-200 bg-rose-50 p-5 text-sm text-rose-700">{error}</p>;
  if (!account) return <p className={`rounded-2xl border p-5 text-sm ${cardClasses} ${textClasses}`}>Loading your account...</p>;

  const details = [
    { label: 'Username', value: account.username },
    { label: 'Email', value: account.email, note: 'Your email address cannot be changed.' },
    { label: 'Role', value: account.role },
    { label: 'Member since', value: formatDate(account.createdAt) },
  ];

  return (
    <section className="space-y-4" aria-label="My account page">
      <div className={`rounded-2xl border p-5 shadow-sm ${cardClasses}`}>
        <h1 className={`text-2xl font-black ${titleClasses}`}>My account</h1>
        <p className={`mt-3 text-sm ${textClasses}`}>Your details and account settings.</p>
      </div>

      <div className="grid items-start gap-4 md:grid-cols-2">
        <div className={`rounded-2xl border p-5 shadow-sm ${cardClasses}`}>
          <h2 className={`text-lg font-bold ${titleClasses}`}>Personal details</h2>
          <ProfileForm isDark={isDark} account={account} onSaved={setAccount} />
        </div>

        <div className={`rounded-2xl border p-5 shadow-sm ${cardClasses}`}>
          <h2 className={`text-lg font-bold ${titleClasses}`}>Account details</h2>
          <dl className="mt-4 space-y-4">
            {details.map((detail) => (
              <div key={detail.label}>
                <dt className={`text-xs uppercase tracking-[0.15em] ${labelClasses}`}>{detail.label}</dt>
                <dd className={`mt-1 text-sm font-semibold wrap-anywhere ${titleClasses}`}>{detail.value}</dd>
                {detail.note && <dd className={`mt-1 text-xs ${labelClasses}`}>{detail.note}</dd>}
              </div>
            ))}
          </dl>
        </div>
      </div>

      <div className={`rounded-2xl border p-5 shadow-sm ${cardClasses}`}>
        <h2 className={`text-lg font-bold ${titleClasses}`}>Security and sign-in</h2>
        <ul className="mt-4 grid gap-3 md:grid-cols-2">
          <MfaCard isDark={isDark} />
          <GoogleCard isDark={isDark} connectedAt={account.googleConnectedAt} />
          {plannedSettings.map((setting) => (
            <li key={setting.title} className={`rounded-2xl border p-4 ${isDark ? 'border-slate-700' : 'border-slate-200'}`}>
              <div className="flex items-start justify-between gap-3">
                <h3 className={`text-sm font-bold ${titleClasses}`}>{setting.title}</h3>
                <span className={`shrink-0 rounded-full border px-2 py-1 text-[10px] font-semibold ${badgeClasses}`}>Coming soon</span>
              </div>
              <p className={`mt-2 text-sm leading-6 ${textClasses}`}>{setting.description}</p>
            </li>
          ))}
          <li className={`rounded-2xl border p-4 ${isDark ? 'border-slate-700' : 'border-slate-200'}`}>
            <h3 className={`text-sm font-bold ${titleClasses}`}>Delete account</h3>
            <p className={`mt-2 text-sm leading-6 ${textClasses}`}>Remove your account and personal data. You can change your mind for 30 days.</p>
            <Link to="/account/delete" className={`mt-3 inline-block ${getFormClasses(isDark).dangerButton}`}>Delete account</Link>
          </li>
        </ul>
      </div>
    </section>
  );
}
