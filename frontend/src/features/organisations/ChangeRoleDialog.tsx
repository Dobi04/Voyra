import { useEffect, useState } from 'react';
import { changeMemberRole, getAssignableRoles } from '../../api/organisations';
import ConfirmDialog from '../../components/ConfirmDialog';
import { getErrorMessage } from '../../lib/http';
import { getFormClasses } from '../../lib/themeClasses';
import type { AssignableRole, OrganisationMember } from '../../types/organisation';

type Props = {
  isDark: boolean;
  organisationId: number;
  member: OrganisationMember;
  onClose: () => void;
  onChanged: (role: string) => void;
};

/** The API sends the roles with their descriptions, so a new one appears here without a change. */
export default function ChangeRoleDialog({ isDark, organisationId, member, onClose, onChanged }: Props) {
  const classes = getFormClasses(isDark);
  const [roles, setRoles] = useState<AssignableRole[] | null>(null);
  const [loadError, setLoadError] = useState<string | null>(null);
  const [selected, setSelected] = useState<string>(member.role);
  const newRole = roles?.find(({ role }) => role === selected && role !== member.role);

  useEffect(() => {
    let isCurrent = true;
    getAssignableRoles(organisationId)
      .then((data) => { if (isCurrent) setRoles(data); })
      .catch((requestError: unknown) => { if (isCurrent) setLoadError(getErrorMessage(requestError, 'Failed to load the roles.')); });
    return () => { isCurrent = false; };
  }, [organisationId]);

  const handleConfirm = async () => {
    if (!newRole) return;
    await changeMemberRole(organisationId, member.memberId, newRole.role);
    onChanged(newRole.role);
  };

  return (
    <ConfirmDialog isDark={isDark} title="Change role" confirmLabel="Change role" busyLabel="Changing..." errorMessage="Failed to change the role." isDangerous={false} canConfirm={newRole !== undefined} onConfirm={handleConfirm} onClose={onClose}>
      {!roles && !loadError && <p>Loading roles...</p>}
      {loadError && <p role="alert" className={classes.error}>{loadError}</p>}
      {roles && (
        <fieldset>
          <legend className={`${classes.label} wrap-anywhere`}>Role of {member.username}</legend>
          <div className="space-y-2">
            {roles.map(({ role, description, requiresMfa }) => (
              <label key={role} className={`flex cursor-pointer items-start gap-3 rounded-xl border px-4 py-3 ${isDark ? 'border-slate-700 hover:bg-slate-800' : 'border-slate-200 hover:bg-slate-50'}`}>
                <input type="radio" name="role" checked={selected === role} onChange={() => setSelected(role)} className="mt-1 h-4 w-4 shrink-0 accent-brand-500" />
                <span className="min-w-0">
                  <span className={`block font-semibold ${classes.title}`}>{role} {role === member.role && <span className={`font-normal ${classes.muted}`}>(current)</span>}</span>
                  <span className="block">{description}</span>
                  {requiresMfa && <span className={`mt-1 block font-medium ${isDark ? 'text-brand-300' : 'text-brand-700'}`}>Works only after the member turns on two-factor authentication.</span>}
                </span>
              </label>
            ))}
          </div>
        </fieldset>
      )}
      {newRole && (
        <p>
          <strong className={`wrap-anywhere ${classes.title}`}>{member.username}</strong> will change from {member.role} to <strong className={classes.title}>{newRole.role}</strong>, and will get an email about it.
        </p>
      )}
    </ConfirmDialog>
  );
}
