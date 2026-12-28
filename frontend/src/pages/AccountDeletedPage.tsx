import { Link, useLocation, useOutletContext } from 'react-router-dom';
import type { LayoutOutletContext } from '../layouts/MainLayout';
import { formatDate } from '../lib/format';
import { getFormClasses } from '../lib/themeClasses';

/** Public, because deleting the account signs the user out. */
export default function AccountDeletedPage() {
  const outletContext = useOutletContext<LayoutOutletContext | undefined>();
  const classes = getFormClasses(outletContext?.theme === 'dark');
  const deletionDate = (useLocation().state as { deletionDate?: string } | null)?.deletionDate;

  return (
    <section className={`mx-auto max-w-lg ${classes.card}`} aria-label="Account deleted page">
      <h1 className={`text-2xl font-black ${classes.title}`}>Your account is deleted</h1>
      <p role="status" className={`mt-3 text-sm leading-6 ${classes.text}`}>
        {deletionDate
          ? <>You can restore it until <strong className={classes.title}>{formatDate(deletionDate)}</strong>. Log in as usual and confirm it. After that, your data is deleted permanently.</>
          : 'You can restore it for 30 days after the deletion. Log in as usual and confirm it.'}
        {' '}We have also sent you an email with the date.
      </p>
      <Link to="/" className={`mt-5 inline-block ${classes.secondaryButton}`}>Go to the home page</Link>
    </section>
  );
}
