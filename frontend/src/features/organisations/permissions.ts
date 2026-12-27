import type { OrganisationRole } from '../../types/organisation';

export type OrganisationPermissions = {
  canViewMembers: boolean;
  canEdit: boolean;
  canRemoveMembers: boolean;
  canTransfer: boolean;
  canDelete: boolean;
  canLeave: boolean;
};

const nothing: OrganisationPermissions = {
  canViewMembers: false, canEdit: false, canRemoveMembers: false, canTransfer: false, canDelete: false, canLeave: false,
};
const member: OrganisationPermissions = { ...nothing, canViewMembers: true, canLeave: true };

const permissionsByRole: Record<OrganisationRole, OrganisationPermissions> = {
  Owner: { canViewMembers: true, canEdit: true, canRemoveMembers: true, canTransfer: true, canDelete: true, canLeave: false },
  Participant: member,
  Driver: member,
};

/** What the page offers to a role in the organisation. This is only for display: the API decides. */
export function getPermissions(role: OrganisationRole | null): OrganisationPermissions {
  // A role this version does not know yet gets what every member has.
  return role ? permissionsByRole[role] ?? member : nothing;
}
