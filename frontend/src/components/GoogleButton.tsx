import { useState } from 'react';
import { openExternalPage } from '../lib/navigation';
import { getErrorMessage } from '../lib/http';
import { getFormClasses } from '../lib/themeClasses';

type Props = {
  isDark: boolean;
  label: string;
  /** Asks the API for the Google page to open. */
  onStart: () => Promise<string>;
};

/** Leaves the application for Google. The colours of the logo and of the button follow Google's branding rules. */
export default function GoogleButton({ isDark, label, onStart }: Props) {
  const [isBusy, setIsBusy] = useState(false);
  const [error, setError] = useState('');

  const handleClick = async () => {
    setError('');
    setIsBusy(true);
    try {
      openExternalPage(await onStart());
    } catch (requestError: unknown) {
      setError(getErrorMessage(requestError, 'Google sign-in is not available right now.'));
      setIsBusy(false);
    }
  };

  return (
    <div>
      <button
        type="button"
        onClick={handleClick}
        disabled={isBusy}
        className={`flex w-full items-center justify-center gap-3 rounded-2xl border px-4 py-3 text-sm font-semibold transition disabled:cursor-not-allowed disabled:opacity-50 ${
          isDark ? 'border-[#8E918F] bg-[#131314] text-[#E3E3E3] hover:border-brand-400' : 'border-[#747775] bg-white text-[#1F1F1F] hover:border-brand-500'
        }`}
      >
        <svg viewBox="0 0 48 48" className="h-5 w-5 shrink-0" aria-hidden="true">
          <path fill="#EA4335" d="M24 9.5c3.54 0 6.71 1.22 9.21 3.6l6.85-6.85C35.9 2.38 30.47 0 24 0 14.62 0 6.51 5.38 2.56 13.22l7.98 6.19C12.43 13.72 17.74 9.5 24 9.5z" />
          <path fill="#4285F4" d="M46.98 24.55c0-1.57-.15-3.09-.38-4.55H24v9.02h12.94c-.58 2.96-2.26 5.48-4.78 7.18l7.73 6c4.51-4.18 7.09-10.36 7.09-17.65z" />
          <path fill="#FBBC05" d="M10.53 28.59c-.48-1.45-.76-2.99-.76-4.59s.27-3.14.76-4.59l-7.98-6.19C.92 16.46 0 20.12 0 24c0 3.88.92 7.54 2.56 10.78l7.97-6.19z" />
          <path fill="#34A853" d="M24 48c6.48 0 11.93-2.13 15.89-5.81l-7.73-6c-2.15 1.45-4.92 2.3-8.16 2.3-6.26 0-11.57-4.22-13.47-9.91l-7.98 6.19C6.51 42.62 14.62 48 24 48z" />
        </svg>
        {isBusy ? 'Opening Google...' : label}
      </button>
      {error && <p role="alert" className={`mt-3 ${getFormClasses(isDark).error}`}>{error}</p>}
    </div>
  );
}
