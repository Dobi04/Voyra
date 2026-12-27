import { useState } from 'react';
import type { ReactNode } from 'react';
import { getErrorMessage } from '../lib/http';
import { getFormClasses } from '../lib/themeClasses';
import Dialog from './Dialog';

type Props = {
  isDark: boolean;
  title: string;
  confirmLabel: string;
  busyLabel: string;
  errorMessage: string;
  canConfirm?: boolean;
  /** Closing or leaving the page after success is up to the caller. */
  onConfirm: () => Promise<void>;
  onClose: () => void;
  children: ReactNode;
};

/** Asks before an action that is hard to undo. It stays open and says why when the action fails. */
export default function ConfirmDialog({ isDark, title, confirmLabel, busyLabel, errorMessage, canConfirm = true, onConfirm, onClose, children }: Props) {
  const classes = getFormClasses(isDark);
  const [isBusy, setIsBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const handleSubmit = async (event: React.FormEvent<HTMLFormElement>) => {
    event.preventDefault();
    if (!canConfirm || isBusy) return;
    setIsBusy(true);
    setError(null);
    try {
      await onConfirm();
    } catch (requestError: unknown) {
      setError(getErrorMessage(requestError, errorMessage));
    } finally {
      setIsBusy(false);
    }
  };

  return (
    <Dialog isDark={isDark} title={title} onClose={onClose} isBusy={isBusy}>
      <form onSubmit={handleSubmit} className={`space-y-5 text-sm leading-6 ${classes.text}`}>
        {children}
        {error && <p role="alert" className={classes.error}>{error}</p>}
        <div className="flex flex-col-reverse gap-3 sm:flex-row sm:justify-end">
          <button type="button" onClick={onClose} disabled={isBusy} className={classes.secondaryButton}>Cancel</button>
          <button type="submit" disabled={!canConfirm || isBusy} className={classes.dangerButton}>{isBusy ? busyLabel : confirmLabel}</button>
        </div>
      </form>
    </Dialog>
  );
}
