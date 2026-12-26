import { useEffect, useState } from 'react';
import { Link } from 'react-router-dom';
import { getAccountsWithoutMfa } from '../../api/admin';
import { getErrorMessage } from '../../lib/http';
import { getFormClasses } from '../../lib/themeClasses';

/** How many administrators have no two-factor authentication, with a link to the list. */
export default function AdminMfaCard({ isDark }: { isDark: boolean }) {
  const [count, setCount] = useState<number | null>(null);
  const [error, setError] = useState('');
  const classes = getFormClasses(isDark);

  useEffect(() => {
    let isCurrent = true;
    getAccountsWithoutMfa(1, 1)
      .then((result) => { if (isCurrent) setCount(result.totalCount); })
      .catch((requestError: unknown) => { if (isCurrent) setError(getErrorMessage(requestError, 'Failed to load the number of administrators.')); });
    return () => { isCurrent = false; };
  }, []);

  return (
    <div className={`flex flex-wrap items-center justify-between gap-4 ${classes.card}`}>
      <div>
        <h2 className={`text-lg font-bold ${classes.title}`}>Administrators without two-factor authentication</h2>
        {error
          ? <p role="alert" className={`mt-1 ${classes.error}`}>{error}</p>
          : <p className={`mt-1 text-2xl font-black ${classes.title}`} data-testid="admins-without-mfa">{count ?? '...'}</p>}
      </div>
      <Link to="/admin/mfa" className={classes.secondaryButton}>View list</Link>
    </div>
  );
}
