import { useState } from 'react';
import { transferOrganisation } from '../../api/organisations';
import ConfirmDialog from '../../components/ConfirmDialog';
import { getFormClasses } from '../../lib/themeClasses';
import type { OrganisationDetails, OrganisationMember } from '../../types/organisation';
import MemberPicker from './MemberPicker';
import { useOrganisationMembers } from './useOrganisationMembers';

type Props = {
  isDark: boolean;
  organisation: OrganisationDetails;
  onClose: () => void;
  onTransferred: (newOwner: string) => void;
};

export default function TransferOwnershipDialog({ isDark, organisation, onClose, onTransferred }: Props) {
  const classes = getFormClasses(isDark);
  const query = useOrganisationMembers(organisation.id);
  const [newOwner, setNewOwner] = useState<OrganisationMember | null>(null);
  const hasNobody = !query.isLoading && !query.error && query.totalPages === 1 && query.items.every((member) => member.role === 'Owner');

  const handleConfirm = async () => {
    if (!newOwner) return;
    await transferOrganisation(organisation.id, newOwner.memberId);
    onTransferred(newOwner.username);
  };

  return (
    <ConfirmDialog isDark={isDark} title="Transfer ownership" confirmLabel="Transfer ownership" busyLabel="Transferring..." errorMessage="Failed to transfer the ownership." canConfirm={newOwner !== null} onConfirm={handleConfirm} onClose={onClose}>
      {hasNobody && <p>There is nobody to transfer to. The new owner must first join the organisation.</p>}
      <MemberPicker isDark={isDark} query={query} legend="New owner" selectedId={newOwner?.memberId ?? null} onSelect={setNewOwner} />
      {!hasNobody && (
        <p>
          <strong className={`wrap-anywhere ${classes.title}`}>{newOwner?.username ?? 'The member you choose'}</strong> will become the owner, and <strong className={classes.title}>you will become a regular participant</strong>.
          You will no longer be able to edit or delete the organisation or remove members, and only the new owner can give the ownership back.
          The new owner needs two-factor authentication. If they have not turned it on yet, nothing changes.
        </p>
      )}
    </ConfirmDialog>
  );
}
