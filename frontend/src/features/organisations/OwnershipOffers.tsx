import { useEffect, useState } from 'react';
import { acceptOwnershipOffer, declineOwnershipOffer, getOwnershipOffers } from '../../api/ownershipOffers';
import Dialog from '../../components/Dialog';
import OrganisationLogo from '../../components/OrganisationLogo';
import { useMfaStatus } from '../../hooks/useMfaStatus';
import { formatTimestamp } from '../../lib/format';
import { getErrorMessage } from '../../lib/http';
import { getFormClasses } from '../../lib/themeClasses';
import type { OwnershipOffer } from '../../types/organisation';
import OwnerMfaNotice from './OwnerMfaNotice';

type Props = { isDark: boolean; onAccepted: () => void };

/** Organisations that the user can take over because their owners have deleted their accounts. */
export default function OwnershipOffers({ isDark, onAccepted }: Props) {
  const classes = getFormClasses(isDark);
  const [offers, setOffers] = useState<OwnershipOffer[]>([]);
  const [opened, setOpened] = useState<OwnershipOffer | null>(null);
  const [message, setMessage] = useState('');
  const [error, setError] = useState('');

  const [version, setVersion] = useState(0);
  const reload = () => setVersion((current) => current + 1);

  useEffect(() => {
    let isCurrent = true;
    getOwnershipOffers()
      .then((data) => { if (isCurrent) setOffers(data); })
      // Not the text from the API: the list of organisations on the same page may show it too.
      .catch(() => { if (isCurrent) setError('Offers to take over organisations could not be loaded. Reload the page to see them.'); });
    return () => { isCurrent = false; };
  }, [version]);

  const finish = (text: string) => {
    setOpened(null);
    setMessage(text);
    setError('');
    reload();
  };

  return (
    <>
      {message && <p role="status" className={`${classes.card} ${classes.success}`}>{message}</p>}
      {error && <p role="alert" className={`${classes.card} ${classes.error}`}>{error}</p>}
      {offers.map((offer) => (
        <article key={offer.id} className={`flex flex-col gap-4 rounded-2xl border p-5 sm:flex-row sm:items-center sm:justify-between ${isDark ? 'border-brand-500/40 bg-brand-500/10' : 'border-brand-300 bg-brand-50'}`}>
          <div className="flex min-w-0 items-center gap-3">
            <OrganisationLogo name={offer.organisationName} logo={offer.organisationLogo} sizeClasses="h-12 w-12" />
            <div className="min-w-0">
              <h2 className={`font-bold wrap-anywhere ${classes.title}`}>{offer.organisationName} needs a new owner</h2>
              <p className={`mt-1 text-sm ${classes.text}`}>You can take over until {formatTimestamp(offer.expiresAt)}.</p>
              <OfferMfaReminder isDark={isDark} />
            </div>
          </div>
          <button type="button" onClick={() => setOpened(offer)} aria-label={`Answer the offer for ${offer.organisationName}`} className={`shrink-0 ${classes.primaryButton}`}>Answer</button>
        </article>
      ))}
      {opened && (
        <OfferDialog
          isDark={isDark}
          offer={opened}
          onClose={() => setOpened(null)}
          onAccepted={() => { finish(`You are now the owner of ${opened.organisationName}.`); onAccepted(); }}
          onDeclined={() => finish(`You declined to take over ${opened.organisationName}.`)}
          onFailed={reload}
        />
      )}
    </>
  );
}

/** On the card too, because a Manager without two-factor authentication is reminded wherever the organisation is shown. */
function OfferMfaReminder({ isDark }: { isDark: boolean }) {
  const { isOff } = useMfaStatus();
  if (!isOff) return null;
  return <div className="mt-3"><OwnerMfaNotice isDark={isDark}>Turn it on before you accept.</OwnerMfaNotice></div>;
}

type DialogProps = { isDark: boolean; offer: OwnershipOffer; onClose: () => void; onAccepted: () => void; onDeclined: () => void; onFailed: () => void };

function OfferDialog({ isDark, offer, onClose, onAccepted, onDeclined, onFailed }: DialogProps) {
  const classes = getFormClasses(isDark);
  const mfa = useMfaStatus();
  const [isBusy, setIsBusy] = useState(false);
  const [error, setError] = useState('');

  const answer = async (request: (id: number) => Promise<void>, onDone: () => void) => {
    setError('');
    setIsBusy(true);
    try {
      await request(offer.id);
      onDone();
    } catch (requestError: unknown) {
      setError(getErrorMessage(requestError, 'Your answer could not be saved.'));
      setIsBusy(false);
      onFailed(); // The offer may no longer be open.
    }
  };

  return (
    <Dialog isDark={isDark} title={`Take over ${offer.organisationName}?`} onClose={onClose} isBusy={isBusy}>
      <div className={`space-y-4 text-sm leading-6 ${classes.text}`}>
        <p>Its owner has left Voyra. If you accept, you become the owner right away: you manage the organisation and its members, and you can also delete it or transfer it to someone else.</p>
        <p>You can answer until <strong className={classes.title}>{formatTimestamp(offer.expiresAt)}</strong>. "Not now" only closes this window. "Decline" is final.</p>
        {mfa.isOff && <OwnerMfaNotice isDark={isDark}>Turn it on first, and then come back to accept. You can decline without it.</OwnerMfaNotice>}
        {error && <p role="alert" className={classes.error}>{error}</p>}
        <div className="flex flex-col gap-3 sm:flex-row sm:justify-end">
          <button type="button" onClick={onClose} disabled={isBusy} className={classes.secondaryButton}>Not now</button>
          <button type="button" onClick={() => answer(declineOwnershipOffer, onDeclined)} disabled={isBusy} className={classes.dangerButton}>Decline</button>
          {!mfa.isOff && <button type="button" onClick={() => answer(acceptOwnershipOffer, onAccepted)} disabled={isBusy || mfa.isLoading} className={classes.primaryButton}>Accept</button>}
        </div>
      </div>
    </Dialog>
  );
}
