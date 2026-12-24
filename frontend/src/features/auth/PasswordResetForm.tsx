import { useState } from 'react';
import { requestPasswordReset, resetPassword } from '../../api/auth';
import { getErrorMessage } from '../../lib/http';

type Props = {
  isDark: boolean;
  onBack: () => void;
  onDone: (message: string) => void;
};

const minPasswordLength = 8;
const maxPasswordLength = 72;

/** Asks for an email address, then for the emailed code and a new password. */
export default function PasswordResetForm({ isDark, onBack, onDone }: Props) {
  const [step, setStep] = useState<'request' | 'reset'>('request');
  const [email, setEmail] = useState('');
  const [code, setCode] = useState('');
  const [password, setPassword] = useState('');
  const [repeatedPassword, setRepeatedPassword] = useState('');
  const [error, setError] = useState('');
  const [message, setMessage] = useState('');
  const [isSubmitting, setIsSubmitting] = useState(false);

  const labelClasses = `mb-2 block text-sm font-medium ${isDark ? 'text-[#D4D9DE]' : 'text-[#515B66]'}`;
  const mutedClasses = isDark ? 'text-[#9AA3AD]' : 'text-[#6B737C]';
  const linkClasses = `font-semibold underline ${isDark ? 'text-brand-300' : 'text-brand-700'}`;
  const inputClasses = `w-full rounded-xl border px-3 py-3 text-sm outline-none transition focus:border-brand-500 focus:ring-2 focus:ring-brand-500/30 ${
    isDark
      ? 'border-[#3B434C] bg-[#1B1F23] text-[#F1F3F5] placeholder:text-[#9AA3AD]'
      : 'border-[#EDE7DF] bg-white text-[#2B3036] placeholder:text-[#6B737C]'
  }`;

  const run = async (action: () => Promise<void>) => {
    setError('');
    setMessage('');
    setIsSubmitting(true);
    try {
      await action();
    } catch (requestError: unknown) {
      setError(getErrorMessage(requestError, 'Something went wrong.'));
    } finally {
      setIsSubmitting(false);
    }
  };

  const sendCode = () => run(async () => {
    setMessage(await requestPasswordReset(email.trim()));
    setStep('reset');
  });

  const handleSubmit = (event: React.FormEvent<HTMLFormElement>) => {
    event.preventDefault();
    if (step === 'request') {
      void sendCode();
      return;
    }
    if (password !== repeatedPassword) {
      setMessage('');
      setError('The passwords do not match.');
      return;
    }
    void run(async () => onDone(await resetPassword({ email: email.trim(), code: code.trim(), newPassword: password })));
  };

  return (
    <div className="mt-4">
      <h2 className="text-center text-xl font-semibold">Reset your password</h2>
      <p className={`mt-2 text-center text-sm ${mutedClasses}`}>
        {step === 'request'
          ? 'Enter the email address of your account. We will send you a code.'
          : 'Enter the code from the email and choose a new password.'}
      </p>

      <form className="mt-5 space-y-4" onSubmit={handleSubmit}>
        {step === 'request' ? (
          <label className="block">
            <span className={labelClasses}>Email</span>
            <input type="email" value={email} onChange={(event) => setEmail(event.target.value)} required maxLength={100} autoComplete="email" className={inputClasses} placeholder="you@example.com" />
          </label>
        ) : (
          <>
            <label className="block">
              <span className={labelClasses}>Code</span>
              <input value={code} onChange={(event) => setCode(event.target.value.toUpperCase())} required maxLength={20} autoComplete="one-time-code" spellCheck={false} className={`${inputClasses} text-center tracking-widest`} />
            </label>
            <label className="block">
              <span className={labelClasses}>New password</span>
              <input type="password" value={password} onChange={(event) => setPassword(event.target.value)} required minLength={minPasswordLength} maxLength={maxPasswordLength} autoComplete="new-password" className={inputClasses} />
            </label>
            <label className="block">
              <span className={labelClasses}>Repeat the new password</span>
              <input type="password" value={repeatedPassword} onChange={(event) => setRepeatedPassword(event.target.value)} required maxLength={maxPasswordLength} autoComplete="new-password" className={inputClasses} />
            </label>
          </>
        )}

        {error && <p role="alert" className={`text-sm font-medium ${isDark ? 'text-rose-300' : 'text-rose-700'}`}>{error}</p>}
        {message && <p role="status" className={`text-sm font-medium ${isDark ? 'text-emerald-300' : 'text-emerald-700'}`}>{message}</p>}

        <button type="submit" disabled={isSubmitting} className="w-full rounded-2xl voyra-gradient px-4 py-3 text-sm font-semibold text-white shadow-lg shadow-brand-900/30 transition enabled:hover:brightness-110 disabled:cursor-not-allowed disabled:opacity-50">
          {isSubmitting ? 'Please wait...' : step === 'request' ? 'Send code' : 'Change password'}
        </button>
      </form>

      <div className={`mt-4 space-y-2 text-center text-xs ${mutedClasses}`}>
        {step === 'reset' && (
          <p>
            No email after a minute? Check the spam folder or{' '}
            <button type="button" onClick={sendCode} disabled={isSubmitting} className={linkClasses}>send a new code</button>
          </p>
        )}
        <p><button type="button" onClick={onBack} className={linkClasses}>Back to login</button></p>
      </div>
    </div>
  );
}
