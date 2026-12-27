import { useState } from 'react';
import { sendMfaSetupCode } from '../../../api/mfa';
import { getErrorMessage } from '../../../lib/http';
import { getFormClasses } from '../../../lib/themeClasses';
import type { MfaConfirmation } from '../../../types/mfa';

type Props = {
  isDark: boolean;
  /** Where the code comes from: email before MFA is on, the app or a recovery code afterwards. */
  codeSource: 'email' | 'app';
  submitLabel: string;
  isDangerous?: boolean;
  onSubmit: (data: MfaConfirmation) => Promise<void>;
  onCancel: () => void;
};

export default function ConfirmIdentityForm({ isDark, codeSource, submitLabel, isDangerous = false, onSubmit, onCancel }: Props) {
  const [password, setPassword] = useState('');
  const [code, setCode] = useState('');
  const [message, setMessage] = useState('');
  const [error, setError] = useState('');
  const [isBusy, setIsBusy] = useState(false);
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
    void run(() => onSubmit({ password, code: code.trim() }));
  };

  return (
    <form onSubmit={handleSubmit} className="mt-4 max-w-md space-y-4">
      <label className="block">
        <span className={classes.label}>Password</span>
        <input type="password" value={password} onChange={(event) => setPassword(event.target.value)} required maxLength={128} autoComplete="current-password" className={classes.input} />
      </label>
      <div>
        <label htmlFor="mfa-identity-code" className={classes.label}>{codeSource === 'email' ? 'Code from the email' : 'Authenticator or recovery code'}</label>
        <div className="flex flex-col gap-2 sm:flex-row">
          <input id="mfa-identity-code" value={code} onChange={(event) => setCode(event.target.value.toUpperCase())} required maxLength={40} autoComplete="one-time-code" spellCheck={false} className={`${classes.input} min-w-0 tracking-widest`} />
          {codeSource === 'email' && (
            <button type="button" disabled={isBusy} onClick={() => run(async () => setMessage(await sendMfaSetupCode()))} className={`shrink-0 ${classes.secondaryButton}`}>Send code</button>
          )}
        </div>
      </div>
      {error && <p role="alert" className={classes.error}>{error}</p>}
      {message && <p role="status" className={classes.success}>{message}</p>}
      <div className="flex flex-wrap gap-2">
        <button type="submit" disabled={isBusy} className={isDangerous ? classes.dangerButton : classes.primaryButton}>{isBusy ? 'Please wait...' : submitLabel}</button>
        <button type="button" onClick={onCancel} className={classes.secondaryButton}>Cancel</button>
      </div>
    </form>
  );
}
