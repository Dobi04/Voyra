import { useState } from 'react';
import { QRCodeSVG } from 'qrcode.react';
import { confirmMfaApp } from '../../../api/mfa';
import { getErrorMessage } from '../../../lib/http';
import { getFormClasses } from '../../../lib/themeClasses';
import type { MfaSetup } from '../../../types/mfa';
import CopyButton from './CopyButton';

type Props = {
  isDark: boolean;
  setup: MfaSetup;
  onConfirmed: (recoveryCodes: string[]) => void;
  onCancel: () => void;
};

/** Shows the key of a new authenticator app and checks its first code. The QR code is drawn in the browser. */
export default function ConnectAppForm({ isDark, setup, onConfirmed, onCancel }: Props) {
  const [code, setCode] = useState('');
  const [error, setError] = useState('');
  const [isBusy, setIsBusy] = useState(false);
  const classes = getFormClasses(isDark);

  const handleSubmit = async (event: React.FormEvent<HTMLFormElement>) => {
    event.preventDefault();
    setError('');
    setIsBusy(true);
    try {
      onConfirmed(await confirmMfaApp(code));
    } catch (requestError: unknown) {
      setCode('');
      setError(getErrorMessage(requestError, 'Something went wrong.'));
      setIsBusy(false);
    }
  };

  return (
    <div className="mt-4 grid items-start gap-6 md:grid-cols-2">
      <div>
        <p className={`text-sm leading-6 ${classes.text}`}>1. Scan the QR code with an authenticator app, such as Google Authenticator, Microsoft Authenticator or Aegis.</p>
        {/* Always dark on white, because many scanners cannot read inverted codes. */}
        <div className="mx-auto mt-4 w-fit rounded-2xl border border-slate-200 bg-white p-4">
          <QRCodeSVG value={setup.uri} size={192} title="QR code for the authenticator app" />
        </div>
        <p className={`mt-4 text-sm ${classes.text}`}>Cannot scan it? Type this key into the app:</p>
        <p className={`mt-2 font-mono text-sm font-semibold wrap-anywhere ${classes.title}`} data-testid="manual-key">{setup.manualKey.match(/.{1,4}/g)?.join(' ')}</p>
        <CopyButton text={setup.manualKey} label="Copy key" className={`mt-3 ${classes.secondaryButton}`} />
      </div>

      <form onSubmit={handleSubmit} className="space-y-4">
        <label className="block">
          <span className={`mb-2 block text-sm leading-6 ${classes.text}`}>2. Enter the 6-digit code that the app shows.</span>
          <input aria-label="Code from the new app" value={code} onChange={(event) => setCode(event.target.value.replace(/\D/g, ''))} required maxLength={6} pattern="[0-9]{6}" inputMode="numeric" autoComplete="one-time-code" className={`${classes.input} text-center text-lg tracking-widest`} />
        </label>
        <p className={`text-xs ${classes.muted}`}>Finish within 10 minutes. Nothing changes until this code is confirmed.</p>
        {error && <p role="alert" className={classes.error}>{error}</p>}
        <div className="flex flex-wrap gap-2">
          <button type="submit" disabled={isBusy} className={classes.primaryButton}>{isBusy ? 'Please wait...' : 'Confirm'}</button>
          <button type="button" onClick={onCancel} className={classes.secondaryButton}>Cancel</button>
        </div>
      </form>
    </div>
  );
}
