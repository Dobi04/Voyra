import { useEffect, useState } from 'react';
import { Link, useLocation, useNavigate, useOutletContext } from 'react-router-dom';
import { getAccount } from '../api/account';
import { connectGoogle, disconnectGoogle, sendGoogleConnectCode, sendGoogleDisconnectCode, startGoogleConnect } from '../api/google';
import { getMfaStatus } from '../api/mfa';
import GoogleButton from '../components/GoogleButton';
import ConfirmIdentityForm from '../features/account/ConfirmIdentityForm';
import { useGoogleEnabled } from '../hooks/useGoogleEnabled';
import type { LayoutOutletContext } from '../layouts/MainLayout';
import { formatDate } from '../lib/format';
import { getErrorMessage } from '../lib/http';
import { getFormClasses } from '../lib/themeClasses';
import type { Account } from '../types/account';
import type { GoogleLocationState } from '../types/google';

type Details = { account: Account; isMfaOn: boolean };

const loadDetails = async (): Promise<Details> => {
  const [account, mfa] = await Promise.all([getAccount(), getMfaStatus()]);
  return { account, isMfaOn: Boolean(mfa.enabledAt) };
};

/** Connects and disconnects Google. Connecting continues here after the return from Google. */
export default function GooglePage() {
  const outletContext = useOutletContext<LayoutOutletContext | undefined>();
  const isDark = outletContext?.theme === 'dark';
  const classes = getFormClasses(isDark);
  const isEnabled = useGoogleEnabled();
  const navigate = useNavigate();
  const connectingEmail = (useLocation().state as GoogleLocationState)?.connectingEmail;
  const [step, setStep] = useState<'overview' | 'connect' | 'disconnect'>(connectingEmail === undefined ? 'overview' : 'connect');
  const [details, setDetails] = useState<Details | null>(null);
  const [message, setMessage] = useState('');
  const [error, setError] = useState('');

  useEffect(() => {
    let isCurrent = true;
    loadDetails()
      .then((data) => { if (isCurrent) setDetails(data); })
      .catch((requestError: unknown) => { if (isCurrent) setError(getErrorMessage(requestError, 'Failed to load the Google settings.')); });
    return () => { isCurrent = false; };
  }, []);

  if (error) return <p role="alert" className="rounded-2xl border border-rose-200 bg-rose-50 p-5 text-sm text-rose-700">{error}</p>;
  if (!details) return <p className={`${classes.card} text-sm ${classes.text}`}>Loading the Google settings...</p>;

  const { account, isMfaOn } = details;
  const isConnected = Boolean(account.googleConnectedAt);
  const codeSource = isMfaOn ? 'app' : 'email';

  // Otherwise reloading the page would open the form for connecting again.
  const forgetConnecting = () => { if (connectingEmail !== undefined) void navigate('.', { replace: true, state: null }); };

  const finish = async (text: string) => {
    setMessage(text);
    forgetConnecting();
    try {
      setDetails(await loadDetails());
      setStep('overview');
    } catch (requestError: unknown) {
      setError(getErrorMessage(requestError, 'Failed to load the Google settings.'));
    }
  };

  const cancel = () => {
    forgetConnecting();
    setStep('overview');
  };

  return (
    <section className="space-y-4" aria-label="Google account page">
      <div className={classes.card}>
        <Link to="/account" className={`text-sm ${classes.link}`}>Back to my account</Link>
        <div className="mt-3 flex flex-wrap items-center gap-3">
          <h1 className={`text-2xl font-black ${classes.title}`}>Google account</h1>
          <span className={classes.badge}>{isConnected ? 'Connected' : 'Not connected'}</span>
        </div>
        <p className={`mt-3 text-sm leading-6 ${classes.text}`}>
          Google replaces only the password. If two-factor authentication is on, logging in still needs its code.
        </p>
      </div>

      <div className={classes.card}>
        {step === 'overview' && (
          <>
            {message && <p role="status" className={`mb-4 ${classes.success}`}>{message}</p>}
            {isConnected ? (
              <>
                <p className={`text-sm leading-6 ${classes.text}`}>Connected since {formatDate(account.googleConnectedAt)}.</p>
                {account.hasPassword ? (
                  <button type="button" onClick={() => { setMessage(''); setStep('disconnect'); }} className={`mt-4 ${classes.dangerButton}`}>Disconnect Google</button>
                ) : (
                  <p className={`mt-2 text-sm leading-6 ${classes.text}`}>
                    Google is the only way to sign in to this account, so it cannot be disconnected. To add a password, log out and choose "Forgot password?" in the login form.
                  </p>
                )}
              </>
            ) : isEnabled ? (
              <>
                <p className={`text-sm leading-6 ${classes.text}`}>
                  Choose a Google account, then confirm your identity here. Its email address may differ from yours in Voyra. Your other sessions will be signed out.
                </p>
                <div className="mt-4 max-w-xs"><GoogleButton isDark={isDark} label="Connect Google" onStart={startGoogleConnect} /></div>
              </>
            ) : (
              <p className={`text-sm leading-6 ${classes.text}`}>Google sign-in is not available.</p>
            )}
          </>
        )}

        {step === 'connect' && (
          <>
            <h2 className={`text-lg font-bold ${classes.title}`}>Confirm your identity</h2>
            <p className={`mt-2 text-sm leading-6 wrap-anywhere ${classes.text}`}>You are connecting <strong className={classes.title}>{connectingEmail}</strong>.</p>
            <ConfirmIdentityForm key="connect" isDark={isDark} codeSource={codeSource} onSendCode={sendGoogleConnectCode} submitLabel="Connect Google" onSubmit={async (data) => finish(await connectGoogle(data))} onCancel={cancel} />
          </>
        )}

        {step === 'disconnect' && (
          <>
            <h2 className={`text-lg font-bold ${classes.title}`}>Disconnect Google</h2>
            <p className={`mt-2 text-sm leading-6 ${classes.text}`}>You will sign in with your username and password. Your other sessions will be signed out.</p>
            <ConfirmIdentityForm key="disconnect" isDark={isDark} codeSource={codeSource} onSendCode={sendGoogleDisconnectCode} submitLabel="Disconnect Google" isDangerous onSubmit={async (data) => finish(await disconnectGoogle(data))} onCancel={cancel} />
          </>
        )}
      </div>
    </section>
  );
}
