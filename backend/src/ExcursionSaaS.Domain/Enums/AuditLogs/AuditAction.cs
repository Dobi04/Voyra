namespace ExcursionSaaS.Domain.Enums.AuditLogs
{
    public enum AuditAction
    {
        Create = 0,
        Update = 1,
        Delete = 2,
        Login = 3,
        LoginFailed = 4,
        PasswordReset = 5,
        MfaEnabled = 6,
        MfaDisabled = 7,
        MfaAppReplaced = 8,
        MfaRecoveryCodesCreated = 9,
        MfaFailed = 10,
        GoogleConnected = 11,
        GoogleDisconnected = 12,
        OrganisationRoleChanged = 13,
        AccountDeletionRequested = 14,
        AccountRestored = 15,
        AccountDeleted = 16,
        OwnershipOffered = 17,
        OwnershipOfferAccepted = 18,
        OwnershipOfferDeclined = 19,
        OwnershipOfferExpired = 20,
        OwnershipOfferCancelled = 21,
        OwnershipTransferred = 22,
        OrganisationSuspended = 23,
        OrganisationReactivated = 24
    }
}
