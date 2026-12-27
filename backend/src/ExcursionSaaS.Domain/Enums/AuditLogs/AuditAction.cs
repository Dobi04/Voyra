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
        OrganisationRoleChanged = 13
    }
}
