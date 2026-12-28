import { useCallback } from 'react';
import { Link, useOutletContext } from 'react-router-dom';
import { getAccountsWithoutMfa } from '../api/admin';
import { Pagination } from '../components/Pagination';
import { usePagedQuery } from '../hooks/usePagedQuery';
import type { LayoutOutletContext } from '../layouts/MainLayout';
import { getFormClasses } from '../lib/themeClasses';

const noFilters = {};

/** Accounts whose role requires two-factor authentication, but which have not turned it on. */
export default function AccountsWithoutMfaPage() {
  const outletContext = useOutletContext<LayoutOutletContext | undefined>();
  const isDark = outletContext?.theme === 'dark';
  const classes = getFormClasses(isDark);
  const loader = useCallback((_: typeof noFilters, page: number, pageSize: number) => getAccountsWithoutMfa(page, pageSize), []);
  const query = usePagedQuery(noFilters, 10, loader);

  return (
    <section className="space-y-4" aria-label="Administrators without two-factor authentication">
      <div className={classes.card}>
        <Link to="/admin" className={`text-sm ${classes.link}`}>Back to the admin panel</Link>
        <h1 className={`mt-3 text-2xl font-black ${classes.title}`}>Administrators without two-factor authentication</h1>
        <p className={`mt-3 text-sm leading-6 ${classes.text}`}>They can use Voyra only after they turn it on. The setup opens by itself when they sign in.</p>
      </div>

      {query.isLoading && <p className={`${classes.card} text-sm ${classes.text}`}>Loading accounts...</p>}
      {query.error && <p role="alert" className="rounded-2xl border border-rose-200 bg-rose-50 p-4 text-sm text-rose-700">{query.error}</p>}
      {!query.isLoading && !query.error && query.totalCount === 0 && <p className={`${classes.card} text-sm ${classes.text}`}>Every administrator uses two-factor authentication.</p>}

      <ul className="space-y-3">
        {query.items.map((account) => (
          <li key={account.id} className={classes.card}>
            <div className="flex items-start justify-between gap-3">
              <div className="min-w-0">
                <h2 className={`font-bold wrap-anywhere ${classes.title}`}>{account.username}</h2>
                <p className={`mt-1 text-sm wrap-anywhere ${classes.text}`}>{account.name} {account.surname} · {account.email}</p>
              </div>
              <span className={classes.badge}>{account.role}</span>
            </div>
          </li>
        ))}
      </ul>
      {query.totalPages > 1 && <Pagination isDark={isDark} page={query.page} totalPages={query.totalPages} totalCount={query.totalCount} onPageChange={query.setPage} />}
    </section>
  );
}
