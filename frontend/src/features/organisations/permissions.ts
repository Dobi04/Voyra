import type { OrganisationRole } from '../../types/organisation';

export type OrganisationPermissions = {
  canViewMembers: boolean;
  /** Name, logo, description and type. */
  canEdit: boolean;
  /** Visibility, plan and prices. */
  canEditTerms: boolean;
  canAssignRoles: boolean;
  canTransfer: boolean;
  canDelete: boolean;
  canLeave: boolean;
  /** Whether a member with this role can be removed. */
  canRemove: (role: OrganisationRole) => boolean;
};

const nothing: OrganisationPermissions = {
  canViewMembers: false, canEdit: false, canEditTerms: false, canAssignRoles: false, canTransfer: false, canDelete: false, canLeave: false,
  canRemove: () => false,
};
const member: OrganisationPermissions = { ...nothing, canViewMembers: true, canLeave: true };

const permissionsByRole: Record<OrganisationRole, OrganisationPermissions> = {
  Owner: {
    canViewMembers: true, canEdit: true, canEditTerms: true, canAssignRoles: true, canTransfer: true, canDelete: true, canLeave: false,
    canRemove: (role) => role !== 'Owner',
  },
  Manager: { ...member, canEdit: true, canRemove: (role) => role !== 'Owner' && role !== 'Manager' },
  Organiser: member,
  Guide: member,
  Driver: member,
  Participant: member,
};

/**
 * What the page offers to a role in the organisation. This is only for display: the API decides.
 * A role that waits for two-factor authentication offers what every member has, and so does every role while the
 * organisation is suspended.
 */
export function getPermissions(role: OrganisationRole | null, isWaitingForMfa = false, isSuspended = false): OrganisationPermissions {
  if (!role) return nothing;
  // The same for a role this version does not know yet.
  return isWaitingForMfa || isSuspended ? member : permissionsByRole[role] ?? member;
}
