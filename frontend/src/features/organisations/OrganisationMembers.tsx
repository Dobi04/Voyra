import { useState } from 'react';
import { removeOrganisationMember } from '../../api/organisations';
import ConfirmDialog from '../../components/ConfirmDialog';
import { Pagination } from '../../components/Pagination';
import { formatDate } from '../../lib/format';
import { getFormClasses } from '../../lib/themeClasses';
import type { OrganisationMember } from '../../types/organisation';
import ChangeRoleDialog from './ChangeRoleDialog';
import type { OrganisationPermissions } from './permissions';
import { useOrganisationMembers } from './useOrganisationMembers';

type Props = {
  isDark: boolean;
  organisationId: number;
  permissions: OrganisationPermissions;
  onChanged: (message: string) => void;
};

export default function OrganisationMembers({ isDark, organisationId, permissions, onChanged }: Props) {
  const classes = getFormClasses(isDark);
  const query = useOrganisationMembers(organisationId);
  const [memberToRemove, setMemberToRemove] = useState<OrganisationMember | null>(null);
  const [memberToChange, setMemberToChange] = useState<OrganisationMember | null>(null);

  const handleRemove = async () => {
    if (!memberToRemove) return;
    await removeOrganisationMember(organisationId, memberToRemove.memberId);
    setMemberToRemove(null);
    query.reload();
    onChanged('Member removed.');
  };

  const handleRoleChanged = (username: string, role: string) => {
    setMemberToChange(null);
    query.reload();
    onChanged(`${username} now has the role ${role}.`);
  };

  return (
    <section className={classes.card} aria-labelledby="membersTitle">
      <h2 id="membersTitle" className={`text-lg font-bold ${classes.title}`}>Members</h2>
      {query.isLoading && query.items.length === 0 && <p className={`mt-3 text-sm ${classes.text}`}>Loading members...</p>}
      {query.error && <p role="alert" className={`mt-3 ${classes.error}`}>{query.error}</p>}
      <ul className={`mt-2 divide-y ${isDark ? 'divide-slate-800' : 'divide-slate-200'}`}>
        {query.items.map((member) => (
          <li key={member.memberId} className="flex min-h-16 flex-wrap items-center justify-between gap-3 py-3">
            <div className="min-w-0">
              <p className={`text-sm font-semibold wrap-anywhere ${classes.title}`}>{member.username}</p>
              <p className={`mt-1 text-xs ${classes.muted}`}>{member.role} · Joined {formatDate(member.joinedAt)}</p>
              {member.isWaitingForMfa && <p className={`mt-1 text-xs font-medium ${isDark ? 'text-brand-300' : 'text-brand-700'}`}>Waiting for two-factor authentication</p>}
            </div>
            <div className="flex flex-wrap gap-2">
              {permissions.canAssignRoles && member.role !== 'Owner' && (
                <button type="button" onClick={() => setMemberToChange(member)} aria-label={`Change role of ${member.username}`} className={classes.secondaryButton}>Change role</button>
              )}
              {permissions.canRemove(member.role) && (
                <button type="button" onClick={() => setMemberToRemove(member)} aria-label={`Remove ${member.username}`} className={classes.secondaryButton}>Remove</button>
              )}
            </div>
          </li>
        ))}
      </ul>
      {query.totalPages > 1 && <div className="mt-3"><Pagination isDark={isDark} page={query.page} totalPages={query.totalPages} totalCount={query.totalCount} onPageChange={query.setPage} /></div>}

      {memberToChange && (
        <ChangeRoleDialog isDark={isDark} organisationId={organisationId} member={memberToChange} onChanged={(role) => handleRoleChanged(memberToChange.username, role)} onClose={() => setMemberToChange(null)} />
      )}
      {memberToRemove && (
        <ConfirmDialog isDark={isDark} title="Remove member" confirmLabel="Remove member" busyLabel="Removing..." errorMessage="Failed to remove the member." onConfirm={handleRemove} onClose={() => setMemberToRemove(null)}>
          <p><strong className={`wrap-anywhere ${classes.title}`}>{memberToRemove.username}</strong> will lose access to what only members can see. If the organisation is public, they can join again.</p>
        </ConfirmDialog>
      )}
    </section>
  );
}
