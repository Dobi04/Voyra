export type AuditLogEntry = {
  id: number;
  entityName: string;
  entityId: string;
  action: number;
  userId: number | null;
  username: string;
  timestamp: string;
  oldValues: string | null;
  newValues: string | null;
  ipAddress: string | null;
};

export const AUDIT_ACTION_OPTIONS = ['Create', 'Update', 'Delete', 'Login', 'LoginFailed', 'PasswordReset', 'MfaEnabled', 'MfaDisabled', 'MfaAppReplaced', 'MfaRecoveryCodesCreated', 'MfaFailed', 'GoogleConnected', 'GoogleDisconnected', 'OrganisationRoleChanged', 'AccountDeletionRequested', 'AccountRestored', 'AccountDeleted', 'OwnershipOffered', 'OwnershipOfferAccepted', 'OwnershipOfferDeclined', 'OwnershipOfferExpired', 'OwnershipOfferCancelled', 'OwnershipTransferred', 'OrganisationSuspended', 'OrganisationReactivated'] as const;

export function formatAuditAction(action: number): string {
  return ['Create', 'Update', 'Delete', 'Login', 'Login Failed', 'Password Reset', 'MFA Enabled', 'MFA Disabled', 'MFA App Replaced', 'MFA Recovery Codes Created', 'MFA Failed', 'Google Connected', 'Google Disconnected', 'Organisation Role Changed', 'Account Deletion Requested', 'Account Restored', 'Account Deleted Permanently', 'Ownership Offered', 'Ownership Offer Accepted', 'Ownership Offer Declined', 'Ownership Offer Expired', 'Ownership Offer Cancelled', 'Ownership Transferred', 'Organisation Suspended', 'Organisation Reactivated'][action] ?? 'Unknown';
}