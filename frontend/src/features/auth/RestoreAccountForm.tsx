import axios from 'axios';
import { useEffect, useState } from 'react';
import { getRestoreInfo, restoreAccount } from '../../api/accountDeletion';
import type { SignedInUser } from '../../api/auth';
import { formatDate } from '../../lib/format';
import { getErrorMessage } from '../../lib/http';
import { getFormClasses } from '../../lib/themeClasses';
import type { AccountRestoreInfo } from '../../types/accountDeletion';

type Props = {
  isDark: boolean;
  /** Leaves the account deleted. The text is the reason, or empty when the user chose it. */
  onBack: (message: string) => void;
  onSignedIn: (user: SignedInUser) => void;
};

/** Shown after a correct login to a deleted account. Nothing is restored until the user confirms it. */
export default function RestoreAccountForm({ isDark, onBack, onSignedIn }: Props) {
  const classes = getFormClasses(isDark);
  const [info, setInfo] = useState<AccountRestoreInfo | null>(null);
  const [error, setError] = useState('');
  const [isBusy, setIsBusy] = useState(false);

  useEffect(() => {
    let isCurrent = true;
    getRestoreInfo()
      .then((data) => { if (isCurrent) setInfo(data); })
      .catch((requestError: unknown) => { if (isCurrent) setError(getErrorMessage(requestError, 'Something went wrong. Please log in again.')); });
    return () => { isCurrent = false; };
  }, []);

  const handleRestore = async () => {
    setError('');
    setIsBusy(true);
    try {
      onSignedIn(await restoreAccount());
    } catch (requestError: unknown) {
      const message = getErrorMessage(requestError, 'Something went wrong.');
      // The login is valid for a few minutes only.
      if (axios.isAxiosError(requestError) && requestError.response?.status === 401) {
        onBack(message);
        return;
      }
      setError(message);
      setIsBusy(false);
    }
  };

  return (
    <div className="mt-4">
      <h2 className={`text-xl font-semibold ${classes.title}`}>Your account is deleted</h2>
      {info ? (
        <p className={`mt-3 text-sm leading-6 wrap-anywhere ${classes.text}`}>
          The data of <strong className={classes.title}>{info.username}</strong> will be deleted permanently on <strong className={classes.title}>{formatDate(info.deletionDate)}</strong>.
          Until then you can restore the account. Organisations that someone has already taken over stay with their new owners.
        </p>
      ) : !error && <p role="status" className={`mt-3 text-sm ${classes.text}`}>Loading...</p>}
      {error && <p role="alert" className={`mt-3 ${classes.error}`}>{error}</p>}
      <div className="mt-5 flex flex-col gap-2">
        {info && <button type="button" onClick={handleRestore} disabled={isBusy} className={classes.primaryButton}>{isBusy ? 'Restoring...' : 'Restore account'}</button>}
        <button type="button" onClick={() => onBack('')} disabled={isBusy} className={classes.secondaryButton}>{info ? 'Keep it deleted' : 'Back'}</button>
      </div>
    </div>
  );
}
