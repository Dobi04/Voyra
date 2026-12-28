import { useState } from 'react';
import axios from 'axios';
import { loginWithMfa, type SignedInUser } from '../../api/auth';
import { getErrorMessage } from '../../lib/http';

type Props = {
  isDark: boolean;
  /** Returns to the first step, with the reason or an empty text. */
  onBack: (message: string) => void;
  onSignedIn: (user: SignedInUser) => void;
  /** The code was correct, but the account is deleted. */
  onRestoreRequired: () => void;
  backLabel?: string;
};

/** The second step of a login: a code from the authenticator app, or a recovery code. */
export default function MfaLoginForm({ isDark, onBack, onSignedIn, onRestoreRequired, backLabel = 'Back to login' }: Props) {
  const [useRecoveryCode, setUseRecoveryCode] = useState(false);
  const [code, setCode] = useState('');
  const [error, setError] = useState('');
  const [isSubmitting, setIsSubmitting] = useState(false);

  const mutedClasses = isDark ? 'text-[#9AA3AD]' : 'text-[#6B737C]';
  const linkClasses = `font-semibold underline ${isDark ? 'text-brand-300' : 'text-brand-700'}`;
  const inputClasses = `w-full rounded-xl border px-3 py-3 text-center text-lg tracking-widest outline-none transition focus:border-brand-500 focus:ring-2 focus:ring-brand-500/30 ${
    isDark ? 'border-[#3B434C] bg-[#1B1F23] text-[#F1F3F5]' : 'border-[#EDE7DF] bg-white text-[#2B3036]'
  }`;

  const handleSubmit = async (event: React.FormEvent<HTMLFormElement>) => {
    event.preventDefault();
    setError('');
    setIsSubmitting(true);
    try {
      const result = await loginWithMfa(code.trim());
      if (result.restoreRequired) onRestoreRequired();
      else onSignedIn(result);
    } catch (requestError: unknown) {
      const message = getErrorMessage(requestError, 'Something went wrong.');
      // The password check is valid for a few minutes only.
      if (axios.isAxiosError(requestError) && requestError.response?.status === 401) {
        onBack(message);
        return;
      }
      setCode('');
      setError(message);
      setIsSubmitting(false);
    }
  };

  const switchMethod = () => {
    setUseRecoveryCode((current) => !current);
    setCode('');
    setError('');
  };

  return (
    <div className="mt-4">
      <h2 className="text-center text-xl font-semibold">Two-factor authentication</h2>
      <p className={`mt-2 text-center text-sm ${mutedClasses}`}>
        {useRecoveryCode ? 'Enter one of your recovery codes. Each one works only once.' : 'Enter the 6-digit code from your authenticator app.'}
      </p>

      <form className="mt-5 space-y-4" onSubmit={handleSubmit}>
        <label className="block">
          <span className={`mb-2 block text-sm font-medium ${isDark ? 'text-[#D4D9DE]' : 'text-[#515B66]'}`}>{useRecoveryCode ? 'Recovery code' : 'Authenticator code'}</span>
          {useRecoveryCode ? (
            <input key="recovery" value={code} onChange={(event) => setCode(event.target.value.toUpperCase())} required maxLength={40} autoFocus autoComplete="off" spellCheck={false} className={inputClasses} />
          ) : (
            <input key="app" value={code} onChange={(event) => setCode(event.target.value.replace(/\D/g, ''))} required maxLength={6} pattern="[0-9]{6}" inputMode="numeric" autoFocus autoComplete="one-time-code" className={inputClasses} />
          )}
        </label>

        {error && <p role="alert" className={`text-sm font-medium ${isDark ? 'text-rose-300' : 'text-rose-700'}`}>{error}</p>}

        <button type="submit" disabled={isSubmitting} className="w-full rounded-2xl voyra-gradient px-4 py-3 text-sm font-semibold text-white shadow-lg shadow-brand-900/30 transition enabled:hover:brightness-110 disabled:cursor-not-allowed disabled:opacity-50">
          {isSubmitting ? 'Please wait...' : 'Continue'}
        </button>
      </form>

      <div className="mt-4 space-y-2 text-center text-xs">
        <p><button type="button" onClick={switchMethod} className={linkClasses}>{useRecoveryCode ? 'Use the authenticator app' : 'Use a recovery code'}</button></p>
        <p><button type="button" onClick={() => onBack('')} className={linkClasses}>{backLabel}</button></p>
      </div>
    </div>
  );
}
