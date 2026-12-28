import { useState } from 'react';
import { startGoogleConfirmation } from '../../api/google';
import GoogleButton from '../../components/GoogleButton';
import { getErrorMessage } from '../../lib/http';
import { getFormClasses } from '../../lib/themeClasses';
import type { GoogleAction } from '../../types/google';
import type { IdentityConfirmation } from '../../types/mfa';

type Props = {
  isDark: boolean;
  /** Where the code comes from: email before MFA is on, the app or a recovery code afterwards. With none, Google is enough. */
  codeSource: 'email' | 'app' | 'none';
  /** Sends the code when it comes from email. */
  onSendCode?: () => Promise<string>;
  /** For an account without a password: Google confirms this action in its place. */
  google?: { action: GoogleAction; isConfirmed: boolean };
  submitLabel: string;
  isDangerous?: boolean;
  onSubmit: (data: IdentityConfirmation) => Promise<void>;
  onCancel: () => void;
};

export default function ConfirmIdentityForm({ isDark, codeSource, onSendCode, google, submitLabel, isDangerous = false, onSubmit, onCancel }: Props) {
  const [password, setPassword] = useState('');
  const [code, setCode] = useState('');
  const [message, setMessage] = useState('');
  const [error, setError] = useState('');
  const [isBusy, setIsBusy] = useState(false);
  const [isRepeating, setIsRepeating] = useState(false);
  const classes = getFormClasses(isDark);

  const run = async (action: () => Promise<void>) => {
    setError('');
    setMessage('');
    setIsBusy(true);
    try {
      await action();
    } catch (requestError: unknown) {
      setError(getErrorMessage(requestError, 'Something went wrong.'));
    } finally {
      setIsBusy(false);
    }
  };

  const handleSubmit = (event: React.FormEvent<HTMLFormElement>) => {
    event.preventDefault();
    void run(() => onSubmit(google ? { code: code.trim() } : { password, code: code.trim() }));
  };

  // Google comes first: the browser leaves this page, so nothing typed here would survive.
  if (google && (!google.isConfirmed || isRepeating)) {
    return (
      <div className="mt-4 max-w-md space-y-4">
        <p className={`text-sm leading-6 ${classes.text}`}>Your account has no password. Choose your Google account again to confirm that it is you, then come back here to {codeSource === 'none' ? 'finish' : 'enter the code'}.</p>
        <GoogleButton isDark={isDark} label="Confirm with Google" onStart={() => startGoogleConfirmation(google.action)} />
        <button type="button" onClick={onCancel} className={classes.secondaryButton}>Cancel</button>
      </div>
    );
  }

  return (
    <form onSubmit={handleSubmit} className="mt-4 max-w-md space-y-4">
      {google ? (
        <div className="flex flex-wrap items-center justify-between gap-2">
          <p className={classes.success}>Confirmed with Google. This is valid for 5 minutes.</p>
          <button type="button" onClick={() => setIsRepeating(true)} className={`text-sm ${classes.link}`}>Confirm again</button>
        </div>
      ) : (
        <label className="block">
          <span className={classes.label}>Password</span>
          <input type="password" value={password} onChange={(event) => setPassword(event.target.value)} required maxLength={128} autoComplete="current-password" className={classes.input} />
        </label>
      )}
      {codeSource !== 'none' && <div>
        <label htmlFor="mfa-identity-code" className={classes.label}>{codeSource === 'email' ? 'Code from the email' : 'Authenticator or recovery code'}</label>
        <div className="flex flex-col gap-2 sm:flex-row">
          <input id="mfa-identity-code" value={code} onChange={(event) => setCode(event.target.value.toUpperCase())} required maxLength={40} autoComplete="one-time-code" spellCheck={false} className={`${classes.input} min-w-0 tracking-widest`} />
          {codeSource === 'email' && onSendCode && (
            <button type="button" disabled={isBusy} onClick={() => run(async () => setMessage(await onSendCode()))} className={`shrink-0 ${classes.secondaryButton}`}>Send code</button>
          )}
        </div>
      </div>}
      {error && <p role="alert" className={classes.error}>{error}</p>}
      {message && <p role="status" className={classes.success}>{message}</p>}
      <div className="flex flex-wrap gap-2">
        <button type="submit" disabled={isBusy} className={isDangerous ? classes.dangerButton : classes.primaryButton}>{isBusy ? 'Please wait...' : submitLabel}</button>
        <button type="button" onClick={onCancel} className={classes.secondaryButton}>Cancel</button>
      </div>
    </form>
  );
}
