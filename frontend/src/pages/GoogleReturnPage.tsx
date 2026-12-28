import { useCallback, useEffect, useState } from 'react';
import { Link, useNavigate, useOutletContext } from 'react-router-dom';
import type { SignedInUser } from '../api/auth';
import { getGoogleResult } from '../api/google';
import ChooseUsernameForm from '../features/auth/google/ChooseUsernameForm';
import LinkAccountForm from '../features/auth/google/LinkAccountForm';
import MfaLoginForm from '../features/auth/MfaLoginForm';
import RestoreAccountForm from '../features/auth/RestoreAccountForm';
import type { LayoutOutletContext } from '../layouts/MainLayout';
import { getErrorMessage } from '../lib/http';
import { refreshSession, storeSignedInUser } from '../lib/session';
import { getFormClasses } from '../lib/themeClasses';
import type { GoogleLocationState, GoogleResult } from '../types/google';

const failedMessage = 'The Google sign-in could not be finished. Please try again.';

/** Opened by the API after the return from Google. The address contains nothing: the API says what comes next. */
export default function GoogleReturnPage() {
  const outletContext = useOutletContext<LayoutOutletContext | undefined>();
  const isDark = outletContext?.theme === 'dark';
  const classes = getFormClasses(isDark);
  const navigate = useNavigate();
  const [result, setResult] = useState<GoogleResult | null>(null);
  const [nextStep, setNextStep] = useState<'mfa' | 'restore' | null>(null);
  const [error, setError] = useState('');

  const finish = useCallback(async (user: SignedInUser, returnPath: string) => {
    await storeSignedInUser(user);
    void navigate(returnPath, { replace: true });
  }, [navigate]);

  useEffect(() => {
    let isCurrent = true;

    const load = async () => {
      try {
        const data = await getGoogleResult();
        const isSignedIn = data.step === 'SignedIn' && await refreshSession();
        if (!isCurrent) return;

        if (data.step === 'SignedIn') {
          if (isSignedIn) void navigate(data.returnPath, { replace: true });
          else setError(failedMessage);
        } else if (data.step === 'Connect' || data.step === 'Confirmed') {
          const state: GoogleLocationState = data.step === 'Connect'
            ? { connectingEmail: data.email ?? '' }
            : { confirmedAction: data.action ?? undefined };
          void navigate(data.returnPath, { replace: true, state });
        } else {
          setResult(data);
          setNextStep(data.step === 'MfaRequired' ? 'mfa' : data.step === 'RestoreRequired' ? 'restore' : null);
          if (data.step === 'Error') setError(data.message || failedMessage);
        }
      } catch (requestError: unknown) {
        if (isCurrent) setError(getErrorMessage(requestError, failedMessage));
      }
    };

    void load();
    return () => { isCurrent = false; };
  }, [navigate]);

  const returnPath = result?.returnPath ?? '/';

  const leave = (message: string) => {
    if (message) setError(message);
    else void navigate(returnPath, { replace: true });
  };

  return (
    <section className="mx-auto max-w-md" aria-label="Sign in with Google">
      <div className={classes.card}>
        {error ? (
          <>
            <h1 className={`text-2xl font-black ${classes.title}`}>Google sign-in</h1>
            <p role="alert" className={`mt-3 leading-6 ${classes.error}`}>{error}</p>
            <Link to={returnPath} replace className={`mt-5 inline-block ${classes.secondaryButton}`}>Back</Link>
          </>
        ) : nextStep === 'mfa' ? (
          <MfaLoginForm
            isDark={isDark}
            backLabel="Cancel"
            onBack={leave}
            onSignedIn={(user) => void finish(user, returnPath)}
            onRestoreRequired={() => setNextStep('restore')}
          />
        ) : nextStep === 'restore' ? (
          <RestoreAccountForm isDark={isDark} onBack={leave} onSignedIn={(user) => void finish(user, returnPath)} />
        ) : result?.step === 'ChooseUsername' ? (
          <ChooseUsernameForm isDark={isDark} result={result} onSignedIn={(user) => void finish(user, returnPath)} />
        ) : result?.step === 'EnterPassword' ? (
          <LinkAccountForm isDark={isDark} email={result.email ?? ''} onSignedIn={(user) => void finish(user, returnPath)} onMfaRequired={() => setNextStep('mfa')} onRestoreRequired={() => setNextStep('restore')} />
        ) : (
          <p role="status" className={`text-sm ${classes.text}`}>Finishing the Google sign-in...</p>
        )}
      </div>
    </section>
  );
}
