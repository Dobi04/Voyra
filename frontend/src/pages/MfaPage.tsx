import { useEffect, useRef, useState } from 'react';
import { Link, useLocation, useNavigate, useOutletContext } from 'react-router-dom';
import { createRecoveryCodes, disableMfa, getMfaStatus, sendMfaSetupCode, startMfaReplacement, startMfaSetup } from '../api/mfa';
import ConfirmIdentityForm from '../features/account/ConfirmIdentityForm';
import ConnectAppForm from '../features/account/mfa/ConnectAppForm';
import MfaSetupNotice from '../features/account/mfa/MfaSetupNotice';
import RecoveryCodesPanel from '../features/account/mfa/RecoveryCodesPanel';
import { useMfaSetup } from '../hooks/useMfaSetup';
import type { LayoutOutletContext } from '../layouts/MainLayout';
import { formatDate } from '../lib/format';
import { getErrorMessage } from '../lib/http';
import { takeReturnPath } from '../lib/mfaSetup';
import { refreshSession } from '../lib/session';
import { getFormClasses } from '../lib/themeClasses';
import type { GoogleAction, GoogleLocationState } from '../types/google';
import type { IdentityConfirmation, MfaSetup, MfaStatus } from '../types/mfa';

type Action = 'enable' | 'replace' | 'recovery-codes' | 'disable';

type Step =
  | { name: 'overview' }
  | { name: 'identity'; action: Action }
  | { name: 'app'; setup: MfaSetup }
  | { name: 'codes'; codes: string[] };

const googleActions: Record<Action, GoogleAction> = {
  enable: 'MfaSetup',
  replace: 'MfaReplaceApp',
  'recovery-codes': 'MfaNewRecoveryCodes',
  disable: 'MfaDisable',
};

const identityTexts: Record<Action, { title: string; description: string; submit: string }> = {
  enable: { title: 'Confirm your identity', description: 'This also needs the code that we send to your email address.', submit: 'Continue' },
  replace: { title: 'Replace the authenticator app', description: 'The current app keeps working until the new one is confirmed. Lost your phone? Use a recovery code.', submit: 'Continue' },
  'recovery-codes': { title: 'Create new recovery codes', description: 'The old codes will stop working.', submit: 'Create codes' },
  disable: { title: 'Turn off two-factor authentication', description: 'Logging in will no longer need a code from your phone.', submit: 'Turn off' },
};

/** Turns two-factor authentication on and off, and manages the app and recovery codes. */
export default function MfaPage() {
  const outletContext = useOutletContext<LayoutOutletContext | undefined>();
  const isDark = outletContext?.theme === 'dark';
  const classes = getFormClasses(isDark);
  const [status, setStatus] = useState<MfaStatus | null>(null);
  // Set after a return from Google, which confirmed one action. The API checks it again.
  const navigate = useNavigate();
  const confirmedAction = (useLocation().state as GoogleLocationState)?.confirmedAction;
  const { isRequired: mustSetUp } = useMfaSetup();
  const [step, setStep] = useState<Step>(() => {
    const action = (Object.keys(googleActions) as Action[]).find((key) => googleActions[key] === confirmedAction);
    return action ? { name: 'identity', action } : { name: 'overview' };
  });
  const [message, setMessage] = useState('');
  const [error, setError] = useState('');

  const showLoadingError = (requestError: unknown) => setError(getErrorMessage(requestError, 'Failed to load the two-factor settings.'));

  useEffect(() => {
    let isCurrent = true;
    getMfaStatus()
      .then((data) => { if (isCurrent) setStatus(data); })
      .catch((requestError: unknown) => { if (isCurrent) showLoadingError(requestError); });
    return () => { isCurrent = false; };
  }, []);

  // The setup was finished in another tab, or is no longer required. While the app is being confirmed here, the recovery
  // codes may be on their way, so leaving must wait.
  const wasRequired = useRef(false);
  useEffect(() => {
    if (mustSetUp) wasRequired.current = true;
    if (mustSetUp || !wasRequired.current || step.name === 'app' || step.name === 'codes') return;
    wasRequired.current = false;
    const returnPath = takeReturnPath();
    if (returnPath) void navigate(returnPath, { replace: true });
    else {
      setStep({ name: 'overview' });
      getMfaStatus().then(setStatus).catch(showLoadingError);
    }
  }, [mustSetUp, step.name, navigate]);

  const finish = async (text: string) => {
    setMessage(text);
    await getMfaStatus().then(setStatus).catch(showLoadingError);
    setStep({ name: 'overview' });
  };

  const start = (action: Action) => {
    setMessage('');
    setStep({ name: 'identity', action });
  };

  const confirmIdentity = async (action: Action, data: IdentityConfirmation) => {
    if (action === 'enable') setStep({ name: 'app', setup: await startMfaSetup(data) });
    else if (action === 'replace') setStep({ name: 'app', setup: await startMfaReplacement(data) });
    else if (action === 'recovery-codes') setStep({ name: 'codes', codes: await createRecoveryCodes(data) });
    else await finish(await disableMfa(data));
    // The Google confirmation works once, so the next action must ask for a new one.
    if (confirmedAction) void navigate('.', { replace: true, state: null });
  };

  const handleAppConfirmed = async (codes: string[]) => {
    if (codes.length > 0) setStep({ name: 'codes', codes });
    else await finish('The new authenticator app is connected. Your recovery codes have not changed.');
  };

  /** Turning it on opens the rest of the application, and the page that was asked for. Not before the codes are saved. */
  const finishSetup = async () => {
    // Asked again even if the setup is no longer required: another request may already have noticed that MFA is on.
    await refreshSession();
    const returnPath = takeReturnPath();
    if (returnPath) return void navigate(returnPath, { replace: true });
    await finish('Two-factor authentication is on.');
  };

  const cancel = () => setStep({ name: 'overview' });

  if (error) return <p role="alert" className="rounded-2xl border border-rose-200 bg-rose-50 p-5 text-sm text-rose-700">{error}</p>;
  if (!status) return <p className={`${classes.card} text-sm ${classes.text}`}>Loading the two-factor settings...</p>;

  const isOn = Boolean(status.enabledAt);

  return (
    <section className="space-y-4" aria-label="Two-factor authentication page">
      <div className={classes.card}>
        {!mustSetUp && <Link to="/account" className={`text-sm ${classes.link}`}>Back to my account</Link>}
        <div className={`${mustSetUp ? '' : 'mt-3 '}flex flex-wrap items-center gap-3`}>
          <h1 className={`text-2xl font-black ${classes.title}`}>Two-factor authentication</h1>
          <span className={classes.badge}>{isOn ? 'On' : 'Off'}</span>
        </div>
        <p className={`mt-3 text-sm leading-6 ${classes.text}`}>
          Logging in also needs a code from an app on your phone, so a stolen password or Google account is not enough.
        </p>
      </div>

      {mustSetUp && !isOn && step.name !== 'codes' && <MfaSetupNotice isDark={isDark} />}

      <div className={classes.card}>
        {step.name === 'overview' && (
          <>
            {message && <p role="status" className={`mb-4 ${classes.success}`}>{message}</p>}
            {isOn ? (
              <>
                <p className={`text-sm leading-6 ${classes.text}`}>On since {formatDate(status.enabledAt)}. Unused recovery codes: {status.recoveryCodesLeft}.</p>
                {status.isRequired && <p className={`mt-2 text-sm leading-6 ${classes.text}`}>Your role requires two-factor authentication, so it cannot be turned off.</p>}
                <div className="mt-4 flex flex-wrap gap-2">
                  <button type="button" onClick={() => start('replace')} className={classes.secondaryButton}>Replace app</button>
                  <button type="button" onClick={() => start('recovery-codes')} className={classes.secondaryButton}>New recovery codes</button>
                  {!status.isRequired && <button type="button" onClick={() => start('disable')} className={classes.dangerButton}>Turn off</button>}
                </div>
              </>
            ) : (
              <>
                <p className={`text-sm leading-6 ${classes.text}`}>You need an authenticator app on your phone and access to your email. Your other sessions will be signed out.</p>
                <button type="button" onClick={() => start('enable')} className={`mt-4 ${classes.primaryButton}`}>Start setup</button>
              </>
            )}
          </>
        )}

        {step.name === 'identity' && (
          <>
            <h2 className={`text-lg font-bold ${classes.title}`}>{identityTexts[step.action].title}</h2>
            <p className={`mt-2 text-sm leading-6 ${classes.text}`}>{identityTexts[step.action].description}</p>
            <ConfirmIdentityForm
              key={step.action}
              isDark={isDark}
              codeSource={step.action === 'enable' ? 'email' : 'app'}
              onSendCode={sendMfaSetupCode}
              google={status.hasPassword ? undefined : { action: googleActions[step.action], isConfirmed: confirmedAction === googleActions[step.action] }}
              submitLabel={identityTexts[step.action].submit}
              isDangerous={step.action === 'disable'}
              onSubmit={(data) => confirmIdentity(step.action, data)}
              onCancel={cancel}
            />
          </>
        )}

        {step.name === 'app' && (
          <>
            <h2 className={`text-lg font-bold ${classes.title}`}>Connect your authenticator app</h2>
            <ConnectAppForm isDark={isDark} setup={step.setup} onConfirmed={handleAppConfirmed} onCancel={cancel} />
          </>
        )}

        {step.name === 'codes' && (
          <>
            <h2 className={`text-lg font-bold ${classes.title}`}>Your recovery codes</h2>
            <RecoveryCodesPanel isDark={isDark} codes={step.codes} onDone={() => isOn ? finish('Your new recovery codes are active.') : finishSetup()} />
          </>
        )}
      </div>
    </section>
  );
}
