import { useState } from 'react';
import { offerOrganisation } from '../../api/organisations';
import ConfirmDialog from '../../components/ConfirmDialog';
import { getFormClasses } from '../../lib/themeClasses';
import type { OrganisationDetails, OrganisationMember } from '../../types/organisation';
import MemberPicker from './MemberPicker';
import { useOrganisationMembers } from './useOrganisationMembers';

type Props = {
  isDark: boolean;
  organisation: OrganisationDetails;
  onClose: () => void;
  onOffered: (candidate: string) => void;
};

export default function TransferOwnershipDialog({ isDark, organisation, onClose, onOffered }: Props) {
  const classes = getFormClasses(isDark);
  const query = useOrganisationMembers(organisation.id);
  const [newOwner, setNewOwner] = useState<OrganisationMember | null>(null);
  const hasNobody = !query.isLoading && !query.error && query.totalPages === 1 && query.items.every((member) => member.role === 'Owner');

  const handleConfirm = async () => {
    if (!newOwner) return;
    await offerOrganisation(organisation.id, newOwner.memberId);
    onOffered(newOwner.username);
  };

  return (
    <ConfirmDialog isDark={isDark} title="Transfer ownership" confirmLabel="Send offer" busyLabel="Sending..." errorMessage="Failed to send the offer." canConfirm={newOwner !== null} onConfirm={handleConfirm} onClose={onClose}>
      {hasNobody && <p>There is nobody to transfer to. The new owner must first join the organisation.</p>}
      <MemberPicker isDark={isDark} query={query} legend="New owner" selectedId={newOwner?.memberId ?? null} onSelect={setNewOwner} />
      {!hasNobody && (
        <>
          <p>
            <strong className={`wrap-anywhere ${classes.title}`}>{newOwner?.username ?? 'The member you choose'}</strong> gets an offer and has 7 days to accept or decline it. Until they accept, you stay the owner and nothing changes. You can withdraw the offer.
          </p>
          <p>
            If they accept, they become the owner and <strong className={classes.title}>you become a regular participant</strong>.
            You will no longer be able to edit or delete the organisation or remove members, and only the new owner can offer the ownership back to you.
            They need two-factor authentication to accept.
          </p>
        </>
      )}
    </ConfirmDialog>
  );
}
