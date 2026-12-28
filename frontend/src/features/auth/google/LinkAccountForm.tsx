import { useState } from 'react';
import type { SignedInUser } from '../../../api/auth';
import { linkGoogle } from '../../../api/google';
import { getErrorMessage } from '../../../lib/http';
import { getFormClasses } from '../../../lib/themeClasses';

type Props = {
  isDark: boolean;
  email: string;
  onSignedIn: (user: SignedInUser) => void;
  onMfaRequired: () => void;
  onRestoreRequired: () => void;
};

/** Asks once for the password of the existing account with the same email. */
export default function LinkAccountForm({ isDark, email, onSignedIn, onMfaRequired, onRestoreRequired }: Props) {
  const [password, setPassword] = useState('');
  const [error, setError] = useState('');
  const [isBusy, setIsBusy] = useState(false);
  const classes = getFormClasses(isDark);

  const handleSubmit = async (event: React.FormEvent<HTMLFormElement>) => {
    event.preventDefault();
    setError('');
    setIsBusy(true);
    try {
      const result = await linkGoogle(password);
      if (result.mfaRequired) onMfaRequired();
      else if (result.restoreRequired) onRestoreRequired();
      else onSignedIn(result);
    } catch (requestError: unknown) {
      setPassword('');
      setError(getErrorMessage(requestError, 'Something went wrong.'));
      setIsBusy(false);
    }
  };

  return (
    <>
      <h1 className={`text-2xl font-black ${classes.title}`}>Connect Google to your account</h1>
      <p className={`mt-3 text-sm leading-6 wrap-anywhere ${classes.text}`}>
        A Voyra account with <strong className={classes.title}>{email}</strong> already exists. Enter its password once, and you can sign in with Google from now on. Your other sessions will be signed out.
      </p>
      <form onSubmit={handleSubmit} className="mt-5 space-y-4">
        <label className="block">
          <span className={classes.label}>Voyra password</span>
          <input type="password" value={password} onChange={(event) => setPassword(event.target.value)} required maxLength={128} autoFocus autoComplete="current-password" className={classes.input} />
        </label>
        {error && <p role="alert" className={classes.error}>{error}</p>}
        <button type="submit" disabled={isBusy} className={`w-full ${classes.primaryButton}`}>{isBusy ? 'Please wait...' : 'Connect and sign in'}</button>
      </form>
      <p className={`mt-4 text-xs leading-5 ${classes.muted}`}>Forgot the password? Reset it in the login form, then continue with Google again.</p>
    </>
  );
}
