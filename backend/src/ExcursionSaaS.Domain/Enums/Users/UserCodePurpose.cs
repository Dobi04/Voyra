namespace ExcursionSaaS.Domain.Enums.Users
{
    /// <summary>A code works only for the action it was created for.</summary>
    public enum UserCodePurpose
    {
        PasswordReset = 0,
        MfaSetup = 1,
        GoogleConnect = 2,
        GoogleDisconnect = 3,
        AccountDelete = 4
    }
}
