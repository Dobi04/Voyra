import axios from 'axios';
import { useState } from 'react';
import type { ReactNode } from 'react';
import { leaveOrganisation } from '../../api/organisations';
import { withdrawOwnershipOffer } from '../../api/ownershipOffers';
import ConfirmDialog from '../../components/ConfirmDialog';
import { formatTimestamp } from '../../lib/format';
import { getErrorMessage } from '../../lib/http';
import { getFormClasses } from '../../lib/themeClasses';
import type { OrganisationDetails } from '../../types/organisation';
import DeleteOrganisationDialog from './DeleteOrganisationDialog';
import type { OrganisationPermissions } from './permissions';
import TransferOwnershipDialog from './TransferOwnershipDialog';

type Props = {
  isDark: boolean;
  organisation: OrganisationDetails;
  permissions: OrganisationPermissions;
  /** An offer was sent or withdrawn. The message says which. */
  onOfferChanged: (message: string) => void;
  /** The offer ended before it could be withdrawn, so the page is out of date. */
  onOfferClosed: (error: string) => void;
  onLeft: () => void;
  onDeleted: () => void;
};

type DialogName = 'transfer' | 'withdraw' | 'leave' | 'delete';

/** The actions that are hard to undo. They stay at the bottom of the page, away from everything else. */
export default function OrganisationSettings({ isDark, organisation, permissions, onOfferChanged, onOfferClosed, onLeft, onDeleted }: Props) {
  const classes = getFormClasses(isDark);
  const [openDialog, setOpenDialog] = useState<DialogName | null>(null);
  const close = () => setOpenDialog(null);
  const offer = organisation.pendingTransfer;

  const withdraw = async (offerId: number) => {
    try {
      await withdrawOwnershipOffer(offerId);
    } catch (error: unknown) {
      // 404 when it was accepted, because the user is no longer the owner.
      if (!axios.isAxiosError(error) || ![404, 409].includes(error.response?.status ?? 0)) throw error;
      close();
      onOfferClosed(error.response?.status === 404 ? 'The offer can no longer be withdrawn. The page shows the current owner.' : getErrorMessage(error, 'This offer is no longer open.'));
      return;
    }
    close();
    onOfferChanged('The offer was withdrawn. You are still the owner.');
  };

  const row = (title: string, description: string, button?: ReactNode) => (
    <li className="flex flex-col gap-3 py-4 last:pb-0 sm:flex-row sm:items-center sm:justify-between">
      <div className="min-w-0">
        <h3 className={`text-sm font-bold ${classes.title}`}>{title}</h3>
        <p className={`mt-1 text-sm leading-6 ${classes.text}`}>{description}</p>
      </div>
      {button}
    </li>
  );
  const button = (label: string, dialog: DialogName) => (
    <button type="button" onClick={() => setOpenDialog(dialog)} className={`shrink-0 ${classes.dangerButton}`}>{label}</button>
  );

  return (
    <section className={classes.card} aria-labelledby="settingsTitle">
      <h2 id="settingsTitle" className={`text-lg font-bold ${classes.title}`}>{permissions.canDelete ? 'Settings' : 'Membership'}</h2>
      <ul className={`mt-1 divide-y ${isDark ? 'divide-slate-800' : 'divide-slate-200'}`}>
        {permissions.canTransfer && (offer
          ? row('Transfer ownership', `Offered to ${offer.candidateUsername}, who can answer until ${formatTimestamp(offer.expiresAt)}. Until they accept, you are the owner.`, button('Withdraw offer', 'withdraw'))
          : row('Transfer ownership', 'Offer the organisation to another member. If they accept, you stay as a regular participant.', button('Transfer ownership', 'transfer')))}
        {permissions.canLeave
          ? row('Leave organisation', 'You will no longer be a member.', button('Leave organisation', 'leave'))
          : row('Leave organisation', 'The owner cannot leave. Transfer the ownership first, or delete the organisation.')}
        {permissions.canDelete && row('Delete organisation', 'Permanently delete the organisation and everything in it.', button('Delete organisation', 'delete'))}
      </ul>

      {openDialog === 'transfer' && <TransferOwnershipDialog isDark={isDark} organisation={organisation} onClose={close} onOffered={(candidate) => { close(); onOfferChanged(`The offer was sent to ${candidate}. You stay the owner until they accept it.`); }} />}
      {openDialog === 'withdraw' && offer && (
        <ConfirmDialog isDark={isDark} title="Withdraw the offer" confirmLabel="Withdraw offer" busyLabel="Withdrawing..." errorMessage="Failed to withdraw the offer."
          onConfirm={() => withdraw(offer.offerId)} onClose={close}>
          <p><strong className={`wrap-anywhere ${classes.title}`}>{offer.candidateUsername}</strong> will no longer be able to accept the organisation, and will be told by email. You can then offer it to someone else.</p>
        </ConfirmDialog>
      )}
      {openDialog === 'delete' && <DeleteOrganisationDialog isDark={isDark} organisation={organisation} onClose={close} onDeleted={onDeleted} />}
      {openDialog === 'leave' && (
        <ConfirmDialog isDark={isDark} title="Leave organisation" confirmLabel="Leave organisation" busyLabel="Leaving..." errorMessage="Failed to leave the organisation." onConfirm={async () => { await leaveOrganisation(organisation.id); onLeft(); }} onClose={close}>
          <p>
            You will no longer be a member of <strong className={`wrap-anywhere ${classes.title}`}>{organisation.organisationName}</strong>.{' '}
            {organisation.isSuspended
              ? 'You will not be able to see it or join again while it is suspended.'
              : organisation.visibility === 'Private'
              ? 'The organisation is private, so you will not be able to see it or join again on your own.'
              : 'You can join again later while the organisation is public.'}
          </p>
        </ConfirmDialog>
      )}
    </section>
  );
}
