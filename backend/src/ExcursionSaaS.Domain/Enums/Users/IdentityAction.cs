namespace ExcursionSaaS.Domain.Enums.Users
{
    /// <summary>
    /// An action that needs identity to be confirmed again. A Google confirmation works only for the action it was
    /// created for, so every new action needs its own value.
    /// </summary>
    public enum IdentityAction
    {
        MfaSetup,
        MfaReplaceApp,
        MfaNewRecoveryCodes,
        MfaDisable,
        GoogleConnect,
        GoogleDisconnect,
        AccountDelete
    }
}
