import { useState } from 'react';
import { transferOrganisation } from '../../api/organisations';
import ConfirmDialog from '../../components/ConfirmDialog';
import { Pagination } from '../../components/Pagination';
import { getFormClasses } from '../../lib/themeClasses';
import type { OrganisationDetails, OrganisationMember } from '../../types/organisation';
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
  const candidates = query.items.filter((member) => member.memberId !== organisation.ownerId);
  const hasNobody = !query.isLoading && !query.error && query.totalPages === 1 && candidates.length === 0;

  const handleConfirm = async () => {
    if (!newOwner) return;
    await transferOrganisation(organisation.id, newOwner.memberId);
    onTransferred(newOwner.username);
  };

  return (
    <ConfirmDialog isDark={isDark} title="Transfer ownership" confirmLabel="Transfer ownership" busyLabel="Transferring..." errorMessage="Failed to transfer the ownership." canConfirm={newOwner !== null} onConfirm={handleConfirm} onClose={onClose}>
      {query.isLoading && query.items.length === 0 && <p>Loading members...</p>}
      {query.error && <p role="alert" className={classes.error}>{query.error}</p>}
      {hasNobody && <p>There is nobody to transfer to. The new owner must first join the organisation.</p>}
      {candidates.length > 0 && (
        <fieldset>
          <legend className={classes.label}>New owner</legend>
          <div className="space-y-2">
            {candidates.map((member) => (
              <label key={member.memberId} className={`flex cursor-pointer items-center gap-3 rounded-xl border px-4 py-3 ${isDark ? 'border-slate-700 hover:bg-slate-800' : 'border-slate-200 hover:bg-slate-50'}`}>
                <input type="radio" name="newOwner" checked={newOwner?.memberId === member.memberId} onChange={() => setNewOwner(member)} className="h-4 w-4 shrink-0 accent-brand-500" />
                <span className={`min-w-0 font-semibold wrap-anywhere ${classes.title}`}>{member.username}</span>
                <span className={`ml-auto shrink-0 text-xs ${classes.muted}`}>{member.role}</span>
              </label>
            ))}
          </div>
        </fieldset>
      )}
      {query.totalPages > 1 && <Pagination isDark={isDark} page={query.page} totalPages={query.totalPages} totalCount={query.totalCount} onPageChange={query.setPage} />}
      {!hasNobody && (
        <p>
          <strong className={`wrap-anywhere ${classes.title}`}>{newOwner?.username ?? 'The member you choose'}</strong> will become the owner, and <strong className={classes.title}>you will become a regular participant</strong>.
          You will no longer be able to edit or delete the organisation or remove members, and only the new owner can give the ownership back.
        </p>
      )}
    </ConfirmDialog>
  );
}
